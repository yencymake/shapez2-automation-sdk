using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation.Sdk.Tests;

internal static class IslandBatchFixtures
{
    internal static void Verify(string root)
    {
        int checks = 0;
        void Require(bool condition, string reason) { checks++; if (!condition) throw new InvalidOperationException(reason); }
        void Reject(Action action, string reason) {
            try { action(); } catch (ArgumentException) { checks++; return; } catch (InvalidOperationException) { checks++; return; }
            throw new InvalidOperationException(reason);
        }
        uint[] ids = Enumerable.Range(1, 3000).Select(value => (uint)value).ToArray();
        string text = string.Join(',', ids.Reverse());
        Require(IslandBatchContract.Parse(text).SequenceEqual(ids), "3000 IDs must be canonicalized without truncation");
        Require(IslandBatchContract.Fingerprint(ids) == IslandBatchContract.Fingerprint(ids.Reverse()), "fingerprint must ignore order");
        foreach (string invalid in new[] { "", "1,1", "1,,2", "-1", "4294967296", "1,", "1,a" }) Reject(() => IslandBatchContract.Parse(invalid), "invalid IDs accepted");
        Reject(() => IslandBatchContract.RequireSelection(ids, ids.Skip(1)), "partial selection accepted");
        Reject(() => IslandBatchContract.RequireSelection(ids, ids.Concat(new[] { 4000u })), "outside platform selected");
        Reject(() => IslandBatchContract.RequireConfirmation(ids, 2999, IslandBatchContract.Fingerprint(ids), true), "wrong count accepted");
        Reject(() => IslandBatchContract.RequireConfirmation(ids, 3000, "wrong", true), "wrong hash accepted");
        Reject(() => IslandBatchContract.RequireConfirmation(ids, 3000, IslandBatchContract.Fingerprint(ids), false), "missing destructive confirmation accepted");
        IslandBatchContract.RequireSelection(ids, ids.Reverse());
        IslandBatchContract.RequireConfirmation(ids, 3000, IslandBatchContract.Fingerprint(ids), true);
        int nativeEvents = 0;
        Reject(() => IslandBatchContract.Dispatch(ids, ids.Skip(1), 3000, IslandBatchContract.Fingerprint(ids), true, () => nativeEvents++), "wrong selection invoked native delete");
        Require(nativeEvents == 0, "selection rejection must cause zero native events");
        IslandBatchContract.Dispatch(ids, ids.Reverse(), 3000, IslandBatchContract.Fingerprint(ids), true, () => nativeEvents++);
        Require(nativeEvents == 1, "3000 targets must invoke one native event");
        ClientFixtures(root, Require).GetAwaiter().GetResult();
        Console.WriteLine($"PASS island batch authorization and reusable client: {checks} assertions");
    }

