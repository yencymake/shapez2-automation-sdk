using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    internal static IReadOnlyDictionary<string, string[]> WorkflowOptions { get; } = new Dictionary<string, string[]>
    {
        ["session-prepare"] = ["run-dir", "launch", "launch-mode", "launch-timeout", "allow-write", "game-arg", "skip-main-menu"],
        ["session-status"] = ["run-dir"], ["session-audit"] = ["run-dir"],
        ["session-run"] = ["run-dir", "file", "probe", "allow-write"],
        ["session-close"] = ["run-dir", "allow-write", "handoff"],
        ["layout-apply"] = ["file", "dry-run", "allow-write", "confirm-edit"],
        ["blueprint-inspect"] = ["path", "code"],
        ["blueprint-start-preview"] = ["path", "code", "allow-write"],
        ["blueprint-export"] = ["island-ids", "output"],
        ["island-resource-status"] = ["island-ids"],
        ["blueprint-place"] = ["path", "code", "x", "y", "z", "rotation", "allow-write", "confirm-place"],
        ["observe-io"] = ["island-ids", "duration-ms", "interval-ms", "limit"],
        ["operation-status"] = ["operation-id", "kind"]
    };

    private bool TryRunWorkflowCommand(string command, OptionBag options, out JsonNode response)
    {
        response = null!;
        if (!WorkflowOptions.ContainsKey(command)) return false;
        var transport = new WorkflowTransport(root.FullName, TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            if (command.StartsWith("session-", StringComparison.Ordinal))
            {
                response = ExecuteSessionCommand(command[8..], options, transport, repoRoot.FullName);
                return true;
            }
            response = command switch
            {
                "layout-apply" => transport.Send("layout_apply", new()
                {
                    ["planJson"] = JsonNode.Parse(File.ReadAllText(options.RequireString("file")))!.ToJsonString(),
                    ["dryRun"] = options.Has("dry-run").ToString().ToLowerInvariant(),
                    ["allowWrite"] = options.Has("allow-write").ToString().ToLowerInvariant(),
                    ["confirmEdit"] = options.Has("confirm-edit").ToString().ToLowerInvariant()
                }),
                "blueprint-inspect" => transport.Send("blueprint_inspect", BlueprintSource(options)),
                "blueprint-start-preview" => StartBlueprintPreview(options, transport),
                "blueprint-export" => ExportBlueprintFile(options, transport),
                "island-resource-status" => transport.Send("island_resource_status", new() { ["islandIds"] = options.RequireString("island-ids") }),
                "blueprint-place" => BlueprintPlacementWorkflow.Place(
                    options.Has("path") ? options.RequireString("path") : null,
                    options.Has("code") ? options.RequireString("code") : null,
                    options.RequireInt("x"),
                    options.RequireInt("y"),
                    options.RequireInt("z"),
                    options.GetInt("rotation", 0),
                    options.Has("allow-write"),
                    options.Has("confirm-place"),
                    transport),
                "observe-io" => ObserveIo(options, transport),
                "operation-status" => OperationStatus(options, transport),
                _ => throw new ArgumentException("unknown workflow")
            };
        }
        catch (WorkflowRejectedException error) { response = error.Response; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or TimeoutException or System.Text.Json.JsonException)
        {
            string state = error is TimeoutException ? "unknown" : "failed";
            response = WorkflowTransport.Envelope(false, command, state, error.Message,
                new JsonObject { ["exceptionType"] = error.GetType().Name, ["lastCommandId"] = transport.LastCommandId },
                WorkflowFailureDetails.FromException(error, transport.LastCommandId, transport.LastCommandResponseReceived));
        }
        return true;
    }

    private static JsonObject ExecuteSessionCommand(string action, OptionBag options, WorkflowTransport transport, string repo)
    {
        string runDir = options.RequireString("run-dir");
        return action switch
        {
            "prepare" => AutomationSession.PrepareSession(runDir, new SessionPrepareOptions(
                Launch: options.Has("launch"),
                AllowWrite: options.Has("allow-write"),
                LaunchMode: options.Has("launch-mode") ? options.RequireString("launch-mode") : null,
                LaunchTimeoutSeconds: options.GetInt("launch-timeout", 420),
                GameArgs: options.GetValues("game-arg").ToArray(),
                SkipMainMenu: options.Has("skip-main-menu")), transport, repo),
            "status" => AutomationSession.StatusSession(runDir, transport),
            "audit" => AutomationSession.AuditSession(runDir, transport),
            "run" => ExecuteSessionRun(runDir, options, transport, repo),
            "close" => AutomationSession.CloseSession(runDir, new SessionCloseOptions(
                AllowWrite: options.Has("allow-write"),
                Handoff: options.Has("handoff")), transport),
            _ => throw new ArgumentException("unknown session action"),
        };
    }

    private static JsonObject ExecuteSessionRun(string runDir, OptionBag options, WorkflowTransport transport, string repo)
    {
        if (options.Has("probe") == options.Has("file"))
            throw new ArgumentException("session-run requires exactly one of --file or --probe");
        if (options.Has("probe"))
            return AutomationSession.RunProbeSession(runDir, new SessionProbeOptions(options.RequireString("probe"), options.Has("allow-write")), transport, repo);
        return AutomationSession.RunScriptSession(runDir, new SessionScriptOptions(options.RequireString("file"), options.Has("allow-write")), transport);
    }

    private static Dictionary<string, string> BlueprintSource(OptionBag options)
    {
        bool path = options.Has("path"), code = options.Has("code");
        if (path == code) throw new ArgumentException("provide exactly one of --path or --code");
        return path ? new() { ["path"] = Path.GetFullPath(options.RequireString("path")) } : new() { ["code"] = options.RequireString("code") };
    }

    private static JsonObject ExportBlueprintFile(OptionBag options, WorkflowTransport transport)
    {
        string? output = options.Has("output") ? Path.GetFullPath(options.RequireString("output")) : null;
        if (output != null && File.Exists(output)) throw new ArgumentException("blueprint output already exists; choose a fresh .spz2bp path");
        JsonObject response = transport.Send("blueprint_export", new() { ["islandIds"] = options.RequireString("island-ids") });
        if (response["ok"]?.GetValue<bool>() == true && output != null)
        {
            if (!output.EndsWith(".spz2bp", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("blueprint output requires .spz2bp extension");
            using var file = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
            file.Write(response["data"]!["code"]!.GetValue<string>()); response["data"]!["path"] = output;
        }
        return response;
    }

    private static JsonObject StartBlueprintPreview(OptionBag options, WorkflowTransport transport)
    {
        if (!options.Has("allow-write")) throw new ArgumentException("blueprint-start-preview requires --allow-write");
        var values = BlueprintSource(options); values["allowWrite"] = "true";
        return transport.Send("blueprint_start_preview", values);
    }

    private static JsonObject OperationStatus(OptionBag options, WorkflowTransport transport)
    {
        string token = options.RequireString("operation-id");
        string kind = options.RequireString("kind");
        if (kind == "fixture") return transport.Send("fixture_batch_status", new() { ["operationId"] = token });
        if (kind == "delete") return transport.Send("island_operation_status", new() { ["planToken"] = token });
        if (kind != "command" || token.Length > 100 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) throw new ArgumentException("--kind must be command, fixture or delete; command id must be a safe basename");
        string file = Path.Combine(transport.Root, "outbox", token + ".json");
        if (File.Exists(file)) return JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        bool queued = File.Exists(Path.Combine(transport.Root, "inbox", token + ".cmd"));
        return WorkflowTransport.Envelope(queued, "operation-status", queued ? "pending" : "unknown", queued ? "command is queued; acceptance is not confirmed" : "command outcome is unknown", new JsonObject { ["commandId"] = token });
    }

    private static JsonObject ObserveIo(OptionBag options, WorkflowTransport transport)
    {
        int duration = options.GetInt("duration-ms", 0), cadence = options.GetInt("interval-ms", 250);
        // 250 ms is the bridge command dispatch cadence; maximum is a developer observation window.
        if (duration < 0 || duration > 60000 || cadence < 250 || cadence > 10000) throw new ArgumentException("duration-ms must be 0..60000 and interval-ms 250..10000");
        var values = new Dictionary<string, string> { ["islandIds"] = options.RequireString("island-ids"), ["limit"] = options.GetInt("limit", 200).ToString(CultureInfo.InvariantCulture) };
        JsonObject firstStatus = transport.Data("status", new());
        transport.Bind(firstStatus);
        var samples = new JsonArray();
        var clock = Stopwatch.StartNew();
        do
        {
            samples.Add(transport.Data("building_io_snapshot", values));
            if (clock.ElapsedMilliseconds >= duration) break;
            int pause = (int)Math.Min(cadence, duration - clock.ElapsedMilliseconds);
            if (pause > 0) Task.Delay(pause).GetAwaiter().GetResult();
        } while (true);
        return WorkflowTransport.Envelope(true, "observe-io", "succeeded", "I/O samples captured; resident item counts are not throughput", new JsonObject
        {
            ["durationMs"] = clock.ElapsedMilliseconds,
            ["sampleCount"] = samples.Count,
            ["samples"] = samples,
            ["bridgeInstanceId"] = firstStatus["bridgeInstanceId"]?.DeepClone(),
            ["savegameInternalUuid"] = firstStatus["savegameInternalUuid"]?.DeepClone()
        });
    }
}
