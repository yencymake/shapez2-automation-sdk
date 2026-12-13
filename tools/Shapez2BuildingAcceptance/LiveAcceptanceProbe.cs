using System.Diagnostics;
using Newtonsoft.Json.Linq;

internal static class LiveAcceptanceProbe
{
    // Two temporary 1x1 foundations in the explicitly empty test-fixture region;
    // removed after the scenario. Coordinates are chunk units, not tile units.
    private const int FixtureChunkX = 22000, FixtureChunkY = 22000;
    internal static int Run(string[] args)
    {
        string Value(string key) { int i = Array.IndexOf(args, key); if (i < 0 || i + 1 >= args.Length) throw new ArgumentException("missing " + key); return args[i + 1]; }
        string output = Path.GetFullPath(Value("--artifacts-dir")), root = Path.GetFullPath(Value("--bridge-root"));
        int owner = int.Parse(Value("--game-pid"));
        var client = new NativeCommandClient(root, Path.Combine(output, "live-commands"), null);
        string acceptanceToken = null;
        var scopedOps = new HashSet<string> { "edit_building", "building_configuration", "set_building_configuration", "undo_player_action", "player_action_history_snapshot", "generator_quota", "generator_quota_probe" };
        JObject Send(string op, Dictionary<string, string> fields, bool expectedSuccess) {
            var args = new Dictionary<string, string>(fields);
            if (acceptanceToken != null && scopedOps.Contains(op)) args["acceptanceToken"] = acceptanceToken;
            return client.Send(op, args, expectedSuccess);
        }
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)Send(op, fields, true)["data"];
        var islands = new List<uint>(); JObject proof = new();
        bool cleaned = false; Exception primaryFailure = null;
        int baselineUndo = -1;
        try {
            if (Process.GetProcessById(owner).HasExited) throw new InvalidOperationException("tracked game owner is absent");
            var status = Data("status", new());
            if ((int)status["bridgeProcessId"] != owner || !(bool)status["targetTestSaveLoaded"] || !(bool)status["writeCommandsAllowed"]) throw new InvalidOperationException("fresh owner and exact fixed-save gates required");
            var capabilities = Data("capabilities", new());
            if (!capabilities["commands"].Any(c => (string)c["op"] == "generator_quota_probe")) throw new InvalidOperationException("fresh candidate bridge command absent");
            baselineUndo = (int)Data("player_action_history_snapshot", new())["undoStackCount"];
            string Definition(string filter) {
                var data = Data("building_definition_status", new() { ["filter"] = filter, ["limit"] = "50" });
                var rows = (JArray)(data["items"] ?? data["definitions"]);
                var names = rows.Select(r => (string)(r["id"] ?? r["definition"])).Where(n => n != null && n.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
                string selected = names.SingleOrDefault(n => n.EndsWith("DefaultInternalVariant", StringComparison.Ordinal)) ?? (names.Length == 1 ? names[0] : null);
                return selected ?? throw new InvalidOperationException("ambiguous native definition: " + data);
            }
            string source = Definition("SandboxItemProducer"), fluid = Definition("SandboxFluidProducer"), label = Definition("Label");
            // Reserved fixture region. Native dry-run/creation must reject occupied
            // coordinates; the probe never replaces existing islands.
            foreach (int x in new[] { FixtureChunkX, FixtureChunkX + 2 }) {
                var lookup = Data("island_origin_lookup", new() { ["origins"] = x + "," + FixtureChunkY + ",0" });
                if ((int)lookup["origins"][0]["matchCount"] != 0) throw new InvalidOperationException("acceptance fixture coordinate is occupied");
                var created = Data("place_fixture_island", new() { ["platformDefinition"] = "Foundation_1x1", ["x"] = x.ToString(), ["y"] = FixtureChunkY.ToString(), ["z"] = "0", ["buildingCount"] = "0", ["allowWrite"] = "true" });
                islands.Add((uint)created["created"]["id"]);
            }
            File.WriteAllText(Path.Combine(output, "fixture-manifest.json"), new JObject { ["islands"] = new JArray(islands), ["ownerPid"] = owner, ["saveRequested"] = false, ["sourceDefinition"] = source, ["fluidDefinition"] = fluid, ["replacementDefinition"] = label }.ToString());
            var scope = Data("building_acceptance_scope", new() { ["action"] = "begin", ["islandIds"] = string.Join(",", islands), ["allowWrite"] = "true", ["confirmProbe"] = "true" });
            acceptanceToken = (string)scope["token"];
            if (Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_DIAGNOSE") == "1") {
                var diagnostics = new JArray();
                void Probe(string name, uint islandId, string definition, int x, int y) {
                    JObject response = client.Send("edit_building", new() { ["action"] = "add", ["islandId"] = islandId.ToString(), ["definition"] = definition, ["x"] = x.ToString(), ["y"] = y.ToString(), ["z"] = "0", ["rotation"] = "0", ["dryRun"] = "true", ["acceptanceToken"] = acceptanceToken }, null);
                    diagnostics.Add(new JObject { ["name"] = name, ["islandId"] = islandId, ["definition"] = definition, ["x"] = x, ["y"] = y, ["response"] = response });
                }
                int[] grid = { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18 };
                foreach (int y in grid) foreach (int x in grid) Probe("source-grid", islands[0], source, x, y);
                Probe("fluid-14-4", islands[0], fluid, 14, 4);
                Probe("label-12-12", islands[1], label, 12, 12);
                File.WriteAllText(Path.Combine(output, "placement-diagnostics.json"), new JObject { ["diagnosisOnly"] = true, ["nativePlacementCheckIsSoleAuthority"] = true, ["probeCount"] = diagnostics.Count, ["results"] = diagnostics }.ToString());
                proof["diagnosisOnly"] = true; proof["placementDiagnosticCount"] = diagnostics.Count;
            }
            else {
            void Settle(int id) {
                long blockedProgress = Convert.ToInt64(OfflineBuildingWorld.Get(LaneConstants.ItemSpacingHalf, "Value"));
                var elapsed = Stopwatch.StartNew();
                do {
                    var current = Data("building_configuration", new() { ["buildingId"] = id.ToString() });
                    if ((string)current["state"]["itemShape"] == "CrRgSbWy" && (long?)current["state"]["progressRaw"] == blockedProgress) return;
                } while (elapsed.Elapsed < TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("fixture source did not produce nonempty native WIP");
            }
            Console.WriteLine("Live preflight passed: fresh owner, gates, native definitions, two empty fixture islands");
            var map = MapTransactionScenario.Run(Send, Settle, islands[0], islands[1], source, label);
            map["host"] = "game-mono"; map["bridgeInstanceId"] = status["bridgeInstanceId"];
            File.WriteAllText(Path.Combine(output, "map-proof.json"), map.ToString());
            Console.WriteLine("PASS game native map/state/undo: " + map["checks"].Count());
            if ((int)Data("player_action_history_snapshot", new())["undoStackCount"] != 0) throw new InvalidOperationException("fixture native transaction undo stack baseline not restored");
            // The game owns native simulation updates. Do not manually advance native state here;
            // subsequent status commands wait for real frames at the bridge's 250 ms cadence.
            var quota = QuotaFixtureScenario.Run(Send, Settle, _ => { }, islands[0], source, fluid);
            quota["host"] = "game-mono"; quota["bridgeInstanceId"] = status["bridgeInstanceId"];
            File.WriteAllText(Path.Combine(output, "quota-proof.json"), quota.ToString());
            Console.WriteLine("PASS game real quota hooks/lifecycle: " + quota["checks"].Count());
            proof["mapAccepted"] = true; proof["quotaAccepted"] = true;
            }
        }
        catch (Exception ex) { primaryFailure = ex; }
        finally {
            var cleanupFailures = new JArray();
            void Cleanup(string step, Action action) { try { action(); } catch (Exception ex) { cleanupFailures.Add(new JObject { ["step"] = step, ["type"] = ex.GetType().FullName, ["message"] = ex.Message }); } }
            // Island selection/deletion is a normal player action; capture history
            // before it so cleanup cannot be mistaken for a scenario mutation.
            if (islands.Count > 0) Cleanup("normal-player-history-before-island-cleanup", () => { JToken history = client.Send("player_action_history_snapshot", new(), true)["data"]; proof["normalPlayerHistoryBeforeCleanup"] = history; if (primaryFailure == null && (int)history["undoStackCount"] != baselineUndo) primaryFailure = new InvalidOperationException("normal player undo history changed before fixture cleanup"); });
            foreach (uint id in islands.AsEnumerable().Reverse()) {
                Cleanup("select-island-" + id, () => client.Send("select_island", new() { ["islandId"] = id.ToString(), ["allowWrite"] = "true" }, true));
                Cleanup("delete-island-" + id, () => client.Send("delete_island", new() { ["islandId"] = id.ToString(), ["allowWrite"] = "true" }, true));
            }
            if (islands.Count > 0) {
                Cleanup("verify-island-cleanup", () => { var elapsed = Stopwatch.StartNew(); while (true) { var remaining = (JObject)client.Send("island_origin_lookup", new() { ["origins"] = FixtureChunkX + "," + FixtureChunkY + ",0;" + (FixtureChunkX + 2) + "," + FixtureChunkY + ",0" }, true)["data"]; if (remaining["origins"].All(o => (int)o["matchCount"] == 0)) break; if (elapsed.Elapsed > TimeSpan.FromSeconds(5)) throw new InvalidOperationException("fixture island cleanup not observed"); } });
            }
            if (acceptanceToken != null) {
                string token = acceptanceToken; acceptanceToken = null;
                Cleanup("end-acceptance-scope", () => client.Send("building_acceptance_scope", new() { ["action"] = "end", ["acceptanceToken"] = token, ["allowWrite"] = "true", ["confirmProbe"] = "true" }, true));
                Cleanup("expired-acceptance-token-rejected", () => client.Send("player_action_history_snapshot", new() { ["acceptanceToken"] = token }, false));
            }
            cleaned = cleanupFailures.Count == 0; proof["fixtureIslandsRemoved"] = cleaned; proof["gameOwnerPid"] = owner;
            proof["primaryFailure"] = primaryFailure == null ? null : new JObject { ["type"] = primaryFailure.GetType().FullName, ["message"] = primaryFailure.Message, ["stack"] = primaryFailure.StackTrace };
            proof["cleanupFailures"] = cleanupFailures;
            try { File.WriteAllText(Path.Combine(output, "probe-result.json"), proof.ToString()); }
            catch (Exception ex) { if (primaryFailure == null) primaryFailure = ex; else primaryFailure.Data["probe-result-write-failure"] = ex.GetType().FullName + ":" + ex.Message; }
        }
        if (primaryFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        if (!cleaned) throw new InvalidOperationException("building acceptance cleanup failed; see probe-result.json");
        return 0;
    }
}
