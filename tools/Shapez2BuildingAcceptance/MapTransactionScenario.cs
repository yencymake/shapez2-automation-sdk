using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// One assertion sequence is used with the actual bridge in both headless and
// game hosts. IDs are observed per run; cross-host comparison uses semantic facts.
internal static class MapTransactionScenario
{
    internal static JObject Run(Func<string, Dictionary<string, string>, bool, JObject> send,
        Action<int> settleSource, uint firstIsland, uint secondIsland, string sourceDefinition, string replacementDefinition)
    {
        var checks = new JArray();
        void Require(bool value, string name) { if (!value) throw new InvalidOperationException("transaction acceptance: " + name); checks.Add(name); }
        JObject Data(string op, Dictionary<string, string> args, bool success = true) => (JObject)send(op, args, success)["data"];
        JObject Read(int id) => Data("building_configuration", new() { ["buildingId"] = id.ToString() });
        Dictionary<string, string> Write(string action) => new() { ["action"] = action, ["allowWrite"] = "true", ["confirmEdit"] = "true" };
        JObject Add(uint island, string definition, int x, int y) {
            var request = Write("add"); request["islandId"] = island.ToString(); request["definition"] = definition;
            request["x"] = x.ToString(); request["y"] = y.ToString(); request["z"] = "0";
            return Data("edit_building", request);
        }
        Dictionary<string, string> Edit(int id, string action) {
            var request = Write(action); request["buildingId"] = id.ToString(); request["expectedEditToken"] = (string)Read(id)["building"]["editToken"];
            return request;
        }
        void Undo() { var data = Data("undo_player_action", new() { ["allowWrite"] = "true" }); Require((bool)data["undoScheduled"], "native undo was scheduled"); }
        void At(JObject snapshot, uint island, int x, int y, string rotation, string name) {
            var b = snapshot["building"];
            Require((uint)b["islandId"] == island && (int)b["x"] == x && (int)b["y"] == y && (string)b["rotation"] == rotation, name);
        }
        var outsideScope = Write("add"); outsideScope["islandId"] = uint.MaxValue.ToString(); outsideScope["definition"] = sourceDefinition;
        outsideScope["x"] = "2"; outsideScope["y"] = "2"; outsideScope["z"] = "0";
        send("edit_building", outsideScope, false); Require(true, "fixture actor rejects islands outside explicit scope");
        var unbuildable = Write("add"); unbuildable["islandId"] = firstIsland.ToString(); unbuildable["definition"] = sourceDefinition;
        unbuildable["x"] = AcceptanceFixtureGeometry.RejectedUnbuildableX.ToString(); unbuildable["y"] = AcceptanceFixtureGeometry.RejectedUnbuildableY.ToString(); unbuildable["z"] = "0"; unbuildable["dryRun"] = "true";
        JObject rejectedUnbuildable = send("edit_building", unbuildable, false);
        JObject unbuildableDiagnostic = (JObject)rejectedUnbuildable["data"];
        Require((bool)unbuildableDiagnostic["dryRun"] && !(bool)unbuildableDiagnostic["applied"] && !(bool)unbuildableDiagnostic["nativeActionExecuted"], "rejected dry-run is explicitly non-mutating");
        Require((int)unbuildableDiagnostic["nativeState"]["islandBuildingCount"] == 0 && (int)unbuildableDiagnostic["nativeState"]["undoStackCount"] == 0, "native diagnostic confirms no map or undo mutation");
        Require((string)unbuildableDiagnostic["actor"]["role"] == "GameInternal" && (bool)unbuildableDiagnostic["group"]["allowed"], "unbuildable placement diagnostic reports fixture actor and allowed group");
        Require(unbuildableDiagnostic["connectorTiles"] is JArray unbuildableTiles && unbuildableTiles.Count == 1 && (bool)unbuildableTiles[0]["valid"] && !(bool)unbuildableTiles[0]["buildable"] && !(bool)unbuildableTiles[0]["occupiedByNonDeletedBuilding"], "native dry-run reports sampled empty but unbuildable tile");
        var added = Add(firstIsland, sourceDefinition, AcceptanceFixtureGeometry.FirstSourceX, AcceptanceFixtureGeometry.FirstSourceY);
        int originalId = (int)added["after"]["buildingId"], current = originalId;
        Require((bool)added["applied"], "add actual native building");
        var initial = Read(current);
        string initialRotation = (string)initial["building"]["rotation"];
        send("set_building_configuration", new() { ["buildingId"] = current.ToString(), ["property"] = "shapeCode", ["valueJson"] = JsonConvert.SerializeObject("CrRgSbWy"), ["expectedValueJson"] = "\"\"" }, false);
        Require((string)Read(current)["before"]["properties"][0]["value"] == "", "backend rejects missing write authority without mutation");
        Data("set_building_configuration", new() { ["buildingId"] = current.ToString(), ["property"] = "shapeCode", ["valueJson"] = JsonConvert.SerializeObject("CrRgSbWy"), ["expectedValueJson"] = "\"\"", ["allowWrite"] = "true" });
        settleSource(current);
        var wip = (JObject)Read(current)["state"];
        Require((string)wip["itemShape"] == "CrRgSbWy" && (long)wip["progressRaw"] > 0, "nonempty native WIP exists before transaction");
        void Preserved(int id, string name) {
            var state = Read(id)["state"];
            Require((string)state["sha256"] == (string)wip["sha256"] && (string)state["itemShape"] == "CrRgSbWy" && (long)state["progressRaw"] == (long)wip["progressRaw"], name);
        }
        var stale = Edit(current, "move");
        var move = Edit(current, "move"); move["x"] = "6"; move["y"] = "6"; move["z"] = "0";
        var moved = Data("edit_building", move); current = (int)moved["after"]["buildingId"];
        At(Read(current), firstIsland, 6, 6, initialRotation, "move within island"); Preserved(current, "move preserves exact native serialized WIP");
        stale["x"] = "9"; stale["y"] = "9"; stale["z"] = "0";
        send("edit_building", stale, false); Preserved(current, "stale identity cannot mutate state");
        var rotate = Edit(current, "rotate"); rotate["rotation"] = "1";
        var rotated = Data("edit_building", rotate); int rotatedId = (int)rotated["after"]["buildingId"]; current = rotatedId;
        string rotatedDirection = (string)Read(current)["building"]["rotation"];
        Require(rotatedDirection != initialRotation, "rotate actually changes native transform"); Preserved(current, "rotation preserves exact native serialized WIP");
        var cross = Edit(current, "move"); cross["islandId"] = secondIsland.ToString(); cross["x"] = "8"; cross["y"] = "8"; cross["z"] = "0";
        var crossed = Data("edit_building", cross); int crossedId = (int)crossed["after"]["buildingId"]; current = crossedId;
        At(Read(current), secondIsland, 8, 8, rotatedDirection, "cross-island move"); Preserved(current, "cross-island move preserves WIP");
        var blocker = Add(secondIsland, replacementDefinition, 12, 12); int blockerId = (int)blocker["after"]["buildingId"];
        var collision = Edit(current, "move"); collision["x"] = "12"; collision["y"] = "12"; collision["z"] = "0";
        send("edit_building", collision, false);
        At(Read(current), secondIsland, 8, 8, rotatedDirection, "collision rejection leaves source in place"); Preserved(current, "collision rejection preserves WIP");
        var outside = Edit(current, "move"); outside["x"] = "200"; outside["y"] = "200"; outside["z"] = "0";
        var rejected = send("edit_building", outside, false);
        JObject diagnostic = (JObject)rejected["data"];
        Require((bool)diagnostic["nativeIsPossible"] == false && diagnostic["diagnosticError"] == null, "native placement rejection diagnostic is complete");
        Require((string)diagnostic["actor"]["role"] == "GameInternal" && (bool)diagnostic["group"]["allowed"] && (short)diagnostic["group"]["maxAllowedLayer"] > 0, "diagnostic reports fixture actor and native group/layer permissions");
        Require(diagnostic["connectorTiles"] is JArray tiles && tiles.Count > 0 && tiles.All(t => t["local"] != null && t["global"] != null && t["valid"] != null && t["buildable"] != null && t["notchFlag"] != null && t["occupiedByNonDeletedBuilding"] != null), "diagnostic reports every transformed connector tile check");
        Require(diagnostic["placementRequirements"] is JArray && diagnostic["deleteChecks"] is JArray, "diagnostic reports placement requirements and delete checks");
        Preserved(current, "native layout rejection preserves WIP");
        var sameType = Edit(current, "replace"); sameType["definition"] = sourceDefinition;
        var reset = Data("edit_building", sameType);
        int resetId = (int)reset["after"]["buildingId"];
        Require(!(bool)reset["configurationPreserved"] && (string)Read(resetId)["before"]["properties"][0]["value"] == "", "same-type replacement uses native default configuration without bridge inheritance");
        Undo(); current = crossedId; Preserved(current, "undo same-type replacement restores source configuration and WIP");
        var replace = Edit(current, "replace"); replace["definition"] = replacementDefinition;
        var replaced = Data("edit_building", replace); int replacementId = (int)replaced["after"]["buildingId"];
        Require((string)Read(replacementId)["before"]["configurationType"] == "LabelConfiguration", "replace creates new native configuration type");
        Undo(); current = crossedId; Preserved(current, "undo replacement restores source configuration and WIP");
        var deletion = Edit(current, "delete"); Data("edit_building", deletion);
        send("building_configuration", new() { ["buildingId"] = current.ToString() }, false);
        Undo(); Preserved(current, "undo deletion restores exact native state");
        Undo(); send("building_configuration", new() { ["buildingId"] = blockerId.ToString() }, false);
        Undo(); current = rotatedId; At(Read(current), firstIsland, 6, 6, rotatedDirection, "undo cross-island move restores original island"); Preserved(current, "undo cross-island move restores WIP");
        Undo(); current = (int)moved["after"]["buildingId"]; At(Read(current), firstIsland, 6, 6, initialRotation, "undo rotation restores orientation"); Preserved(current, "undo rotation restores WIP");
        Undo(); current = originalId; At(Read(current), firstIsland, AcceptanceFixtureGeometry.FirstSourceX, AcceptanceFixtureGeometry.FirstSourceY, initialRotation, "undo move restores original position and identity"); Preserved(current, "undo move restores WIP");
        Undo(); send("building_configuration", new() { ["buildingId"] = originalId.ToString() }, false);
        Require(true, "undo original add removes source");
        return new JObject { ["scenario"] = "native-map-transactions-v1", ["checks"] = checks, ["initialWipShape"] = wip["itemShape"], ["initialWipProgressRaw"] = wip["progressRaw"], ["finalFixtureBuildings"] = 0 };
    }
}
