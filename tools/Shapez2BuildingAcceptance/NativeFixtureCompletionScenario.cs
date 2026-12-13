using System.Reflection;
using Game.Core.Coordinates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Exercises the completion observer over real native map data. The headless host
// does not execute the HUD placement pipeline or claim live/UI equivalence.
internal static class NativeFixtureCompletionScenario
{
    internal static void Verify(NativeBridgeHost host, OfflineBuildingWorld world, JArray checks)
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Type bridgeType = host.BridgeInstance.GetType(), planType = bridgeType.GetNestedType("FixtureBatchPlan", BindingFlags.NonPublic)!;
        object plan = Activator.CreateInstance(planType, nonPublic: true)!;
        void Set(string field, object value) => planType.GetField(field, Members)!.SetValue(plan, value);
        object Get(string field) => planType.GetField(field, Members)!.GetValue(plan)!;
        void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); checks.Add(name); }
        var fixture = new Dictionary<string, string> { ["platformDefinition"] = "Foundation_1x1", ["x"] = "0", ["y"] = "0", ["z"] = "0", ["rotation"] = "0", ["buildingCount"] = "48" };
        var actions = new JArray();
        for (int i = 0; i < 48; i++) {
            string prefix = "building" + (i + 1);
            int x = 4 + 2 * (i % 7), y = 4 + 2 * (i / 7);
            fixture[prefix + "Definition"] = world.SourceDefinition.Id.ToString(); fixture[prefix + "X"] = x.ToString(); fixture[prefix + "Y"] = y.ToString();
            fixture[prefix + "Z"] = "0"; fixture[prefix + "Rotation"] = "0";
            actions.Add(new JObject { ["clientId"] = "fixture-" + i, ["action"] = "add", ["islandId"] = OfflineBuildingWorld.Number(world.FirstIsland.Id),
                ["definition"] = world.SourceDefinition.Id.ToString(), ["x"] = x, ["y"] = y, ["z"] = 0, ["rotation"] = 0 });
        }
        var entry = host.PrepareFixture(fixture, new GlobalChunkCoordinate(0, 0, 0));
        var expected = new JArray(entry.BuildingBlueprint.Entries.OrderBy(row => row.Tile_L.z).ThenBy(row => row.Tile_L.y).ThenBy(row => row.Tile_L.x).Select(row => new JObject {
            ["definition"] = row.Definition.Id.ToString(), ["x"] = row.Tile_L.x, ["y"] = row.Tile_L.y, ["z"] = row.Tile_L.z,
            ["rotation"] = row.Rotation.ToString(), ["configurationBase64"] = row.AdditionalConfigData == null || row.AdditionalConfigData.Length == 0 ? null : Convert.ToBase64String(row.AdditionalConfigData)
        }));
        ((Dictionary<Dictionary<string, string>, JArray>)Get("ExpectedLayouts")).Add(fixture, expected);
        ((Dictionary<Dictionary<string, string>, byte[]>)Get("ExpectedIslandConfigurations")).Add(fixture, entry.Configuration);
        Set("Session", world.Session); Set("NativeStarted", true); Set("NativeFinished", false); Set("DeadlineUnixMs", 0L);
        Set("Fixtures", new List<Dictionary<string, string>> { fixture }); Set("Before", new HashSet<uint>()); Set("Requested", 1);
        Set("Id", "fixture-postcondition-regression"); Set("Op", "create_fixture_batch");
        FieldInfo active = bridgeType.GetField("fixtureBatchPlan", Members)!;
        active.SetValue(host.BridgeInstance, plan);
        string token = (string)Get("Token"); bool added = false;
        JObject Status(bool success = true) => (JObject)host.SendUnscoped("fixture_batch_status", new() { ["operationId"] = token }, success)["data"];
        try {
            JObject data = Status();
            Require((string)data["state"] == "pending" && (bool)data["completionDeadlineExceeded"] && !(bool)data["nativePlacementFinished"], "expired observation remains pending while native placement is unfinished");
            var placed = host.Send("layout_apply", new() { ["planJson"] = new JObject { ["actions"] = actions }.ToString(Formatting.None), ["allowWrite"] = "true", ["confirmEdit"] = "true" });
            added = true;
            Require((bool)placed["data"]["singleNativeAction"] && world.FirstIsland.BuildingsCount == 48, "completion regression uses 48 real buildings in one native layout action");
            Set("NativeFinished", true); Set("NativeResultOk", true); Set("NativeResultReason", "map-observed");
            Set("NativeResultObservedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            data = Status();
            Require((string)data["state"] == "succeeded" && (bool)data["completionDeadlineExceeded"] && (bool)data["configurationsVerified"] && (int)data["verification"][0]["actualBuildingCount"] == 48,
                "late native completion succeeds only after all 48 layouts and native configuration bytes match");
            Require(data["createdIslandIds"].Count() == 1 && (long)data["timing"]["layoutObservedUnixMs"] > 0, "late completion retains exact resource IDs and independent verification timing");
            Set("State", "pending"); Set("Error", null); fixture["buildingCount"] = "49";
            data = Status(false);
            Require((string)data["error"] == "fixture-batch/building-count-mismatch" && (int)data["verification"][0]["actualBuildingCount"] == 48 && data["createdIslandIds"].Count() == 1,
                "finished partial layout fails with actual counts and owned IDs rather than observer timeout");
            fixture["buildingCount"] = "48"; Set("State", "pending"); Set("Error", null);
            expected[0]["configurationBase64"] = "/w==";
            data = Status(false);
            Require((string)data["error"] == "fixture-batch/native-blueprint-configuration-or-layout-mismatch" && data["verification"][0]["firstMismatch"] != null,
                "late mismatched native configuration remains failed with exact first difference");
        }
        finally {
            active.SetValue(host.BridgeInstance, null);
            if (added) host.Send("undo_player_action", new() { ["allowWrite"] = "true" });
        }
        Require(world.FirstIsland.BuildingsCount == 0, "native undo restores the 48-building completion fixture");
    }
}
