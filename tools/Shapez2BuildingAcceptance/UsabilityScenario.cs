using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class UsabilityScenario
{
    internal static JObject Run(Func<string, Dictionary<string, string>, bool, JObject> send, uint first, uint second, string definition)
    {
        var checks = new JArray();
        void Require(bool result, string name) { if (!result) throw new InvalidOperationException("usability acceptance: " + name); checks.Add(name); }
        JObject Data(string op, Dictionary<string, string> values, bool ok = true) => (JObject)send(op, values, ok)["data"];
        JObject Add(string client, uint island, int x) => new JObject { ["clientId"] = client, ["action"] = "add", ["islandId"] = island, ["definition"] = definition,
            ["x"] = x, ["y"] = AcceptanceFixtureGeometry.FirstSourceY, ["z"] = 0, ["rotation"] = 0,
            ["configuration"] = new JObject { ["property"] = "shapeCode", ["value"] = "CrRgSbWy" } };
        JObject Plan(params JObject[] actions) => new JObject { ["actions"] = new JArray(actions) };
        Dictionary<string, string> Fields(JObject plan, bool dry = false) => new() { ["planJson"] = plan.ToString(Formatting.None), ["allowWrite"] = "true", ["confirmEdit"] = "true", ["dryRun"] = dry ? "true" : "false" };
        // Use native layout queries rather than trusting action acceptance.
        var inventory = Data("island_resource_status", new() { ["islandIds"] = first + "," + second });
        Require(((JArray)inventory["present"]).Count == 2 && ((JArray)inventory["missingIslandIds"]).Count == 0, "exact resource inventory");
        JObject plan = Plan(Add("source-a", first, AcceptanceFixtureGeometry.FirstSourceX), Add("source-b", second, AcceptanceFixtureGeometry.FirstSourceX));
        var dry = Data("layout_apply", Fields(plan, true));
        Require((string)dry["state"] == "ready" && !(bool)dry["applied"] && (int)dry["undoStackBefore"] == (int)dry["undoStackAfter"], "whole-plan native preflight does not modify history");
        JObject invalid = (JObject)plan.DeepClone(); invalid["actions"][1]["definition"] = "Missing_Bridge_Fixture_Definition";
        send("layout_apply", Fields(invalid), false); Require(true, "invalid later definition rejects whole plan");
        var applied = Data("layout_apply", Fields(plan));
        Require((bool)applied["applied"] && (int)applied["undoStackAfter"] == (int)applied["undoStackBefore"] + 1, "two edits use one native undo action");
        var rows = (JArray)applied["items"];
        Require((string)rows[0]["clientId"] == "source-a" && (string)rows[1]["clientId"] == "source-b" && (int)rows[0]["after"]["buildingId"] != (int)rows[1]["after"]["buildingId"], "client IDs resolve to distinct real building IDs");
        foreach (var row in rows) {
            var config = Data("building_configuration", new() { ["buildingId"] = row["after"]["buildingId"].ToString() });
            Require((string)config["before"]["properties"][0]["value"] == "CrRgSbWy", "explicit new configuration applied: " + row["clientId"]);
        }
        JObject stale = Plan(new JObject { ["clientId"] = "stale", ["action"] = "rotate", ["buildingId"] = rows[0]["after"]["buildingId"], ["expectedEditToken"] = "stale", ["rotation"] = 1 });
        send("layout_apply", Fields(stale), false); Require(true, "stale object token rejects plan");
        JObject duplicate = Plan(Add("dup", first, AcceptanceFixtureGeometry.SecondSourceX), Add("dup", first, AcceptanceFixtureGeometry.FluidSourceX));
        send("layout_apply", Fields(duplicate), false); Require(true, "duplicate client IDs rejected");
        JObject outside = Plan(Add("outside", uint.MaxValue, AcceptanceFixtureGeometry.FirstSourceX));
        send("layout_apply", Fields(outside), false); Require(true, "fixture actor cannot batch-edit an island outside its scope");
        Data("undo_player_action", new() { ["allowWrite"] = "true" });
        foreach (var row in rows) send("building_configuration", new() { ["buildingId"] = row["after"]["buildingId"].ToString() }, false);
        Require(true, "one native undo removes both created buildings");
        return new JObject { ["passed"] = true, ["checks"] = checks, ["scope"] = "actual bridge/native player actions; two-island layout plan" };
    }

}
