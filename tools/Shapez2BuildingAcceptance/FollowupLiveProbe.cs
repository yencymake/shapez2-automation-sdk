using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Bounded generic bridge acceptance executed only after the canonical public
// session has reported ready for the exact fixed test save.
internal static class FollowupLiveProbe
{
    private const int FixtureX = 22040, FixtureY = 22000;
    private static readonly TimeSpan CompletionDeadline = TimeSpan.FromSeconds(30);

    internal static int Run(string[] args)
    {
        string Value(string key) { int index = Array.IndexOf(args, key); return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("missing " + key); }
        string root = Path.GetFullPath(Value("--bridge-root")), output = Path.GetFullPath(Value("--artifacts-dir"));
        int owner = int.Parse(Value("--game-pid"));
        Directory.CreateDirectory(output);
        var client = new NativeCommandClient(root, Path.Combine(output, "followup-native-commands"), null);
        var checks = new JArray(); var owned = new JArray(); var islandOrigins = new[] { $"{FixtureX},{FixtureY},0", $"{FixtureX + 4},{FixtureY},0" };
        var proof = new JObject { ["passed"] = false, ["cleanupCompleted"] = false, ["saveRequested"] = false,
            ["gameOwnerPid"] = owner, ["checks"] = checks, ["ownedIslandIds"] = owned, ["scope"] = "generic fixed-save bridge follow-up; native fixture geometry and bounded cleanup; not live performance acceptance" };
        string proofPath = Path.Combine(output, "followup-live-proof.json");
        void Save() => File.WriteAllText(proofPath, proof.ToString());
        void Require(bool passed, string text) { if (!passed) throw new InvalidOperationException(text); checks.Add(text); Save(); }
        JObject Send(string op, Dictionary<string, string> fields, bool? expected = true) => client.Send(op, fields, expected);
        JObject Data(string op, Dictionary<string, string> fields = null) => (JObject)Send(op, fields ?? new(), true)["data"];
        JObject Cli(string label, params string[] arguments)
        {
            string repo = Directory.GetCurrentDirectory();
            string executable = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
            string[] argv = new[] { executable, "--root", root, "--timeout", "25", "--strict-exit-code" }.Concat(arguments).ToArray();
            string log = SuggestionLiveChecks.CliLogPath(output, label, argv);
            int exit = LoggedProcess.Run(repo, log, 35, "dotnet", argv);
            if (exit != 0) throw new InvalidOperationException("CLI " + label + " failed with exit=" + exit + "; see " + log);
            JObject response = JObject.Parse(File.ReadAllText(log));
            if ((bool?)response["ok"] != true) throw new InvalidOperationException("CLI " + label + " rejected: " + response);
            return response;
        }
        void RequireFailure(string op, Dictionary<string, string> fields, string code, string label)
        {
            JObject response = Send(op, fields, false);
            Require((string)response["errorCode"] == code && (string)response["failure"]?["reasonCode"] == code &&
                !string.IsNullOrWhiteSpace((string)response["failure"]?["nextAction"]), label + " returns stable typed code and recovery guidance");
        }
        string ExactDefinition(string id, FollowupDefinitionKind kind = FollowupDefinitionKind.Building)
        {
            FollowupDefinitionLookup lookup = FollowupDefinitionLookupHelper.Exact(
                (operation, fields) => Send(operation, fields), kind, id);
            if (!lookup.Found) throw new InvalidOperationException("required exact native " + kind.ToString().ToLowerInvariant() + " definition unavailable: " + id);
            return id;
        }
        string DefaultDefinition(string filter)
        {
            JArray definitions = (JArray)Data("building_definition_status", new() { ["filter"] = filter, ["limit"] = "200" })["definitions"];
            string[] matches = definitions.Select(row => (string)row["id"]).Where(id => id != null && id.EndsWith("DefaultInternalVariant", StringComparison.Ordinal)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException($"expected exactly one native {filter} *DefaultInternalVariant, found {matches.Length}");
            return matches[0];
        }
        void CaptureIds(JObject data)
        {
            if (data["createdIslandIds"] is not JArray ids) return;
            foreach (JToken id in ids) if (!owned.Any(value => JToken.DeepEquals(value, id))) { owned.Add(id.DeepClone()); Save(); }
        }
        bool fixtureWriteAccepted = false, fixtureOperationTerminal = false;
        JObject Wait(string op, string tokenKey, string token)
        {
            var elapsed = Stopwatch.StartNew();
            while (true) {
                JObject response = Send(op, new() { [tokenKey] = token }, null);
                JObject data = response["data"] as JObject ?? new JObject(); CaptureIds(data);
                string state = (string)data["state"];
                if (op == "fixture_batch_status" && (state == "succeeded" || state == "failed")) fixtureOperationTerminal = true;
                if ((bool?)response["ok"] != true || state == "failed") throw new InvalidOperationException("native operation failed: " + response);
                if (state == "succeeded") return data;
                if (state != "pending" || elapsed.Elapsed >= CompletionDeadline) throw new TimeoutException("native completion absent: " + response);
                // Each status request is paced by the bridge inbox cadence; no synthetic waits or simulation advancement.
            }
        }
        Exception primary = null;
        Save();
        try {
            Process process = Process.GetProcessById(owner);
            JObject status = Data("status");
            Require(!process.HasExited && (int?)status["bridgeProcessId"] == owner && (bool?)status["targetTestSaveLoaded"] == true &&
                (bool?)status["writeCommandsAllowed"] == true && !string.IsNullOrWhiteSpace((string)status["bridgeInstanceId"]) &&
                !string.IsNullOrWhiteSpace((string)status["savegameInternalUuid"]), "exact current owner, bridge instance, native save identity and fixed-save write gates");
            string instance = (string)status["bridgeInstanceId"], save = (string)status["savegameInternalUuid"];
            proof["bridgeInstanceId"] = instance; proof["savegameInternalUuid"] = save;

            RequireFailure("unknown_followup_operation", new(), "unknown_operation", "unknown operation rejection");
            RequireFailure("list_islands", new() { ["limit"] = "NaN" }, "invalid_parameter", "invalid numeric parameter rejection");
            RequireFailure("status", new() { ["expectedSavegameUuid"] = "stale-save-identity" }, "savegame_changed", "stale save identity rejection");

            JObject initialConditions = Data("runtime_conditions_snapshot");
            JObject first = (JObject)initialConditions.DeepClone();
            JObject second = Data("runtime_conditions_snapshot", new() { ["policy"] = "unrestricted" });
            foreach (JObject sample in new[] { first, second }) {
                Require((string)sample["bridgeInstanceId"] == instance && (int?)sample["bridgeProcessId"] == owner &&
                    (string)sample["savegameInternalUuid"] == save && sample["frame"]?["count"]?.Type == JTokenType.Integer &&
                    sample["frame"]?["monotonicTimestamp"]?.Type == JTokenType.Integer && sample["frame"]?["monotonicFrequency"]?.Type == JTokenType.Integer &&
                    sample["simulation"]?["tickUnit"]?.Value<string>() == "Game.Core.Simulation.Ticks.Value", "runtime sample preserves native process/save/frame/monotonic/simulation identities");
                JObject window = (JObject)sample["window"];
                if ((bool?)window["observable"] == true)
                    Require((int?)window["ownerProcessId"] == owner && window["visible"]?.Type == JTokenType.Boolean && window["minimized"]?.Type == JTokenType.Boolean,
                        "observable native window belongs to the exact current game PID");
                else Require(window["visible"]?.Type == JTokenType.Null && window["minimized"]?.Type == JTokenType.Null && !string.IsNullOrWhiteSpace((string)window["reason"]),
                    "unobservable window remains null with an explicit reason");
            }
            Require((string)first["performance"]?["status"] == "not-evaluated" &&
                (string)second["performance"]?["policy"] == "unrestricted" &&
                new[] { "comparable", "not-comparable", "not-evaluated" }.Contains((string)second["performance"]?["status"]),
                "runtime sampling records policy comparison separately from functional acceptance");
            JObject compared = (JObject)second["performance"];
            if ((long?)compared["frameDelta"] == 0) Require(compared["framesPerSecond"]?.Type == JTokenType.Null && !string.IsNullOrWhiteSpace((string)compared["frameRateReason"]),
                "no frame advancement yields no guessed frame rate");
            if ((long?)compared["simulationTickDelta"] == 0) Require(compared["simulationTicksPerWallSecond"]?.Type == JTokenType.Null && !string.IsNullOrWhiteSpace((string)compared["simulationRateReason"]),
                "no simulation advancement yields no guessed simulation rate");
            proof["runtimeConditionsFunctionalStatus"] = "passed";
            proof["performanceObservation"] = new JObject { ["first"] = first["performance"].DeepClone(), ["second"] = second["performance"].DeepClone() };

            string[] required = { "SandboxItemProducerDefaultInternalVariant", "BeltDefaultForwardInternalVariant", "TrashDefaultInternalVariant",
                "RotatorOneQuadInternalVariant", "Splitter1To2LInternalVariant", "Merger2To1LInternalVariant" };
            var definitions = required.ToDictionary(id => id, id => ExactDefinition(id), StringComparer.Ordinal);
            definitions["Foundation_1x1"] = ExactDefinition("Foundation_1x1", FollowupDefinitionKind.Platform);
            definitions["fluid"] = DefaultDefinition("FluidProducer"); definitions["signal"] = DefaultDefinition("ConstantSignal");
            proof["nativeDefinitions"] = JObject.FromObject(definitions);
            string originList = string.Join(';', islandOrigins);
            JObject originsBefore = Data("island_origin_lookup", new() { ["origins"] = originList });
            Require(originsBefore["origins"].All(row => (int)row["matchCount"] == 0), "both exact reserved platform origins are empty before creation");

            var fixtures = new JArray();
            for (int index = 0; index < 2; index++) {
                JObject Building(string key, int x, int y) => new() { ["definition"] = definitions[key], ["x"] = x, ["y"] = y, ["z"] = 0, ["rotation"] = 0 };
                var source = Building("SandboxItemProducerDefaultInternalVariant", 4, 4); source["resourceItemCode"] = "CrRgSbWy";
                fixtures.Add(new JObject { ["platformDefinition"] = definitions["Foundation_1x1"], ["x"] = FixtureX + index * 4, ["y"] = FixtureY, ["z"] = 0,
                    ["rotation"] = index == 0 ? 0 : 1, ["buildings"] = new JArray(source, Building("BeltDefaultForwardInternalVariant", 5, 4),
                        Building("TrashDefaultInternalVariant", 6, 4), Building("RotatorOneQuadInternalVariant", 4, 8),
                        Building("Splitter1To2LInternalVariant", 8, 8), Building("Merger2To1LInternalVariant", 12, 8),
                        Building("fluid", 8, 4), Building("signal", 12, 4)) });
            }
            var batch = new JObject { ["fixtures"] = fixtures };
            JObject dryCreate = Data("create_fixture_batch", new() { ["fixturesJson"] = batch.ToString(Formatting.None), ["dryRun"] = "true" });
            Require((string)dryCreate["state"] == "ready" && (int?)dryCreate["requestedCount"] == 2, "two-island native blueprint fixture batch preflight");
            JObject accepted = (JObject)Send("create_fixture_batch", new() { ["fixturesJson"] = batch.ToString(Formatting.None), ["allowWrite"] = "true", ["confirmCreate"] = "true" }, null)["data"];
            if ((bool?)accepted["accepted"] != true || string.IsNullOrWhiteSpace((string)accepted["operationId"])) throw new InvalidOperationException("native fixture batch was not accepted with a stable operation ID");
            fixtureWriteAccepted = true;
            CaptureIds(accepted);
            JObject completed = Wait("fixture_batch_status", "operationId", (string)accepted["operationId"]);
            CaptureIds(completed);
            Require(owned.Count == 2, "native blueprint completion captured both exact created island IDs");
            uint[] ids = owned.Select(value => (uint)value).ToArray();

            var before = Data("island_batch_snapshot", new() { ["islandIds"] = string.Join(',', ids), ["coordinateSpace"] = "island-local" });
            var layoutHash = (string)before["layoutSha256"];
            int undoBefore = (int)Data("player_action_history_snapshot")["undoStackCount"];
            JObject dryEdit = Cli("building-add-dry-run", "edit-building", "--action", "add", "--island-id", ids[0].ToString(), "--definition",
                "BeltDefaultForwardInternalVariant", "--x", "16", "--y", "16", "--z", "0", "--dry-run");
            JObject dryData = (JObject)dryEdit["data"];
            JObject afterDry = Data("island_batch_snapshot", new() { ["islandIds"] = string.Join(',', ids), ["coordinateSpace"] = "island-local" });
            Require((bool?)dryData["nativePlacementCheckPassed"] == true && (bool?)dryData["applied"] == false &&
                (string)afterDry["layoutSha256"] == layoutHash && (int)Data("player_action_history_snapshot")["undoStackCount"] == undoBefore,
                "canonical CLI add dry-run runs native placement check without map or undo changes");

            var io = Data("building_io_snapshot", new() { ["islandIds"] = string.Join(',', ids), ["limit"] = "200" });
            JObject ioProjection = FollowupIoValidation.Validate(afterDry, io, definitions, Require);
            proof["nativeIo"] = ioProjection;
            Require((string)afterDry["layoutSha256"] == layoutHash,
                "read-only edit preflight preserves both native platform layouts");
            proof["nativeIoEndpointCount"] = ioProjection["endpointCount"]?.DeepClone();
            proof["functionalStatus"] = "passed"; Save();
        }
        catch (Exception error) { primary = error; proof["error"] = error.ToString(); Save(); }
        finally {
            if (fixtureWriteAccepted && !fixtureOperationTerminal) {
                proof["cleanupCompleted"] = false;
                proof["cleanupError"] = "native fixture placement remains pending; no destructive cleanup was sent";
            } else if (owned.Count > 0) {
                try {
                    uint[] ids = owned.Select(value => (uint)value).ToArray();
                    JObject plan = Data("delete_islands", new() { ["islandIds"] = string.Join(',', ids), ["dryRun"] = "true" });
                    Data("select_islands", new() { ["islandIds"] = string.Join(',', ids), ["allowWrite"] = "true" });
                    JObject delete = Data("delete_islands", new() { ["islandIds"] = string.Join(',', ids), ["planToken"] = (string)plan["planToken"],
                        ["expectedCount"] = ids.Length.ToString(), ["expectedFingerprint"] = (string)plan["expectedFingerprint"],
                        ["expectedBridgeInstanceId"] = (string)plan["bridgeInstanceId"], ["expectedSavegameUuid"] = (string)plan["savegameInternalUuid"],
                        ["allowWrite"] = "true", ["confirmDelete"] = "true" });
                    if ((bool?)delete["accepted"] != true || (string)delete["state"] != "pending") throw new InvalidOperationException("native exact deletion was not accepted: " + delete);
                    Wait("island_operation_status", "planToken", (string)delete["planToken"]);
                    JObject remaining = Data("island_origin_lookup", new() { ["origins"] = string.Join(';', islandOrigins) });
                    bool cleared = remaining["origins"].All(row => (int)row["matchCount"] == 0);
                    proof["cleanupCompleted"] = cleared; proof["remainingOrigins"] = remaining["origins"].DeepClone();
                    if (cleared) Require(true, "exact owned fixture islands are removed and both origins return to empty");
                    else throw new InvalidOperationException("fixture origins remain after exact deletion");
                }
                catch (Exception cleanupError) { proof["cleanupError"] = cleanupError.ToString(); proof["cleanupCompleted"] = false; }
            } else if (fixtureWriteAccepted) {
                proof["cleanupCompleted"] = false; proof["cleanupError"] = "native fixture operation completed without any capturable owned island IDs";
            } else proof["cleanupCompleted"] = true;
            proof["passed"] = primary == null && (bool?)proof["cleanupCompleted"] == true;
            Save();
        }
        if (primary != null) throw new InvalidOperationException("follow-up live probe failed; retained proof=" + proofPath, primary);
        if ((bool?)proof["cleanupCompleted"] != true) throw new InvalidOperationException("follow-up probe cleanup incomplete; retained proof=" + proofPath);
        Console.WriteLine("PASS generic follow-up live probe: " + checks.Count + " assertions; owned islands cleaned; proof=" + proofPath);
        return 0;
    }
}
