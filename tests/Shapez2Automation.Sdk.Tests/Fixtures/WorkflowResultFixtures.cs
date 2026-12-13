using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Shapez2Automation.Sdk.Tests;

internal static class WorkflowResultFixtures
{
    internal static int Verify(string repo)
    {
        string scope = Path.Combine(repo, "artifacts", "workflow-result-fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scope);
        string cli = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
        if (!File.Exists(cli)) throw new FileNotFoundException("built CLI required", cli);
        bool passed = false;
        try
        {
        string toolingAssembly = typeof(LoggedProcess).Assembly.Location;
        string identityFile = Path.Combine(scope, "identity-child.done");
        var identityStart = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { toolingAssembly, "process-child", identityFile, "60000", "0" }) identityStart.ArgumentList.Add(arg);
        using Process identity = Process.Start(identityStart) ?? throw new InvalidOperationException("workflow fixture identity process failed to start");
        int assertions = 0, commands = 0;
        void Require(bool value, string reason) { assertions++; if (!value) throw new InvalidOperationException(reason); }
        try
        {
            using (var bridge = new FakeBridge(Path.Combine(scope, "observe"), identity.Id, false))
            {
                JsonObject response = RunCli("observe", bridge.Root, ["observe-io", "--island-ids", "77", "--duration-ms", "0"]);
                Require(response["ok"]?.GetValue<bool>() == true, "observe-io failed: " + response.ToJsonString());
                Require(response["data"]?["sampleCount"]?.GetValue<int>() == 1 && response["data"]?["samples"]?[0]?["endpoints"]?.AsArray().Count == 1,
                    "observe-io composite sample was lost or detached incorrectly: " + response.ToJsonString());
                Require(bridge.Operations.SequenceEqual(["status", "building_io_snapshot"]), "observe-io native operation order changed");
                commands += bridge.Operations.Count;
            }

            string blueprint = Path.Combine(scope, "fixture.spz2bp");
            File.WriteAllText(blueprint, "fixture-code");
            using (var bridge = new FakeBridge(Path.Combine(scope, "place-success"), identity.Id, false))
            {
                JsonObject response = RunCli("place-success", bridge.Root, ["blueprint-place", "--path", blueprint, "--x", "22012", "--y", "22000", "--z", "0", "--rotation", "0", "--allow-write", "--confirm-place"]);
                Require(response["ok"]?.GetValue<bool>() == true, "blueprint-place failed: " + response.ToJsonString());
                Require(response["data"]?["createdIslandIds"]?.AsArray().Select(ReadUInt).SequenceEqual([77u]) == true,
                    "blueprint-place did not return its created island ID: " + response.ToJsonString());
                Require(response["data"]?["inspection"]?["buildingCount"]?.GetValue<int>() == 3 && response["data"]?["snapshot"]?["items"]?.AsArray().Count == 1,
                    "blueprint-place detached result data incorrectly: " + response.ToJsonString());
                Require(bridge.Operations.SequenceEqual(["status", "blueprint_inspect", "list_islands", "blueprint_start_preview", "confirm_blueprint_placement_at_coordinate", "list_islands", "island_batch_snapshot", "stop_blueprint"]),
                    "blueprint-place success operation order or preview cleanup changed: " + string.Join(',', bridge.Operations));
                commands += bridge.Operations.Count;
            }

            using (var bridge = new FakeBridge(Path.Combine(scope, "place-rejection"), identity.Id, true))
            {
                JsonObject response = RunCli("place-rejection", bridge.Root, ["blueprint-place", "--path", blueprint, "--x", "22012", "--y", "22000", "--z", "0", "--rotation", "0", "--allow-write", "--confirm-place"], 3);
                Require(response["ok"]?.GetValue<bool>() == false && response["message"]?.GetValue<string>() == "fixture snapshot rejection",
                    "native rejection was not returned as a workflow error: " + response.ToJsonString());
                Require(response["data"]?["createdIslandIds"]?.AsArray().Select(ReadUInt).SequenceEqual([77u]) == true && response["data"]?["inspection"]?["buildingCount"]?.GetValue<int>() == 3,
                    "failed placement lost returned IDs or inspection context: " + response.ToJsonString());
                string[] order = bridge.Operations.ToArray();
                Require(Array.IndexOf(order, "island_batch_snapshot") >= 0 && Array.IndexOf(order, "stop_blueprint") > Array.IndexOf(order, "island_batch_snapshot"),
                    "preview cleanup did not run after an accepted placement followed by snapshot rejection: " + string.Join(',', order));
                commands += order.Length;
            }

            using (var bridge = new FakeBridge(Path.Combine(scope, "place-rejection-and-cleanup"), identity.Id, true, rejectCleanup: true))
            {
                JsonObject response = RunCli("place-rejection-and-cleanup", bridge.Root, ["blueprint-place", "--path", blueprint, "--x", "22012", "--y", "22000", "--z", "0", "--rotation", "0", "--allow-write", "--confirm-place"], 3);
                Require(response["ok"]?.GetValue<bool>() == false && response["errorCode"]?.GetValue<string>() == "workflow/cleanup-failed" &&
                    response["data"]?["cleanupError"]?.GetValue<string>() == "fixture cleanup refusal",
                    "cleanup rejection must remain alongside the original workflow failure: " + response.ToJsonString());
                Require(response["failure"]?["reasonCode"]?.GetValue<string>() == "workflow_failure_unknown" &&
                    response["failure"]?["writeOutcome"]?.GetValue<string>() == "response-received" &&
                    response["failure"]?["retryable"] == null,
                    "unknown original failure must retain conservative typed outcome when cleanup also fails: " + response.ToJsonString());
                commands += bridge.Operations.Count;
            }

            Console.WriteLine($"PASS workflow result transport fixtures: {assertions} assertions, {commands} bridge commands");
            passed = true;
            return 0;
        }
        finally
        {
            if (!identity.HasExited) { identity.Kill(true); identity.WaitForExit(5000); }
        }
        }
        finally
        {
            if (passed && Directory.Exists(scope)) Directory.Delete(scope, recursive: true);
        }

        JsonObject RunCli(string name, string bridgeRoot, string[] command, int expectedExit = 0)
        {
            string log = Path.Combine(scope, name + ".cli.log");
            string[] args = [cli, "--root", bridgeRoot, "--timeout", "20", "--strict-exit-code", .. command];
            int exit = LoggedProcess.Run(repo, log, 30, "dotnet", args);
            if (exit != expectedExit) throw new InvalidOperationException($"{name} CLI exit {exit}, expected {expectedExit}; log={log}");
            return JsonNode.Parse(File.ReadAllText(log)) as JsonObject ?? throw new InvalidDataException(name + " CLI produced no JSON response: " + log);
        }

        static uint ReadUInt(JsonNode? node) => node?.GetValue<uint>() ?? throw new InvalidDataException("created ID was not unsigned integer");
    }

