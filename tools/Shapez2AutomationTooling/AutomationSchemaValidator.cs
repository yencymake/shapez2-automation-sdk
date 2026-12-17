using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal static class AutomationSchemaValidator
{
    private static readonly string[] RequiredSchemas =
    [
        "automation-fixture.schema.json",
        "automation-scenario.schema.json",
        "capabilities.schema.json",
        "command-file.schema.json",
        "response-envelope.schema.json",
        "state.schema.json",
        "runtime-conditions-snapshot.schema.json",
        "feature-service.schema.json",
        "graphics-settings-snapshot.schema.json",
        "layout-plan.schema.json",
        "automation-workflow.schema.json",
    ];

    private static readonly HashSet<string> SupportedControlPaths =
    [
        "game-controller",
        "game-event",
        "mod-service",
        "ui-input",
        "fixture-only",
        "legacy-duplicate",
        "read-only",
    ];

    private static readonly Dictionary<string, string> ControlPathPolicy = new(StringComparer.Ordinal)
    {
        ["copy_selection"] = "game-event",
        ["paste_selection"] = "game-event",
        ["click_ui_button"] = "game-event",
        ["delete_island"] = "game-event",
        ["delete_islands"] = "game-event",
        ["confirm_blueprint_placement_at_coordinate"] = "game-controller",
        ["select_island"] = "game-controller",
        ["select_islands"] = "game-controller",
        ["port_flow_observation"] = "mod-service",
        ["runtime_conditions_snapshot"] = "read-only",
        ["feature_services"] = "read-only",
        ["feature_action"] = "mod-service",
        ["feature_operation_status"] = "read-only",
        ["feature_io_snapshot"] = "read-only",
        ["placement_observation_start"] = "mod-service",
        ["placement_observation_stop"] = "mod-service",
        ["place_fixture_island"] = "game-controller",
        ["create_fixture_batch"] = "game-controller",
        ["generator_quota"] = "fixture-only",
        ["generator_quota_probe"] = "fixture-only",
        ["building_acceptance_scope"] = "fixture-only",
        ["delete_building_action"] = "fixture-only",
        ["set_research_level_fixture"] = "fixture-only",
    };

    internal static readonly string[] ReleaseDocs =
    [
        "docs/README.md",
        "docs/guides/automation-bridge-install.md",
        "docs/guides/automation-bridge-compatibility.md",
        "docs/internal/bridge-compatibility-boundary.md",
        "docs/internal/native-placement-compatibility.md",
        "docs/guides/internal-blueprint-copy-paste.md",
        "docs/guides/graphics-settings.md",
        "docs/guides/building-editing.md",
        "docs/guides/batch-operations.md",
        "docs/guides/usability-workflows.md",
        "docs/guides/session-probe-runner.md",
        "docs/guides/feature-services.md",
        "docs/internal/building-acceptance.md",
        "docs/guides/native-sdk-reference.md",
        "docs/guides/csharp-toolchain.md",
        "docs/guides/mod-toggle.md",
        "docs/guides/test-save-profile.md",
        "docs/internal/placement-event-observation.md",
        "docs/guides/automation-bridge-known-limitations.md",
        "docs/guides/automation-bridge-contributing.md",
        "docs/guides/automation-bridge-changelog.md",
        "docs/guides/automation-bridge.md",
        "docs/guides/automation-ai-skill.md",
        "docs/guides/automation-bridge-protocol.md",
        "docs/guides/automation-bridge-roadmap.md",
        "docs/guides/automation-bridge-release.md",
        "docs/guides/automation-bridge-release-zip.md",
        "docs/zh-CN/README.md",
        "docs/zh-CN/guides/automation-bridge-install.md",
        "docs/zh-CN/guides/automation-bridge-compatibility.md",
        "docs/zh-CN/guides/internal-blueprint-copy-paste.md",
        "docs/zh-CN/guides/graphics-settings.md",
        "docs/zh-CN/guides/building-editing.md",
        "docs/zh-CN/guides/batch-operations.md",
        "docs/zh-CN/guides/usability-workflows.md",
        "docs/zh-CN/guides/session-probe-runner.md",
        "docs/zh-CN/guides/feature-services.md",
        "docs/zh-CN/guides/native-sdk-reference.md",
        "docs/zh-CN/guides/csharp-toolchain.md",
        "docs/zh-CN/guides/mod-toggle.md",
        "docs/zh-CN/guides/test-save-profile.md",
        "docs/zh-CN/guides/automation-bridge-known-limitations.md",
        "docs/zh-CN/guides/automation-bridge-contributing.md",
        "docs/zh-CN/guides/automation-bridge-changelog.md",
        "docs/zh-CN/guides/automation-bridge.md",
        "docs/zh-CN/guides/automation-ai-skill.md",
        "docs/zh-CN/guides/automation-bridge-protocol.md",
        "docs/zh-CN/guides/automation-bridge-roadmap.md",
        "docs/zh-CN/guides/automation-bridge-release.md",
        "docs/zh-CN/guides/automation-bridge-release-zip.md",
        "docs/internal/project-split.md",
    ];

    private static readonly string[] ForbiddenOsInputMarkers =
    [
        "DllImport(\"user32.dll\")",
        "user32.dll",
        "DllImport",
        "SendInput(",
        "SetCursorPos(",
        "GetForegroundWindow(",
        "GetWindowThreadProcessId(",
        "GetCursorPos(",
        "mouse_event(",
        "keybd_event(",
        "NativeWindowsInput",
        "pendingNativeInputs",
    ];

    private static readonly string[] ProfileOnlyLiterals =
    [
        "shapez2-1.3.0-rc1-coordinate-placement-v1",
        "\"1.3.0-rc1\"",
        "\"6000.3.28f1 (8f082d2fe476)\"",
    ];

    internal sealed record ValidationResult(
        bool Ok,
        int SchemaCount,
        int CommandCount,
        int ControlPathParityCount,
        string SelectIslandsControlPath,
        int ScenarioCount,
        int ScenarioFixtureReferenceCount,
        string CompatibilityBoundary,
        string SourceContract,
        string BridgeIndependence);

    private sealed record CommandInfo(
        string Op,
        string Cli,
        string Phase,
        bool RequiresWrite,
        bool Destructive,
        string Summary,
        string[] Parameters)
    {
        internal string Category => GetCategory(Op, Cli, Phase);

        internal string GetStability(HashSet<string> explicitExperimentalOps) =>
            explicitExperimentalOps.Contains(Op) || Destructive ? "experimental" : "stable";
    }

    private sealed record ControlPathParse(
        Dictionary<string, string> EarlyPaths,
        string ReadOnlyPath,
        Dictionary<string, string> SwitchPaths,
        string DefaultPath);

    internal static ValidationResult Validate(DirectoryInfo root)
    {
        string schemaDirectory = Path.Combine(root.FullName, "schemas", "shapez2-automation");
        Dictionary<string, JsonObject> schemas = LoadSchemas(schemaDirectory);
        string bridgeRoot = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge");
        string bridgePath = Path.Combine(bridgeRoot, "AutomationBridge.cs");
        string routerPath = Path.Combine(bridgeRoot, "Core", "AutomationBridge.CommandRouter.cs");
        string routerText = ReadRequired(routerPath);
        string bridgeText = string.Join(
            Environment.NewLine,
            new[]
            {
                bridgePath,
                routerPath,
                Path.Combine(bridgeRoot, "Core", "AutomationBridge.JsonAndIo.cs"),
                Path.Combine(bridgeRoot, "Modules", "AutomationBridge.MetaAndMenu.cs"),
                Path.Combine(bridgeRoot, "Modules", "AutomationBridge.ViewportAndScreenshots.cs"),
                Path.Combine(bridgeRoot, "Modules", "AutomationBridge.Ui.cs"),
                Path.Combine(bridgeRoot, "Modules", "AutomationBridge.ActionsAndDefinitions.cs"),
                Path.Combine(bridgeRoot, "Modules", "AutomationBridge.PortEquivalence.cs"),
            }.Select(ReadRequired));
        JsonObject manifest = ParseObject(Path.Combine(bridgeRoot, "manifest.json"));
        Require(manifest["Assemblies"] != null, "Bridge manifest has no Assemblies entry");
        List<CommandInfo> commands = ExtractCommands(routerText, routerPath);
        HashSet<string> explicitExperimentalOps = ParseStabilityPolicy(routerText, routerPath, commands);

        JsonObject capabilities = schemas["capabilities.schema.json"];
        JsonObject commandSchema = capabilities["$defs"]?.AsObject()["commandDescriptor"]?.AsObject()
            ?? throw new InvalidOperationException("capabilities.schema.json is missing $defs.commandDescriptor");
        ValidateCommandRegistry(commands, commandSchema, explicitExperimentalOps);
        ValidateRouterCompleteness(commands, routerText);

        ControlPathParse controlPath = ParseControlPath(routerText, routerPath);
        ValidateControlPathParity(commands, controlPath);
        ValidateControlPathMutationDetection(commands, routerText, routerPath);
        ValidateRuntimeConditionsContract(root, commands, bridgeText, schemas["state.schema.json"], schemas["runtime-conditions-snapshot.schema.json"], schemas["response-envelope.schema.json"]);
        foreach (string parameter in new[] { "expectedBridgeProcessId", "expectedBridgeInstanceId", "expectedSavegameUuid", "policy" })
            Require(schemas["command-file.schema.json"]["properties"]?[parameter] is JsonObject,
                "command-file parameter schema must be inside properties: " + parameter);

        string controllerPath = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Adapters", "CoordinateBlueprintPlacementController.cs");
        string compatibilityPath = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Compatibility", "CoordinateBlueprintPlacementCompatibility.cs");
        string cliPath = Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "Program.cs");
        string mcpPath = Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp", "Program.cs");
        string controllerText = ReadRequired(controllerPath);
        string compatibilityText = ReadRequired(compatibilityPath);
        string cliText = ReadRequired(cliPath);
        string mcpText = ReadRequired(mcpPath);

        ValidateFocusCoordinateContract(bridgeText, bridgePath);
        ValidateIslandOriginLookupContract(root, commands, bridgeText, cliText);
        ValidateCoordinateControllerContract(commands, explicitExperimentalOps, bridgeText, controllerText, compatibilityText, cliText, mcpText);
        ValidateCompatibilityBoundaryContract(root, controllerText, compatibilityText, compatibilityPath);
        ValidateNativeInputSafetyContract(root, commands, bridgeText);
        InternalBlueprintBehaviorChecks.Run();
        ValidateInternalBlueprintContract(root, commands, explicitExperimentalOps, bridgeText, cliText);
        ValidateBridgeIndependenceContract(root, mcpText);
        ValidateCapabilitiesExample(commands, capabilities, explicitExperimentalOps);
        ValidateDocumentationLinks(root);

        (int scenarioCount, int fixtureCount) = ValidateScenarios(
            root,
            schemas["automation-scenario.schema.json"],
            schemas["automation-fixture.schema.json"]);

        return new ValidationResult(
            true,
            schemas.Count,
            commands.Count,
            commands.Count,
            ControlPath(commands, "select_islands", true, controlPath),
            scenarioCount,
            fixtureCount,
            "passed",
            "passed",
            "passed");
    }

    private static Dictionary<string, JsonObject> LoadSchemas(string directory)
    {
        if (!Directory.Exists(directory)) throw new InvalidOperationException($"Schema directory not found: {directory}");
        Dictionary<string, JsonObject> schemas = new(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(directory, "*.schema.json").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            JsonObject schema = ParseObject(path);
            foreach (string key in new[] { "$schema", "title", "type" })
                if (schema[key] == null) throw new InvalidOperationException($"{path}: missing schema metadata {key}");
            schemas[Path.GetFileName(path)] = schema;
        }
        if (schemas.Count == 0) throw new InvalidOperationException($"No schema files found in {directory}");
        foreach (string required in RequiredSchemas)
            if (!schemas.ContainsKey(required)) throw new InvalidOperationException($"Missing schema: {required}");
        return schemas;
    }

    private static List<CommandInfo> ExtractCommands(string source, string sourcePath)
    {
        Regex descriptor = new(
            "new CommandDescriptor\\(\\\"(?<op>[^\\\"]+)\\\",\\s*\\\"(?<cli>[^\\\"]+)\\\",\\s*\\\"(?<phase>[^\\\"]+)\\\",\\s*(?<write>true|false),\\s*(?<destructive>true|false),\\s*\\\"(?<summary>(?:[^\\\"\\\\]|\\\\.)*)\\\"(?<tail>[^)]*)\\)",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        List<CommandInfo> commands = [];
        foreach (Match match in descriptor.Matches(source))
        {
            string summary = Regex.Unescape(match.Groups["summary"].Value);
            string[] parameters = Regex.Matches(match.Groups["tail"].Value, "\\\"([^\\\"]+)\\\"")
                .Select(parameter => parameter.Groups[1].Value)
                .ToArray();
            commands.Add(new CommandInfo(
                match.Groups["op"].Value,
                match.Groups["cli"].Value,
                match.Groups["phase"].Value,
                bool.Parse(match.Groups["write"].Value),
                bool.Parse(match.Groups["destructive"].Value),
                summary,
                parameters));
        }
        if (commands.Count == 0) throw new InvalidOperationException($"{sourcePath}: no CommandDescriptor entries found");
        return commands;
    }

    private static HashSet<string> ParseStabilityPolicy(string source, string sourcePath, List<CommandInfo> commands)
    {
        string method = ExtractMethodBody(source, "private static string GetStability", sourcePath);
        if (!method.Contains("return \"experimental\";", StringComparison.Ordinal) ||
            !method.Contains("return destructive ? \"experimental\" : \"stable\";", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{sourcePath}: GetStability fallback contract changed");
        }

        var registeredOps = commands.Select(c => c.Op).ToHashSet(StringComparer.Ordinal);
        var explicitExperimentalOps = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(method, "string\\.Equals\\(op,\\s*\\\"(?<op>[^\\\"]+)\\\",\\s*StringComparison\\.Ordinal\\)"))
        {
            string op = match.Groups["op"].Value;
            Require(registeredOps.Contains(op), $"{sourcePath}: GetStability references unregistered command '{op}'");
            explicitExperimentalOps.Add(op);
        }

        Require(explicitExperimentalOps.Count > 0, $"{sourcePath}: no explicit experimental ops found in GetStability");
        return explicitExperimentalOps;
    }

    private static void ValidateCommandRegistry(List<CommandInfo> commands, JsonObject commandSchema, HashSet<string> explicitExperimentalOps)
    {
        HashSet<string> ops = new(StringComparer.Ordinal);
        HashSet<string> cliNames = new(StringComparer.Ordinal);
        foreach (CommandInfo command in commands)
        {
            string stability = command.GetStability(explicitExperimentalOps);
            JsonObject value = new()
            {
                ["op"] = command.Op,
                ["cli"] = command.Cli,
                ["phase"] = command.Phase,
                ["category"] = command.Category,
                ["stability"] = stability,
                ["controlPath"] = ExpectedControlPath(command.Op, command.RequiresWrite),
                ["requiresWrite"] = command.RequiresWrite,
                ["destructive"] = command.Destructive,
                ["summary"] = command.Summary,
                ["parameters"] = new JsonArray(command.Parameters.Select(parameter => JsonValue.Create(parameter)).ToArray()),
            };
            ValidateValue(value, commandSchema, $"command[{command.Op}]", commandSchema);
            if (!ops.Add(command.Op)) throw new InvalidOperationException($"duplicate command op: {command.Op}");
            if (!cliNames.Add(command.Cli)) throw new InvalidOperationException($"duplicate command cli: {command.Cli}");
            if (command.Destructive && !command.RequiresWrite) throw new InvalidOperationException($"destructive command must require write: {command.Op}");
            if (command.RequiresWrite && !command.Parameters.Contains("allowWrite", StringComparer.Ordinal))
                throw new InvalidOperationException($"write command missing allowWrite parameter marker: {command.Op}");
            if (IsUnsupportedExtension(command.Category, stability))
                throw new InvalidOperationException($"bridge command registry contains an unsupported extension command: {command.Op}");
        }
    }

    private static void ValidateRouterCompleteness(List<CommandInfo> commands, string routerText)
    {
        HashSet<string> routedOps = Regex.Matches(
            routerText,
            "Register(?:Session|SessionWrite|Menu)Route\\(\\\"(?<op>[^\\\"]+)\\\"")
            .Select(match => match.Groups["op"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (CommandInfo command in commands)
        {
            Require(routedOps.Contains(command.Op), $"command registered in CommandRegistry has no route in CommandRouter: {command.Op}");
        }
    }

    private static void ValidateControlPathParity(List<CommandInfo> commands, ControlPathParse parsed)
    {
        foreach (CommandInfo command in commands)
        {
            string expected = ExpectedControlPath(command.Op, command.RequiresWrite);
            string actual = ControlPath(commands, command.Op, command.RequiresWrite, parsed);
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                throw new InvalidOperationException($"control path drift for {command.Op}: canonical={expected}, C#={actual}");
        }
    }

    private static void ValidateControlPathMutationDetection(List<CommandInfo> commands, string source, string sourcePath)
    {
        string mutated = Regex.Replace(
            source,
            "(case \\\"select_islands\\\":.*?return \\\")game-controller(\\\";)",
            "$1ui-input$2",
            RegexOptions.Singleline);
        if (mutated == source) throw new InvalidOperationException($"{sourcePath}: control path negative-test setup failed");
        ControlPathParse mutatedParse = ParseControlPath(mutated, sourcePath);
        bool detected = false;
        try { ValidateControlPathParity(commands, mutatedParse); }
        catch (InvalidOperationException exception) when (exception.Message.Contains("select_islands", StringComparison.Ordinal)) { detected = true; }
        if (!detected) throw new InvalidOperationException("C# control path mutation was not detected");

        Dictionary<string, string> mutatedCanonical = new(ControlPathPolicy, StringComparer.Ordinal)
        {
            ["select_islands"] = "ui-input",
        };
        string actual = ControlPath(commands, "select_islands", true, ParseControlPath(source, sourcePath));
        if (string.Equals(mutatedCanonical["select_islands"], actual, StringComparison.Ordinal))
            throw new InvalidOperationException("canonical control path mutation was not detected");
    }

    private static ControlPathParse ParseControlPath(string source, string sourcePath)
    {
        string method = ExtractMethodBody(source, "private static string GetControlPath", sourcePath);
        Match readOnlyMatch = Regex.Match(method, "if\\s*\\(\\s*!requiresWrite\\s*\\)\\s*\\{\\s*return \\\"(?<path>[^\\\"]+)\\\";", RegexOptions.Singleline);
        if (!readOnlyMatch.Success) throw new InvalidOperationException($"{sourcePath}: GetControlPath read-only clause missing");
        string readOnlyPath = readOnlyMatch.Groups["path"].Value;
        ValidateControlPath(readOnlyPath, sourcePath);

        string switchBody = ExtractBlockAfterToken(method, "switch (normalized)", sourcePath);
        Dictionary<string, string> switchPaths = new(StringComparer.Ordinal);
        Regex caseGroup = new("(?<cases>(?:case\\s+\\\"[^\\\"]+\\\"\\s*:\\s*)+)return\\s+\\\"(?<path>[^\\\"]+)\\\";", RegexOptions.Singleline);
        foreach (Match match in caseGroup.Matches(switchBody))
        {
            string path = match.Groups["path"].Value;
            ValidateControlPath(path, sourcePath);
            foreach (Match caseMatch in Regex.Matches(match.Groups["cases"].Value, "case\\s+\\\"([^\\\"]+)\\\""))
            {
                string op = caseMatch.Groups[1].Value;
                if (!switchPaths.TryAdd(op, path)) throw new InvalidOperationException($"{sourcePath}: duplicate GetControlPath op {op}");
            }
        }
        Match defaultMatch = Regex.Match(switchBody, "default\\s*:\\s*return\\s+\\\"(?<path>[^\\\"]+)\\\";", RegexOptions.Singleline);
        if (!defaultMatch.Success) throw new InvalidOperationException($"{sourcePath}: GetControlPath default missing");
        string defaultPath = defaultMatch.Groups["path"].Value;
        ValidateControlPath(defaultPath, sourcePath);
        return new ControlPathParse(new Dictionary<string, string>(StringComparer.Ordinal), readOnlyPath, switchPaths, defaultPath);
    }

    private static string ControlPath(List<CommandInfo> commands, string op, bool requiresWrite, ControlPathParse parsed)
    {
        string normalized = op.ToLowerInvariant();
        if (parsed.EarlyPaths.TryGetValue(normalized, out string? early)) return early;
        if (!requiresWrite) return parsed.ReadOnlyPath;
        return parsed.SwitchPaths.TryGetValue(normalized, out string? selected) ? selected : parsed.DefaultPath;
    }

    private static string ExpectedControlPath(string op, bool requiresWrite)
    {
        if (!requiresWrite) return "read-only";
        return ControlPathPolicy.TryGetValue(op.ToLowerInvariant(), out string? path) ? path : "game-controller";
    }

    private static void ValidateControlPath(string path, string sourcePath)
    {
        if (!SupportedControlPaths.Contains(path)) throw new InvalidOperationException($"{sourcePath}: unsupported control path {path}");
    }

    private static void ValidateFocusCoordinateContract(string bridgeText, string bridgePath)
    {
        string focusPosition = ExtractMethodBody(bridgeText, "private string FocusPosition", bridgePath);
        string focusChunk = ExtractMethodBody(bridgeText, "private string FocusChunk", bridgePath);
        Require(focusPosition.Contains("GetFloat(command, \"x\"", StringComparison.Ordinal) && focusPosition.Contains("GetFloat(command, \"y\"", StringComparison.Ordinal), "focus-position must retain raw world-space float coordinates");
        Require(focusChunk.Contains("new GlobalChunkCoordinate(", StringComparison.Ordinal) && focusChunk.Contains("chunk.ToCenter_W()", StringComparison.Ordinal), "focus-chunk must resolve GlobalChunkCoordinate.ToCenter_W()");
        Require(bridgeText.Contains("\"focus_chunk\"", StringComparison.Ordinal) && bridgeText.Contains("\"focus-chunk\"", StringComparison.Ordinal), "focus-chunk must be registered and dispatched");
        foreach (string marker in new[] { "BuildCoordinatePlacementDiagnosticsJson", "AppendCoordinatePlacementDiagnosticsJson", "\"requestedChunkX\"", "\"resolvedWorldX\"", "\"actualViewportCenterX\"", "\"actualCameraCenterX\"", "\"projectedScreenX\"", "\"projectedDepth\"", "\"screenWidth\"", "\"inViewport\"", "\"placementKind\"", "\"frameNumber\"" })
            Require(bridgeText.Contains(marker, StringComparison.Ordinal), $"coordinate diagnostics marker missing: {marker}");
        Require(focusChunk.Contains("new CoordinatePlacementDiagnostics(chunk)", StringComparison.Ordinal), "focus-chunk must defer shared diagnostics until viewport stabilization");
    }

    private static void ValidateIslandOriginLookupContract(
        DirectoryInfo root,
        List<CommandInfo> commands,
        string bridgeText,
        string cliText)
    {
        CommandInfo command = commands.FirstOrDefault(candidate => candidate.Op == "island_origin_lookup")
            ?? throw new InvalidOperationException("island origin lookup command is missing from the registry");
        Require(command.Cli == "island-origin-lookup" && command.Phase == "session", "island origin lookup command identity drifted");
        Require(!command.RequiresWrite && !command.Destructive, "island origin lookup must stay read-only");
        Require(command.Parameters.SequenceEqual(new[] { "origins" }, StringComparer.Ordinal), "island origin lookup parameters drifted");

        string lookupPath = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Modules", "AutomationBridge.IslandOriginLookup.cs");
        string lookup = ReadRequired(lookupPath);
        foreach (string marker in new[]
        {
            "MaxIslandOriginLookupCoordinates = 8",
            "MaxIslandOriginLookupMatchesPerCoordinate = 2",
            "encodedOrigins.Split(';')",
            "entry.Split(',')",
            "seen.Add(origin)",
            "session.MapModel.Islands",
            "scannedBuildingCount += island.BuildingsCount",
            "island.Position.x",
            "island.Position.y",
            "island.Position.z",
            "bucket.MatchCount++",
            "bucket.Matches.Count < MaxIslandOriginLookupMatchesPerCoordinate",
        }) Require(lookup.Contains(marker, StringComparison.Ordinal), $"island origin lookup safety marker missing: {marker}");

        Require(bridgeText.Contains("RegisterSessionRoute(\"island_origin_lookup\"", StringComparison.Ordinal), "island origin lookup dispatch is missing");
        Require(cliText.Contains("\"island-origin-lookup\" => new(\"island_origin_lookup\"", StringComparison.Ordinal), "island origin lookup CLI mapping is missing");

        string listIslands = ExtractMethodBody(bridgeText, "private string BuildIslandsJson", "AutomationBridge.MetaAndMenu.cs");
        Require(listIslands.Contains("Math.Min(limit, 500)", StringComparison.Ordinal) &&
            listIslands.Contains("session.MapModel.Islands.Skip(offset).Take(safeLimit)", StringComparison.Ordinal) &&
            bridgeText.Contains("BuildIslandsJson(s, GetInt(cmd, \"limit\", 80), GetInt(cmd, \"offset\", 0))", StringComparison.Ordinal) &&
            cliText.Contains("\"list-islands\" => new(\"list_islands\", (\"limit\", options.GetInt(\"limit\", 80)), (\"offset\", options.GetInt(\"offset\", 0)))", StringComparison.Ordinal),
            "list-islands must preserve the capped ordered default page and expose additive offset pagination");
    }

    private static void ValidateCoordinateControllerContract(List<CommandInfo> commands, HashSet<string> explicitExperimentalOps, string bridge, string controller, string compatibility, string cli, string mcp)
    {
        foreach (string marker in new[]
        {
            "new CommandDescriptor(\"confirm_blueprint_placement_at_coordinate\", \"confirm-blueprint-placement-at-coordinate\"",
            "RegisterSessionWriteRoute(\"confirm_blueprint_placement_at_coordinate\"",
            "coordinateBlueprintPlacementController.Start(session, id, op, target, ParseRotation(rotation));",
            "WriteCoordinateBlueprintPlacementCompletion(session);",
            "AppendJsonProperty(data, \"nativeValidObserved\"",
            "AppendJsonProperty(data, \"coordinatePlacementProfileId\"",
            "AppendJsonProperty(data, \"mapObserved\"",
            "AppendJsonProperty(data, \"cleanupFailed\"",
        }) Require(bridge.Contains(marker, StringComparison.Ordinal), $"coordinate bridge contract marker missing: {marker}");

        string coordinate = ExtractMethodBody(bridge, "private string ConfirmBlueprintPlacementAtCoordinate", "AutomationBridge.ActionsAndDefinitions.cs");
        Require(!coordinate.Contains("\"pending\":true", StringComparison.Ordinal) && coordinate.Contains("return null;", StringComparison.Ordinal), "coordinate confirmation must remain pending until native and map evidence complete");

        foreach (string marker in new[]
        {
            "ModularEntityPlacer<FlatPlacementData>", "modularPlacer.InsertTracker(tracker, completeTrackerIndex + 1);",
            "modularPlacer.RemoveTracker<OneShotTracker>();", "runner.OnExecuteValidPlacement.Register(onExecuteValidPlacement);",
            "runner.OnExecuteInvalidPlacement.Register(onExecuteInvalidPlacement);",
            "runner.OnPlacementFailsToExecuteDueToUnexpectedErrors.Register(onUnexpectedPlacementError);",
            "CaptureCleanupFailure(", "currentSession.MapModel.TryGetIsland(target", "nativeValidObserved", "mapObserved",
            "SessionTimeoutSeconds", "CoordinateBlueprintPlacementCompatibilityGate.VerifyRuntimeIdentity();",
            "CoordinateBlueprintPlacementCompatibilityGate.VerifyActivePlacerStructure(modularPlacer);",
            "input.StartPosition = target;", "input.EndPosition = target;", "input.Rotation = rotation;",
            "((IActionablePlacementInput)input).Confirmed = true;", "inputUpdated = true;",
        }) Require(controller.Contains(marker, StringComparison.Ordinal), $"coordinate controller marker missing: {marker}");
        foreach (string marker in new[]
        {
            "CoordinateBlueprintPlacementCompatibilityProfile", "CurrentProfileId", "ExpectedTrackerCount = 7", "ExpectedProcessorCount = 14",
            "GameVersionFileName", "ExecutableFileName", "IBlueprintInput<GlobalChunkCoordinate>", "IModularEntityPlacer",
            "GameSessionOrchestrator", "VerifyRuntimeIdentity", "VerifyActivePlacerStructure", "VerifySequence", "SHA256",
            "\"CompletePlacementTracker\"", "\"GeneralIslandPlacementRulesProcessor\"", "\"BlueprintPlaceEventRaiser\"",
            "\"DowngradeBuildingAllowabilityFromContainingIsland\"",
        }) Require(compatibility.Contains(marker, StringComparison.Ordinal), $"compatibility marker missing: {marker}");
        foreach (string marker in new[] { "ExecutePlacementAction", "ActionModifyIsland", "WorldToScreenPoint", "pendingNativeInputs", "NativeInput", "FocusPosition", "FocusChunk", "System.Reflection" })
            Require(!controller.Contains(marker, StringComparison.Ordinal), $"forbidden coordinate controller marker remains: {marker}");
        Require(cli.Contains("\"confirm-blueprint-placement-at-coordinate\" => BuildWriteRequest(\"confirm-blueprint-placement-at-coordinate\", \"confirm_blueprint_placement_at_coordinate\"", StringComparison.Ordinal), "C# CLI coordinate command is missing");
        Require(mcp.Contains("\"shapez2_automation_list_commands\"", StringComparison.Ordinal) && mcp.Contains("sdk.Meta.CapabilitiesAsync", StringComparison.Ordinal), "C# MCP does not proxy canonical capabilities");

        foreach (string marker in new[]
        {
            "the game has no active blueprint placement controller", "the active game placement is not an island blueprint",
            "the active island blueprint placer is not the pinned FlatPlacementData modular placer",
            "CoordinateBlueprintPlacementCompatibilityGate.VerifyActivePlacerStructure(modularPlacer);",
            "coordinate blueprint controller already owns an active placement", "session changed before coordinate placement completed",
            "active placer changed before a valid coordinate placement", "\"invalid-placement\"", "\"placement-ended\"",
            "cleanup failed", "CaptureCleanupFailure(",
        }) Require(controller.Contains(marker, StringComparison.Ordinal), $"coordinate failure contract marker missing: {marker}");

        CommandInfo coordinateCommand = commands.FirstOrDefault(command => command.Op == "confirm_blueprint_placement_at_coordinate")
            ?? throw new InvalidOperationException("coordinate command missing from registry");
        Require(ExpectedControlPath(coordinateCommand.Op, coordinateCommand.RequiresWrite) == "game-controller", "coordinate command control path drifted");
        Require(coordinateCommand.GetStability(explicitExperimentalOps) == "experimental", "coordinate command stability drifted");
    }

    private static void ValidateCompatibilityBoundaryContract(DirectoryInfo root, string controller, string compatibility, string compatibilityPath)
    {
        foreach (string marker in new[] { "CoordinateBlueprintPlacementCompatibilityProfile", "CoordinateBlueprintPlacementCompatibilityGate", "CurrentProfileId", "VerifyRuntimeIdentity", "VerifyActivePlacerStructure" })
            Require(compatibility.Contains(marker, StringComparison.Ordinal), $"compatibility profile marker missing: {marker}");
        foreach (string marker in new[] { "FileVersionInfo", "SHA256", "VerifyTextFile(", "VerifyFile(", "ExpectedTrackerCount", "ExpectedProcessorCount", "shapez2-1.3.0-rc1-coordinate-placement-v1" })
            Require(!controller.Contains(marker, StringComparison.Ordinal), $"profile implementation leaked into controller: {marker}");

        HashSet<string> hashes = Regex.Matches(compatibility, "[A-F0-9]{64}")
            .Select(match => match.Value)
            .ToHashSet(StringComparer.Ordinal);
        string sourceRoot = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge");
        foreach (string path in Directory.GetFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFullPath(path).Equals(Path.GetFullPath(compatibilityPath), StringComparison.OrdinalIgnoreCase)) continue;
            string text = File.ReadAllText(path);
            foreach (string marker in ProfileOnlyLiterals)
                Require(!text.Contains(marker, StringComparison.Ordinal), $"profile identity literal leaked outside compatibility source: {path}");
            foreach (string hash in hashes)
                Require(!text.Contains(hash, StringComparison.Ordinal), $"profile hash leaked outside compatibility source: {path}");
        }
        foreach (string relative in ReleaseDocs)
            Require(File.Exists(Path.Combine(root.FullName, relative.Replace('/', Path.DirectorySeparatorChar))), $"release material missing: {relative}");
    }

    private static void ValidateNativeInputSafetyContract(DirectoryInfo root, List<CommandInfo> commands, string bridgeText)
    {
        string nativePath = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "NativeWindowsInput.cs");
        Require(!File.Exists(nativePath), $"direct OS input source must not exist: {nativePath}");
        VerifyAtomicPublisherInputMarkerMask();
        VerifyReadOnlyWindowInspectionMask();
        foreach (string path in Directory.GetFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (path.Split(Path.DirectorySeparatorChar).Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase))) continue;
            string text = File.ReadAllText(path);
            string relativePath = Path.GetRelativePath(root.FullName, path).Replace('\\', '/');
            text = MaskReviewedAtomicPublisherImports(relativePath, text);
            text = MaskReviewedReadOnlyWindowInspectionImports(relativePath, text);
            string? marker = FindForbiddenOsInputMarker(text);
            Require(marker == null, $"direct OS input marker {marker} remains in {path}");
        }
        foreach (string removed in new[] { "confirm_blueprint_placement", "press_shortcut", "press_key", "type_text", "click_screen", "delete_island_action" })
            Require(commands.All(command => !string.Equals(command.Op, removed, StringComparison.OrdinalIgnoreCase)),
                $"removed legacy command must not reappear in CommandRegistry: {removed}");
    }

    private static void ValidateRuntimeConditionsContract(
        DirectoryInfo root,
        List<CommandInfo> commands,
        string bridgeText,
        JsonObject stateSchema,
        JsonObject snapshotSchema,
        JsonObject responseSchema)
    {
        CommandInfo command = commands.SingleOrDefault(candidate => candidate.Op == "runtime_conditions_snapshot")
            ?? throw new InvalidOperationException("runtime conditions snapshot is missing from the bridge registry");
        Require(command.Cli == "runtime-conditions-snapshot" && command.Phase == "session" &&
            !command.RequiresWrite && !command.Destructive && command.Parameters.SequenceEqual(new[] { "policy" }, StringComparer.Ordinal),
            "runtime conditions snapshot must stay a read-only session command with only the optional policy parameter");
        Require(stateSchema["properties"]?["runtimeConditions"]?["$ref"]?.GetValue<string>() == "runtime-conditions-snapshot.schema.json",
            "state schema must expose the runtime conditions snapshot contract");
        Require(snapshotSchema["required"]?.AsArray().Any(value => value?.GetValue<string>() == "observationStatus") == true,
            "runtime conditions schema must mark observation status explicitly");
        Require(responseSchema["properties"]?["failure"]?["required"]?.AsArray().Select(value => value?.GetValue<string>())
            .SequenceEqual(new[] { "reasonCode", "category", "nextAction", "retryable", "writeOutcome" }, StringComparer.Ordinal) == true &&
            responseSchema["allOf"]?.AsArray().Any(rule => rule?["if"]?["properties"]?["ok"]?["const"]?.GetValue<bool>() == false &&
                rule?["then"]?["required"]?.AsArray().Any(field => field?.GetValue<string>() == "failure") == true) == true,
            "error responses must require a structured, conservative failure detail object");

        string cliPath = Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "Program.cs");
        string catalogPath = Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "AutomationCli.CommandCatalog.cs");
        string mcpPath = Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp", "Program.cs");
        string cli = ReadRequired(cliPath);
        string catalog = ReadRequired(catalogPath);
        string mcp = ReadRequired(mcpPath);
        Require(cli.Contains("\"runtime-conditions-snapshot\" => new(\"runtime_conditions_snapshot\"", StringComparison.Ordinal),
            "CLI must map runtime-conditions-snapshot to the bridge operation");
        Require(catalog.Contains("[\"runtime-conditions-snapshot\"] = [\"policy\"]", StringComparison.Ordinal),
            "CLI option catalog must permit the runtime policy argument");
        Require(mcp.Contains("shapez2_automation_runtime_conditions_snapshot", StringComparison.Ordinal) &&
            mcp.Contains("sdk.Meta.RuntimeConditionsSnapshotAsync", StringComparison.Ordinal),
            "MCP must expose and forward the runtime conditions snapshot through the canonical SDK");
        Require(bridgeText.Contains("BuildRuntimeConditionsJson(s, GetString(cmd, \"policy\", null))", StringComparison.Ordinal),
            "bridge dispatcher must pass the requested policy to the snapshot comparator");
    }

    private static void VerifyAtomicPublisherInputMarkerMask()
    {
        const string relativePath = "src/Shapez2AutomationBridge/Transport/AtomicFilePublication.cs";
        const string createFileImport = "[DllImport(\"kernel32.dll\", EntryPoint = \"CreateFileW\", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]";
        const string setInformationImport = "[DllImport(\"kernel32.dll\", EntryPoint = \"SetFileInformationByHandle\", ExactSpelling = true, SetLastError = true)]";
        string reviewedSource = createFileImport + Environment.NewLine + setInformationImport + Environment.NewLine +
            "FileRenameInfoEx = 22; RenameReplaceIfExists | RenamePosixSemantics";
        Require(FindForbiddenOsInputMarker(MaskReviewedAtomicPublisherImports(relativePath, reviewedSource)) == null,
            "the two reviewed atomic file API imports must be narrowly masked from the OS-input scan");
        string unknownImportSource = reviewedSource + Environment.NewLine + "[DllImport(\"kernel32.dll\")]";
        Require(FindForbiddenOsInputMarker(MaskReviewedAtomicPublisherImports(relativePath, unknownImportSource)) == "DllImport",
            "an additional unreviewed P/Invoke must remain visible to the OS-input scan");
        Require(FindForbiddenOsInputMarker(MaskReviewedAtomicPublisherImports(relativePath, reviewedSource + Environment.NewLine + "SendInput(")) == "SendInput(",
            "an existing OS-input marker must remain visible in the atomic publisher source");
    }

    private static void VerifyReadOnlyWindowInspectionMask()
    {
        const string relativePath = "src/Shapez2AutomationBridge/Diagnostics/AutomationBridge.RuntimeConditionsSnapshot.cs";
        const string imports = "[DllImport(\"user32.dll\", EntryPoint = \"GetWindowThreadProcessId\", ExactSpelling = true)]\n" +
            "[DllImport(\"user32.dll\", EntryPoint = \"IsWindowVisible\", ExactSpelling = true)]\n" +
            "[DllImport(\"user32.dll\", EntryPoint = \"IsIconic\", ExactSpelling = true)]\n" +
            "[DllImport(\"user32.dll\", EntryPoint = \"GetForegroundWindow\", ExactSpelling = true)]\n";
        const string calls = "GetWindowThreadProcessId(handle, out uint processId); IsWindowVisible(handle); IsIconic(handle); GetForegroundWindow(); " +
            "extern uint GetWindowThreadProcessId(); extern bool IsWindowVisible(); extern bool IsIconic(); extern IntPtr GetForegroundWindow();";
        string reviewed = imports + calls;
        Require(FindForbiddenOsInputMarker(MaskReviewedReadOnlyWindowInspectionImports(relativePath, reviewed)) == null,
            "the reviewed read-only window accessors must be narrowly masked");
        bool extraImportRejected = false;
        try { _ = MaskReviewedReadOnlyWindowInspectionImports(relativePath, reviewed + "\n[DllImport(\"user32.dll\", EntryPoint = \"SetForegroundWindow\")]\n"); }
        catch (InvalidOperationException) { extraImportRejected = true; }
        Require(extraImportRejected, "an additional user32 import must be rejected by the narrow read-only window allowlist");
        Require(FindForbiddenOsInputMarker(MaskReviewedReadOnlyWindowInspectionImports(relativePath, reviewed + " SendInput(")) == "SendInput(",
            "read-only window inspection must not mask operating-system input calls");
        Require(FindForbiddenOsInputMarker(MaskReviewedReadOnlyWindowInspectionImports("src/Other.cs", reviewed)) == "user32.dll",
            "read-only window imports must remain forbidden outside their reviewed bridge partial");
    }

    private static string MaskReviewedAtomicPublisherImports(string relativePath, string source)
    {
        if (!string.Equals(relativePath, "src/Shapez2AutomationBridge/Transport/AtomicFilePublication.cs", StringComparison.Ordinal))
            return source;

        const string createFileImport = "[DllImport(\"kernel32.dll\", EntryPoint = \"CreateFileW\", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]";
        const string setInformationImport = "[DllImport(\"kernel32.dll\", EntryPoint = \"SetFileInformationByHandle\", ExactSpelling = true, SetLastError = true)]";
        Require(CountOccurrences(source, createFileImport) == 1, "atomic publisher must contain exactly one reviewed CreateFileW import");
        Require(CountOccurrences(source, setInformationImport) == 1, "atomic publisher must contain exactly one reviewed SetFileInformationByHandle import");
        Require(source.Contains("FileRenameInfoEx = 22", StringComparison.Ordinal) &&
                source.Contains("RenameReplaceIfExists | RenamePosixSemantics", StringComparison.Ordinal),
            "atomic publisher must retain the reviewed replace-existing POSIX rename flags");
        return source.Replace(createFileImport, string.Empty, StringComparison.Ordinal)
            .Replace(setInformationImport, string.Empty, StringComparison.Ordinal);
    }

    private static string MaskReviewedReadOnlyWindowInspectionImports(string relativePath, string source)
    {
        if (!string.Equals(relativePath, "src/Shapez2AutomationBridge/Diagnostics/AutomationBridge.RuntimeConditionsSnapshot.cs", StringComparison.Ordinal))
            return source;

        string[] methods = ["GetWindowThreadProcessId", "IsWindowVisible", "IsIconic", "GetForegroundWindow"];
        Require(CountOccurrences(source, "DllImport(") == methods.Length && CountOccurrences(source, "user32.dll") == methods.Length,
            "runtime conditions must not add other native DLL imports");
        foreach (string method in methods)
        {
            string import = $"[DllImport(\"user32.dll\", EntryPoint = \"{method}\", ExactSpelling = true)]";
            Require(CountOccurrences(source, import) == 1 && CountOccurrences(source, method) == 3,
                "runtime conditions must contain one exact reviewed import, one declaration and one call for " + method);
            source = source.Replace(import, string.Empty, StringComparison.Ordinal).Replace(method, string.Empty, StringComparison.Ordinal);
        }
        return source;
    }

    private static int CountOccurrences(string source, string value)
    {
        int count = 0;
        int offset = 0;
        while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }
        return count;
    }

    private static string? FindForbiddenOsInputMarker(string source)
    {
        return ForbiddenOsInputMarkers.FirstOrDefault(marker => source.Contains(marker, StringComparison.Ordinal));
    }

    private static void ValidateInternalBlueprintContract(DirectoryInfo root, List<CommandInfo> commands, HashSet<string> explicitExperimentalOps, string bridgeText, string cliText)
    {
        foreach (string op in new[] { "copy_selection", "paste_selection" })
        {
            CommandInfo command = commands.Single(candidate => candidate.Op == op);
            Require(command.RequiresWrite && command.Phase == "target-session" && command.GetStability(explicitExperimentalOps) == "experimental",
                "internal blueprint commands must retain write gates and experimental status");
            Require(cliText.Contains(command.Cli, StringComparison.Ordinal), "internal blueprint CLI missing");
        }
        foreach (string removed in new[] { "copy_selection_internal", "paste_selection_internal", "copy_selection_clipboard", "paste_clipboard" })
            Require(commands.All(command => command.Op != removed), "duplicate copy/paste command must remain removed: " + removed);
        Require(!bridgeText.Contains("systemCopyBuffer", StringComparison.Ordinal), "bridge must not access the system clipboard");
        Require(!File.Exists(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "AutomationBridge.ClipboardCopy.cs")),
            "legacy clipboard state machine must remain removed");
        string source = ReadRequired(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Modules", "AutomationBridge.InternalBlueprint.cs"));
        string scope = ReadRequired(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Adapters", "NativeBlueprintClipboardScope.cs"));
        string transient = ReadRequired(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Contracts", "TransientBooleanOverride.cs"));
        foreach (string marker in new[] { "systemCopyBuffer", "FromSelection(", "PasteClipboard(", "StartClipboardCopy(", "TryScheduleAction(", "ActionModifyIsland" })
            Require(!source.Contains(marker, StringComparison.Ordinal), "internal blueprint must not duplicate native behavior or use clipboard: " + marker);
        Require(!scope.Contains(".Value =", StringComparison.Ordinal), "internal auto-copy scope must not persist user preferences");
        Require(transient.Contains("finally", StringComparison.Ordinal), "transient override restoration is required");
        Require(bridgeText.Contains("internalBlueprintBuffer.ObserveSession(session)", StringComparison.Ordinal) &&
            bridgeText.Contains("internalBlueprintBuffer.Clear()", StringComparison.Ordinal), "internal blueprint lifecycle invalidation missing");
        Require(commands.Single(candidate => candidate.Op == "paste_selection").Parameters.Contains("blueprintToken", StringComparer.Ordinal),
            "internal paste requires an explicit token");
        Require(source.Contains("snapshot.CodeSha256", StringComparison.Ordinal) &&
            ReadRequired(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Contracts", "SessionBlueprintBuffer.cs"))
                .Contains("CodeSha256", StringComparison.Ordinal),
            "internal blueprint copy must expose a digest for exact serialized-content comparison");

        foreach (string op in new[] { "placement_observation_start", "placement_observation_stop" })
        {
            CommandInfo command = commands.Single(candidate => candidate.Op == op);
            Require(command.RequiresWrite && command.Phase == "target-session" && command.Parameters.Contains("allowWrite", StringComparer.Ordinal),
                "native placement event observer lifecycle commands must remain fixed-save write gated");
            Require(ExpectedControlPath(op, command.RequiresWrite) == "mod-service", "native placement observer control path drifted: " + op);
        }
        Require(commands.Single(candidate => candidate.Op == "placement_observation_read").RequiresWrite == false,
            "native placement observer read must remain read-only");
        string observer = ReadRequired(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Diagnostics", "AutomationBridge.PlacementEventObserver.cs"));
        foreach (string marker in new[]
        {
            "IEvent<T> gameEvent", "IEvent<T0, T1> gameEvent", "IEvent gameEvent", "OnPlacementDataChanged", "TryRegister(callback)",
            "TryUnregister(callback)", "MaximumExecutionEvents", "MaximumDataSnapshots", "placement observer callback",
            "ReferenceEquals(session, currentSession)", "observerError",
        }) Require(observer.Contains(marker, StringComparison.Ordinal), "native placement observer safety marker missing: " + marker);
        Require(bridgeText.Contains("placementEventObserver.Tick(session)", StringComparison.Ordinal) &&
            bridgeText.Contains("placementEventObserver.EndSession(\"session-ended\")", StringComparison.Ordinal) &&
            bridgeText.Contains("placementEventObserver.EndSession(\"bridge-disposed\"", StringComparison.Ordinal),
            "native placement observer must detach on session change and bridge disposal");
    }

    private static void ValidateBridgeIndependenceContract(DirectoryInfo root, string mcpText)
    {
        BridgeIndependenceChecks.Run(root);
    }

    private static void ValidateDocumentationLinks(DirectoryInfo root)
    {
        List<string> markdownFiles =
        [
            Path.Combine(root.FullName, "README.md"),
            Path.Combine(root.FullName, "README.zh-CN.md"),
            Path.Combine(root.FullName, "AGENTS.md"),
            Path.Combine(root.FullName, "CONTRIBUTING.md"),
            Path.Combine(root.FullName, "SECURITY.md"),
            Path.Combine(root.FullName, "src", "Shapez2Automation.Sdk", "README.md"),
            Path.Combine(root.FullName, "src", "Shapez2Automation.Session", "README.md"),
            Path.Combine(root.FullName, "src", "Shapez2Automation.Contracts", "README.md"),
        ];
        markdownFiles.AddRange(Directory.GetFiles(Path.Combine(root.FullName, "docs"), "*.md", SearchOption.AllDirectories));
        foreach (string relative in ReleaseDocs)
            Require(File.Exists(Path.Combine(root.FullName, relative.Replace('/', Path.DirectorySeparatorChar))), "ReleaseDoc missing: " + relative);

        foreach (string file in markdownFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string body = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(body, @"\[[^\]]+\]\((?<target>[^)\r\n]+)\)"))
            {
                string target = match.Groups["target"].Value.Trim().Trim('<', '>');
                if (target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith('#'))
                {
                    continue;
                }

                string pathPart = target.Split('#')[0];
                if (string.IsNullOrWhiteSpace(pathPart)) continue;
                string resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, pathPart.Replace('/', Path.DirectorySeparatorChar)));
                Require(File.Exists(resolved) || Directory.Exists(resolved),
                    $"{Path.GetRelativePath(root.FullName, file)}: unresolved markdown link '{target}'");
            }
        }
    }

    private static void ValidateCapabilitiesExample(List<CommandInfo> commands, JsonObject schema, HashSet<string> explicitExperimentalOps)
    {
        JsonObject example = new()
        {
            ["protocolVersion"] = 1,
            ["bridge"] = "Shapez2AutomationBridge",
            ["root"] = "C:/Users/example/AppData/LocalLow/tobspr Games/shapez 2/Shapez2AutomationBridge",
            ["requiredTestSaveName"] = "test-save",
            ["commandCount"] = commands.Count,
            ["commands"] = new JsonArray(commands.Select(command => ToJson(command, explicitExperimentalOps)).ToArray()),
        };
        ValidateValue(example, schema, "capabilities-example", schema);
        Require(example["commandCount"]!.GetValue<int>() == example["commands"]!.AsArray().Count, "capabilities commandCount does not match command list");
    }

    private static (int ScenarioCount, int FixtureCount) ValidateScenarios(DirectoryInfo root, JsonObject scenarioSchema, JsonObject fixtureSchema)
    {
        string scenarioDirectory = Path.Combine(root.FullName, "tools", "Shapez2AutomationRunner", "scenarios");
        int scenarios = 0;
        int fixtures = 0;
        foreach (string path in Directory.GetFiles(scenarioDirectory, "*.json").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            JsonObject scenario = ParseObject(path);
            ValidateValue(scenario, scenarioSchema, path, scenarioSchema);
            foreach (JsonNode? fixtureNode in scenario["fixtureFiles"]?.AsArray() ?? [])
            {
                string fixtureName = fixtureNode!.GetValue<string>();
                string fixturePath = Path.GetFullPath(Path.Combine(scenarioDirectory, fixtureName));
                Require(File.Exists(fixturePath), $"{path}: fixture does not exist: {fixtureName}");
                ValidateValue(ParseObject(fixturePath), fixtureSchema, fixturePath, fixtureSchema);
                fixtures++;
            }
            scenarios++;
        }
        return (scenarios, fixtures);
    }

    private static JsonObject ToJson(CommandInfo command, HashSet<string> explicitExperimentalOps) => new()
    {
        ["op"] = command.Op,
        ["cli"] = command.Cli,
        ["phase"] = command.Phase,
        ["category"] = command.Category,
        ["stability"] = command.GetStability(explicitExperimentalOps),
        ["controlPath"] = ExpectedControlPath(command.Op, command.RequiresWrite),
        ["requiresWrite"] = command.RequiresWrite,
        ["destructive"] = command.Destructive,
        ["summary"] = command.Summary,
        ["parameters"] = new JsonArray(command.Parameters.Select(parameter => JsonValue.Create(parameter)).ToArray()),
    };

    private static string GetCategory(string op, string cli, string phase)
    {
        string normalized = op.ToLowerInvariant();
        string cliName = cli.ToLowerInvariant();
        if (phase == "meta") return "meta";
        if (phase == "menu") return "menu";
        if (normalized.Contains("ui", StringComparison.Ordinal) || cliName.Contains("button", StringComparison.Ordinal)) return "ui";
        if (normalized.Contains("screenshot", StringComparison.Ordinal) || normalized.Contains("focus", StringComparison.Ordinal)) return "screenshot";
        if (normalized.Contains("fixture", StringComparison.Ordinal)) return "fixture";
        return "game-session";
    }

    private static bool IsUnsupportedExtension(string category, string stability) =>
        category.EndsWith("-extension", StringComparison.OrdinalIgnoreCase) || string.Equals(stability, "extension", StringComparison.OrdinalIgnoreCase);

    private static void ValidateValue(JsonNode? value, JsonObject schema, string path, JsonObject rootSchema)
    {
        if (schema["$ref"] is JsonValue reference)
        {
            ValidateValue(value, ResolveReference(rootSchema, reference.GetValue<string>()), path, rootSchema);
            return;
        }
        if (schema["type"] is JsonNode typeNode)
        {
            IEnumerable<string> accepted = typeNode is JsonArray types
                ? types.Select(type => type!.GetValue<string>())
                : [typeNode.GetValue<string>()];
            Require(accepted.Any(type => TypeMatches(value, type)), $"{path}: expected {string.Join(',', accepted)}");
        }
        if (schema["enum"] is JsonArray values)
            Require(values.Any(candidate => JsonEqual(candidate, value)), $"{path}: enum value mismatch");
        if (value is JsonValue stringValue && stringValue.TryGetValue<string>(out string? text) && schema["minLength"] != null)
            Require(text.Length >= schema["minLength"]!.GetValue<int>(), $"{path}: string shorter than minLength");
        if (value is JsonArray array && schema["minItems"] != null)
            Require(array.Count >= schema["minItems"]!.GetValue<int>(), $"{path}: array shorter than minItems");
        if (value is JsonValue number && number.TryGetValue<double>(out double numeric) && schema["minimum"] != null)
            Require(numeric >= schema["minimum"]!.GetValue<double>(), $"{path}: value below minimum");
        if (value is JsonObject objectValue)
        {
            if (schema["required"] is JsonArray required)
                foreach (JsonNode? item in required)
                    Require(objectValue[item!.GetValue<string>()] != null, $"{path}: missing required property {item.GetValue<string>()}");
            if (schema["properties"] is JsonObject properties)
                foreach ((string name, JsonNode? child) in properties)
                    if (objectValue[name] != null && child is JsonObject childSchema)
                        ValidateValue(objectValue[name], childSchema, $"{path}.{name}", rootSchema);
        }
        if (value is JsonArray list && schema["items"] is JsonObject itemSchema)
            for (int index = 0; index < list.Count; index++) ValidateValue(list[index], itemSchema, $"{path}[{index}]", rootSchema);
    }

    private static JsonObject ResolveReference(JsonObject rootSchema, string reference)
    {
        Require(reference.StartsWith("#/", StringComparison.Ordinal), $"unsupported external schema ref: {reference}");
        JsonNode? current = rootSchema;
        foreach (string part in reference[2..].Split('/')) current = current!.AsObject()[part];
        return current?.AsObject() ?? throw new InvalidOperationException($"schema ref does not resolve to object: {reference}");
    }

    private static bool TypeMatches(JsonNode? value, string type) => type switch
    {
        "object" => value is JsonObject,
        "array" => value is JsonArray,
        "string" => value is JsonValue text && text.TryGetValue<string>(out _),
        "integer" => value is JsonValue integer && integer.TryGetValue<int>(out _),
        "number" => value is JsonValue number && number.TryGetValue<double>(out _),
        "boolean" => value is JsonValue boolean && boolean.TryGetValue<bool>(out _),
        "null" => value == null,
        _ => true,
    };

    private static bool JsonEqual(JsonNode? left, JsonNode? right) =>
        string.Equals(left?.ToJsonString(), right?.ToJsonString(), StringComparison.Ordinal);

    private static string ExtractMethodBody(string source, string signature, string sourcePath)
    {
        int signatureIndex = source.IndexOf(signature, StringComparison.Ordinal);
        Require(signatureIndex >= 0, $"{sourcePath}: method missing: {signature}");
        return ExtractBlockAfterToken(source, signature, sourcePath);
    }

    private static string ExtractBlockAfterToken(string source, string token, string sourcePath)
    {
        int tokenIndex = source.IndexOf(token, StringComparison.Ordinal);
        Require(tokenIndex >= 0, $"{sourcePath}: token missing: {token}");
        int open = source.IndexOf('{', tokenIndex);
        Require(open >= 0, $"{sourcePath}: opening brace missing for {token}");
        int depth = 0;
        for (int index = open; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}' && --depth == 0) return source[(open + 1)..index];
        }
        throw new InvalidOperationException($"{sourcePath}: closing brace missing for {token}");
    }

    private static JsonObject ParseObject(string path)
    {
        try { return JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidOperationException("JSON root is not an object"); }
        catch (Exception exception) { throw new InvalidOperationException($"{path}: invalid JSON: {exception.Message}", exception); }
    }

    private static string ReadRequired(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Required source file not found", path);
        return File.ReadAllText(path);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
