using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation;

internal static partial class AutomationSession
{
    private static JsonObject RunProbe(string directory, JsonObject manifest, SessionProbeOptions options, WorkflowTransport transport, string repo)
    {
        if (manifest["state"]?.GetValue<string>() != "ready") throw new InvalidOperationException("session probe requires a ready prepared session");
        string dll = Path.GetFullPath(options.ProbeDllPath);
        if (!File.Exists(dll) || !dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("--probe must name an existing prebuilt .dll");
        string tooling = Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2AutomationTooling"), "shapez2-automation-tooling.dll");
        if (!File.Exists(tooling)) throw new InvalidOperationException("canonical Tooling process collector is required");
        JsonObject status = BindLive(manifest, transport);
        string runDirectory = Path.GetFullPath(directory);
        string log = Path.Combine(runDirectory, "session-probe.stdout.log");
        string errorLog = Path.Combine(runDirectory, "session-probe.stderr.log");
        string processManifest = log + ".process.json";
        if (File.Exists(processManifest) || File.Exists(log) || File.Exists(errorLog)) throw new InvalidOperationException("probe output already exists; use a fresh session run directory");
        int gamePid = status["bridgeProcessId"]!.GetValue<int>();
        DateTime observationDeadlineUtc = DateTime.UtcNow + transport.Remaining;
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string value in new[] { tooling, "collect", repo, log, "--stderr-log", errorLog, "dotnet", dll, "--game-pid", gamePid.ToString(CultureInfo.InvariantCulture), "--bridge-root", transport.Root, "--artifacts-dir", runDirectory, "--session-run-dir", runDirectory }) start.ArgumentList.Add(value);
        if (options.AllowWrite) start.ArgumentList.Add("--allow-write");
        using (FileStream operationLock = Lock(directory)) {
            manifest = Load(directory); EnsureNoActiveProbe(manifest);
            manifest["probeState"] = "starting"; manifest["probeDll"] = dll; manifest["probeGamePid"] = gamePid; manifest["probeStartedUtc"] = DateTime.UtcNow.ToString("O");
            manifest["probeObservationDeadlineUtc"] = observationDeadlineUtc.ToString("O");
            manifest["probeAllowWrite"] = options.AllowWrite; manifest["probeProcessManifest"] = processManifest; Save(directory, manifest);
        }
        using Process collector = Process.Start(start) ?? throw new InvalidOperationException("canonical Tooling collector did not start");
        string collectorStart = collector.StartTime.ToUniversalTime().ToString("O");
        manifest = UpdateProbeManifest(directory, current => { current["probeCollectorPid"] = collector.Id; current["probeCollectorStartedUtc"] = collectorStart; });
        Task<string> stdout = collector.StandardOutput.ReadToEndAsync(), stderr = collector.StandardError.ReadToEndAsync();
        var clock = Stopwatch.StartNew();
        JsonObject? runningProcess = null;
        while (runningProcess == null && !collector.HasExited && clock.Elapsed < transport.Remaining) {
            // Tooling publishes this JSON incrementally with File.WriteAllText; shared reads preserve its writer share mode.
            try {
                if (File.Exists(processManifest)) {
                    var published = ReadJsonObjectShared(processManifest);
                    // The collector first publishes its own preparation record,
                    // then adds owner_pid after Process.Start. Preparation is
                    // not evidence that the probe owner has been published.
                    if (ProbeOwnerPublished(published)) runningProcess = published;
                }
            }
            catch (IOException) { }
            catch (JsonException) { }
            if (runningProcess == null) Thread.Sleep(50);
        }
        if (runningProcess != null) {
            int? runningPid = runningProcess["owner_pid"]?.GetValue<int>();
            string? runningStart = null;
            if (runningPid is int probePid) try { using Process owner = Process.GetProcessById(probePid); runningStart = owner.StartTime.ToUniversalTime().ToString("O"); } catch (ArgumentException) { }
            if (runningStart != null)
                manifest = UpdateProbeManifest(directory, current => { current["probeOwnerPid"] = runningPid; current["probeOwnerStartedUtc"] = runningStart; current["probeState"] = "running"; });
        }
        bool exited = collector.WaitForExit(transport.Remaining);
        if (!exited)
        {
            int? ownerPidAtDeadline = null; string? ownerStartAtDeadline = null;
            if (File.Exists(processManifest)) {
                JsonObject process = ReadJsonObjectShared(processManifest);
                ownerPidAtDeadline = process["owner_pid"]?.GetValue<int>();
                if (ownerPidAtDeadline is int ownerPid) { try { using Process owner = Process.GetProcessById(ownerPid); ownerStartAtDeadline = owner.StartTime.ToUniversalTime().ToString("O"); } catch (ArgumentException) { } }
            }
            manifest = UpdateProbeManifest(directory, current => { current["probeState"] = "unknown"; current["probeDeadlineUtc"] = DateTime.UtcNow.ToString("O"); current["probeOwnerPid"] = ownerPidAtDeadline; current["probeOwnerStartedUtc"] = ownerStartAtDeadline; });
            return WorkflowTransport.Envelope(false, "session-run", "unknown", "probe observation budget expired; owner and recovery evidence were preserved", new JsonObject { ["manifestPath"] = ManifestPath(directory), ["processManifest"] = processManifest, ["elapsedMs"] = clock.ElapsedMilliseconds });
        }
        File.WriteAllText(Path.Combine(runDirectory, "session-probe.collector.stderr.log"), stderr.GetAwaiter().GetResult());
        File.WriteAllText(Path.Combine(runDirectory, "session-probe.collector.stdout.log"), stdout.GetAwaiter().GetResult());
        int exitCode = collector.ExitCode; int? completedPid = null; string? completedStart = null; string? terminationSource = null;
        if (File.Exists(processManifest)) {
            JsonObject process = ReadJsonObjectShared(processManifest);
            completedPid = process["owner_pid"]?.GetValue<int>(); terminationSource = process["termination_source"]?.GetValue<string>();
            if (completedPid is int ownerPid) { try { using Process owner = Process.GetProcessById(ownerPid); completedStart = owner.StartTime.ToUniversalTime().ToString("O"); } catch (ArgumentException) { } }
        }
        manifest = UpdateProbeManifest(directory, current => { current["probeExitCode"] = exitCode; current["probeCompletedUtc"] = DateTime.UtcNow.ToString("O"); current["probeState"] = exitCode == 0 ? "succeeded" : "failed"; current["probeOwnerPid"] = completedPid; if (completedStart != null) current["probeOwnerStartedUtc"] = completedStart; current["probeTerminationSource"] = terminationSource; });
        return WorkflowTransport.Envelope(exitCode == 0, "session-run", exitCode == 0 ? "succeeded" : "failed", exitCode == 0 ? "probe completed" : "probe failed; inspect captured logs", new JsonObject { ["exitCode"] = exitCode, ["stdout"] = log, ["stderr"] = errorLog, ["processManifest"] = processManifest, ["elapsedMs"] = clock.ElapsedMilliseconds, ["manifestPath"] = ManifestPath(directory) });
    }

    private static bool ProbeOwnerPublished(JsonObject process) => process["owner_pid"] is JsonValue value && value.TryGetValue<int>(out int pid) && pid > 0;

    private static JsonObject UpdateProbeManifest(string directory, Action<JsonObject> update)
    {
        using FileStream operationLock = Lock(directory);
        JsonObject current = Load(directory); update(current); Save(directory, current); return current;
    }

    private static JsonObject ReadJsonObjectShared(string path)
    {
        using FileStream stream = AtomicFilePublication.OpenReadShared(path);
        return JsonNode.Parse(stream) as JsonObject ?? throw new InvalidDataException("JSON evidence must be an object: " + path);
    }
}