    private static async Task ClientFixtures(string root, Action<bool, string> require)
    {
        string run = Path.Combine(root, "artifacts", "batch-client", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        bool passed = false;
        try
        {
        File.WriteAllText(Path.Combine(run, "resources.json"), new JsonObject { ["owner_pid"] = Environment.ProcessId,
            ["staging"] = run, ["resources"] = new JsonArray("inbox", "outbox"), ["disposition"] = "test evidence retained; no background owners" }.ToJsonString());
        var client = new AutomationBridgeClient(run);
        async Task Respond(Task<JsonObject> pending, bool ok, JsonObject? data = null, bool wrongId = false) {
            // SendAsync publishes the complete command before its first response wait.
            string inbox = Path.Combine(run, "inbox");
            var commands = Directory.GetFiles(inbox, "*.cmd");
            require(commands.Length == 1, "one command expected");
            using var stream = AtomicFilePublication.OpenReadShared(commands[0]);
            using var reader = new StreamReader(stream);
            var fields = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
            string id = fields["id"];
            string destination = Path.Combine(run, "outbox", id + ".json");
            AtomicFilePublication.WriteTextAtomic(destination, new JsonObject { ["id"] = wrongId ? "other" : id, ["ok"] = ok, ["data"] = data ?? new JsonObject() }.ToJsonString());
            File.Move(commands[0], commands[0] + ".processed");
            try { var response = await pending; require(response["ok"]!.GetValue<bool>() == ok, "response rejection was hidden"); }
            catch (InvalidDataException) when (wrongId) { require(true, "wrong response identity rejected"); }
        }
        // Use synchronous small files for deterministic arrival; production publication itself is awaited below.
        async Task<JsonObject> Start(string op, IReadOnlyDictionary<string, string>? values = null) => await client.SendAsync(op, values, TimeSpan.FromSeconds(5));
        async Task WaitPublished(Task pending) {
            string inbox = Path.Combine(run, "inbox");
            if (Directory.Exists(inbox) && Directory.GetFiles(inbox, "*.cmd").Length == 1) return;
            using var watcher = new FileSystemWatcher(inbox, "*.cmd") { EnableRaisingEvents = true };
            var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.Created += (_, _) => arrived.TrySetResult(); watcher.Renamed += (_, _) => arrived.TrySetResult();
            if (Directory.GetFiles(inbox, "*.cmd").Length == 0) await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            require(!pending.IsFaulted, "client failed before dispatch");
        }
        var first = Start("status"); await WaitPublished(first); await Respond(first, true);
        var reject = Start("delete_islands"); await WaitPublished(reject); await Respond(reject, false);
        var wrong = Start("status"); await WaitPublished(wrong); await Respond(wrong, true, wrongId: true);
        int before = Directory.GetFiles(Path.Combine(run, "inbox"), "*.cmd*").Length;
        foreach (var bad in new[] {
            new Dictionary<string, string> { ["id"] = "../outside" },
            new Dictionary<string, string> { ["x"] = "1\nop=delete_island" },
            new Dictionary<string, string> { ["op"] = "injected" }
        }) {
            bool rejected = false;
            try { await Start("status", bad); } catch (ArgumentException) { rejected = true; }
            require(rejected, "unsafe transport fields accepted");
        }
        require(Directory.GetFiles(Path.Combine(run, "inbox"), "*.cmd*").Length == before, "invalid request published a file");
        var batch = client.SendBatchAsync(new[] { new BridgeCommand("first", new Dictionary<string, string>()), new BridgeCommand("second", new Dictionary<string, string>()) }, TimeSpan.FromSeconds(5));
        await WaitPublished(batch);
        var cmd = Directory.GetFiles(Path.Combine(run, "inbox"), "*.cmd").Single();
        using var batchStream = AtomicFilePublication.OpenReadShared(cmd);
        using var batchReader = new StreamReader(batchStream);
        string batchId = batchReader.ReadToEnd().Split('\n').Single(line => line.StartsWith("id="))[3..];
        AtomicFilePublication.WriteTextAtomic(Path.Combine(run, "outbox", batchId + ".json"), new JsonObject { ["id"] = batchId, ["ok"] = false }.ToJsonString());
        var result = await batch;
        require(!result.TransportSequenceSucceeded && result.Responses.Count == 1, "batch must stop on first rejection with partial responses");
        require(Directory.GetFiles(Path.Combine(run, "inbox"), "*.cmd").Length == 1, "batch silently continued after failure");
        File.Move(cmd, cmd + ".processed");
        void PublishPending(bool completed) {
            string path = Directory.GetFiles(Path.Combine(run, "inbox"), "*.cmd").Single();
            using var shared = AtomicFilePublication.OpenReadShared(path);
            using var text = new StreamReader(shared);
            var fields = text.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
            require(fields["op"] == (completed ? "fixture_batch_status" : "create_fixture_batch"), "wait reissued the mutation instead of observing it");
            AtomicFilePublication.WriteTextAtomic(Path.Combine(run, "outbox", fields["id"] + ".json"), new JsonObject {
                ["id"] = fields["id"], ["ok"] = true, ["data"] = new JsonObject {
                    ["operationId"] = "stable-operation", ["state"] = completed ? "succeeded" : "pending", ["completed"] = completed
                }
            }.ToJsonString());
            File.Move(path, path + ".processed");
        }
        var readiness = client.SendAndWaitAsync(new("create_fixture_batch", new Dictionary<string, string>()), "fixture_batch_status", "operationId", TimeSpan.FromSeconds(5));
        await WaitPublished(readiness); PublishPending(false);
        require(!readiness.IsCompleted, "accepted operation was treated as ready");
        await WaitPublished(readiness); PublishPending(true);
        var final = await readiness;
        require(final["data"]!["completed"]!.GetValue<bool>(), "native completion observation was lost");
        var timeout = client.SendAsync("status", timeout: TimeSpan.FromMilliseconds(500));
        await WaitPublished(timeout);
        bool timedOut = false;
        try { await timeout; } catch (TimeoutException error) { timedOut = error.Message.Contains("Acceptance is unknown"); }
        require(timedOut, "timeout incorrectly implied native cancellation or success");
        passed = true;
        }
        finally
        {
            if (passed && Directory.Exists(run)) Directory.Delete(run, recursive: true);
        }
    }
}