    private sealed class FakeBridge : IDisposable
    {
        private readonly string root;
        private readonly int gamePid;
        private readonly bool rejectSnapshot;
        private readonly bool rejectCleanup;
        private readonly CancellationTokenSource stop = new();
        private readonly Task server;
        internal string Root => root;
        internal ConcurrentQueue<string> Operations { get; } = new();

        internal FakeBridge(string root, int gamePid, bool rejectSnapshot, bool rejectCleanup = false)
        {
            this.root = Path.GetFullPath(root); this.gamePid = gamePid; this.rejectSnapshot = rejectSnapshot; this.rejectCleanup = rejectCleanup;
            Directory.CreateDirectory(Path.Combine(root, "inbox")); Directory.CreateDirectory(Path.Combine(root, "outbox"));
            server = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (!stop.IsCancellationRequested)
            {
                foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "inbox"), "*.cmd"))
                {
                    try
                    {
                        var fields = File.ReadAllLines(path).Where(line => line.Contains('=')).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
                        string id = fields["id"], op = fields["op"];
                        Operations.Enqueue(op);
                        bool ok = true;
                        JsonObject data = op switch
                        {
                            "status" => new JsonObject { ["targetTestSaveLoaded"] = true, ["writeCommandsAllowed"] = true, ["bridgeProcessId"] = gamePid, ["bridgeInstanceId"] = "fixture-instance", ["savegameInternalUuid"] = "fixture-save" },
                            "blueprint_inspect" => new JsonObject { ["nativeImportAccepted"] = true, ["previewStarted"] = false, ["islandCount"] = 1, ["buildingCount"] = 3 },
                            "list_islands" => fields.GetValueOrDefault("offset") == "0" && Operations.Count(value => value == "confirm_blueprint_placement_at_coordinate") != 0
                                ? new JsonObject { ["items"] = new JsonArray(new JsonObject { ["id"] = 77 }), ["total"] = 1 }
                                : new JsonObject { ["items"] = new JsonArray(), ["total"] = 0 },
                            "blueprint_start_preview" or "confirm_blueprint_placement_at_coordinate" or "stop_blueprint" => new JsonObject { ["state"] = "succeeded" },
                            "island_batch_snapshot" => Snapshot(),
                            "building_io_snapshot" => new JsonObject { ["endpoints"] = new JsonArray(new JsonObject { ["key"] = "item:out" }), ["observedAtUtc"] = DateTimeOffset.UtcNow.ToString("O") },
                            _ => throw new InvalidOperationException("unexpected fake bridge operation: " + op)
                        };
                        if (op == "island_batch_snapshot" && rejectSnapshot) ok = false;
                        if (op == "stop_blueprint" && rejectCleanup) { ok = false; }
                        AtomicFilePublication.WriteTextAtomic(Path.Combine(root, "outbox", id + ".json"), new JsonObject
                        {
                            ["id"] = id, ["ok"] = ok, ["message"] = ok ? "" : op == "stop_blueprint" ? "fixture cleanup refusal" : "fixture snapshot rejection", ["data"] = data
                        }.ToJsonString());
                        string processed = Path.Combine(root, "processed-" + Path.GetFileName(path));
                        if (File.Exists(path)) File.Move(path, processed, true);
                    }
                    catch (IOException) { }
                }
                await Task.Delay(20, stop.Token);
            }

            JsonObject Snapshot() => new() { ["items"] = new JsonArray(new JsonObject { ["buildings"] = new JsonArray(
                new JsonObject { ["definition"] = "a" }, new JsonObject { ["definition"] = "b" }, new JsonObject { ["definition"] = "c" }) }) };
        }

        public void Dispose()
        {
            stop.Cancel();
            try { server.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
            stop.Dispose();
        }
    }
}
