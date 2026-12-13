using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class UsabilityLiveProbe
{
    private const int X = 22000, Y = 22000; // Established disposable fixture region, chunk units.
    internal static int Run(string[] args)
    {
        string Value(string key) { int index = Array.IndexOf(args, key); return index < 0 ? throw new ArgumentException(key) : args[index + 1]; }
        string root = Value("--bridge-root"), output = Value("--artifacts-dir"), repo = Directory.GetCurrentDirectory();
        // Runner uses project-directory cwd for external probes.
        while (!Directory.Exists(Path.Combine(repo, "src", "Shapez2Automation.Cli"))) repo = Directory.GetParent(repo)?.FullName ?? throw new InvalidOperationException("checkout root unavailable");
        var client = new NativeCommandClient(root, Path.Combine(output, "usability-commands"), null);
        var checks = new JArray(); var owned = new List<uint>();
        var proof = new JObject { ["passed"] = false, ["cleanupCompleted"] = false, ["checks"] = checks, ["saveRequested"] = false,
            ["gameOwnerPid"] = int.Parse(Value("--game-pid")), ["scope"] = "bounded native layout, I/O, blueprint and CLI/session workflow; no player UI equivalence or throughput claim" };
        string proofPath = Path.Combine(output, "usability-live-proof.json");
        void Save() { proof["ownedIslandIds"] = new JArray(owned); File.WriteAllText(proofPath, proof.ToString()); }
        void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); Save(); }
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)client.Send(op, fields, true)["data"];
        JObject Wait(string op, string field, string token) {
            var clock = Stopwatch.StartNew();
            while (true) {
                JObject response = client.Send(op, new() { [field] = token }, null);
                if ((bool?)response["ok"] != true) throw new InvalidOperationException(response.ToString());
                JObject data = (JObject)response["data"];
                if ((string)data["state"] == "succeeded") return data;
                if ((string)data["state"] != "pending" || clock.ElapsedMilliseconds >= 15000) throw new InvalidOperationException("operation did not complete: " + data);
            }
        }
        void Delete(uint[] ids) {
            if (ids.Length == 0) return;
            string csv = string.Join(',', ids);
            JObject plan = Data("delete_islands", new() { ["islandIds"] = csv, ["dryRun"] = "true" });
            Data("select_islands", new() { ["islandIds"] = csv, ["allowWrite"] = "true" });
            Data("delete_islands", new() { ["islandIds"] = csv, ["planToken"] = (string)plan["planToken"], ["expectedCount"] = ids.Length.ToString(),
                ["expectedFingerprint"] = (string)plan["expectedFingerprint"], ["expectedBridgeInstanceId"] = (string)plan["bridgeInstanceId"], ["expectedSavegameUuid"] = (string)plan["savegameInternalUuid"], ["allowWrite"] = "true", ["confirmDelete"] = "true" });
            Wait("island_operation_status", "planToken", (string)plan["planToken"]);
            foreach (uint id in ids) owned.Remove(id);
            Save();
        }
        JObject Cli(string label, params string[] arguments) => CliExpected(label, 0, arguments);
        JObject CliExpected(string label, int expectedExit, params string[] arguments) {
            string log = Path.Combine(output, label + ".json");
            var values = new[] { Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll"), "--root", root, "--timeout", "30", "--strict-exit-code" }.Concat(arguments);
            int exit = LoggedProcess.Run(repo, log, 40, "dotnet", values);
            if (exit != expectedExit) throw new InvalidOperationException("CLI " + label + " unexpected exit=" + exit + "; see " + log);
            JObject result = JObject.Parse(File.ReadAllText(log));
            if ((bool?)result["ok"] != (expectedExit == 0)) throw new InvalidOperationException("CLI success field mismatch: " + label);
            return result;
        }
        try {
            Save();
            JObject status = Data("status", new());
            Require((int)status["bridgeProcessId"] == int.Parse(Value("--game-pid")) && (bool)status["targetTestSaveLoaded"] && (bool)status["writeCommandsAllowed"], "fresh exact game identity and fixed-save gates");
            string origins = string.Join(';', new[] { 0, 3, 6, 12, 24 }.Select(dx => $"{X + dx},{Y},0"));
            Require(Data("island_origin_lookup", new() { ["origins"] = origins })["origins"].All(row => (int)row["matchCount"] == 0), "all disposable fixture and clone targets are empty");
            string DefaultDefinition(string filter) {
                string[] found = Data("building_definition_status", new() { ["filter"] = filter, ["limit"] = "200" })["definitions"].Select(row => (string)row["id"]).Where(value => value.EndsWith("DefaultInternalVariant", StringComparison.Ordinal)).ToArray();
                if (found.Length != 1) throw new InvalidOperationException("exact registered default fixture definition unavailable or ambiguous: " + filter);
                return found[0];
            }
            string fluidDefinition = DefaultDefinition("FluidProducer"), signalDefinition = DefaultDefinition("ConstantSignal");
            var fixtures = new JArray();
            foreach (int dx in new[] { 0, 3, 6 }) fixtures.Add(new JObject { ["platformDefinition"] = "Foundation_1x1", ["x"] = X + dx, ["y"] = Y, ["z"] = 0, ["rotation"] = 0,
                ["buildings"] = dx != 6 ? new JArray() : new JArray(
                    new JObject { ["definition"] = "SandboxItemProducerDefaultInternalVariant", ["x"] = 4, ["y"] = 4, ["z"] = 0, ["rotation"] = 0, ["resourceItemCode"] = "CrRgSbWy" },
                    new JObject { ["definition"] = fluidDefinition, ["x"] = 8, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 },
                    new JObject { ["definition"] = signalDefinition, ["x"] = 14, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 }) });
            JObject created = client.Send("create_fixture_batch", new() { ["fixturesJson"] = new JObject { ["fixtures"] = fixtures }.ToString(Formatting.None), ["allowWrite"] = "true", ["confirmCreate"] = "true" });
            var fixtureReady = Wait("fixture_batch_status", "operationId", (string)created["data"]["operationId"]);
            owned.AddRange(fixtureReady["createdIslandIds"].Select(value => (uint)value)); Save();
            uint a = owned[0], b = owned[1], source = owned[2];
            string scope = (string)Data("building_acceptance_scope", new() { ["action"] = "begin", ["islandIds"] = a + "," + b, ["allowWrite"] = "true", ["confirmProbe"] = "true" })["token"];
            JObject Scoped(string op, Dictionary<string, string> values, bool expected) { var fields = new Dictionary<string, string>(values) { ["acceptanceToken"] = scope }; return client.Send(op, fields, expected); }
            JObject native = UsabilityScenario.Run(Scoped, a, b, "SandboxItemProducerDefaultInternalVariant");
            proof["nativeLayout"] = native;
            Data("building_acceptance_scope", new() { ["action"] = "end", ["acceptanceToken"] = scope, ["allowWrite"] = "true", ["confirmProbe"] = "true" });
            Require((bool)native["passed"], "same native multi-building/undo assertions pass in game Mono");
            JObject io = Data("building_io_snapshot", new() { ["islandIds"] = source.ToString(), ["limit"] = "20" });
            JObject ioAgain = Data("building_io_snapshot", new() { ["islandIds"] = source.ToString(), ["limit"] = "20" });
            Require(io["endpoints"].Any() && io["endpoints"].Select(row => (string)row["key"]).SequenceEqual(ioAgain["endpoints"].Select(row => (string)row["key"])), "logical item endpoint keys stable across native snapshots");
            Require(new[] { "item", "fluid", "signal" }.All(medium => io["endpoints"].Any(row => (string)row["medium"] == medium)), "item, fluid and signal native endpoint identities observed in game");
            string code = (string)Data("blueprint_export", new() { ["islandIds"] = source.ToString() })["code"];
            JObject inspect = Data("blueprint_inspect", new() { ["code"] = code });
            Require((bool)inspect["nativeImportAccepted"] && (int)inspect["islandCount"] == 1 && (int)inspect["buildingCount"] == 3 && !(bool)inspect["previewStarted"], "native export/inspect preserves exact fixture counts without preview");
            string blueprint = Path.Combine(output, "fixture.spz2bp"); File.WriteAllText(blueprint, code);
            string referenceDirectory = Environment.GetEnvironmentVariable("SPZ2_AUTOMATION_UI_REFERENCE");
            JObject manual = referenceDirectory == null ? ManualBlueprintReference.Capture(client, output, source, X + 12, Y, id => { owned.Add(id); Save(); }) : ManualBlueprintReference.Reuse(client, output, referenceDirectory, source);
            owned.Remove((uint)manual["observedIslandId"]); Save();
            Require((bool)manual["nativeUiObserved"] && (bool)manual["undoRestoredTarget"], "recorded native UI reference is valid and its placement was undone");
            proof["manualReference"] = manual;
            Data("focus_chunk", new() { ["x"] = "0", ["y"] = "0", ["z"] = "0" });
            JObject viewportBefore = Data("viewport_snapshot", new());
            JObject placement = Cli("blueprint-place", "blueprint-place", "--path", blueprint, "--x", (X + 12).ToString(), "--y", Y.ToString(), "--z", "0", "--rotation", "0", "--allow-write", "--confirm-place");
            owned.AddRange(placement["data"]["createdIslandIds"].Select(value => (uint)value)); Save();
            Require(placement["data"]["createdIslandIds"].Count() == 1, "single-call blueprint placement observes exact created IDs and counts");
            Require(JToken.DeepEquals(ManualBlueprintReference.Normalize((JObject)manual["nativeUiReference"]), ManualBlueprintReference.Normalize((JObject)placement["data"]["snapshot"])), "native UI and coordinate controller agree on definitions, transforms and configurations");
            JObject viewportAfter = Data("viewport_snapshot", new());
            Require(new[] { "centerX", "centerY", "cameraX", "cameraY", "zoom", "targetZoom", "z", "angle", "rotationDegrees" }.All(key => Math.Abs((double)viewportAfter[key] - (double)viewportBefore[key]) <= 0.01), "off-screen controller placement preserves the unrelated camera viewport");
            proof["uiControllerCompared"] = true;
            uint[] controllerIds = placement["data"]["createdIslandIds"].Select(value => (uint)value).ToArray();
            string sourceHash = (string)Data("island_batch_snapshot", new() { ["islandIds"] = source.ToString(), ["coordinateSpace"] = "island-local" })["layoutSha256"];
            Data("undo_player_action", new() { ["allowWrite"] = "true" });
            var undoClock = Stopwatch.StartNew();
            while ((int)Data("island_origin_lookup", new() { ["origins"] = $"{X + 12},{Y},0" })["origins"][0]["matchCount"] != 0) {
                if (undoClock.ElapsedMilliseconds >= 10000) throw new InvalidOperationException("controller undo target not restored");
            }
            foreach (uint id in controllerIds) owned.Remove(id);
            Require((int)Data("player_action_history_snapshot", new())["undoStackCount"] == (int)manual["undoStackBefore"], "controller and native UI both restore baseline player undo history");
            CliExpected("blueprint-all-invalid", 3, "blueprint-place", "--path", blueprint, "--x", (X + 6).ToString(), "--y", Y.ToString(), "--z", "0", "--rotation", "0", "--allow-write", "--confirm-place");
            Data("blueprint_start_preview", new() { ["code"] = code, ["allowWrite"] = "true" });
            Data("stop_blueprint", new() { ["allowWrite"] = "true" });
            Require((int)Data("player_action_history_snapshot", new())["undoStackCount"] == (int)manual["undoStackBefore"] && (string)Data("island_batch_snapshot", new() { ["islandIds"] = source.ToString(), ["coordinateSpace"] = "island-local" })["layoutSha256"] == sourceHash, "occupied-target rejection and separate cancellation preserve native map and history");
            string sessionDir = Path.Combine(output, "cli-session");
            Cli("session-prepare", "session-prepare", "--run-dir", sessionDir);
            string scriptPath = Path.Combine(output, "matrix.json");
            var script = JObject.Parse(File.ReadAllText(Path.Combine(repo, "samples", "session-matrix.json")));
            script["matrix"] = new JObject { ["platformRotation"] = new JArray(0, 1), ["shape"] = new JArray("CrRgSbWy") };
            script["steps"][0]["parameters"]["fixturesJson"]["fixtures"][0]["x"] = X + 24;
            script["steps"][0]["parameters"]["fixturesJson"]["fixtures"][0]["y"] = Y;
            File.WriteAllText(scriptPath, script.ToString());
            JObject run = Cli("session-matrix", "session-run", "--run-dir", sessionDir, "--file", scriptPath, "--allow-write");
            Require(run["data"]["cases"].Count() == 2 && run["data"]["cases"].All(row => (string)row["state"] == "succeeded"), "two-case declarative matrix completes with independent fixture cleanup");
            Cli("session-handoff", "session-close", "--run-dir", sessionDir, "--allow-write", "--handoff");
            Cli("session-close-again", "session-close", "--run-dir", sessionDir, "--allow-write", "--handoff");
            Require(!Process.GetProcessById(int.Parse(Value("--game-pid"))).HasExited, "handoff and repeated close retain attached exact game");
            Delete(owned.ToArray());
            Require(Data("island_origin_lookup", new() { ["origins"] = origins })["origins"].All(row => (int)row["matchCount"] == 0), "all owned fixture regions restored");
            proof["cleanupCompleted"] = true; proof["passed"] = true; Save();
            Console.WriteLine("PASS usability live: " + checks.Count + " checks plus " + native["checks"].Count() + " native layout checks");
            return 0;
        }
        catch (Exception error) {
            proof["failure"] = error.ToString(); proof["failureResourcePolicy"] = "canonical Runner closes its exact owner without save; outer restoration scope verifies all save hashes";
            Save(); Console.Error.WriteLine(error); return 1;
        }
    }
}
