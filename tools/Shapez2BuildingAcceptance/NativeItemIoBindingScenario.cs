using System.Reflection;
using Game.Content.BuildingPath.Simulation;
using Game.Content.BuildingPath;
using Game.Content.Features;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Newtonsoft.Json.Linq;

internal static class NativeItemIoBindingScenario
{
    private sealed record Platform(IslandModel Island, BuildingModel Producer, BuildingModel Belt, BuildingModel Trash);
    private sealed record DelegateSlot(object Instance, FieldInfo Field, Delegate Value);

    internal static JObject Verify(NativeBridgeHost bridge, OfflineBuildingWorld world, string output)
    {
        var checks = new JArray();
        void Require(bool pass, string message) { if (!pass) throw new InvalidOperationException("native item I/O binding: " + message); checks.Add(message); }
        int initialBuildings = world.Model.BuildingCount, initialIslands = world.Model.IslandCount;
        int initialHistory = ((System.Collections.ICollection)typeof(PlayerActionManager).GetField("UndoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world.Actions)!).Count;
        var createdBuildings = new List<BuildingId>();
        var createdIslands = new List<IslandId>();
        Platform AddPlatform(int chunkX, bool clockwise)
        {
            var island = world.Model.CreateIsland(world.IoIslandDefinition, new GlobalChunkTransform(new GlobalChunkCoordinate(chunkX, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(island.Id);
            short sx = 4, sy = 4, bx = clockwise ? (short)4 : (short)5, by = clockwise ? (short)5 : (short)4, tx = clockwise ? (short)4 : (short)6, ty = clockwise ? (short)6 : (short)4;
            GridRotation rotation = clockwise ? GridRotation.RotateCW : GridRotation.NoRotate;
            GlobalTileTransform Global(short x, short y) { var origin = island.Transform.Position; return new IslandTileTransform(new IslandTileCoordinate(x, y, 0), rotation).ToGlobal(in origin); }
            var producer = world.Model.CreateBuilding(world.IoProducerDefinition, Global(sx, sy), new ItemProducerConfiguration()); createdBuildings.Add(producer.Id);
            var belt = world.Model.CreateBuilding(world.IoBeltDefinition, Global(bx, by), new LabelConfiguration()); createdBuildings.Add(belt.Id);
            var trash = world.Model.CreateBuilding(world.IoTrashDefinition, Global(tx, ty), new LabelConfiguration()); createdBuildings.Add(trash.Id);
            return new Platform(island, producer, belt, trash);
        }
        JObject Snapshot(string ids) => (JObject)bridge.SendUnscoped("building_io_snapshot", new() { ["islandIds"] = ids, ["limit"] = "50" })["data"];
        JObject Binding(JObject data, int buildingId, string role, int simulationIndex) => ((JArray)data["buildings"]).OfType<JObject>()
            .Single(row => (int)row["buildingId"] == buildingId)[role == "receiver" ? "receiverBindings" : "providerBindings"].OfType<JObject>()
            .Single(row => (string)row["role"] == role && (int)row["simulationIndex"] == simulationIndex);
        void PivotMatches(JObject binding, object connector, string label)
        {
            var pivot = ((ITileSimulationConnector)connector).Pivot;
            JObject observed = (JObject)binding["globalPivot"];
            Require((int)observed["x"] == pivot.Position.x && (int)observed["y"] == pivot.Position.y && (int)observed["z"] == pivot.Position.z &&
                    (string)observed["direction"] == pivot.Direction.ToString(), label + " reports native physical pivot");
        }
        List<DelegateSlot> CaptureHooks(IEnumerable<object> lanes)
        {
            var result = new List<DelegateSlot>();
            foreach (object lane in lanes.Distinct(ReferenceEqualityComparer.Instance))
                for (Type type = lane.GetType(); type != null; type = type.BaseType)
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (typeof(Delegate).IsAssignableFrom(field.FieldType) && field.GetValue(lane) is Delegate callback) result.Add(new DelegateSlot(lane, field, callback));
            return result;
        }
        bool SameHooks(List<DelegateSlot> before, List<DelegateSlot> after) => before.Count == after.Count && before.Zip(after).All(pair =>
            ReferenceEquals(pair.First.Instance, pair.Second.Instance) && pair.First.Field == pair.Second.Field && ReferenceEquals(pair.First.Value, pair.Second.Value));

        try {
            Platform noRotate = AddPlatform(4, clockwise: false);
            Platform cw = AddPlatform(6, clockwise: true);
            foreach (Platform platform in new[] { noRotate, cw }) {
                var producer = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)];
                var beltSource = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Belt.Id)];
                var trash = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Trash.Id)];
                var producerConnectors = (IConnectableSimulation)producer.Localized;
                var beltConnectors = (IConnectableSimulation)beltSource.Localized;
                var trashConnectors = (IConnectableSimulation)trash.Localized;
                var sourceOutput = (IItemProviderConnector)producerConnectors.GetConnector(0);
                var beltInput = (IItemReceiverConnector)beltConnectors.GetConnector(0);
                var beltOutput = (IItemProviderConnector)beltConnectors.GetConnector(1);
                var trashInput = (IItemReceiverConnector)trashConnectors.GetConnector(0);
                Require(sourceOutput.TryConnect(beltInput), "native producer connects to single belt path: " + platform.Island.Id);
                Require(beltOutput.TryConnect(trashInput), "native belt path connects to Trash receiver: " + platform.Island.Id);
                Require(ReferenceEquals(sourceOutput.Provider.NextLane, beltInput.Receiver) && ReferenceEquals(beltOutput.Provider.NextLane, trashInput.Receiver), "native handoff reference graph is producer to belt to Trash");
                var trashSim = (IItemSimulation)trash.Simulation;
                object[] lanes = { sourceOutput.Provider, beltInput.Receiver, beltOutput.Provider, trashSim.GetItemReceiver(0), trashSim.GetItemReceiver(1), trashSim.GetItemReceiver(2), trashSim.GetItemReceiver(3) };
                List<DelegateSlot> hooksBefore = CaptureHooks(lanes);
                Require(hooksBefore.Count >= 4, "fixture exposes native Trash acceptance hook delegates before snapshot");

                JObject snapshot = Snapshot(OfflineBuildingWorld.Number(platform.Island.Id).ToString());
                if ((bool)snapshot["complete"] != true) {
                    string diagnostic = string.Join("; ", ((JArray)snapshot["buildings"]).OfType<JObject>().SelectMany(row =>
                        ((JArray)row["receiverBindings"]).Concat((JArray)row["providerBindings"]).OfType<JObject>()
                            .Select(binding => row["definition"] + "/" + binding["role"] + ":" + binding["connectorMappingStatus"])));
                    string path = Path.Combine(output, "native-item-io-diagnostic.json"); File.WriteAllText(path, snapshot.ToString());
                    MethodInfo checker = bridge.Assembly.GetType("Shapez2AutomationBridge.NativeConnectorAuthority")!.GetMethod("IsAuditedConveyorWrapper", BindingFlags.Static | BindingFlags.NonPublic)!;
                    object wrapper = world.Routing.Sources[OfflineBuildingWorld.Number(platform.Belt.Id)].Localized;
                    bool contract = (bool)NativeBridgeHost.Invoke(checker, null, wrapper.GetType());
                    Type authority = bridge.Assembly.GetType("Shapez2AutomationBridge.NativeConnectorAuthority")!;
                    MethodInfo verify = authority.GetMethod("VerifyType", BindingFlags.Static | BindingFlags.NonPublic)!;
                    bool wrapperIdentity = (bool)NativeBridgeHost.Invoke(verify, null, typeof(ConnectableConveyorSimulation), "Game.Content.BuildingPath.Simulation.ConnectableConveyorSimulation");
                    Type genericPath = typeof(ConnectablePathSimulation<,,>).MakeGenericType(typeof(ConveyorPathSimulation), typeof(BuildingItemInput), typeof(BuildingItemOutput));
                    bool baseIdentity = (bool)NativeBridgeHost.Invoke(verify, null, genericPath, "Game.Content.BuildingPath.ConnectablePathSimulation");
                    bool receiverIdentity = (bool)NativeBridgeHost.Invoke(verify, null, typeof(ItemReceiverConnector), "ItemReceiverConnector");
                    bool providerIdentity = (bool)NativeBridgeHost.Invoke(verify, null, typeof(ItemProviderConnector), "ItemProviderConnector");
                    throw new InvalidOperationException("native item I/O binding: known topology incomplete for " + platform.Belt.Transform.Rotation + ": " + diagnostic + "; contract=" + contract + "; wrapper=" + wrapperIdentity + "; base=" + baseIdentity + "; receiver=" + receiverIdentity + "; provider=" + providerIdentity + "; snapshot=" + path);
                }
                Require(true, "known localized native topology is completely mapped for rotation " + platform.Belt.Transform.Rotation);
                JArray endpoints = (JArray)snapshot["endpoints"];
                Require(endpoints.Count == 7 && endpoints.All(item => ((string)item["connectorMappingStatus"]).StartsWith("confirmed-", StringComparison.Ordinal)), "seven native item endpoints have confirmed bindings for rotation " + platform.Belt.Transform.Rotation);
                Require(endpoints.Count(item => (string)item["role"] == "receiver") == 5 && endpoints.Count(item => (string)item["role"] == "provider") == 2, "receiver/provider endpoint roles match producer, path and Trash");
                PivotMatches(Binding(snapshot, OfflineBuildingWorld.Number(platform.Producer.Id), "provider", 0), producerConnectors.GetConnector(0), "producer output");
                PivotMatches(Binding(snapshot, OfflineBuildingWorld.Number(platform.Belt.Id), "receiver", 0), beltConnectors.GetConnector(0), "belt input");
                PivotMatches(Binding(snapshot, OfflineBuildingWorld.Number(platform.Belt.Id), "provider", 0), beltConnectors.GetConnector(1), "belt output");
                for (int index = 0; index < 4; index++) PivotMatches(Binding(snapshot, OfflineBuildingWorld.Number(platform.Trash.Id), "receiver", index), trashConnectors.GetConnector(index), "Trash receiver " + index);
                string beltReceiverKey = OfflineBuildingWorld.Number(platform.Belt.Id) + ":item:receiver:0";
                string trashReceiverKey = OfflineBuildingWorld.Number(platform.Trash.Id) + ":item:receiver:0";
                JObject sourceEndpoint = endpoints.OfType<JObject>().Single(item => (string)item["key"] == OfflineBuildingWorld.Number(platform.Producer.Id) + ":item:provider:0");
                JObject beltEndpoint = endpoints.OfType<JObject>().Single(item => (string)item["key"] == OfflineBuildingWorld.Number(platform.Belt.Id) + ":item:provider:0");
                Require(((JArray)sourceEndpoint["connectedEndpointKeys"]).Select(item => (string)item).SequenceEqual(new[] { beltReceiverKey }), "producer connection points only to the native belt receiver");
                Require(((JArray)beltEndpoint["connectedEndpointKeys"]).Select(item => (string)item).SequenceEqual(new[] { trashReceiverKey }), "belt connection points only to the native Trash receiver, not its shared receiver alias");
                Require(SameHooks(hooksBefore, CaptureHooks(lanes)), "read-only building I/O snapshot leaves all native lane hook delegates unchanged");

                if (!platform.Equals(noRotate)) continue;
                var originalProducer = producer;
                var otherProducer = world.Routing.Sources[OfflineBuildingWorld.Number(cw.Producer.Id)];
                var wrongNativeBuilding = ((ConnectableBuildingSimulation)otherProducer.Localized).Building;
                var wrongWrapper = new ConnectableBuildingSimulation(wrongNativeBuilding, (ISimulation)producer.Simulation);
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)] = producer with { Localized = wrongWrapper };
                JObject stale = Snapshot(OfflineBuildingWorld.Number(platform.Island.Id).ToString());
                Require((bool)stale["complete"] == false && ((string)Binding(stale, OfflineBuildingWorld.Number(platform.Producer.Id), "provider", 0)["connectorMappingStatus"]).Contains("stale-native-building-instance", StringComparison.Ordinal), "stale native building identity remains unconfirmed");
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)] = originalProducer;

                var unknownProxy = DispatchProxy.Create<ILocalizedTileSimulation, LocalizedProxy>();
                ((LocalizedProxy)(object)unknownProxy).Source = producer;
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)] = producer with { Localized = unknownProxy };
                JObject unknown = Snapshot(OfflineBuildingWorld.Number(platform.Island.Id).ToString());
                Require((bool)unknown["complete"] == false && ((string)Binding(unknown, OfflineBuildingWorld.Number(platform.Producer.Id), "provider", 0)["connectorMappingStatus"]).Contains("unrecognized", StringComparison.Ordinal), "unknown localized simulation wrapper remains unconfirmed");
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Producer.Id)] = originalProducer;

                object beltWrapper = beltSource.Localized;
                var pathWrapper = (ConnectableConveyorSimulation)beltWrapper;
                var ambiguousPath = new ConnectableConveyorSimulation(new List<BuildingInstance> { pathWrapper.Buildings[0], pathWrapper.Buildings[0] }, (ConveyorPathSimulation)beltSource.Simulation);
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Belt.Id)] = beltSource with { Localized = ambiguousPath };
                JObject ambiguous = Snapshot(OfflineBuildingWorld.Number(platform.Island.Id).ToString());
                Require((bool)ambiguous["complete"] == false && ((string)Binding(ambiguous, OfflineBuildingWorld.Number(platform.Belt.Id), "receiver", 0)["connectorMappingStatus"]).Contains("not-uniquely-present", StringComparison.Ordinal), "ambiguous path membership remains unconfirmed");
                world.Routing.Sources[OfflineBuildingWorld.Number(platform.Belt.Id)] = beltSource;
            }

            IslandModel pathIsland = world.Model.CreateIsland(world.IoIslandDefinition, new GlobalChunkTransform(new GlobalChunkCoordinate(8, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(pathIsland.Id);
            var pathOrigin = pathIsland.Transform.Position;
            GlobalTileTransform PathTile(short x) => new IslandTileTransform(new IslandTileCoordinate(x, 4, 0), GridRotation.NoRotate).ToGlobal(in pathOrigin);
            var pathBuildingA = world.Model.CreateBuilding(world.IoBeltDefinition, PathTile(4), new LabelConfiguration()); createdBuildings.Add(pathBuildingA.Id);
            var pathBuildingB = world.Model.CreateBuilding(world.IoBeltDefinition, PathTile(5), new LabelConfiguration()); createdBuildings.Add(pathBuildingB.Id);
            var sourceA = world.Routing.Sources[OfflineBuildingWorld.Number(pathBuildingA.Id)];
            var sourceB = world.Routing.Sources[OfflineBuildingWorld.Number(pathBuildingB.Id)];
            var nativeA = ((ConnectableConveyorSimulation)sourceA.Localized).Buildings[0];
            var nativeB = ((ConnectableConveyorSimulation)sourceB.Localized).Buildings[0];
            var sharedPath = (ConveyorPathSimulation)sourceA.Simulation;
            var localizedPath = new ConnectableConveyorSimulation(new List<BuildingInstance> { nativeA, nativeB }, sharedPath);
            world.Routing.Sources[OfflineBuildingWorld.Number(pathBuildingA.Id)] = sourceA with { Simulation = sharedPath, Localized = localizedPath };
            world.Routing.Sources[OfflineBuildingWorld.Number(pathBuildingB.Id)] = sourceB with { Simulation = sharedPath, Localized = localizedPath };
            JObject interior = Snapshot(OfflineBuildingWorld.Number(pathIsland.Id).ToString());
            Require((bool)interior["complete"] == false && ((string)Binding(interior, OfflineBuildingWorld.Number(pathBuildingA.Id), "provider", 0)["connectorMappingStatus"]).Contains("path-interior-building-endpoint-not-exposed", StringComparison.Ordinal) &&
                    ((string)Binding(interior, OfflineBuildingWorld.Number(pathBuildingB.Id), "receiver", 0)["connectorMappingStatus"]).Contains("path-interior-building-endpoint-not-exposed", StringComparison.Ordinal),
                "collapsed native path endpoints are not attributed to interior belt buildings");

            IslandModel badIsland = world.Model.CreateIsland(world.IoIslandDefinition, new GlobalChunkTransform(new GlobalChunkCoordinate(10, 0, 0), GridRotation.NoRotate), null);
            createdIslands.Add(badIsland.Id);
            var badTransform = new IslandTileTransform(new IslandTileCoordinate(8, 4, 0), GridRotation.NoRotate);
            var badOrigin = badIsland.Transform.Position;
            var badBuilding = world.Model.CreateBuilding(world.IoBadCountDefinition, badTransform.ToGlobal(in badOrigin), new ItemProducerConfiguration());
            createdBuildings.Add(badBuilding.Id);
            JObject badCount = Snapshot(OfflineBuildingWorld.Number(badIsland.Id).ToString());
            Require((bool)badCount["complete"] == false && ((string)Binding(badCount, OfflineBuildingWorld.Number(badBuilding.Id), "provider", 0)["connectorMappingStatus"]).Contains("endpoint-count-does-not-match", StringComparison.Ordinal), "native receiver/provider count mismatch remains unconfirmed");

            Require(world.Model.BuildingCount == initialBuildings + 9 && world.Model.IslandCount == initialIslands + 4, "test fixtures exist only in isolated native fixture maps");
        }
        finally {
            foreach (BuildingId building in createdBuildings.AsEnumerable().Reverse()) world.Model.DeleteBuilding(in building);
            foreach (IslandId island in createdIslands.AsEnumerable().Reverse()) world.Model.DeleteIsland(in island);
        }
        Require(world.Model.BuildingCount == initialBuildings && world.Model.IslandCount == initialIslands, "native fixture buildings and islands are exactly restored");
        int finalHistory = ((System.Collections.ICollection)typeof(PlayerActionManager).GetField("UndoStack", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world.Actions)!).Count;
        Require(finalHistory == initialHistory, "direct native fixture topology changes leave player history unchanged");
        File.WriteAllText(Path.Combine(output, "native-item-io-binding-proof.json"), new JObject { ["checks"] = checks, ["host"] = "dotnet-raw-native-dlls", ["snapshotReadOnly"] = true, ["liveAcceptanceClaimed"] = false }.ToString());
        Console.WriteLine("PASS native item I/O binding: " + checks.Count + " assertions; offline fixture map/history restored");
        return new JObject { ["checks"] = checks, ["completeNativeEndpointCountPerRotation"] = 7, ["liveAcceptanceClaimed"] = false };
    }
}
