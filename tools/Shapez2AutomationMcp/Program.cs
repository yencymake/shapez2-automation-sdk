using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shapez2Automation;

internal static partial class Program
{
    private enum WireFormat
    {
        ContentLength,
        Ndjson,
    }

    private const string ProtocolVersion = "2024-11-05";
    private static readonly DirectoryInfo RepoRoot = FindRoot();
    private static readonly bool IsPackagedLayout = File.Exists(Path.Combine(RepoRoot.FullName, "mcp", "Shapez2AutomationMcp.csproj"));
    private static readonly string CliProject = IsPackagedLayout
        ? Path.Combine(RepoRoot.FullName, "cli", "Shapez2Automation.Cli.csproj")
        : Path.Combine(RepoRoot.FullName, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj");
    private static readonly string SdkDirectory = IsPackagedLayout
        ? Path.Combine(RepoRoot.FullName, "sdk")
        : Path.Combine(RepoRoot.FullName, "src", "Shapez2Automation.Sdk");
    // Existing CLI startup/build allowance; this is not an extension of a native operation deadline.
    private const int CliStartupAllowanceSeconds = 20;
    private static string ResolveCliDll() => Shapez2AutomationPaths.ResolveBuiltAssembly(Path.GetDirectoryName(CliProject)!, "shapez2-automation.dll");

    private static int Main()
    {
        Stream input = Console.OpenStandardInput();
        Stream output = Console.OpenStandardOutput();
        while (ReadMessage(input, out WireFormat format) is JsonObject request)
        {
            JsonObject? response = Handle(request);
            if (response != null) WriteMessage(output, response, format);
        }
        return 0;
    }

    private static JsonObject? Handle(JsonObject request)
    {
        JsonNode? id = request["id"]?.DeepClone();
        if (id == null) return null;
        string method = request["method"]?.GetValue<string>() ?? string.Empty;
        JsonNode result = method switch
        {
            "initialize" => new JsonObject
            {
                ["protocolVersion"] = ProtocolVersion,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["resources"] = new JsonObject() },
                ["serverInfo"] = new JsonObject { ["name"] = "shapez2-automation", ["version"] = "0.1.0" },
            },
            "tools/list" => new JsonObject { ["tools"] = ToolDefinitions() },
            "resources/list" => new JsonObject { ["resources"] = ResourceDefinitions() },
            "resources/read" => ReadResource(request["params"] as JsonObject),
            "tools/call" => CallTool(request["params"] as JsonObject),
            _ => new JsonObject { ["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"Method not found: {method}" } },
        };
        JsonObject response = new() { ["jsonrpc"] = "2.0", ["id"] = id };
        if (method is not ("initialize" or "tools/list" or "resources/list" or "resources/read" or "tools/call"))
            response["error"] = result["error"]?.DeepClone();
        else
            response["result"] = result;
        return response;
    }

    private static JsonArray ToolDefinitions()
    {
        return new JsonArray(
            GraphicsSettingsTool(),
            Tool("shapez2_automation_feature_services", "Discover optional Mod-owned services and their current instance identities."),
            Tool("shapez2_automation_feature_action", "Delegate an explicitly confirmed action to its owning Mod; retain its operation ID.",
                Props(("serviceId", Str()), ("expectedServiceInstanceId", Str()), ("action", Str()), ("islandIds", Str()),
                    ("allowWrite", new JsonObject { ["const"] = true }), ("confirmAction", new JsonObject { ["const"] = true }), ("dryRun", Bool())),
                "serviceId", "expectedServiceInstanceId", "action", "islandIds", "allowWrite", "confirmAction"),
            Tool("shapez2_automation_feature_operation_status", "Read an existing Mod operation without dispatching another action.",
                Props(("serviceId", Str()), ("expectedServiceInstanceId", Str()), ("operationId", Str())), "serviceId", "expectedServiceInstanceId", "operationId"),
            Tool("shapez2_automation_feature_io_snapshot", "Read the owning Mod's authoritative virtual port mapping.",
                Props(("serviceId", Str()), ("expectedServiceInstanceId", Str()), ("islandIds", Str())), "serviceId", "expectedServiceInstanceId", "islandIds"),
            Tool("shapez2_automation_doctor", "Compact bridge health and write-gate diagnostics."),
            Tool("shapez2_automation_runtime_conditions_snapshot", "Read-only sample of application focus, current-process window visibility, frame/time counters and effective graphics limits.",
                Props(("policy", new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("focused", "visible-unfocused", "unrestricted") }))),
            Tool("shapez2_automation_launch_status", "Read local bridge state without sending a command."),
            Tool("shapez2_automation_list_commands", "List bridge command metadata.", Props(("category", Str()), ("stability", Str()), ("summary", Bool()), ("limit", Int()))),
            Tool("shapez2_automation_next_step", "Return the next recommended action."),
            Tool("shapez2_automation_run_command", "Run a CLI command after bridge-side safety checks.", Props(("args", Array(Str()))), "args"),
            Tool("shapez2_automation_latest_failure", "Return recent failed bridge responses.", Props(("limit", Int()))),
            SmokeTool(),
            Tool("shapez2_automation_failure_bundle", "Write a reusable diagnostics bundle.", Props(("label", Str()), ("limit", Int()), ("outputDir", Str()))),
            Tool("shapez2_automation_cleanup_bridge_files", "Delete old bridge files after explicit confirmation.", Props(("maxAgeHours", Num()), ("confirmCleanup", new JsonObject { ["const"] = true })), "confirmCleanup"),
            Tool("shapez2_automation_list_islands", "List islands in the current session with optional limit and offset pagination.", Props(("limit", Int()), ("offset", Int()))),
            Tool("shapez2_automation_island_batch_snapshot", "Read an exact island group with coordinate space, native layout hash, and session identity.",
                Props(("islandIds", Str()), ("coordinateSpace", new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("global", "island-local") })), "islandIds"),
            Tool("shapez2_automation_blueprint_inspect", "Inspect a .spz2bp file or blueprint code using the native importer without starting a preview.",
                Props(("path", Str()), ("code", Str()))),
            Tool("shapez2_automation_blueprint_export", "Export an island group as a native blueprint string without preview or clipboard changes.",
                Props(("islandIds", Str())), "islandIds"),
            Tool("shapez2_automation_building_io_snapshot", "Read stable native item endpoint identities, geometry, lane state, and connection observations for an island group.",
                Props(("islandIds", Str()), ("limit", Int())), "islandIds"),
            Tool("shapez2_automation_session_status", "Read and observe the live status of a prepared automation session directory.",
                Props(("runDir", Str())), "runDir"),
            Tool("shapez2_automation_session_audit", "Audit journaled commands, unknown outcomes, and active restorations for a prepared session directory.",
                Props(("runDir", Str())), "runDir"));
    }

