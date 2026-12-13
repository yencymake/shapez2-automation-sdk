using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation.Cli;

internal static class Program
{
    private static int Main(string[] args) => new AutomationCli(args).Run();
}

internal static class AppConstants
{
    public const string CliVersion = "0.1.0";
    public const int ProtocolVersion = 1;
    public const string ToolName = "shapez2-automation";
    public const string BridgeModId = "local.Shapez2AutomationBridge";
    public const string BridgeDirectoryName = Shapez2AutomationPaths.BridgeDirectoryName;
}

internal sealed partial class AutomationCli
{
    private readonly string[] args;
    private readonly TextWriter outWriter;
    private readonly TextWriter errWriter;
    private readonly string? repoRootOverride;
    private readonly JsonSerializerOptions jsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private DirectoryInfo repoRoot = new(Directory.GetCurrentDirectory());
    private DirectoryInfo root = DefaultRoot();
    private double timeoutSeconds = 10.0d;
    private bool strictExitCode;

    public AutomationCli(string[] args, TextWriter? outputWriter = null, TextWriter? errorWriter = null, string? repoRootOverride = null)
    {
        this.args = args;
        outWriter = outputWriter ?? Console.Out;
        errWriter = errorWriter ?? Console.Error;
        this.repoRootOverride = repoRootOverride;
    }

