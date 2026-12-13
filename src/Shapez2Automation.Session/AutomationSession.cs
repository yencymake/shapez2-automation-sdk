using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation;

// The manifest is the recovery authority. Only exact IDs returned by this run are cleaned.
internal static partial class AutomationSession
{
    private const string ManifestName = "session.json";
    private static string ManifestPath(string directory) => Path.Combine(Path.GetFullPath(directory), ManifestName);

    internal static bool ProcessStartTimesMatch(DateTime actualStartUtc, string? expectedStartUtc)
        => ProcessStartTimesMatchCore(actualStartUtc, expectedStartUtc, OperatingSystem.IsWindows());

    internal static bool ProcessStartTimesMatchCore(DateTime actualStartUtc, string? expectedStartUtc, bool exactTickMatch)
    {
        if (string.IsNullOrWhiteSpace(expectedStartUtc)) return false;
        DateTime utc = actualStartUtc.Kind == DateTimeKind.Utc ? actualStartUtc : actualStartUtc.ToUniversalTime();
        if (string.Equals(utc.ToString("O"), expectedStartUtc, StringComparison.Ordinal)) return true;
        if (exactTickMatch) return false;
        if (!DateTime.TryParse(expectedStartUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime expected))
            return false;
        return Math.Abs((utc - expected.ToUniversalTime()).TotalMilliseconds) <= 1500.0;
    }
    private static JsonObject Load(string directory)
    {
        using FileStream stream = AtomicFilePublication.OpenReadShared(ManifestPath(directory));
        return JsonNode.Parse(stream)!.AsObject();
    }
    private static void Save(string directory, JsonObject manifest) {
        string path = ManifestPath(directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFilePublication.WriteTextAtomic(path, manifest.ToJsonString(new() { WriteIndented = false }));
    }

    internal static JsonObject PrepareSession(string runDirectory, SessionPrepareOptions options, WorkflowTransport transport, string repo)
    {
        string directory = Path.GetFullPath(runDirectory);
        using FileStream operationLock = Lock(directory);
        return Prepare(directory, options, transport, repo);
    }

    internal static JsonObject StatusSession(string runDirectory, WorkflowTransport transport)
    {
        string directory = Path.GetFullPath(runDirectory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != transport.Root) throw new InvalidOperationException("session bridge root differs from --root");
        EnsureNoActiveProbe(manifest);
        if (manifest["state"]?.GetValue<string>() is "closed" or "handed-off") {
            if (manifest["runtimeConditions"] == null) {
                manifest["runtimeConditions"] = UnsupportedRuntimeConditions();
                Save(directory, manifest);
            }
            return WorkflowTransport.Envelope(true, "session-status", manifest["state"]!.GetValue<string>(), "session has reached its requested final state", (JsonObject)manifest.DeepClone());
        }
        JsonObject status = BindLive(manifest, transport);
        manifest["observedStatus"] = status.DeepClone();
        manifest["runtimeConditions"] = status["runtimeConditions"]?.DeepClone();
        Save(directory, manifest);
        return WorkflowTransport.Envelope(true, "session-status", "ready", "session identity and gates observed", (JsonObject)manifest.DeepClone());
    }

    internal static JsonObject AuditSession(string runDirectory, WorkflowTransport transport)
    {
        string directory = Path.GetFullPath(runDirectory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != transport.Root) throw new InvalidOperationException("session bridge root differs from --root");
        return Audit(directory, manifest);
    }

    internal static JsonObject RunScriptSession(string runDirectory, SessionScriptOptions options, WorkflowTransport transport)
    {
        string directory = Path.GetFullPath(runDirectory);
        using FileStream operationLock = Lock(directory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != transport.Root) throw new InvalidOperationException("session bridge root differs from --root");
        EnsureNoActiveProbe(manifest);
        return RunScript(directory, manifest, options, transport);
    }

    internal static JsonObject RunProbeSession(string runDirectory, SessionProbeOptions options, WorkflowTransport transport, string repo)
    {
        string directory = Path.GetFullPath(runDirectory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != transport.Root) throw new InvalidOperationException("session bridge root differs from --root");
        EnsureNoActiveProbe(manifest);
        return RunProbe(directory, manifest, options, transport, repo);
    }

    internal static JsonObject CloseSession(string runDirectory, SessionCloseOptions options, WorkflowTransport transport)
    {
        string directory = Path.GetFullPath(runDirectory);
        using FileStream operationLock = Lock(directory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != transport.Root) throw new InvalidOperationException("session bridge root differs from --root");
        EnsureNoActiveProbe(manifest);
        return Close(directory, manifest, options.AllowWrite, options.Handoff, transport);
    }

    private static JsonObject Prepare(string directory, SessionPrepareOptions options, WorkflowTransport transport, string repo)
    {
        if (File.Exists(ManifestPath(directory))) throw new InvalidOperationException("session already exists; use session-status or session-close");
        Directory.CreateDirectory(directory);
        var manifest = new JsonObject { ["schemaVersion"] = 1, ["runId"] = Guid.NewGuid().ToString("N"), ["sessionToken"] = Guid.NewGuid().ToString("N"),
            ["bridgeRoot"] = transport.Root, ["runDirectory"] = directory, ["state"] = "preparing", ["startedUtc"] = DateTime.UtcNow.ToString("O"),
            ["controllerPid"] = Environment.ProcessId, ["ownsGame"] = false, ["resources"] = new JsonArray(), ["commands"] = new JsonArray(), ["restorations"] = new JsonArray(),
            ["saveFilesBefore"] = SaveHashes(transport.Root) };
        Save(directory, manifest);
        transport.Journal = (op, fields, response) => Journal(directory, manifest, op, fields, response);
        try {
            if (options.SkipMainMenu && !options.Launch) throw new ArgumentException("--skip-main-menu applies only to --launch; an attached game was already started");
            if (options.SkipMainMenu && options.LaunchMode is { } skipLaunchMode && !skipLaunchMode.Equals("Background", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--skip-main-menu is supported only with Background launch; Steam URL argument encoding is not verified");
            string[] gameArgs = GameLaunchArguments.WithDirectLoadTestSave(options.GameArgs, options.SkipMainMenu);
            if (gameArgs.Length != 0 && !options.Launch) throw new ArgumentException("game arguments apply only to --launch; an attached game was already started");
            if (gameArgs.Length != 0 && options.LaunchMode is { } requestedMode && !requestedMode.Equals("Background", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("game arguments are supported only with Background launch; Steam URL argument encoding is not verified");
            if (options.Launch) {
                if (!options.AllowWrite) throw new ArgumentException("--launch requires --allow-write to open the configured test save");
                if (Process.GetProcessesByName("shapez 2").Length != 0) throw new InvalidOperationException("an existing game is running; attach without --launch or close it explicitly");
                int startupSeconds = options.LaunchTimeoutSeconds;
                if (startupSeconds < 1 || startupSeconds > 600) throw new ArgumentException("launch-timeout must be 1..600 seconds");
                string runner = Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2AutomationRunner"), "Shapez2AutomationRunner.dll");
                if (!File.Exists(runner)) throw new InvalidOperationException("session launch requires a full checkout and prebuilt Runner; run tooling verify first");
                string collector = Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2AutomationTooling"), "shapez2-automation-tooling.dll");
                if (!File.Exists(collector)) throw new InvalidOperationException("prebuilt canonical Tooling log collector is required");
                var start = new ProcessStartInfo("dotnet") { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string argument in new[] { collector, "collect", repo, Path.Combine(directory, "runner.log"), "dotnet", runner, "session-ready", "-KeepGameOpen", "-RequireTargetPrepareCompletion", "-ArtifactsDir", directory, "-StatusPath", Path.Combine(directory, "runner-status.json") }) start.ArgumentList.Add(argument);
                if (!string.IsNullOrWhiteSpace(options.LaunchMode)) {
                    start.ArgumentList.Add("-LaunchMode");
                    start.ArgumentList.Add(options.LaunchMode);
                }
                if (options.SkipMainMenu) {
                    start.ArgumentList.Add("-SkipMainMenu");
                    manifest["skipMainMenu"] = true;
                }
                if (gameArgs.Length != 0) {
                    foreach (string gameArg in gameArgs) { start.ArgumentList.Add("-GameArg"); start.ArgumentList.Add(gameArg); }
                    manifest["gameArgs"] = new JsonArray(gameArgs.Select(value => (JsonNode)JsonValue.Create(value)!).ToArray());
                }
                using Process runnerProcess = Process.Start(start) ?? throw new InvalidOperationException("Runner did not start");
                Task<string> output = runnerProcess.StandardOutput.ReadToEndAsync(), error = runnerProcess.StandardError.ReadToEndAsync();
                manifest["collectorPid"] = runnerProcess.Id; manifest["collectorStartedUtc"] = runnerProcess.StartTime.ToUniversalTime().ToString("O");
                manifest["ownsGame"] = true; Save(directory, manifest);
                if (!runnerProcess.WaitForExit(TimeSpan.FromSeconds(startupSeconds))) {
                    manifest["state"] = "launch-pending"; Save(directory, manifest);
                    throw new TimeoutException("Runner remains owned and active; inspect runner-status.json and use session-status; do not relaunch");
                }
                File.WriteAllText(Path.Combine(directory, "runner.stdout.log"), output.GetAwaiter().GetResult());
                File.WriteAllText(Path.Combine(directory, "runner.stderr.log"), error.GetAwaiter().GetResult());
                manifest["runnerExitCode"] = runnerProcess.ExitCode;
                if (runnerProcess.ExitCode != 0) throw new InvalidOperationException("canonical Runner preparation failed; see runner logs");
                JsonObject runnerStatus = ReadRunnerStatus(directory);
                ValidateRunnerStatus(runnerStatus, null);
                RecordLaunchWarnings(manifest, runnerStatus);
                manifest["runnerPid"] = runnerStatus["runnerPid"]?.DeepClone();
                manifest["runnerStartedUtc"] = runnerStatus["startedUtc"]?.DeepClone();
                int runnerGamePid = runnerStatus["gameProcessId"]!.GetValue<int>();
                using (Process preparedGame = Process.GetProcessById(runnerGamePid)) {
                    manifest["gameOwnerPid"] = runnerGamePid;
                    manifest["gameStartedUtc"] = preparedGame.StartTime.ToUniversalTime().ToString("O");
                }
                manifest["state"] = "runner-ready";
                Save(directory, manifest);
                if (!transport.StartFreshActionPhase()) throw new InvalidOperationException("action phase budget was already started");
            }
            JsonObject status = RecordRuntimeConditions(transport.Data("status", new()));
            transport.RequireWriteGate(status);
            int pid = status["bridgeProcessId"]!.GetValue<int>();
            using Process game = Process.GetProcessById(pid);
            string gameStartedUtc = game.StartTime.ToUniversalTime().ToString("O");
            if (options.Launch) {
                JsonObject runnerStatus = ReadRunnerStatus(directory);
                ValidateRunnerStatus(runnerStatus, pid);
                manifest["runnerPid"] = runnerStatus["runnerPid"]?.DeepClone();
                manifest["runnerStartedUtc"] = runnerStatus["startedUtc"]?.DeepClone();
            }
            if (options.Launch && (manifest["gameOwnerPid"]?.GetValue<int>() != pid || !ProcessStartTimesMatch(game.StartTime, manifest["gameStartedUtc"]?.GetValue<string>())))
                throw new InvalidOperationException("Runner game process identity changed before bridge handshake");
            manifest["gameOwnerPid"] = pid; manifest["gameStartedUtc"] = gameStartedUtc;
            manifest["bridgeInstanceId"] = status["bridgeInstanceId"]!.DeepClone(); manifest["savegameInternalUuid"] = status["savegameInternalUuid"]!.DeepClone();
            manifest["state"] = "ready"; manifest["observedStatus"] = status.DeepClone(); manifest["runtimeConditions"] = status["runtimeConditions"]?.DeepClone();
            Save(directory, manifest);
            return WorkflowTransport.Envelope(true, "session-prepare", "ready", "fixed test save session prepared", (JsonObject)manifest.DeepClone());
        }
        catch (Exception error) {
            if (manifest["state"]?.GetValue<string>() != "launch-pending") manifest["state"] = "prepare-failed";
            manifest["error"] = error.Message; Save(directory, manifest);
            return WorkflowTransport.Envelope(false, "session-prepare", error is TimeoutException ? "pending" : "failed", error.Message, (JsonObject)manifest.DeepClone(),
                WorkflowFailureDetails.FromException(error, transport.LastCommandId, transport.LastCommandResponseReceived));
        }
    }

    private static JsonObject BindLive(JsonObject manifest, WorkflowTransport transport, bool cleanupOnly = false)
    {
        if (manifest["state"]?.GetValue<string>() is "closed" or "handed-off") throw new InvalidOperationException("session is no longer owned by automation");
        JsonObject status = RecordRuntimeConditions(transport.Data("status", new()));
        transport.RequireWriteGate(status);
        if (manifest["bridgeInstanceId"] == null) {
            if (manifest["ownsGame"]?.GetValue<bool>() != true || manifest["collectorPid"] == null || manifest["collectorStartedUtc"] == null)
                throw new InvalidOperationException("session has no recoverable launch owner identity");
            ValidateRecordedProcess(manifest["collectorPid"]!.GetValue<int>(), manifest["collectorStartedUtc"]!.GetValue<string>(), "Tooling collector");
            JsonObject observed = ReadRunnerStatus(manifest["runDirectory"]!.GetValue<string>());
            if (cleanupOnly && observed["terminalState"]?.GetValue<string>() != "succeeded")
                ValidateFailedRunnerCleanup(manifest, observed, status["bridgeProcessId"]!.GetValue<int>());
            else ValidateRunnerStatus(observed, status["bridgeProcessId"]?.GetValue<int>());
            RecordLaunchWarnings(manifest, observed);
            manifest["gameOwnerPid"] = status["bridgeProcessId"]!.DeepClone();
            using Process preparedGame = Process.GetProcessById(status["bridgeProcessId"]!.GetValue<int>());
            manifest["gameStartedUtc"] = preparedGame.StartTime.ToUniversalTime().ToString("O");
            manifest["bridgeInstanceId"] = status["bridgeInstanceId"]!.DeepClone(); manifest["savegameInternalUuid"] = status["savegameInternalUuid"]!.DeepClone();
            manifest["runnerPid"] = observed["runnerPid"]?.DeepClone(); manifest["runnerStartedUtc"] = observed["startedUtc"]?.DeepClone();
            manifest["state"] = "ready";
        }
        if (!JsonNode.DeepEquals(status["bridgeInstanceId"], manifest["bridgeInstanceId"]) || !JsonNode.DeepEquals(status["savegameInternalUuid"], manifest["savegameInternalUuid"]) || !JsonNode.DeepEquals(status["bridgeProcessId"], manifest["gameOwnerPid"]))
            throw new WorkflowFailureException("session_identity_changed", "session-conflict", "session identity changed; audit before cleanup", false, "not-dispatched", "Audit the current session and recover only resources owned by this manifest.");
        using Process game = Process.GetProcessById(manifest["gameOwnerPid"]!.GetValue<int>());
        if (!ProcessStartTimesMatch(game.StartTime, manifest["gameStartedUtc"]?.GetValue<string>())) throw new WorkflowFailureException("game_process_identity_reused", "session-conflict", "game process identity was reused", false, "not-dispatched", "Audit Runner and bridge identity before any further command.");
        transport.Bind(status);
        return status;
    }

    private static JsonObject RecordRuntimeConditions(JsonObject status)
    {
        if (status["runtimeConditions"] is not JsonObject)
            status["runtimeConditions"] = UnsupportedRuntimeConditions();
        return status;
    }

    private static JsonObject UnsupportedRuntimeConditions() => new JsonObject
    {
        ["observationStatus"] = "unsupported",
        ["reason"] = "bridge-status-does-not-include-runtimeConditions"
    };

    private static JsonObject ReadRunnerStatus(string directory)
    {
        string path = Path.Combine(directory, "runner-status.json");
        if (!File.Exists(path)) throw new InvalidOperationException("Runner status is not available yet; session remains recoverable as launch-pending");
        using FileStream stream = AtomicFilePublication.OpenReadShared(path);
        JsonNode? node = JsonNode.Parse(stream);
        return node as JsonObject ?? throw new InvalidDataException("Runner status must be a JSON object");
    }

    private static void RecordLaunchWarnings(JsonObject manifest, JsonObject runnerStatus)
    {
        if (runnerStatus["warnings"] is JsonArray warnings && warnings.Count != 0)
            manifest["launchWarnings"] = warnings.DeepClone();
    }

    private static void ValidateRunnerStatus(JsonObject runner, int? expectedGamePid)
    {
        if (runner["schemaVersion"]?.GetValue<int>() != 1 || runner["mode"]?.GetValue<string>() != "session-ready" ||
            runner["terminalState"]?.GetValue<string>() != "succeeded" || runner["runnerPid"]?.GetValue<int>() is not > 0 ||
            runner["gameProcessId"]?.GetValue<int>() is not > 0 || !DateTimeOffset.TryParse(runner["startedUtc"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
            throw new InvalidOperationException("canonical Runner has not completed session-ready successfully");
        if (expectedGamePid.HasValue && runner["gameProcessId"]!.GetValue<int>() != expectedGamePid.Value)
            throw new InvalidOperationException("Runner game PID does not match the active bridge process");
    }

    // Recovery is limited to closing a launch that never dispatched work. A
    // failed terminal status publication must not turn into launch acceptance.
    private static void ValidateFailedRunnerCleanup(JsonObject manifest, JsonObject runner, int gamePid)
    {
        if (manifest["runnerExitCode"]?.GetValue<int>() is not int exit || exit == 0 ||
            manifest["resources"]!.AsArray().Count != 0 || manifest["restorations"]!.AsArray().Count != 0 ||
            manifest["commands"]!.AsArray().OfType<JsonObject>().Any(c => c["op"]?.GetValue<string>() != "status" || c["state"]?.GetValue<string>() != "responded"))
            throw new InvalidOperationException("failed Runner cleanup requires an exited launch with no dispatched work");
        string directory=manifest["runDirectory"]!.GetValue<string>();
        using var stream=AtomicFilePublication.OpenReadShared(Path.Combine(directory,"runner.log.process.json"));
        var process=JsonNode.Parse(stream)!.AsObject();
        int runnerPid=runner["runnerPid"]!.GetValue<int>();
        if(process["owner_pid"]?.GetValue<int>()!=runnerPid || process["wrapper_pid"]?.GetValue<int>()!=manifest["collectorPid"]?.GetValue<int>() ||
            process["exit"]?.GetValue<int>()!=exit || process["termination_source"]?.GetValue<string>()!="owner exited")
            throw new InvalidOperationException("failed Runner cleanup has no matching completed process receipt");
        try { using var old=Process.GetProcessById(runnerPid); if(!old.HasExited)throw new InvalidOperationException("failed Runner owner is still active or its PID was reused"); }
        catch(ArgumentException) { }
        using var game=Process.GetProcessById(gamePid);
        ValidateFailedRunnerCleanupWindow(runner,gamePid,game.StartTime.ToUniversalTime());
        manifest["launchCleanupEvidence"]=new JsonObject{["runnerPid"]=runnerPid,["runnerExitCode"]=exit,
            ["gamePid"]=gamePid,["gameStartedUtc"]=game.StartTime.ToUniversalTime().ToString("O"),["cleanupOnly"]=true};
    }

    private static void ValidateFailedRunnerCleanupWindow(JsonObject runner,int gamePid,DateTimeOffset gameStarted)
    {
        if(runner["schemaVersion"]?.GetValue<int>()!=1 || runner["mode"]?.GetValue<string>()!="session-ready" ||
            runner["phase"]?.GetValue<string>()!="cleanup" || runner["terminalState"]?.GetValue<string>()!="running" ||
            runner["gameProcessId"]?.GetValue<int>()!=gamePid ||
            !DateTimeOffset.TryParse(runner["startedUtc"]?.GetValue<string>(),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var began) ||
            !DateTimeOffset.TryParse(runner["updatedUtc"]?.GetValue<string>(),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var last) ||
            began>gameStarted || gameStarted>last)
            throw new InvalidOperationException("failed Runner cleanup PID/start is outside the recorded launch window");
    }

    private static void ValidateRecordedProcess(int pid, string expectedStart, string label)
    {
        try {
            using Process process = Process.GetProcessById(pid);
            if (process.HasExited) return;
            DateTime actualStartUtc = process.StartTime.ToUniversalTime();
            if (!ProcessStartTimesMatch(actualStartUtc, expectedStart)) throw new InvalidOperationException($"{label} PID was reused; recorded start {expectedStart}, current start {actualStartUtc:O}");
        } catch (ArgumentException) { }
    }

    private static void Journal(string directory, JsonObject manifest, string op, Dictionary<string, string> fields, JsonObject? response)
    {
        JsonArray commands = manifest["commands"]!.AsArray();
        string id = fields.GetValueOrDefault("id") ?? throw new InvalidDataException("journal command id missing");
        JsonObject? entry = commands.OfType<JsonObject>().LastOrDefault(row => row["id"]?.GetValue<string>() == id);
        if (entry == null) { entry = new JsonObject { ["id"] = id, ["op"] = op, ["submittedUtc"] = DateTime.UtcNow.ToString("O"), ["parameters"] = JsonSerializerNode(fields), ["state"] = "unknown" }; commands.Add(entry); }
        if (response != null) {
            entry["response"] = response.DeepClone(); entry["state"] = response["ok"]?.GetValue<bool>() == true ? "responded" : "rejected";
            if (IsAsyncOperationOwner(op) && response["data"] is JsonObject data && data["state"] is JsonValue completion && completion.TryGetValue<string>(out string? state))
                entry["completionState"] = state;
            if (op == "generator_quota" && response["ok"]?.GetValue<bool>() == true && fields.GetValueOrDefault("action") == "set" && response["data"]?["quota"] is JsonNode quota) {
                string buildingId = fields.GetValueOrDefault("buildingId") ?? "";
                JsonObject? restoration = manifest["restorations"]!.AsArray().OfType<JsonObject>().LastOrDefault(row =>
                    row["released"]?.GetValue<bool>() != true && row["op"]?.GetValue<string>() == "generator_quota" &&
                    row["parameters"]?["buildingId"]?.GetValue<string>() == buildingId && row["parameters"]?["action"]?.GetValue<string>() == "clear" && row["expectedQuota"] == null);
                if (restoration != null) restoration["expectedQuota"] = quota.DeepClone();
            }
            CaptureReturnedResources(manifest, entry, op, response);
            ReleaseCompletedRestoration(manifest, op, fields, response);
            if (op == "delete_islands" && response["ok"]?.GetValue<bool>() == true && response["data"]?["state"]?.GetValue<string>() == "succeeded")
                ReleaseObservedDeletionResources(manifest, entry);
        }
        Save(directory, manifest);
    }

    private static void CaptureReturnedResources(JsonObject manifest, JsonObject command, string op, JsonObject response)
    {
        var ids = new HashSet<uint>();
        JsonObject? data = response["data"] as JsonObject;
        if ((op == "create_fixture_batch" || op == "fixture_batch_status" || op == "place_fixture_island" || op == "blueprint-place") && data?["createdIslandIds"] is JsonArray batchIds)
            foreach (JsonNode? node in batchIds) if (TryReadIslandId(node, out uint id)) ids.Add(id); else command["resourceCaptureError"] = "response contained a malformed createdIslandIds entry";
        if (op == "place_fixture_island" && data?["created"] is JsonObject created) {
            if (TryReadIslandId(created["id"], out uint createdId)) ids.Add(createdId);
            else command["resourceCaptureError"] = "response contained a malformed created.id";
        }
        if (ids.Count == 0) return;
        foreach (uint id in ids) {
            bool alreadyTracked = manifest["resources"]!.AsArray().OfType<JsonObject>().Any(row => row["islandId"]?.GetValue<uint>() == id && row["released"]?.GetValue<bool>() != true);
            if (!alreadyTracked) manifest["resources"]!.AsArray().Add(new JsonObject { ["kind"] = "island", ["islandId"] = id, ["commandId"] = command["id"]!.DeepClone(), ["operationId"] = response["data"]?["operationId"]?.DeepClone(), ["released"] = false });
        }
    }

    private static bool TryReadIslandId(JsonNode? node, out uint id)
    {
        if (node is JsonValue value && value.TryGetValue<uint>(out id)) return id != 0;
        if (node is JsonValue text && text.TryGetValue<string>(out string? raw) && uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out id)) return id != 0;
        id = 0;
        return false;
    }

    private static bool IsAsyncOperationOwner(string? op) => op is "create_fixture_batch" or "delete_islands" or "feature_action";

    private static bool HasUnresolvedCommands(JsonObject manifest) =>
        manifest["commands"]!.AsArray().OfType<JsonObject>().Any(row =>
            row["state"]?.GetValue<string>() == "unknown" ||
            IsAsyncOperationOwner(row["op"]?.GetValue<string>()) && row["completionState"]?.GetValue<string>() is "pending" or "unknown");

    private static bool HasUntrackedResourceCapture(JsonObject manifest) =>
        manifest["commands"]!.AsArray().OfType<JsonObject>().Any(row => row["resourceCaptureError"] != null && row["resourceCaptureResolvedBy"] == null);

    private static void SetOperationCompletion(JsonObject manifest, string? commandId, string state)
    {
        if (commandId == null) return;
        JsonObject? command = manifest["commands"]!.AsArray().OfType<JsonObject>().LastOrDefault(row => row["id"]?.GetValue<string>() == commandId);
        if (command != null && IsAsyncOperationOwner(command["op"]?.GetValue<string>())) command["completionState"] = state;
    }

    private static void ReconcileUnknownCommands(string directory, JsonObject manifest, WorkflowTransport transport)
    {
        foreach (JsonObject command in manifest["commands"]!.AsArray().OfType<JsonObject>().Where(row => row["state"]?.GetValue<string>() == "unknown").ToArray()) {
            string id = command["id"]?.GetValue<string>() ?? "";
            if (id.Length == 0 || id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_' and not '.')) continue;
            string path = Path.Combine(transport.Root, "outbox", id + ".json");
            if (!File.Exists(path)) continue;
            try {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                JsonObject? response = JsonNode.Parse(stream) as JsonObject;
                if (response == null || response["id"]?.GetValue<string>() != id || response["ok"] is not JsonValue flag || !flag.TryGetValue<bool>(out _)) continue;
                var parameters = command["parameters"]!.AsObject().ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>());
                Journal(directory, manifest, command["op"]!.GetValue<string>(), parameters, response);
            } catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or FormatException) {
                command["reconcileError"] = error.Message;
            }
        }
        Save(directory, manifest);
    }

    private static void ReconcilePendingOperations(string directory, JsonObject manifest, WorkflowTransport transport, string? onlyCommandId = null)
    {
        foreach (JsonObject command in manifest["commands"]!.AsArray().OfType<JsonObject>().Where(row =>
            (onlyCommandId == null || row["id"]?.GetValue<string>() == onlyCommandId) &&
            IsAsyncOperationOwner(row["op"]?.GetValue<string>()) &&
                (row["completionState"]?.GetValue<string>() == "pending" ||
                    (row["op"]?.GetValue<string>() == "feature_action" && row["completionState"]?.GetValue<string>() == "unknown"))).ToArray()) {
            JsonObject? response = command["response"] as JsonObject;
            string op = command["op"]?.GetValue<string>() ?? "";
            string? statusOp = null, tokenKey = null;
            if (op == "create_fixture_batch") { statusOp = "fixture_batch_status"; tokenKey = "operationId"; }
            else if (op == "delete_islands") { statusOp = "island_operation_status"; tokenKey = "planToken"; }
            else if (op == "feature_action") { statusOp = "feature_operation_status"; tokenKey = "operationId"; }
            string? token = tokenKey == null ? null : response?["data"]?[tokenKey]?.GetValue<string>();
            if (statusOp == null || string.IsNullOrWhiteSpace(token)) continue;
            try {
                while (true) {
                    var fields = new Dictionary<string, string> { [tokenKey!] = token };
                    if (op == "feature_action") foreach (string key in new[] { "serviceId", "expectedServiceInstanceId" })
                        fields[key] = command["parameters"]?[key]?.GetValue<string>() ?? throw new InvalidDataException("feature operation service binding missing");
                    JsonObject current = transport.Send(statusOp, fields);
                    string state = current["data"]?["state"]?.GetValue<string>() ?? "unknown";
                    if (state == "pending" && current["ok"]?.GetValue<bool>() == true) continue;
                    if (state != "succeeded" && state != "failed") throw new WorkflowRejectedException(current);
                    SetOperationCompletion(manifest, command["id"]?.GetValue<string>(), state);
                    command["completionResponse"] = current.DeepClone();
                    if (command["response"] is JsonObject original) original["completionStateAfterWait"] = state;
                    Save(directory, manifest);
                    break;
                }
            } catch (Exception error) {
                command["completionReconcileError"] = error.Message;
                Save(directory, manifest);
            }
        }
    }

    private static JsonObject JsonSerializerNode(Dictionary<string, string> values) { var result = new JsonObject(); foreach (var value in values) result[value.Key] = value.Value; return result; }

    private static JsonObject Close(string directory, JsonObject manifest, bool allowWrite, bool handoff, WorkflowTransport transport)
    {
        string state = manifest["state"]!.GetValue<string>();
        if (state is "closed" or "handed-off") return Audit(directory, manifest);
        if (!allowWrite) throw new ArgumentException("session-close requires --allow-write for exact owned resource restoration");
        transport.Journal = (op, fields, response) => Journal(directory, manifest, op, fields, response);
        var errors = new JsonArray();
        ReconcileUnknownCommands(directory, manifest, transport);
        bool ownerExited = TryProveOwnedGameExited(manifest, out string exitEvidence);
        if (!ownerExited) ReconcilePendingOperations(directory, manifest, transport);
        if (ownerExited) foreach (JsonObject command in manifest["commands"]!.AsArray().OfType<JsonObject>().Where(row =>
            IsAsyncOperationOwner(row["op"]?.GetValue<string>()) && row["completionState"]?.GetValue<string>() == "pending")) {
            command["completionState"] = "owner-exited";
            if (command["response"] is JsonObject response) response["completionStateAfterWait"] = "owner-exited";
        }
        bool unresolved = HasUnresolvedCommands(manifest);
        bool liveBound = false;
        if (unresolved) errors.Add("one or more dispatched commands have unknown outcomes; cleanup was deferred until response reconciliation");
        if (ownerExited && !unresolved) {
            foreach (JsonObject restoration in manifest["restorations"]!.AsArray().OfType<JsonObject>().Where(row => row["released"]?.GetValue<bool>() != true)) {
                restoration["released"] = true;
                restoration["releasedBy"] = "game-owner-exit";
            }
            foreach (JsonObject resource in manifest["resources"]!.AsArray().OfType<JsonObject>().Where(row => row["released"]?.GetValue<bool>() != true)) {
                resource["released"] = true;
                resource["releasedBy"] = "game-owner-exit";
            }
            manifest["ownedGameExitEvidence"] = exitEvidence;
            foreach (JsonObject command in manifest["commands"]!.AsArray().OfType<JsonObject>().Where(row => row["resourceCaptureError"] != null && row["resourceCaptureResolvedBy"] == null))
                command["resourceCaptureResolvedBy"] = "game-owner-exit";
        } else if (!ownerExited && !unresolved) {
            try { BindLive(manifest, transport, cleanupOnly: true); liveBound = true; }
            catch (Exception error) { errors.Add("identity binding: " + error.Message); }
            if (errors.Count == 0) ReleaseRestorations(directory, manifest, transport, errors);
            if (HasUntrackedResourceCapture(manifest)) errors.Add("returned resource IDs could not be fully identified; fixture deletion was deferred");
            if (liveBound && !HasUnresolvedCommands(manifest) && !HasUntrackedResourceCapture(manifest)) ReleaseResources(directory, manifest, transport, errors);
            else if (HasUnresolvedCommands(manifest)) errors.Add("unknown command outcome prevents fixture cleanup");
        }
        JsonObject beforeExitHashes = SaveHashes(transport.Root);
        bool unchangedBeforeExit = JsonNode.DeepEquals(beforeExitHashes, manifest["saveFilesBefore"]);
        manifest["saveFilesUnchangedBeforeExit"] = unchangedBeforeExit;
        if (!unchangedBeforeExit) errors.Add("save file hashes changed during this session");
        if (errors.Count == 0 && !handoff && !ownerExited && manifest["ownsGame"]?.GetValue<bool>() == true) {
            try {
                using Process game = Process.GetProcessById(manifest["gameOwnerPid"]!.GetValue<int>());
                string expectedStart = manifest["gameStartedUtc"]!.GetValue<string>();
                if (game.HasExited || !ProcessStartTimesMatch(game.StartTime, expectedStart)) throw new InvalidOperationException("owned game identity changed before close");
                bool closeAccepted = game.CloseMainWindow();
                TimeSpan gracefulBudget = transport.Remaining < TimeSpan.FromSeconds(5) ? transport.Remaining : TimeSpan.FromSeconds(5);
                bool exited = closeAccepted && OwnedGameExitWaiter.WaitForExit(game, gracefulBudget);
                if (!exited && !game.HasExited) {
                    if (!ProcessStartTimesMatch(game.StartTime, expectedStart)) throw new InvalidOperationException("owned game identity changed before forced termination");
                    game.Kill(entireProcessTree: true);
                    if (!OwnedGameExitWaiter.WaitForExit(game, transport.Remaining)) throw new InvalidOperationException("owned game is still running after forced termination at the session close deadline");
                }
                ownerExited = TryProveOwnedGameExited(manifest, out exitEvidence);
                if (!ownerExited) throw new InvalidOperationException("owned game exit could not be verified by PID and start time");
                if (!exited) exitEvidence += closeAccepted ? " (forced termination after graceful close timeout)" : " (forced termination after CloseMainWindow unavailable)";
                manifest["ownedGameExitEvidence"] = exitEvidence;
            } catch (Exception error) { errors.Add("owned game close: " + error.Message); }
        }
        JsonObject afterExitHashes = SaveHashes(transport.Root);
        bool unchangedAfterExit = JsonNode.DeepEquals(afterExitHashes, manifest["saveFilesBefore"]);
        manifest["saveFilesUnchanged"] = unchangedAfterExit;
        if (!unchangedAfterExit) errors.Add("save file hashes changed after the owned process exited");
        manifest["errors"] = errors; manifest["state"] = errors.Count != 0 ? "cleanup-failed" : handoff ? "handed-off" : "closed";
        manifest["gameRetained"] = handoff || manifest["ownsGame"]?.GetValue<bool>() != true || errors.Count != 0;
        Save(directory, manifest);
        return WorkflowTransport.Envelope(errors.Count == 0, "session-close", manifest["state"]!.GetValue<string>(), errors.Count == 0 ? "owned resources released and final state verified" : "cleanup incomplete; game retained for recovery", (JsonObject)manifest.DeepClone());
    }

    private static bool TryProveOwnedGameExited(JsonObject manifest, out string evidence)
    {
        evidence = "";
        if (manifest["gameOwnerPid"]?.GetValue<int>() is not int pid || pid <= 0 || manifest["gameStartedUtc"]?.GetValue<string>() is not string expectedStart || expectedStart.Length == 0)
            return false;
        try {
            using Process process = Process.GetProcessById(pid);
            if (process.HasExited) { evidence = $"PID {pid} ({expectedStart}) reports exited"; return true; }
            DateTime actualStartUtc = process.StartTime.ToUniversalTime();
            if (!ProcessStartTimesMatch(actualStartUtc, expectedStart)) { evidence = $"PID {pid} was reused; recorded owner start {expectedStart}, current start {actualStartUtc:O}"; return true; }
            return false;
        } catch (ArgumentException) {
            evidence = $"PID {pid} ({expectedStart}) is no longer present";
            return true;
        } catch (System.ComponentModel.Win32Exception error) {
            evidence = $"could not verify PID {pid} start time: {error.Message}";
            return false;
        } catch (InvalidOperationException error) {
            evidence = $"could not verify PID {pid}: {error.Message}";
            return false;
        }
    }

    private static void ReleaseResources(string directory, JsonObject manifest, WorkflowTransport transport, JsonArray errors)
    {
        JsonObject[] resources = manifest["resources"]!.AsArray().OfType<JsonObject>().Where(row => row["released"]?.GetValue<bool>() != true).ToArray();
        if (resources.Length == 0) return;
        var safe = new List<JsonObject>();
        var checkedOperations = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (JsonObject resource in resources) {
            string? operation = resource["operationId"]?.GetValue<string>();
            if (operation == null) { safe.Add(resource); continue; }
            if (!checkedOperations.TryGetValue(operation, out bool terminal)) {
                terminal = false;
                try {
                    JsonObject result;
                    do {
                    if (manifest["commands"]!.AsArray().OfType<JsonObject>().Any(row => row["state"]?.GetValue<string>() == "unknown"))
                        throw new InvalidOperationException("another command outcome is unresolved");
                        result = transport.Send("fixture_batch_status", new() { ["operationId"] = operation });
                        bool terminalFailedOwner = result["data"]?["state"]?.GetValue<string>() == "failed" &&
                            result["data"]?["operationId"]?.GetValue<string>() == operation &&
                            result["data"]?["nativePlacementFinished"]?.GetValue<bool>() == true &&
                            result["data"]?["createdIslandIds"] is JsonArray actualIds &&
                            resources.Where(r=>r["operationId"]?.GetValue<string>()==operation).All(r=>
                                actualIds.Any(id=>TryReadIslandId(id,out uint actual)&&actual==r["islandId"]!.GetValue<uint>()));
                        // Failure of placement does not revoke ownership of its
                        // explicitly reported partial resources. Preserve that
                        // failure in the journal while permitting exact cleanup.
                        if (result["ok"]?.GetValue<bool>() != true && !terminalFailedOwner) throw new WorkflowRejectedException(result);
                    } while (result["data"]?["state"]?.GetValue<string>() == "pending");
                    string state = result["data"]?["state"]?.GetValue<string>() ?? "";
                    terminal = state is "succeeded" or "failed";
                    if (!terminal) throw new InvalidOperationException("fixture ownership completion remains unknown");
                } catch (Exception error) { errors.Add($"fixture operation {operation}: {error.Message}"); }
                checkedOperations[operation] = terminal;
            }
            if (terminal) safe.Add(resource);
        }
        if (safe.Count == 0) { Save(directory, manifest); return; }
        uint[] expectedIds = safe.Select(row => row["islandId"]?.GetValue<uint>() ?? throw new InvalidDataException("owned island resource has no exact id")).Distinct().Order().ToArray();
        try {
            JsonObject inventory = transport.Data("island_resource_status", new() { ["islandIds"] = string.Join(',', expectedIds) });
            if (inventory["missingIslandIds"] is not JsonArray missingRows) throw new InvalidDataException("island-resource status omitted missingIslandIds");
            var missing = new HashSet<uint>();
            foreach (JsonNode? row in missingRows) {
                if (!TryReadIslandId(row, out uint id) || !expectedIds.Contains(id)) throw new InvalidDataException("island-resource status returned an invalid or unrequested ID");
                missing.Add(id);
            }
            foreach (JsonObject resource in safe.Where(row => missing.Contains(row["islandId"]!.GetValue<uint>()))) {
                resource["released"] = true; resource["releasedBy"] = "inventory-confirmed-missing";
            }
        } catch (Exception error) { errors.Add("island inventory: " + error.Message); Save(directory, manifest); return; }
        safe = safe.Where(row => row["released"]?.GetValue<bool>() != true).ToList();
        if (safe.Count == 0) { Save(directory, manifest); return; }
        string ids = string.Join(',', safe.Select(row => row["islandId"]!.GetValue<uint>()).Distinct().Order());
        try {
            JsonObject plan = transport.Data("delete_islands", new() { ["islandIds"] = ids, ["dryRun"] = "true" });
            BindLive(manifest, transport);
            JsonObject selected = transport.Send("select_islands", new() { ["islandIds"] = ids, ["allowWrite"] = "true" });
            if (selected["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(selected);
            var values = new Dictionary<string, string> { ["islandIds"] = ids, ["planToken"] = plan["planToken"]!.GetValue<string>(), ["expectedCount"] = safe.Select(row => row["islandId"]!.GetValue<uint>()).Distinct().Count().ToString(CultureInfo.InvariantCulture),
                ["expectedFingerprint"] = plan["expectedFingerprint"]!.GetValue<string>(), ["expectedBridgeInstanceId"] = plan["bridgeInstanceId"]!.GetValue<string>(),
                ["expectedSavegameUuid"] = plan["savegameInternalUuid"]!.GetValue<string>(), ["allowWrite"] = "true", ["confirmDelete"] = "true" };
            BindLive(manifest, transport);
            JsonObject deletion = transport.Send("delete_islands", values);
            if (deletion["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(deletion);
            string? deletionCommandId = deletion["id"]?.GetValue<string>();
            JsonObject complete = deletion["data"] as JsonObject ?? throw new InvalidDataException("island deletion response omitted data");
            while (complete["state"]?.GetValue<string>() == "pending") {
                JsonObject poll = transport.Send("island_operation_status", new() { ["planToken"] = values["planToken"] });
                if (poll["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(poll);
                complete = poll["data"] as JsonObject ?? throw new InvalidDataException("island deletion status omitted data");
            }
            string deletionState = complete["state"]?.GetValue<string>() ?? "unknown";
            if (deletionState is not ("succeeded" or "failed")) throw new InvalidOperationException("owned island cleanup did not reach a terminal state");
            SetOperationCompletion(manifest, deletionCommandId, deletionState);
            JsonObject? deletionEntry = manifest["commands"]!.AsArray().OfType<JsonObject>().LastOrDefault(row => row["id"]?.GetValue<string>() == deletionCommandId);
            if (deletionEntry != null) deletionEntry["completionResponse"] = complete.DeepClone();
            Save(directory, manifest);
            if (deletionState != "succeeded") throw new InvalidOperationException("owned island cleanup did not reach success");
            foreach (JsonObject resource in safe) { resource["released"] = true; resource["releasedBy"] = "delete-islands-completed"; }
        } catch (Exception error) { errors.Add("island cleanup: " + error.Message); }
        Save(directory, manifest);
    }

    private static JsonObject Audit(string directory, JsonObject manifest)
    {
        JsonObject current = SaveHashes(manifest["bridgeRoot"]!.GetValue<string>());
        var data = (JsonObject)manifest.DeepClone();
        data["manifestPath"] = ManifestPath(directory); data["saveFilesUnchangedNow"] = JsonNode.DeepEquals(current, manifest["saveFilesBefore"]);
        data["unreleasedResourceCount"] = manifest["resources"]!.AsArray().Count(row => row?["released"]?.GetValue<bool>() != true);
        int unknownCommands = manifest["commands"]!.AsArray().OfType<JsonObject>().Count(row =>
            row["state"]?.GetValue<string>() == "unknown" ||
            IsAsyncOperationOwner(row["op"]?.GetValue<string>()) && row["completionState"]?.GetValue<string>() is "pending" or "unknown");
        int untrackedResources = manifest["commands"]!.AsArray().OfType<JsonObject>().Count(row => row["resourceCaptureError"] != null && row["resourceCaptureResolvedBy"] == null);
        int unreleasedRestorations = manifest["restorations"]!.AsArray().OfType<JsonObject>().Count(row => row["released"]?.GetValue<bool>() != true);
        data["unknownCommandCount"] = unknownCommands; data["untrackedResourceCaptureCount"] = untrackedResources; data["unreleasedRestorationCount"] = unreleasedRestorations;
        bool failed = manifest["state"]?.GetValue<string>() is "cleanup-failed" or "prepare-failed" or "launch-pending" or "run-failed" ||
            data["unreleasedResourceCount"]!.GetValue<int>() != 0 || unknownCommands != 0 || untrackedResources != 0 || unreleasedRestorations != 0 ||
            data["saveFilesUnchangedNow"]?.GetValue<bool>() != true;
        return WorkflowTransport.Envelope(!failed, "session-audit", manifest["state"]!.GetValue<string>(), "read-only recovery inventory; no game commands sent", data);
    }

    private static JsonObject SaveHashes(string root)
    {
        var hashes = new JsonObject();
        string directory = Path.Combine(Directory.GetParent(root)!.FullName, "savegames");
        if (Directory.Exists(directory)) foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            hashes[Path.GetRelativePath(directory, file)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        return hashes;
    }

    private static FileStream Lock(string directory) {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
}
