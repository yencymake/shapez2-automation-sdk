using System.Reflection;
using Game.Core;
using Newtonsoft.Json.Linq;

internal static class FollowupDefinitionFixtures
{
    internal static JObject Verify(NativeBridgeHost bridge, OfflineBuildingWorld world)
    {
        var checks = new JArray();
        var observed = new JArray();
        void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("follow-up definition fixture: " + name);
            checks.Add(name);
        }

        string ids = OfflineBuildingWorld.Number(world.FirstIsland.Id) + "," + OfflineBuildingWorld.Number(world.SecondIsland.Id);
        JObject before = bridge.ReadIslandBatch(ids);
        FieldInfo undoStackField = typeof(PlayerActionManager).GetField("UndoStack", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(PlayerActionManager).FullName, "UndoStack");
        int historyBefore = ((System.Collections.ICollection)undoStackField.GetValue(world.Actions)!).Count;

        FollowupDefinitionLookup Lookup(FollowupDefinitionKind kind, string id)
        {
            FollowupDefinitionLookup result = FollowupDefinitionLookupHelper.Exact(
                (operation, fields) => bridge.SendUnscoped(operation, fields), kind, id);
            observed.Add(new JObject { ["kind"] = kind.ToString().ToLowerInvariant(), ["requestedId"] = id,
                ["operation"] = result.Operation, ["found"] = result.Found, ["response"] = result.Response.DeepClone() });
            return result;
        }

        var platform = Lookup(FollowupDefinitionKind.Platform, "Foundation_1x1");
        var building = Lookup(FollowupDefinitionKind.Building, world.SourceDefinition.Id.ToString());
        var platformAsBuilding = Lookup(FollowupDefinitionKind.Building, "Foundation_1x1");
        var unknownPlatform = Lookup(FollowupDefinitionKind.Platform, "UnknownAcceptancePlatform");
        Require(platform.Operation == "definition_status" && platform.Found,
            "registered Foundation_1x1 is found through unfiltered native platform definition_status");
        Require(building.Operation == "building_definition_status" && building.Found,
            "offline source definition is found through native building_definition_status");
        Require(platformAsBuilding.Operation == "building_definition_status" && !platformAsBuilding.Found,
            "platform definition queried as a building remains explicitly missing");
        Require(unknownPlatform.Operation == "definition_status" && !unknownPlatform.Found,
            "unknown platform remains explicitly missing");

        JObject after = bridge.ReadIslandBatch(ids);
        int historyAfter = ((System.Collections.ICollection)undoStackField.GetValue(world.Actions)!).Count;
        Require(JToken.DeepEquals(before["layoutSha256"], after["layoutSha256"]) &&
            world.Model.IslandCount == 2 && world.Model.BuildingCount == 0 && historyAfter == historyBefore,
            "definition queries preserve native map layout and player undo history");

        return new JObject { ["passed"] = true, ["checks"] = checks, ["queries"] = observed,
            ["beforeLayoutSha256"] = before["layoutSha256"]?.DeepClone(), ["afterLayoutSha256"] = after["layoutSha256"]?.DeepClone(),
            ["historyBefore"] = historyBefore, ["historyAfter"] = historyAfter,
            ["islandCount"] = world.Model.IslandCount, ["buildingCount"] = world.Model.BuildingCount };
    }
}
