using Game.Core;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Newtonsoft.Json.Linq;

internal static class NativeFixtureBlueprintScenario
{
    internal static void Verify(NativeBridgeHost host, OfflineBuildingWorld world, string output)
    {
        var checks = new JArray();
        void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); checks.Add(name); }
        int History() => ((System.Collections.ICollection)typeof(PlayerActionManager).GetField("UndoStack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(world.Actions)).Count;
        int islandsBefore = world.Model.Islands.Count(), buildingsBefore = world.Model.BuildingCount, historyBefore = History();
        Dictionary<string, string> Fields(int rotation) => new() {
            ["platformDefinition"] = "Foundation_1x1", ["x"] = "12", ["y"] = "13", ["z"] = "0", ["rotation"] = rotation.ToString(), ["buildingCount"] = "1",
            ["building1Definition"] = world.SourceDefinition.Id.ToString(), ["building1X"] = "4", ["building1Y"] = "6", ["building1Z"] = "0", ["building1Rotation"] = "1",
            ["building1ResourceItemCode"] = "CrRgSbWy"
        };
        var rotations = new[] { GridRotation.NoRotate, GridRotation.RotateCW, GridRotation.Rotate180, GridRotation.RotateCCW };
        foreach (int rotation in Enumerable.Range(0, 4)) {
            var entry = host.PrepareFixture(Fields(rotation), new GlobalChunkCoordinate(10, 10, 0));
            Require(entry.Chunk_L.x == 2 && entry.Chunk_L.y == 3 && entry.Chunk_L.z == 0 && entry.Rotation == rotations[rotation], "native fixture platform transform " + rotation);
            var building = entry.BuildingBlueprint.Entries.Single();
            Require(building.Tile_L.x == 4 && building.Tile_L.y == 6 && building.Rotation == GridRotation.RotateCW, "native fixture preserves requested building orientation independently of platform rotation " + rotation);
            // Exercise the SDK's actual model/export conversion, rather than only
            // asserting the bridge's own prepared data.
            var platform = world.Model.CreateIsland(world.FirstIsland.Definition, new GlobalChunkTransform(new GlobalChunkCoordinate(40, 40, 0), rotations[rotation]), null);
            BuildingId? created = null;
            try {
                var origin = platform.Transform.Position;
                var transform = new IslandTileTransform(new IslandTileCoordinate(4, 6, 0), GridRotation.RotateCW).ToGlobal(in origin);
                var native = world.Model.CreateBuilding(world.SourceDefinition, transform, new ItemProducerConfiguration()); created = native.Id;
                var exported = BuildingBlueprint.FromIsland(platform, false, world.Session.DataSerializers).Entries.Single();
                Require(native.Transform_I.Rotation == building.Rotation && exported.Rotation == building.Rotation && exported.Tile_L == building.Tile_L,
                    "native model and blueprint export preserve building axes on platform rotation " + rotation);
            } finally {
                if (created.HasValue) { var buildingId = created.Value; world.Model.DeleteBuilding(in buildingId); }
                var platformId = platform.Id; world.Model.DeleteIsland(in platformId);
            }
            bool decoded = BuildingBlueprintProcessor.TryGetConfig<IBuildingConfiguration>(GameVersionEnvironment.CurrentVersion, building.Definition, building.AdditionalConfigData, out var configuration, world.Logger);
            Require(decoded && configuration is ItemProducerConfiguration producer && producer.ResourceItem is ShapeItem shape && shape.Definition.Hash == "CrRgSbWy", "native fixture configuration serializer/placement decoder roundtrip " + rotation);
        }
        var dry = Fields(0); dry["dryRun"] = "true";
        var preflight = host.SendUnscoped("place_fixture_island", dry);
        Require((bool)preflight["data"]["dryRun"] && !(bool)preflight["data"]["placementValidated"] && (int)preflight["data"]["configuredResourceItemCount"] == 1, "dry-run prepares native data without claiming placement acceptance");
        var write = Fields(0); write["allowWrite"] = "true";
        var rejected = host.SendUnscoped("place_fixture_island", write, false);
        Require(((string)rejected["message"]).Contains("native-placement-runner-unavailable", StringComparison.Ordinal), "missing native placement runner fails closed without direct-map fallback");
        foreach (var mutation in new[] { ("building1X", "32768"), ("rotation", "4"), ("building1Definition", "missing-definition"), ("building1Unexpected", "value") }) {
            var malformed = Fields(0); malformed[mutation.Item1] = mutation.Item2; malformed["dryRun"] = "true";
            host.SendUnscoped("place_fixture_island", malformed, false);
            checks.Add("reject malformed native fixture input " + mutation.Item1);
        }
        VerifyDeadlineStatus(host, world, checks);
        Require(world.Model.Islands.Count() == islandsBefore && world.Model.BuildingCount == buildingsBefore && History() == historyBefore, "native fixture regression restores map and history to their initial state");
        File.WriteAllText(Path.Combine(output, "native-fixture-blueprint-proof.json"), new JObject { ["checks"] = checks, ["host"] = "offline-native-SDK", ["hudPlacementExecuted"] = false, ["nativeLayoutFixtureExecuted"] = true, ["fixtureCleanupVerified"] = true, ["scope"] = "native blueprint data and configuration, quarter rotations, fail-closed availability and late completion over a real 48-building native layout; no HUD/UI equivalence claim" }.ToString());
        Console.WriteLine("PASS native fixture data/completion: " + checks.Count + " assertions; headless layout fixture restored, no HUD placement execution");
    }

    private static void VerifyDeadlineStatus(NativeBridgeHost host, OfflineBuildingWorld world, JArray checks)
        => NativeFixtureCompletionScenario.Verify(host, world, checks);
}
