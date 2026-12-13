using System.Diagnostics;
using Newtonsoft.Json.Linq;

internal static class BatchLiveProbe
{
    // Same reserved fixture region as the established live acceptance; chunk units.
    private const int FixtureX = 22000, FixtureY = 22000;
    private static readonly TimeSpan ObservationDeadline = TimeSpan.FromSeconds(10);
    internal static int Run(string[] args)
    {
        string Value(string key) { int index = Array.IndexOf(args, key); return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException(key); }
        string root = Value("--bridge-root"), output = Value("--artifacts-dir");
        int owner = int.Parse(Value("--game-pid"));
        var client = new NativeCommandClient(root, Path.Combine(output, "batch-commands"), null);
        var checks = new JArray();
        var resources = new JArray();
        var proof = new JObject { ["passed"] = false, ["cleanupCompleted"] = false, ["saveRequested"] = false,
            ["gameOwnerPid"] = owner, ["checks"] = checks, ["createdResources"] = resources, ["scope"] = "two target islands and one retained sentinel; nine buildings plus bounded CLI matrix and 48-building regression; no pressure or save/reload acceptance" };
        void Save() => File.WriteAllText(Path.Combine(output, "batch-proof.json"), proof.ToString());
        void Require(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); Save(); }
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)client.Send(op, fields, true)["data"];
        JObject Observe(string op, string key, string token) {
            var elapsed = Stopwatch.StartNew();
            while (true) {
                JObject response = client.Send(op, new() { [key] = token }, null);
                string state = (string)response["data"]?["state"];
                if ((bool?)response["ok"] != true || state == "failed") throw new InvalidOperationException("native operation failed: " + response);
                if (state == "succeeded") return (JObject)response["data"];
                if (state != "pending" || elapsed.Elapsed >= ObservationDeadline) throw new InvalidOperationException("native completion absent: " + response);
                // Requests themselves are paced by the bridge's 250ms inbox cadence.
            }
        }
        string Ids(IEnumerable<uint> ids) => string.Join(',', ids);
        JObject Snapshot(IEnumerable<uint> ids) => Data("island_batch_snapshot", new() { ["islandIds"] = Ids(ids), ["coordinateSpace"] = "island-local" });
        Dictionary<string, string> DeleteFields(uint[] ids, JObject plan) => new() {
            ["islandIds"] = Ids(ids), ["planToken"] = (string)plan["planToken"], ["expectedCount"] = ids.Length.ToString(),
            ["expectedFingerprint"] = (string)plan["expectedFingerprint"], ["expectedBridgeInstanceId"] = (string)plan["bridgeInstanceId"],
            ["expectedSavegameUuid"] = (string)plan["savegameInternalUuid"], ["allowWrite"] = "true", ["confirmDelete"] = "true"
        };
        void DeleteBatch(uint[] ids, JObject plan = null) {
            plan ??= Data("delete_islands", new() { ["islandIds"] = Ids(ids), ["dryRun"] = "true" });
            Data("select_islands", new() { ["islandIds"] = Ids(ids), ["allowWrite"] = "true" });
            var accepted = Data("delete_islands", DeleteFields(ids, plan));
            Require((bool)accepted["accepted"] && (string)accepted["state"] == "pending", "native mass-delete dispatch remains separate from completion");
            Observe("island_operation_status", "planToken", (string)accepted["planToken"]);
        }
        try {
            Save();
            var status = Data("status", new());
            Require(!Process.GetProcessById(owner).HasExited && (int)status["bridgeProcessId"] == owner && (bool)status["targetTestSaveLoaded"] && (bool)status["writeCommandsAllowed"], "fresh exact game owner and fixed-save write gates");
            proof["bridgeInstanceId"] = status["bridgeInstanceId"];
            var commands = Data("capabilities", new())["commands"].Select(row => (string)row["op"]).ToHashSet();
            Require(new[] { "delete_islands", "create_fixture_batch", "fixture_batch_status", "island_batch_snapshot", "island_operation_status", "ui_buttons" }.All(commands.Contains), "candidate batch capabilities loaded");
            string origins = string.Join(';', new[] { 0, 3, 6 }.Select(offset => $"{FixtureX + offset},{FixtureY},0"));
            var empty = Data("island_origin_lookup", new() { ["origins"] = origins });
            Require(empty["origins"].All(row => (int)row["matchCount"] == 0), "all reserved fixture chunks are empty before writes");
            string source = "SandboxItemProducerDefaultInternalVariant", trash = "TrashDefaultInternalVariant";
            var fixtures = new JArray();
            for (int i = 0; i < 3; i++) fixtures.Add(new JObject {
                ["platformDefinition"] = "Foundation_1x1", ["x"] = FixtureX + i * 3, ["y"] = FixtureY, ["z"] = 0, ["rotation"] = i == 1 ? 1 : 0,
                ["buildings"] = new JArray(
                    new JObject { ["definition"] = source, ["x"] = 4, ["y"] = 4, ["z"] = 0, ["rotation"] = 0, ["resourceItemCode"] = i == 2 ? "CrCrCrCr" : "CrRgSbWy" },
                    new JObject { ["definition"] = "BeltDefaultForwardInternalVariant", ["x"] = 5, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 },
                    new JObject { ["definition"] = trash, ["x"] = 6, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 })
            });
            string json = new JObject { ["fixtures"] = fixtures }.ToString(Newtonsoft.Json.Formatting.None);
            Require((string)Data("create_fixture_batch", new() { ["fixturesJson"] = json, ["dryRun"] = "true" })["state"] == "ready", "entire fixture batch preflight");
            JObject response = client.Send("create_fixture_batch", new() { ["fixturesJson"] = json, ["allowWrite"] = "true", ["confirmCreate"] = "true" }, null);
            Require((bool?)response["ok"] == true && (bool?)response["data"]?["accepted"] == true, "native blueprint batch accepted separately from completion");
            var completed = Observe("fixture_batch_status", "operationId", (string)response["data"]["operationId"]);
            foreach (var island in completed["createdIslandIds"]) resources.Add(island.DeepClone());
            Save();
            Require((bool?)response["ok"] == true && resources.Count == 3, "one request creates three exact owned islands");
            uint[] ids = resources.Select(value => (uint)value).ToArray(), targets = ids.Take(2).ToArray();
            JObject before = Snapshot(ids);
            int historyBeforeRejection = (int)Data("player_action_history_snapshot", new())["undoStackCount"];
            var occupied = client.Send("place_fixture_island", new() { ["platformDefinition"] = "Foundation_1x1", ["x"] = FixtureX.ToString(), ["y"] = FixtureY.ToString(), ["z"] = "0", ["allowWrite"] = "true" }, false);
            Require((bool?)occupied["ok"] == false && (string)Snapshot(ids)["layoutSha256"] == (string)before["layoutSha256"] &&
                (int)Data("player_action_history_snapshot", new())["undoStackCount"] == historyBeforeRejection, "occupied fixture rejects without forced fallback or map/history changes");
            Require(before["items"].All(row => row["buildings"].Count() == 3), "ready observes all nine native buildings");
            Require((string)before["items"][0]["localLayoutSha256"] == (string)before["items"][1]["localLayoutSha256"], "island-local layout matches across global position and platform rotation");
            Require((string)before["items"][0]["localLayoutSha256"] != (string)before["items"][2]["localLayoutSha256"], "native shape configuration differences are retained");
            SuggestionLiveChecks.Verify(client, root, output, ids[0], Require);
            string sentinel = (string)Snapshot(new[] { ids[2] })["layoutSha256"];
            var buttons = Data("ui_buttons", new() { ["limit"] = "1000" });
            var unique = buttons["items"].Where(row => (bool)row["ready"]).GroupBy(row => (string)row["buttonPath"]).Where(group => group.Count() == 1).Select(group => group.First()).FirstOrDefault();
            if (unique != null) {
                var identity = new Dictionary<string, string> { ["buttonPath"] = (string)unique["buttonPath"], ["expectedInstanceId"] = unique["instanceId"].ToString() };
                Require((bool)Data("ui_button_status", identity)["ready"], "exact native button path and instance identity");
                identity["expectedInstanceId"] = "0";
                Require((bool?)client.Send("ui_button_status", identity, false)["ok"] == false, "stale native button instance rejected");
            }
            proof["buttonIdentityObserved"] = unique != null;
            JObject plan = Data("delete_islands", new() { ["islandIds"] = Ids(targets), ["dryRun"] = "true" });
            Data("select_islands", new() { ["islandIds"] = Ids(targets.Take(1)), ["allowWrite"] = "true" });
            int undoBefore = (int)Data("player_action_history_snapshot", new())["undoStackCount"];
            JObject rejected = client.Send("delete_islands", DeleteFields(targets, plan), false);
            Require(((string)rejected["message"]).Contains("selection-mismatch", StringComparison.Ordinal), "selection mismatch rejects native delete");
            Require((string)Snapshot(ids)["layoutSha256"] == (string)before["layoutSha256"] && (int)Data("player_action_history_snapshot", new())["undoStackCount"] == undoBefore, "rejection preserves targets and undo history");
            DeleteBatch(targets, plan);
            Require((string)Snapshot(new[] { ids[2] })["layoutSha256"] == sentinel, "outside sentinel layout and configuration preserved");
            Data("undo_player_action", new() { ["allowWrite"] = "true" });
            var clock = Stopwatch.StartNew(); uint[] restored;
            while (true) {
                var observed = Data("island_origin_lookup", new() { ["origins"] = origins });
                if (observed["origins"].All(row => (int)row["matchCount"] == 1)) {
                    restored = observed["origins"].Select(row => (uint)row["matches"][0]["id"]).ToArray(); break;
                }
                if (clock.Elapsed >= ObservationDeadline) throw new InvalidOperationException("one native undo did not restore both targets");
            }
            var afterUndo = Snapshot(restored);
            string[] LayoutAtOrigins(JObject snapshot) => snapshot["items"].Select(row =>
                string.Join(':', row["island"]["x"], row["island"]["y"], row["island"]["z"], row["island"]["rotation"], row["localLayoutSha256"]))
                .OrderBy(value => value, StringComparer.Ordinal).ToArray();
            Require(LayoutAtOrigins(afterUndo).SequenceEqual(LayoutAtOrigins(before)), "one native undo restores both layouts and configurations");
            DeleteBatch(restored);
            Require(Data("island_origin_lookup", new() { ["origins"] = origins })["origins"].All(row => (int)row["matchCount"] == 0), "one native cleanup batch removes only all owned fixtures");
            proof["cleanupCompleted"] = true; proof["passed"] = true; Save();
            Console.WriteLine("PASS native batch live: " + checks.Count + " checks"); return 0;
        }
        catch (Exception error) {
            proof["failure"] = error.ToString(); proof["failureResourcePolicy"] = "Runner closes this game owner without requesting a save; outer scope verifies unchanged disk save files";
            Save(); Console.Error.WriteLine(error); return 1;
        }
    }
}
