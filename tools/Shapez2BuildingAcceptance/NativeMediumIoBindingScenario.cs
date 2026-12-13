using System.Reflection;
using Game.Content.Features;
using Game.Content.Features.Fluids;
using Game.Content.Features.Signals;
using Game.Content.Features.Signals.Connections;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Newtonsoft.Json.Linq;

internal static class NativeMediumIoBindingScenario
{
    private sealed record Platform(IslandModel Island, BuildingModel Producer, BuildingModel Storage, BuildingModel Signal);

    internal static JObject Verify(NativeBridgeHost bridge, OfflineBuildingWorld world, string output)
    {
        var checks = new JArray();
        void Require(bool pass, string message) { if (!pass) throw new InvalidOperationException("native medium I/O binding: " + message); checks.Add(message); }
        int initialBuildings = world.Model.BuildingCount, initialIslands = world.Model.IslandCount;
        int initialHistory = ((System.Collections.ICollection)typeof(PlayerActionManager).GetField("UndoStack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(world.Actions)!).Count;
        var createdBuildings = new List<BuildingId>();
        var createdIslands = new List<IslandId>();
        Platform AddPlatform(int chunkX, bool clockwise)
        {
            IslandModel island = world.Model.CreateIsland(world.IoIslandDefinition,
                new GlobalChunkTransform(new GlobalChunkCoordinate(chunkX, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(island.Id);
            GridRotation rotation = clockwise ? GridRotation.RotateCW : GridRotation.NoRotate;
            GlobalTileTransform Global(short x, short y)
            {
                var origin = island.Transform.Position;
                return new IslandTileTransform(new IslandTileCoordinate(x, y, 0), rotation).ToGlobal(in origin);
            }
            var producer = world.Model.CreateBuilding(world.IoFluidProducerDefinition, Global(4, 4), new FluidProducerConfiguration(new FluidFlow()));
            var storage = world.Model.CreateBuilding(world.IoFluidStorageDefinition, Global(clockwise ? (short)4 : (short)5, clockwise ? (short)5 : (short)4), new OfflineFluidStorageConfiguration());
            var signalConfiguration = new ConstantSignalConfiguration();
            if (clockwise) signalConfiguration.Value = IntegerSignal.Get(7);
            var signal = world.Model.CreateBuilding(world.IoSignalProducerDefinition, Global(clockwise ? (short)4 : (short)7, clockwise ? (short)7 : (short)4), signalConfiguration);
            createdBuildings.AddRange(new[] { producer.Id, storage.Id, signal.Id });
            return new Platform(island, producer, storage, signal);
        }
        JObject Snapshot(int islandId) => (JObject)bridge.SendUnscoped("building_io_snapshot", new() {
            ["islandIds"] = islandId.ToString(System.Globalization.CultureInfo.InvariantCulture), ["limit"] = "100"
        })["data"];
        JObject Endpoint(JObject snapshot, BuildingModel building, string medium, string role, int index)
        {
            string key = OfflineBuildingWorld.Number(building.Id) + ":" + medium + ":" + role + ":" + index;
            return ((JArray)snapshot["endpoints"]).OfType<JObject>().Single(endpoint => (string)endpoint["key"] == key);
        }
        void PivotMatches(JObject endpoint, object nativeConnector, IslandModel island, string label)
        {
            var pivot = ((ITileSimulationConnector)nativeConnector).Pivot;
            JObject global = (JObject)endpoint["globalPivot"];
            JObject local = (JObject)endpoint["islandPivot"];
            IslandTilePivot expectedLocal = pivot.ToIsland(island.Transform);
            Require((int)global["x"] == pivot.Position.x && (int)global["y"] == pivot.Position.y && (int)global["z"] == pivot.Position.z &&
                (string)global["direction"] == pivot.Direction.ToString(), label + " uses the native global physical pivot");
            Require((int)local["x"] == expectedLocal.Position.x && (int)local["y"] == expectedLocal.Position.y && (int)local["z"] == expectedLocal.Position.z &&
                (string)local["direction"] == expectedLocal.Direction.ToString(), label + " uses native pivot transformed into island coordinates");
        }

        try
        {
            Platform noRotate = AddPlatform(12, false);
            Platform clockwise = AddPlatform(14, true);
            foreach (Platform platform in new[] { noRotate, clockwise })
            {
                FixtureSimulationRouting.Source producer = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)];
                FixtureSimulationRouting.Source storage = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Storage.Id)];
                FixtureSimulationRouting.Source signal = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Signal.Id)];
                var producerConnectors = (IConnectableSimulation)producer.Localized;
                var storageConnectors = (IConnectableSimulation)storage.Localized;
                var signalConnectors = (IConnectableSimulation)signal.Localized;
                var fluidOutput = (IFluidProviderConnector)producerConnectors.GetConnector(0);
                var fluidInput = (IFluidReceiverConnector)storageConnectors.GetConnector(0);
                var fluidStoredOutput = (IFluidProviderConnector)storageConnectors.GetConnector(1);
                Require(fluidOutput.TryConnect(fluidInput), "native producer connects to native storage for " + platform.Producer.Transform.Rotation);
                Require(ReferenceEquals(fluidOutput.Provider.Next, fluidInput.Receiver), "native fluid handoff stores the exact receiver reference");
                var signalOutput = (ISignalProviderConnector)signalConnectors.GetConnector(0);
                if (platform.Signal.Transform.Rotation == GridRotation.RotateCW)
                    ((ConstantSignalSimulation)signal.Simulation).Update(Ticks.Zero, Ticks.FromMilliSeconds(1000));

                JObject snapshot = Snapshot(OfflineBuildingWorld.Number(platform.Island.Id));
                if ((bool)snapshot["complete"] != true)
                {
                    string path = Path.Combine(output, "native-medium-io-diagnostic-" + platform.Producer.Transform.Rotation + ".json");
                    File.WriteAllText(path, snapshot.ToString());
                    string status = string.Join("; ", ((JArray)snapshot["endpoints"]).OfType<JObject>().Select(endpoint =>
                        endpoint["key"] + ":" + endpoint["connectorMappingStatus"]));
                    throw new InvalidOperationException("known native fluid/signal topology incomplete: " + status + "; " + path);
                }
                Require((bool)snapshot["endpointReadComplete"] && (bool)snapshot["geometryComplete"] && (bool)snapshot["topologyComplete"],
                    "fluid/signal endpoint reads, native geometry and observed topology are separately complete for " + platform.Producer.Transform.Rotation);
                Require((bool)snapshot["valueReadComplete"] == (platform.Signal.Transform.Rotation == GridRotation.RotateCW) && (bool)snapshot["complete"] == true,
                    "signal value availability is reported separately from valid confirmed geometry/topology");

                JObject provider = Endpoint(snapshot, platform.Producer, "fluid", "provider", 0);
                JObject input = Endpoint(snapshot, platform.Storage, "fluid", "receiver", 0);
                JObject storedOutput = Endpoint(snapshot, platform.Storage, "fluid", "provider", 0);
                JObject signalEndpoint = Endpoint(snapshot, platform.Signal, "signal", "provider", 0);
                foreach (JObject endpoint in new[] { provider, input, storedOutput, signalEndpoint })
                    Require(((string)endpoint["connectorMappingStatus"]).StartsWith("confirmed-", StringComparison.Ordinal),
                        "exact native connector reference and pivot confirm " + endpoint["key"]);
                Require((string)provider["valueReadStatus"] == "available-native-demand-or-offer" &&
                    (string)input["valueReadStatus"] == "available-native-demand-or-offer" && (bool)input["containerAvailable"],
                    "fluid producer supply and storage demand/container values remain separately sourced from native simulation APIs");
                Require(((JArray)provider["connectedEndpointKeys"]).Select(value => (string)value).SequenceEqual(new[] { (string)input["key"] }) &&
                    (string)provider["connectionReadStatus"] == "matched-native-receiver", "fluid provider topology points to the exact native storage receiver");
                if (platform.Signal.Transform.Rotation == GridRotation.NoRotate)
                    Require((bool)signalEndpoint["signalValueAvailable"] == false && (string)signalEndpoint["valueReadStatus"] == "null-signal-or-not-emitted; no-emission-witness",
                        "null signal remains an explicit no-value/unknown-emission state, not a fabricated zero or proof of non-emission");
                else
                    Require((bool)signalEndpoint["signalValueAvailable"] == true && (string)signalEndpoint["lastEmittedSignal"] == "7" &&
                        (string)signalEndpoint["valueReadStatus"] == "audited-last-emitted-signal",
                        "native signal Update emits and exposes the configured non-empty integer signal");
                PivotMatches(provider, fluidOutput, platform.Island, "fluid producer output");
                PivotMatches(input, fluidInput, platform.Island, "fluid storage input");
                PivotMatches(storedOutput, fluidStoredOutput, platform.Island, "fluid storage output");
                PivotMatches(signalEndpoint, signalOutput, platform.Island, "constant signal output");
            }

            FixtureSimulationRouting.Source original = world.Routing.Sources[OfflineBuildingWorld.Number(noRotate.Producer.Id)];
            var otherNative = ((ConnectableBuildingSimulation)world.Routing.Sources[OfflineBuildingWorld.Number(clockwise.Producer.Id)].Localized).Building;
            var staleWrapper = new ConnectableBuildingSimulation(otherNative, (Game.Core.Simulation.ISimulation)original.Simulation);
            world.Routing.Sources[OfflineBuildingWorld.Number(noRotate.Producer.Id)] = original with { Localized = staleWrapper };
            JObject stale = Snapshot(OfflineBuildingWorld.Number(noRotate.Island.Id));
            Require((bool)stale["complete"] == false && ((string)Endpoint(stale, noRotate.Producer, "fluid", "provider", 0)["connectorMappingStatus"]).Contains("stale-native-building-instance", StringComparison.Ordinal),
                "same fluid simulation under a different native building state/transform remains stale and unconfirmed");
            world.Routing.Sources[OfflineBuildingWorld.Number(noRotate.Producer.Id)] = original;

            var unknown = DispatchProxy.Create<ILocalizedTileSimulation, LocalizedProxy>();
            ((LocalizedProxy)(object)unknown).Source = original;
            world.Routing.Sources[OfflineBuildingWorld.Number(noRotate.Producer.Id)] = original with { Localized = unknown };
            JObject unknownSnapshot = Snapshot(OfflineBuildingWorld.Number(noRotate.Island.Id));
            Require((bool)unknownSnapshot["complete"] == false && ((string)Endpoint(unknownSnapshot, noRotate.Producer, "fluid", "provider", 0)["connectorMappingStatus"]).Contains("unrecognized", StringComparison.Ordinal),
                "unknown fluid localized wrappers remain unconfirmed");
            world.Routing.Sources[OfflineBuildingWorld.Number(noRotate.Producer.Id)] = original;

            IslandModel fluidBadIsland = world.Model.CreateIsland(world.IoIslandDefinition,
                new GlobalChunkTransform(new GlobalChunkCoordinate(16, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(fluidBadIsland.Id);
            var fluidBadOrigin = fluidBadIsland.Transform.Position;
            var fluidBadTransform = new IslandTileTransform(new IslandTileCoordinate(8, 4, 0), GridRotation.NoRotate).ToGlobal(in fluidBadOrigin);
            var fluidBad = world.Model.CreateBuilding(world.IoFluidBadCountDefinition, fluidBadTransform, new FluidProducerConfiguration(new FluidFlow()));
            createdBuildings.Add(fluidBad.Id);
            JObject fluidCountMismatch = Snapshot(OfflineBuildingWorld.Number(fluidBadIsland.Id));
            Require((bool)fluidCountMismatch["complete"] == false && ((string)Endpoint(fluidCountMismatch, fluidBad, "fluid", "provider", 0)["connectorMappingStatus"]).Contains("count-does-not-match", StringComparison.Ordinal),
                "fluid definition/native endpoint count mismatch is unconfirmed");

            IslandModel signalBadIsland = world.Model.CreateIsland(world.IoIslandDefinition,
                new GlobalChunkTransform(new GlobalChunkCoordinate(18, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(signalBadIsland.Id);
            var signalBadOrigin = signalBadIsland.Transform.Position;
            var signalBadTransform = new IslandTileTransform(new IslandTileCoordinate(8, 4, 0), GridRotation.NoRotate).ToGlobal(in signalBadOrigin);
            var signalBad = world.Model.CreateBuilding(world.IoSignalBadCountDefinition, signalBadTransform, new ConstantSignalConfiguration());
            createdBuildings.Add(signalBad.Id);
            JObject signalCountMismatch = Snapshot(OfflineBuildingWorld.Number(signalBadIsland.Id));
            Require((bool)signalCountMismatch["complete"] == false && ((string)Endpoint(signalCountMismatch, signalBad, "signal", "provider", 0)["connectorMappingStatus"]).Contains("count-does-not-match", StringComparison.Ordinal),
                "signal definition/native endpoint count mismatch is unconfirmed");

            Require(world.Model.BuildingCount == initialBuildings + 8 && world.Model.IslandCount == initialIslands + 4,
                "native medium fixture map contains only the explicit two-rotation, fluid-count and signal-count cases");
        }
        finally
        {
            foreach (BuildingId building in createdBuildings.AsEnumerable().Reverse()) world.Model.DeleteBuilding(in building);
            foreach (IslandId island in createdIslands.AsEnumerable().Reverse()) world.Model.DeleteIsland(in island);
        }
        Require(world.Model.BuildingCount == initialBuildings && world.Model.IslandCount == initialIslands,
            "all native fluid/signal fixture buildings and islands are exactly restored");
        int finalHistory = ((System.Collections.ICollection)typeof(PlayerActionManager).GetField("UndoStack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(world.Actions)!).Count;
        Require(finalHistory == initialHistory, "direct native medium fixtures leave player action history unchanged");
        File.WriteAllText(Path.Combine(output, "native-medium-io-binding-proof.json"), new JObject {
            ["checks"] = checks, ["host"] = "dotnet-raw-native-dlls", ["fixtureGeometry"] = "explicit-headless-custom-build-mask",
            ["liveAcceptanceClaimed"] = false, ["valueReadCompleteness"] = "null-signal-case=false; emitted-integer-signal-case=true"
        }.ToString());
        Console.WriteLine("PASS native fluid/signal I/O binding: " + checks.Count + " assertions; map/history restored; no live claim");
        return new JObject { ["checks"] = checks, ["fluidAndSignalEndpointsPerRotation"] = 4, ["liveAcceptanceClaimed"] = false };
    }
}
