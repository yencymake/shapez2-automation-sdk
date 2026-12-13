using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Runs inside the established fixed-save Runner probe and its save-preserving scope.
internal static class SuggestionLiveChecks
{
    internal static string CliLogPath(string output, string label, IEnumerable<string> arguments)
    {
        string logPath = Path.GetFullPath(Path.Combine(Path.GetFullPath(output), label + ".stdout.json"));
        foreach (string argument in arguments) {
            if (Path.IsPathFullyQualified(argument) &&
                string.Equals(Path.GetFullPath(argument), logPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("CLI input path collides with its stdout log: " + logPath);
        }
        return logPath;
    }

    internal static void Preflight(string output)
    {
        string scriptPath = Path.Combine(Path.GetFullPath(output), "regression-script.json");
        _ = CliLogPath(output, "regression-matrix", new[] { "session-run", "--file", scriptPath });
    }

    internal static void Verify(NativeCommandClient client, string root, string output, uint islandId, Action<bool, string> require)
    {
        string repo = Directory.GetCurrentDirectory();
        while (!Directory.Exists(Path.Combine(repo, "src", "Shapez2Automation.Cli")))
            repo = Directory.GetParent(repo)?.FullName ?? throw new InvalidOperationException("checkout root unavailable");
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)client.Send(op, fields)["data"];
        JObject Cli(string label, int seconds, params string[] arguments)
        {
            var values = new[] { Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll"),
                "--root", root,
                "--timeout", seconds.ToString(), "--strict-exit-code" }.Concat(arguments);
            string[] argv = values.ToArray();
            string log = CliLogPath(output, label, argv);
            int exit = LoggedProcess.Run(repo, log, seconds + 10, "dotnet", argv);
            if (exit != 0) throw new InvalidOperationException("CLI " + label + " failed, exit=" + exit + "; see " + log);
            var response = JObject.Parse(File.ReadAllText(log));
            if ((bool?)response["ok"] != true) throw new InvalidOperationException("CLI rejected: " + response);
            return response;
        }

        string token = Guid.NewGuid().ToString("N");
        JObject started = Cli("flow-start", 20, "port-flow-observation", "--action", "start", "--token", token,
            "--island-ids", islandId.ToString(), "--duration-ms", "120000", "--allow-write");
        require((string)started["data"]["state"] == "active" && (int)started["data"]["attachedHookCount"] > 0,
            "explicit CLI observer attaches real native receiver callbacks");
        _ = Cli("flow-snapshot", 20, "port-flow-snapshot", "--id", islandId.ToString());
        Data("building_io_snapshot", new() { ["islandIds"] = islandId.ToString(), ["limit"] = "30" });
        JObject observed = Cli("flow-status", 20, "port-flow-observation", "--action", "status", "--token", token);
        require((int)observed["data"]["attachedHookCount"] == (int)started["data"]["attachedHookCount"],
            "ordinary port-flow and I/O snapshots leave observer callback membership unchanged");
        JObject stopped = Cli("flow-stop", 20, "port-flow-observation", "--action", "stop", "--token", token, "--allow-write");
        _ = Cli("flow-stopped-snapshot", 20, "port-flow-snapshot", "--id", islandId.ToString());
        JObject stoppedAgain = Cli("flow-stopped-status", 20, "port-flow-observation", "--action", "status", "--token", token);
        require((string)stopped["data"]["state"] == "stopped" && (bool)stopped["data"]["foreignHooksPreserved"] &&
            !(bool)stoppedAgain["data"]["hooksRemain"] && (int)stoppedAgain["data"]["attachedHookCount"] == 0,
            "observer stop releases own hooks and ordinary snapshot does not reattach them");

        const int x = 22024, y = 22000; // Existing reserved disposable fixture region, chunk units.
        string origin = $"{x},{y},0";
        require((int)Data("island_origin_lookup", new() { ["origins"] = origin })["origins"][0]["matchCount"] == 0,
            "matrix fixture origin is empty before writes");
        JObject Building(string definition, int bx, int by) => new() { ["definition"] = definition, ["x"] = bx, ["y"] = by, ["z"] = 0, ["rotation"] = 0 };
        var producer = Building("SandboxItemProducerDefaultInternalVariant", 4, 4); producer["resourceItemCode"] = "CrRgSbWy";
        var buildings = new JArray(producer, Building("BeltDefaultForwardInternalVariant", 5, 4), Building("TrashDefaultInternalVariant", 6, 4));
        JObject Step(string name, string op, JObject parameters) => new() { ["name"] = name, ["op"] = op, ["parameters"] = parameters };
        JObject Fixture(JArray content) => new() { ["fixtures"] = new JArray(new JObject {
            ["platformDefinition"] = "Foundation_1x1", ["x"] = x, ["y"] = y, ["z"] = 0,
            ["rotation"] = "${matrix.platformRotation}", ["buildings"] = content }) };
        var script = new JObject { ["matrix"] = new JObject { ["platformRotation"] = new JArray(0, 1) }, ["steps"] = new JArray(
            Step("create", "create_fixture_batch", new JObject { ["confirmCreate"] = true, ["fixturesJson"] = Fixture(buildings) }),
            Step("io", "building_io_snapshot", new JObject { ["islandIds"] = "${steps.create.data.createdIslandIds.0}", ["limit"] = 30 }),
            Step("observe", "port_flow_observation", new JObject { ["action"] = "start", ["islandIds"] = "${steps.create.data.createdIslandIds.0}", ["durationMs"] = 120000 })) };
        string session = Path.Combine(output, "regression-session"), scriptPath = Path.Combine(output, "regression-script.json");
        File.WriteAllText(scriptPath, script.ToString());
        Cli("regression-prepare", 30, "session-prepare", "--run-dir", session);
        JObject matrix = Cli("regression-matrix", 75, "session-run", "--run-dir", session, "--file", scriptPath, "--allow-write");
        JArray cases = (JArray)matrix["data"]["cases"];
        require(cases.Count == 2 && cases.All(row => (string)row["state"] == "succeeded" && !row["cleanupErrors"].Any()),
            "two real CLI matrix cases complete with async observation and independent observer/resource cleanup");
        require(cases.All(row => (bool)row["steps"]["io"]["data"]["complete"] && row["steps"]["io"]["data"]["endpoints"].Count() == 7 &&
            row["steps"]["io"]["data"]["endpoints"].All(endpoint => ((string)endpoint["connectorMappingStatus"]).StartsWith("confirmed-", StringComparison.Ordinal))),
            "all seven real producer/belt/Trash native endpoints are confirmed on both platform rotations");
        require((int)Data("island_origin_lookup", new() { ["origins"] = origin })["origins"][0]["matchCount"] == 0,
            "matrix removes its exact fixtures before next workflow");

        // Reproduce the reported legal 48-building placement through native blueprint input.
        var dense = new JArray();
        for (int i = 0; i < 48; i++) {
            var item = Building("SandboxItemProducerDefaultInternalVariant", 4 + 2 * (i % 7), 4 + 2 * (i / 7));
            item["resourceItemCode"] = "CrRgSbWy"; dense.Add(item);
        }
        script["matrix"] = new JObject { ["platformRotation"] = new JArray(0) };
        script["steps"] = new JArray(Step("create", "create_fixture_batch", new JObject { ["confirmCreate"] = true, ["fixturesJson"] = Fixture(dense) }));
        File.WriteAllText(scriptPath, script.ToString());
        JObject denseResult = Cli("regression-48", 60, "session-run", "--run-dir", session, "--file", scriptPath, "--allow-write");
        JObject completed = (JObject)denseResult["data"]["cases"][0]["steps"]["create"]["data"];
        require((string)completed["state"] == "succeeded" && (bool)completed["nativePlacementFinished"] && (bool)completed["configurationsVerified"] &&
            (int)completed["verification"][0]["actualBuildingCount"] == 48,
            "native 48-building placement completes with exact layout and configuration verification");
        Cli("regression-close", 30, "session-close", "--run-dir", session, "--allow-write", "--handoff");
        Cli("regression-close-again", 30, "session-close", "--run-dir", session, "--allow-write", "--handoff");
        require((int)Data("island_origin_lookup", new() { ["origins"] = origin })["origins"][0]["matchCount"] == 0,
            "repeated session close leaves all regression resources removed");
    }
}