    public int Run()
    {
        try
        {
            repoRoot = !string.IsNullOrWhiteSpace(repoRootOverride) ? new DirectoryInfo(repoRootOverride) : FindRepoRoot();
            var remaining = ParseGlobalOptions(args.ToList());
            if (remaining.Count == 0 || remaining[0] is "-h" or "--help")
            {
                PrintUsage();
                return remaining.Count == 0 ? 2 : 0;
            }

            string command = remaining[0];
            if (remaining.Skip(1).Any(token => token is "-h" or "--help"))
            {
                PrintCommandUsage(command);
                return 0;
            }
            var options = OptionBag.Parse(remaining.Skip(1));
            strictExitCode |= options.Has("strict-exit-code");
            ValidateCommandOptions(command, options);

            switch (command)
            {
                case "version":
                case "about":
                    PrintJson(BuildVersion());
                    return 0;
                case "state":
                case "launch-status":
                    PrintJson(ReadLaunchState());
                    return 0;
                case "next-step":
                    PrintJson(BuildNextStep());
                    return 0;
                case "failure-bundle":
                    PrintJson(BuildFailureBundle(options));
                    return 0;
                case "smoke":
                    PrintJson(RunSmoke(options));
                    return 0;
            }

            if (ModsOptions.ContainsKey(command))
            {
                JsonObject modsResponse = RunModsCommand(command, options);
                PrintJson(modsResponse);
                return StrictResultCode(modsResponse, strictExitCode);
            }

            if (TryRunWorkflowCommand(command, options, out JsonNode workflowResponse))
            {
                PrintJson(workflowResponse);
                return StrictResultCode(workflowResponse, strictExitCode);
            }

            var request = BuildBridgeRequest(command, options);
            if (options.Has("acceptance-token")) request.Values["acceptanceToken"] = options.RequireString("acceptance-token");
            JsonNode response;
            if ((command == "create-fixture-batch" && options.Has("wait-ready")) || (command == "delete-islands" && options.Has("wait-complete")))
            {
                response = new AutomationBridgeClient(root.FullName).SendAndWaitAsync(
                    new BridgeCommand(request.Op, request.Values),
                    command == "delete-islands" ? "island_operation_status" : "fixture_batch_status",
                    command == "delete-islands" ? "planToken" : "operationId", TimeSpan.FromSeconds(timeoutSeconds)).GetAwaiter().GetResult();
            }
            else
            {
                response = SendCommand(request.Op, request.Values);
            }

            if (command == "capabilities")
            {
                response = FilterCapabilitiesResponse(response, options);
            }

            PrintJson(response);
            return StrictResultCode(response, strictExitCode);
        }
        catch (CliException ex)
        {
            errWriter.WriteLine(ex.Message);
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            errWriter.WriteLine($"{ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static int StrictResultCode(JsonNode response, bool strict)
    {
        if (!strict || response is not JsonObject obj) return 0;
        JsonObject statusSource = obj["data"] as JsonObject ?? obj;
        string state = ReadString(statusSource, "completionState", ReadString(statusSource, "completionStatus", ReadString(statusSource, "status", ReadString(statusSource, "state", ""))));
        if (state.Equals("pending", StringComparison.OrdinalIgnoreCase)) return 4;
        if (state.Equals("unknown", StringComparison.OrdinalIgnoreCase)) return 5;
        if (obj["ok"]?.GetValue<bool>() != false) return 0;
        return 3;
    }

    private List<string> ParseGlobalOptions(List<string> tokens)
    {
        var remaining = new List<string>();
        for (int index = 0; index < tokens.Count; index++)
        {
            string token = tokens[index];
            if (token == "--root")
            {
                root = new DirectoryInfo(RequireValue(tokens, ref index, "--root"));
            }
            else if (token == "--timeout")
            {
                timeoutSeconds = ParseDouble(RequireValue(tokens, ref index, "--timeout"), "--timeout");
            }
            else if (token == "--strict-exit-code")
            {
                strictExitCode = true;
            }
            else
            {
                remaining.AddRange(tokens.Skip(index));
                break;
            }
        }

        return remaining;
    }

    private BridgeRequest BuildBridgeRequest(string command, OptionBag options)
    {
        return command switch
        {
            "capabilities" => new("capabilities"),
            "doctor" => new("doctor"),
            "latest-failure" => new("latest_failure", ("limit", options.GetInt("limit", 20))),
            "cleanup-bridge-files" => BuildCleanupRequest(options),
            "ping" => new("ping"),
            "status" => new("status"),
            "runtime-conditions-snapshot" => new("runtime_conditions_snapshot", ("policy", options.GetString("policy", ""))),
            "feature-services" or "feature-action" or "feature-operation-status" or "feature-io-snapshot" => BuildFeatureServiceRequest(command, options),
            "island-origin-lookup" => new("island_origin_lookup", ("origins", options.RequireString("origins"))),
            "definition-status" => new("definition_status"),
            "building-definition-status" => new("building_definition_status", ("filter", options.GetString("filter", "")), ("limit", options.GetInt("limit", 200))),
            "building-runtime-snapshot" => new("building_runtime_snapshot", ("definitionFilter", options.GetString("definition-filter", "")), ("islandId", options.GetNullableUInt("island-id")), ("limit", options.GetInt("limit", 200))),
            "building-configuration" => new("building_configuration", ("buildingId", options.RequireInt("building-id"))),
            "set-building-configuration" => BuildBuildingConfigurationRequest(options),
            "generator-quota" => BuildGeneratorQuotaRequest(options),
            "building-acceptance-scope" => BuildConfirmedWriteRequest("building-acceptance-scope", "confirm-probe", "building_acceptance_scope", options,
                ("action", options.RequireString("action")), ("islandIds", options.GetString("island-ids", "")), ("acceptanceToken", options.GetString("token", "")), ("confirmProbe", "true")),
            "generator-quota-probe" => BuildConfirmedWriteRequest("generator-quota-probe", "confirm-probe", "generator_quota_probe", options,
                ("itemBuildingId", options.RequireInt("item-building-id")), ("secondItemBuildingId", options.RequireInt("second-item-building-id")),
                ("fluidBuildingId", options.RequireInt("fluid-building-id")), ("confirmProbe", "true")),
            "edit-building" => BuildEditBuildingRequest(options),
            "coordinate-overlay" => new("coordinate_overlay", ("enabled", ReadOverlayEnabled(options)), ("maxLabels", options.GetNullableInt("max-labels"))),
            "menu-status" => new("menu_status"),
            "open-test-save" => BuildWriteRequest("open-test-save", "open_test_save", options, waitForMenu: true),
            "list-islands" => new("list_islands", ("limit", options.GetInt("limit", 80)), ("offset", options.GetInt("offset", 0))),
            "port-flow-snapshot" => new("port_flow_snapshot", ("islandId", options.RequireInt("id")), ("includeInternalFluidPorts", options.Has("include-internal-fluid-ports") ? "true" : null)),
            "port-flow-observation" => BuildPortFlowObservationRequest(options),
            "notch-port-pair-probe" => new("notch_port_pair_probe", ("buildingId", options.RequireInt("id"))),
            "platform-equivalence-snapshot" => new("platform_equivalence_snapshot", ("ids", options.RequireString("ids")), ("labels", options.GetString("labels", "")), ("includeInternalFluidPorts", options.Has("exclude-internal-fluid-ports") ? "false" : "true")),
            "graphics-settings-snapshot" => new("graphics_settings_snapshot", ("capture", options.Has("observe-only") ? "false" : "true")),
            "graphics-settings-minimal" => BuildWriteRequest("graphics-settings-minimal", "graphics_settings_minimal", options, ("snapshotToken", options.RequireString("token"))),
            "graphics-settings-set" => BuildWriteRequest("graphics-settings-set", "graphics_settings_set", options, ("snapshotToken", options.RequireString("token")), ("optionId", options.RequireString("option")), ("value", options.RequireString("value"))),
            "graphics-settings-restore" => BuildWriteRequest("graphics-settings-restore", "graphics_settings_restore", options, ("snapshotToken", options.RequireString("token"))),
            "ui-snapshot" => new("ui_snapshot", ("limit", options.GetInt("limit", 120)), ("filter", options.GetString("filter", "")), ("includeInactive", options.Has("include-inactive") ? "true" : null)),
            "viewport-snapshot" => new("viewport_snapshot"),
            "player-action-history-snapshot" => new("player_action_history_snapshot"),
            "placement-observation-start" => BuildWriteRequest("placement-observation-start", "placement_observation_start", options),
            "placement-observation-read" => new("placement_observation_read"),
            "placement-observation-stop" => BuildWriteRequest("placement-observation-stop", "placement_observation_stop", options),
            "ui-button-status" => BuildUiButtonRequest(options, false),
            "screen-hit-probe" => new("screen_hit_probe", ("x", options.GetNullableDouble("x")), ("y", options.GetNullableDouble("y")), ("mustBeSelectable", options.Has("include-nonselectable") ? "false" : "true")),
            "focus-island" => new("focus_island", ("islandId", options.RequireInt("id")), ("viewPreset", options.GetString("view-preset", "")), ("zoom", options.GetNullableDouble("zoom")), ("nativeZoom", options.GetNullableDouble("native-zoom")), ("angle", options.GetNullableDouble("angle")), ("rotationDegrees", options.GetNullableDouble("rotation-degrees"))),
            "focus-position" => new("focus_position", ("x", options.RequireDouble("x")), ("y", options.RequireDouble("y")), ("z", options.GetInt("z", 0)), ("zoom", options.GetNullableDouble("zoom")), ("angle", options.GetNullableDouble("angle")), ("rotationDegrees", options.GetNullableDouble("rotation-degrees"))),
            "focus-chunk" => new("focus_chunk", ("x", options.RequireInt("x")), ("y", options.RequireInt("y")), ("z", options.GetInt("z", 0)), ("zoom", options.GetNullableDouble("zoom")), ("angle", options.GetNullableDouble("angle")), ("rotationDegrees", options.GetNullableDouble("rotation-degrees"))),
            "capture-screenshot" => new("capture_screenshot", ("path", options.RequireString("path")), ("superSize", options.GetInt("super-size", 1))),
            "focus-island-screenshot" => new("focus_island_screenshot", ("islandId", options.RequireInt("id")), ("path", options.RequireString("path")), ("viewPreset", options.GetString("view-preset", "")), ("zoom", options.GetNullableDouble("zoom")), ("nativeZoom", options.GetNullableDouble("native-zoom")), ("angle", options.GetNullableDouble("angle")), ("rotationDegrees", options.GetNullableDouble("rotation-degrees")), ("superSize", options.GetInt("super-size", 1))),
            "click-ui-button" => BuildUiButtonRequest(options, true),
            "copy-selection" => BuildWriteRequest("copy-selection", "copy_selection", options),
            "paste-selection" => BuildWriteRequest("paste-selection", "paste_selection", options, ("blueprintToken", options.RequireString("token"))),
            "confirm-blueprint-placement-at-coordinate" => BuildWriteRequest("confirm-blueprint-placement-at-coordinate", "confirm_blueprint_placement_at_coordinate", options, ("x", options.RequireInt("x")), ("y", options.RequireInt("y")), ("z", options.GetInt("z", 0)), ("rotation", options.GetInt("rotation", 0))),
            "select-island" => BuildWriteRequest("select-island", "select_island", options, ("islandId", options.RequireInt("id"))),
            "select-islands" => BuildWriteRequest("select-islands", "select_islands", options, ("islandIds", options.RequireString("island-ids"))),
            "island-batch-snapshot" => new("island_batch_snapshot", ("islandIds", options.RequireString("island-ids")), ("coordinateSpace", options.GetString("coordinate-space", "global"))),
            "delete-islands" => BuildDeleteIslandsRequest(options),
            "create-fixture-batch" => BuildFixtureBatchRequest(options),
            "fixture-batch-status" => new("fixture_batch_status", ("operationId", options.RequireString("operation-id"))),
            "island-operation-status" => new("island_operation_status", ("planToken", options.RequireString("plan-token"))),
            "ui-buttons" => new("ui_buttons", ("filter", options.GetString("filter", "")), ("includeInactive", options.Has("include-inactive") ? "true" : "false"), ("limit", options.GetInt("limit", 100))),
            "place-fixture-island" => BuildFixtureRequest(options),
            "set-research-level-fixture" => BuildResearchFixtureRequest(options),
            "delete-island" => BuildWriteRequest("delete-island", "delete_island", options, ("islandId", options.RequireInt("id"))),
            "delete-building-action" => BuildDeleteBuildingActionRequest(options),
            "undo-player-action" => BuildWriteRequest("undo-player-action", "undo_player_action", options),
            "start-island-blueprint-preview" => BuildWriteRequest("start-island-blueprint-preview", "start_island_blueprint_preview", options, ("islandId", options.RequireInt("id"))),
            "start-blueprint-file-preview" => BuildWriteRequest("start-blueprint-file-preview", "start_blueprint_file_preview", options, ("path", options.RequireString("path"))),
            "stop-blueprint" => BuildWriteRequest("stop-blueprint", "stop_blueprint", options),
            "save-game" => BuildWriteRequest("save-game", "save_game", options),
            _ => throw new CliException($"Unknown command: {command}", 2),
        };
    }

    private static BridgeRequest BuildCleanupRequest(OptionBag options)
    {
        if (!options.Has("confirm-cleanup"))
        {
            throw new CliException("cleanup-bridge-files deletes old bridge outbox/processed files; use --confirm-cleanup");
        }

        return new BridgeRequest(
            "cleanup_bridge_files",
            ("maxAgeHours", options.GetDouble("max-age-hours", 24.0d)),
            ("confirmCleanup", "true"));
    }

    private BridgeRequest BuildDeleteBuildingActionRequest(OptionBag options)
    {
        if (!options.Has("confirm-delete-building"))
        {
            throw new CliException("delete-building-action removes one building; use --confirm-delete-building");
        }

        return BuildWriteRequest(
            "delete-building-action",
            "delete_building_action",
            options,
            ("buildingId", options.RequireInt("id")),
            ("confirmDeleteBuilding", "true"));
    }

    private BridgeRequest BuildResearchFixtureRequest(OptionBag options)
    {
        if (!options.Has("confirm-research-fixture"))
            throw new CliException("set-research-level-fixture requires --confirm-research-fixture; restore the original level and do not save temporary levels");
        return BuildWriteRequest("set-research-level-fixture", "set_research_level_fixture", options,
            ("researchId", options.RequireString("research-id")), ("level", options.RequireInt("level")),
            ("confirmResearchFixture", "true"));
    }

    private BridgeRequest BuildFixtureRequest(OptionBag options)
    {
        bool dryRun = options.Has("dry-run");
        if (!dryRun)
        {
            RequireWrite(options, "place-fixture-island");
        }

        var request = new BridgeRequest(
            "place_fixture_island",
            ("allowWrite", options.Has("allow-write") ? "true" : null),
            ("platformDefinition", options.GetString("platform-definition", "Foundation_1x1")),
            ("x", options.GetInt("x", 12000)),
            ("y", options.GetInt("y", 12000)),
            ("z", options.GetInt("z", 0)),
            ("rotation", options.GetInt("rotation", 0)),
            ("buildingCount", options.GetValues("building").Count),
            ("dryRun", dryRun ? "true" : null));

        int index = 1;
        foreach (string spec in options.GetValues("building"))
        {
            string[] parts = spec.Split(':');
            if (parts.Length != 5)
            {
                throw new CliException("--building must use definition:x:y:z:rotation");
            }

            string prefix = $"building{index}";
            request.Values[$"{prefix}Definition"] = parts[0];
            request.Values[$"{prefix}X"] = ParseInt(parts[1], "--building x").ToString(CultureInfo.InvariantCulture);
            request.Values[$"{prefix}Y"] = ParseInt(parts[2], "--building y").ToString(CultureInfo.InvariantCulture);
            request.Values[$"{prefix}Z"] = ParseInt(parts[3], "--building z").ToString(CultureInfo.InvariantCulture);
            request.Values[$"{prefix}Rotation"] = ParseInt(parts[4], "--building rotation").ToString(CultureInfo.InvariantCulture);
            index++;
        }

        var configuredBuildingIndices = new HashSet<int>();
        foreach (string spec in options.GetValues("building-resource-item"))
        {
            int separator = spec.IndexOf(':');
            if (separator <= 0 || separator == spec.Length - 1)
            {
                throw new CliException("--building-resource-item must use oneBasedBuildingIndex:shapeHash");
            }

            int buildingIndex = ParseInt(spec.Substring(0, separator), "--building-resource-item building index");
            string shapeHash = spec.Substring(separator + 1);
            if (buildingIndex < 1 || buildingIndex >= index)
            {
                throw new CliException($"--building-resource-item index {buildingIndex} is outside the declared building list");
            }
            if (string.IsNullOrWhiteSpace(shapeHash))
            {
                throw new CliException("--building-resource-item shape hash cannot be empty");
            }
            if (!configuredBuildingIndices.Add(buildingIndex))
            {
                throw new CliException($"--building-resource-item repeats building index {buildingIndex}");
            }

            request.Values[$"building{buildingIndex}ResourceItemCode"] = shapeHash;
        }

        return request;
    }

    private BridgeRequest BuildConfirmedWriteRequest(
        string commandName,
        string confirmOption,
        string op,
        OptionBag options,
        params (string Key, object? Value)[] values)
    {
        if (!options.Has(confirmOption))
        {
            throw new CliException($"{commandName} changes game state; use --{confirmOption}");
        }

        return BuildWriteRequest(commandName, op, options, waitForMenu: false, values);
    }

    private BridgeRequest BuildWriteRequest(
        string commandName,
        string op,
        OptionBag options,
        params (string Key, object? Value)[] values)
    {
        return BuildWriteRequest(commandName, op, options, waitForMenu: false, values);
    }

    private BridgeRequest BuildWriteRequest(
        string commandName,
        string op,
        OptionBag options,
        bool waitForMenu,
        params (string Key, object? Value)[] values)
    {
        RequireWrite(options, commandName);
        if (waitForMenu)
        {
            WaitForMainMenu();
        }

        var request = new BridgeRequest(op, values);
        request.Values["allowWrite"] = "true";
        return request;
    }
}