    private static JsonObject Tool(string name, string description, JsonObject? properties = null, params string[] required)
    {
        properties ??= new JsonObject();
        properties.TryAdd("root", Str());
        properties.TryAdd("timeout", Timeout());
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray(required.Select(item => (JsonNode?)JsonValue.Create(item)).ToArray()),
                ["additionalProperties"] = false,
            },
        };
    }

    private static JsonObject Props(params (string Name, JsonObject Schema)[] values)
    {
        JsonObject result = new();
        foreach (var (name, schema) in values) result[name] = schema;
        return result;
    }

    private static JsonObject Str() => new() { ["type"] = "string" };
    private static JsonObject Bool() => new() { ["type"] = "boolean" };
    private static JsonObject Int() => new() { ["type"] = "integer" };
    private static JsonObject Num() => new() { ["type"] = "number" };
    private static JsonObject Timeout() => new() { ["type"] = "number", ["exclusiveMinimum"] = 0, ["maximum"] = 600 };
    private static JsonObject Array(JsonObject items) => new() { ["type"] = "array", ["items"] = items };

    private static JsonObject SmokeTool()
    {
        JsonObject tool = Tool("shapez2_automation_smoke", "Run C# CLI smoke checks.", Props(("allowWrite", Bool()), ("includeFixture", Bool()), ("x", Int()), ("y", Int()), ("z", Int())));
        tool["inputSchema"]!["allOf"] = new JsonArray(new JsonObject
        {
            ["if"] = new JsonObject { ["properties"] = new JsonObject { ["includeFixture"] = new JsonObject { ["const"] = true } }, ["required"] = new JsonArray("includeFixture") },
            ["then"] = new JsonObject { ["required"] = new JsonArray("allowWrite"), ["properties"] = new JsonObject { ["allowWrite"] = new JsonObject { ["const"] = true } } },
        });
        return tool;
    }

    private static JsonArray ResourceDefinitions()
    {
        return new JsonArray(
            new JsonObject { ["uri"] = "shapez2://automation/state", ["name"] = "Local bridge state snapshot", ["mimeType"] = "application/json" },
            new JsonObject { ["uri"] = "shapez2://automation/commands", ["name"] = "Automation command catalog", ["mimeType"] = "application/json" },
            new JsonObject { ["uri"] = "shapez2://automation/doctor", ["name"] = "Automation doctor", ["mimeType"] = "application/json" },
            new JsonObject { ["uri"] = "shapez2://automation/latest-failure", ["name"] = "Latest bridge failure", ["mimeType"] = "application/json" },
            new JsonObject { ["uri"] = "shapez2://automation/artifacts/recent", ["name"] = "Recent automation artifacts", ["mimeType"] = "application/json" });
    }

    private static JsonNode ReadResource(JsonObject? parameters)
    {
        string uri = parameters?["uri"]?.GetValue<string>() ?? string.Empty;
        JsonNode data = uri switch
        {
            "shapez2://automation/state" => ReadLocalState(parameters),
            "shapez2://automation/commands" => ExecuteListCommands(new JsonObject { ["summary"] = true }),
            "shapez2://automation/doctor" => RunSdk(parameters, allowWrite: false, (sdk, ct) => sdk.Meta.DoctorAsync(ct: ct)),
            "shapez2://automation/latest-failure" => RunSdk(parameters, allowWrite: false, (sdk, ct) => sdk.Meta.LatestFailureAsync(20, ct: ct)),
            "shapez2://automation/artifacts/recent" => RecentArtifacts(),
            _ => new JsonObject { ["ok"] = false, ["error"] = $"unknown resource: {uri}" },
        };
        return new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["uri"] = uri,
                ["mimeType"] = "application/json",
                ["text"] = data.ToJsonString(new JsonSerializerOptions { WriteIndented = false }),
            }),
            ["isError"] = !data.AsObject().TryGetPropertyValue("ok", out JsonNode? ok) || ok?.GetValue<bool>() == false,
        };
    }

    private static JsonNode CallTool(JsonObject? parameters)
    {
        try { return CallToolCore(parameters); }
        catch (Exception error)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = $"Invalid tool arguments: {error.Message}" }),
                ["isError"] = true,
            };
        }
    }

    private static JsonNode CallToolCore(JsonObject? parameters)
    {
        string name = parameters?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject arguments = parameters?["arguments"] as JsonObject ?? new JsonObject();

        JsonNode result = name switch
        {
            "shapez2_automation_graphics_settings" => ExecuteGraphicsSettings(arguments),
            "shapez2_automation_doctor" => RunSdk(arguments, allowWrite: false, (sdk, ct) => sdk.Meta.DoctorAsync(ct: ct)),
            "shapez2_automation_runtime_conditions_snapshot" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Meta.RuntimeConditionsSnapshotAsync(arguments["policy"]?.GetValue<string>(), ct: ct)),
            "shapez2_automation_feature_services" or
            "shapez2_automation_feature_action" or
            "shapez2_automation_feature_operation_status" or
            "shapez2_automation_feature_io_snapshot" => ExecuteFeatureService(name, arguments),
            "shapez2_automation_list_commands" => ExecuteListCommands(arguments),
            "shapez2_automation_latest_failure" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Meta.LatestFailureAsync(GetInt(arguments, "limit", 20), ct: ct)),
            "shapez2_automation_cleanup_bridge_files" => ExecuteCleanupBridgeFiles(arguments),
            "shapez2_automation_list_islands" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Islands.ListAsync(GetInt(arguments, "limit", 80), GetInt(arguments, "offset", 0), ct: ct)),
            "shapez2_automation_island_batch_snapshot" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Islands.BatchSnapshotAsync(
                    ParseIdList(RequireNonEmptyString(arguments, "islandIds")),
                    arguments["coordinateSpace"]?.GetValue<string>(),
                    ct: ct)),
            "shapez2_automation_blueprint_inspect" => ExecuteBlueprintInspect(arguments),
            "shapez2_automation_blueprint_export" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Blueprints.ExportAsync(ParseIdList(RequireNonEmptyString(arguments, "islandIds")), ct: ct)),
            "shapez2_automation_building_io_snapshot" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Buildings.ObserveIoAsync(
                    ParseIdList(RequireNonEmptyString(arguments, "islandIds")),
                    arguments["limit"] == null ? null : GetInt(arguments, "limit", 0),
                    ct: ct)),
            "shapez2_automation_session_status" => ExecuteSessionStatus(arguments),
            "shapez2_automation_session_audit" => ExecuteSessionAudit(arguments),
            "shapez2_automation_launch_status" => RunCli(["launch-status"], arguments),
            "shapez2_automation_next_step" => RunCli(["next-step"], arguments),
            "shapez2_automation_run_command" => ExecuteRunCommand(arguments),
            "shapez2_automation_smoke" => RunCli(SmokeArguments(arguments), arguments),
            "shapez2_automation_failure_bundle" => RunCli(FailureBundleArguments(arguments), arguments),
            _ => new JsonObject { ["ok"] = false, ["error"] = $"unknown tool: {name}" },
        };

        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = result.ToJsonString(new JsonSerializerOptions { WriteIndented = false }),
            }),
            ["isError"] = !result.AsObject().TryGetPropertyValue("ok", out JsonNode? ok) || ok?.GetValue<bool>() == false,
        };
    }

    private static JsonNode ExecuteRunCommand(JsonObject arguments)
    {
        List<string> cliArgs = CommandArguments(arguments);
        return cliArgs.Count == 0
            ? new JsonObject { ["ok"] = false, ["error"] = "missing_args", ["message"] = "args must be a non-empty string array." }
            : RunCli(cliArgs, arguments);
    }

    private static JsonNode ExecuteCleanupBridgeFiles(JsonObject arguments)
    {
        if (arguments["confirmCleanup"]?.GetValue<bool>() != true)
            throw new ArgumentException("confirmCleanup must be true.");
        double maxAgeHours = GetDouble(arguments, "maxAgeHours", 24);
        return RunSdk(arguments, allowWrite: false, (sdk, ct) =>
            sdk.Meta.CleanupBridgeFilesAsync(maxAgeHours, confirmCleanup: true, ct: ct));
    }

    private static JsonNode ExecuteBlueprintInspect(JsonObject arguments)
    {
        string? path = arguments["path"]?.GetValue<string>();
        string? code = arguments["code"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(path) == string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Provide exactly one of 'path' or 'code'.");
        return RunSdk(arguments, allowWrite: false, (sdk, ct) =>
            sdk.Blueprints.InspectAsync(path, code, ct: ct));
    }

    private static JsonNode ExecuteListCommands(JsonObject arguments)
    {
        JsonNode raw = RunSdk(arguments, allowWrite: false, (sdk, ct) => sdk.Meta.CapabilitiesAsync(ct: ct));
        if (raw is not JsonObject obj || obj["ok"]?.GetValue<bool>() != true || obj["data"] is not JsonObject data || data["commands"] is not JsonArray commands)
            return raw;

        string category = arguments["category"]?.GetValue<string>() ?? string.Empty;
        string stability = arguments["stability"]?.GetValue<string>() ?? string.Empty;
        bool summary = arguments["summary"]?.GetValue<bool>() != false;
        int limit = GetInt(arguments, "limit", 0);

        var filtered = new JsonArray();
        foreach (JsonNode? node in commands)
        {
            if (node is not JsonObject command) continue;
            if (!string.IsNullOrEmpty(category) && (command["category"]?.GetValue<string>() ?? string.Empty) != category) continue;
            if (!string.IsNullOrEmpty(stability) && (command["stability"]?.GetValue<string>() ?? string.Empty) != stability) continue;
            filtered.Add(command.DeepClone());
        }

        int totalFiltered = filtered.Count;
        if (limit > 0 && filtered.Count > limit)
            filtered = new JsonArray(filtered.Take(limit).Select(item => item!.DeepClone()).ToArray());

        if (summary)
        {
            var compact = new JsonArray();
            foreach (JsonNode? node in filtered)
            {
                if (node is not JsonObject command) continue;
                compact.Add(new JsonObject
                {
                    ["cli"] = command["cli"]?.GetValue<string>() ?? string.Empty,
                    ["op"] = command["op"]?.GetValue<string>() ?? string.Empty,
                    ["phase"] = command["phase"]?.GetValue<string>() ?? string.Empty,
                    ["category"] = command["category"]?.GetValue<string>() ?? string.Empty,
                    ["stability"] = command["stability"]?.GetValue<string>() ?? string.Empty,
                    ["controlPath"] = command["controlPath"]?.GetValue<string>() ?? string.Empty,
                    ["requiresWrite"] = command["requiresWrite"]?.GetValue<bool>() ?? false,
                    ["destructive"] = command["destructive"]?.GetValue<bool>() ?? false,
                });
            }
            filtered = compact;
        }

        JsonObject compactData = (JsonObject)data.DeepClone();
        compactData["commands"] = filtered;
        compactData["commandCount"] = commands.Count;
        compactData["filteredCommandCount"] = totalFiltered;
        compactData["returnedCommandCount"] = filtered.Count;
        if (!string.IsNullOrEmpty(category)) compactData["categoryFilter"] = category;
        if (!string.IsNullOrEmpty(stability)) compactData["stabilityFilter"] = stability;

        JsonObject response = (JsonObject)obj.DeepClone();
        response["data"] = compactData;
        return response;
    }

    private static JsonNode ExecuteSessionStatus(JsonObject arguments)
    {
        string runDir = RequireNonEmptyString(arguments, "runDir");
        var (bridgeRoot, timeout) = ResolveTarget(arguments);
        try
        {
            return AutomationSessionManager.GetStatus(runDir, bridgeRoot, timeout).Raw;
        }
        catch (Exception error)
        {
            return new JsonObject { ["ok"] = false, ["error"] = "sdk_error", ["message"] = error.Message };
        }
    }

    private static JsonNode ExecuteSessionAudit(JsonObject arguments)
    {
        string runDir = RequireNonEmptyString(arguments, "runDir");
        var (bridgeRoot, _) = ResolveTarget(arguments);
        try
        {
            return AutomationSessionManager.Audit(runDir, bridgeRoot).Raw;
        }
        catch (Exception error)
        {
            return new JsonObject { ["ok"] = false, ["error"] = "sdk_error", ["message"] = error.Message };
        }
    }

    private static JsonNode ReadLocalState(JsonObject? parameters)
    {
        try
        {
            var (bridgeRoot, _) = ResolveTarget(parameters);
            BridgeStateSnapshot? state = new AutomationBridgeClient(bridgeRoot).TryReadState();
            return state == null
                ? new JsonObject { ["ok"] = false, ["error"] = "state_not_found", ["bridgeRoot"] = bridgeRoot }
                : new JsonObject { ["ok"] = true, ["data"] = state.Raw.DeepClone() };
        }
        catch (Exception error)
        {
            return new JsonObject { ["ok"] = false, ["error"] = "sdk_error", ["message"] = error.Message };
        }
    }

    private static (string BridgeRoot, TimeSpan Timeout) ResolveTarget(JsonObject? options)
    {
        double timeout = GetDouble(options ?? new JsonObject(), "timeout", 10);
        if (!double.IsFinite(timeout) || timeout <= 0 || timeout > 600)
            throw new ArgumentException("timeout must be greater than zero and at most 600 seconds");
        string? explicitRoot = options?["root"] is JsonValue rv ? rv.GetValue<string>() : null;
        return (Shapez2AutomationPaths.ResolveDefaultBridgeRoot(explicitRoot), TimeSpan.FromSeconds(timeout));
    }

    private static JsonNode RunSdk(
        JsonObject? options,
        bool allowWrite,
        Func<Shapez2AutomationSdk, CancellationToken, Task<BridgeResponse>> action)
    {
        var (bridgeRoot, timeout) = ResolveTarget(options);
        var sdk = new Shapez2AutomationSdk(bridgeRoot, timeout, allowWrite: allowWrite);
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            BridgeResponse response = action(sdk, cts.Token).GetAwaiter().GetResult();
            return response.Raw;
        }
        catch (Exception error)
        {
            return new JsonObject { ["ok"] = false, ["error"] = "sdk_error", ["message"] = error.Message };
        }
    }

    private static string RequireNonEmptyString(JsonObject arguments, string key)
    {
        string? value = arguments[key]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{key} is required and must be a non-empty string.");
        return value;
    }

    private static long[] ParseIdList(string text)
    {
        string[] parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            throw new ArgumentException("islandIds must contain at least one integer ID.");
        var result = new long[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id < 0)
                throw new ArgumentException($"Invalid island ID in islandIds: '{parts[i]}'.");
            result[i] = id;
        }
        return result;
    }

    private static List<string> CommandArguments(JsonObject arguments)
    {
        if (arguments["args"] is not JsonArray values || values.Any(value => value is not JsonValue)) return [];
        return values.Select(value => value!.GetValue<string>()).ToList();
    }

    private static List<string> SmokeArguments(JsonObject arguments)
    {
        List<string> result = ["smoke"];
        if (arguments["allowWrite"]?.GetValue<bool>() == true) result.Add("--allow-write");
        if (arguments["includeFixture"]?.GetValue<bool>() == true) result.Add("--include-fixture");
        foreach (string key in new[] { "x", "y", "z" })
            if (arguments[key] != null) result.AddRange([$"--{key}", GetInt(arguments, key, 0).ToString()]);
        return result;
    }

    private static List<string> FailureBundleArguments(JsonObject arguments)
    {
        List<string> result = ["failure-bundle", "--label", arguments["label"]?.GetValue<string>() ?? "mcp", "--limit", GetInt(arguments, "limit", 20).ToString()];
        if (arguments["outputDir"] is JsonValue output) result.AddRange(["--output-dir", output.GetValue<string>()]);
        return result;
    }

    private static JsonNode RunCli(List<string> command, JsonObject? options)
    {
        EnsureCliBuilt();
        string cliDll = ResolveCliDll();
        double timeout = GetDouble(options ?? new JsonObject(), "timeout", 10);
        if (!double.IsFinite(timeout) || timeout <= 0 || timeout > 600) throw new ArgumentException("timeout must be greater than zero and at most 600 seconds");
        ProcessStartInfo startInfo = new("dotnet") { WorkingDirectory = RepoRoot.FullName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        startInfo.ArgumentList.Add(cliDll);
        if (options?["root"] is JsonValue root) { startInfo.ArgumentList.Add("--root"); startInfo.ArgumentList.Add(root.GetValue<string>()); }
        if (options?["timeout"] != null) { startInfo.ArgumentList.Add("--timeout"); startInfo.ArgumentList.Add(GetDouble(options, "timeout", 10).ToString(CultureInfo.InvariantCulture)); }
        foreach (string argument in command) startInfo.ArgumentList.Add(argument);
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start dotnet");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(timeout + CliStartupAllowanceSeconds)))
        {
            process.Kill(true);
            if (!process.WaitForExit(5000)) throw new InvalidOperationException("CLI owner did not exit after timeout termination");
            return new JsonObject { ["ok"] = false, ["error"] = "cli_timeout", ["stdout"] = stdoutTask.GetAwaiter().GetResult(), ["stderr"] = stderrTask.GetAwaiter().GetResult() };
        }
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0) return new JsonObject { ["ok"] = false, ["error"] = "cli_failed", ["returncode"] = process.ExitCode, ["stdout"] = stdout, ["stderr"] = stderr };
        JsonObject? result;
        try { result = JsonNode.Parse(stdout) as JsonObject; }
        catch (JsonException error) { return new JsonObject { ["ok"] = false, ["error"] = "invalid_cli_json", ["message"] = error.Message, ["stdout"] = stdout, ["stderr"] = stderr }; }
        if (result == null) return new JsonObject { ["ok"] = false, ["error"] = "invalid_cli_response", ["stdout"] = stdout };
        // These two local CLI queries intentionally retain their legacy direct-state format.
        if (command[0] is "state" or "launch-status")
        {
            if (result["launchStatus"] is not JsonValue state || !state.TryGetValue<string>(out _))
                return new JsonObject { ["ok"] = false, ["error"] = "invalid_cli_state", ["response"] = result };
            return new JsonObject { ["ok"] = true, ["data"] = result };
        }
        if (result["ok"] is not JsonValue flag || !flag.TryGetValue<bool>(out _))
            return new JsonObject { ["ok"] = false, ["error"] = "missing_cli_success_field", ["response"] = result };
        return result;
    }

    private static void EnsureCliBuilt()
    {
        string cliDll = ResolveCliDll();
        DateTime cliBinaryTime = File.Exists(cliDll) ? File.GetLastWriteTimeUtc(cliDll) : DateTime.MinValue;
        bool cliChanged = File.GetLastWriteTimeUtc(CliProject) > cliBinaryTime ||
            Directory.GetFiles(Path.GetDirectoryName(CliProject)!, "*.cs").Any(path => File.GetLastWriteTimeUtc(path) > cliBinaryTime);
        bool sdkChanged = Directory.Exists(SdkDirectory) && Directory.EnumerateFiles(SdkDirectory, "*", SearchOption.AllDirectories)
            .Where(path => (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) &&
                           !Path.GetRelativePath(SdkDirectory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Any(path => File.GetLastWriteTimeUtc(path) > cliBinaryTime);
        if (File.Exists(cliDll) && !cliChanged && !sdkChanged) return;

        ProcessStartInfo start = new("dotnet") { WorkingDirectory = RepoRoot.FullName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(CliProject);
        if (Path.GetFullPath(AppContext.BaseDirectory).Contains(Path.DirectorySeparatorChar + "Release" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("Release");
        }
        start.ArgumentList.Add("--nologo");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not build adjacent CLI");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        cliDll = ResolveCliDll();
        if (process.ExitCode != 0 || !File.Exists(cliDll)) throw new InvalidOperationException($"Adjacent CLI build failed ({process.ExitCode}): {stderr}\n{stdout}");
    }

    private static JsonObject RecentArtifacts()
    {
        string directory = Path.Combine(RepoRoot.FullName, "artifacts");
        JsonArray items = [];
        if (Directory.Exists(directory))
            foreach (string path in Directory.EnumerateFiles(directory, "automation*", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).Take(40))
                items.Add(new JsonObject { ["path"] = Path.GetRelativePath(RepoRoot.FullName, path).Replace('\\', '/'), ["size"] = new FileInfo(path).Length, ["modifiedUnixMs"] = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds() });
        return new JsonObject { ["ok"] = true, ["count"] = items.Count, ["items"] = items };
    }

    private static JsonObject? ReadMessage(Stream input, out WireFormat format)
    {
        format = WireFormat.ContentLength;
        int firstByte;
        while (true)
        {
            firstByte = input.ReadByte();
            if (firstByte < 0) return null;
            if (firstByte is not (' ' or '\t' or '\r' or '\n')) break;
        }

        if (firstByte is '{' or '[')
        {
            format = WireFormat.Ndjson;
            using var lineBytes = new MemoryStream();
            lineBytes.WriteByte((byte)firstByte);
            while (true)
            {
                int b = input.ReadByte();
                if (b < 0 || b == '\n') break;
                if (b != '\r') lineBytes.WriteByte((byte)b);
            }
            return JsonNode.Parse(Encoding.UTF8.GetString(lineBytes.ToArray())) as JsonObject;
        }

        format = WireFormat.ContentLength;
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        StringBuilder line = new();
        line.Append((char)firstByte);
        while (true)
        {
            int value = input.ReadByte();
            if (value < 0) return null;
            if (value == '\n')
            {
                string header = line.ToString().TrimEnd('\r');
                line.Clear();
                if (header.Length == 0) break;
                int separator = header.IndexOf(':');
                if (separator > 0) headers[header[..separator].Trim()] = header[(separator + 1)..].Trim();
            }
            else line.Append((char)value);
        }
        if (!headers.TryGetValue("Content-Length", out string? lengthText) || !int.TryParse(lengthText, out int length) || length <= 0) return null;
        byte[] body = new byte[length];
        for (int offset = 0; offset < length;)
        {
            int read = input.Read(body, offset, length - offset);
            if (read <= 0) return null;
            offset += read;
        }
        return JsonNode.Parse(Encoding.UTF8.GetString(body)) as JsonObject;
    }

    private static void WriteMessage(Stream output, JsonObject message, WireFormat format)
    {
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
        if (format == WireFormat.Ndjson)
        {
            output.Write(body);
            output.WriteByte((byte)'\n');
        }
        else
        {
            byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            output.Write(header);
            output.Write(body);
        }
        output.Flush();
    }

    private static int GetInt(JsonObject values, string name, int fallback) => values[name] == null ? fallback : values[name]!.GetValue<int>();
    private static double GetDouble(JsonObject values, string name, double fallback) => values[name] == null ? fallback : values[name]!.GetValue<double>();

    private static DirectoryInfo FindRoot()
    {
        // Resolve the server's own installation before the caller's working directory.
        // A package must never silently borrow a CLI from an unrelated source checkout.
        foreach (string anchor in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }.Distinct())
        for (DirectoryInfo? current = new(anchor); current != null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "mcp", "Shapez2AutomationMcp.csproj")))
            {
                if (!File.Exists(Path.Combine(current.FullName, "cli", "Shapez2Automation.Cli.csproj")))
                    throw new InvalidOperationException("Runtime package is incomplete: adjacent cli project missing");
                return current;
            }
            if (File.Exists(Path.Combine(current.FullName, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj")) &&
                File.Exists(Path.Combine(current.FullName, "tools", "Shapez2AutomationMcp", "Shapez2AutomationMcp.csproj"))) return current;
        }
        throw new InvalidOperationException("Could not locate a complete bridge source checkout or runtime package");
    }
}
