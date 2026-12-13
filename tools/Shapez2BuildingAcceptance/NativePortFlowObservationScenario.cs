using System.Reflection;
using Game.Core.Belts.BeltPath;
using Game.Core.Coordinates;
using Game.Core.Simulation;
using Newtonsoft.Json.Linq;

internal static class NativePortFlowObservationScenario
{
    internal static JObject Verify(NativeBridgeHost bridge, OfflineBuildingWorld world, string output)
    {
        var checks = new JArray();
        void Require(bool condition, string name) { if (!condition) throw new InvalidOperationException("port-flow observer: " + name); checks.Add(name); }
        string islandId = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString();
        JObject boundary;
        try { boundary = bridge.SendUnscoped("port_flow_snapshot", new() { ["islandId"] = islandId })["data"] as JObject; }
        catch {
            try { NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("BuildPortFlowSnapshotJson", BindingFlags.Instance | BindingFlags.NonPublic), bridge.BridgeInstance, world.Session, new Dictionary<string, string> { ["islandId"] = islandId }); }
            catch (Exception diagnostic) { throw new InvalidOperationException("direct port-flow snapshot diagnostic: " + diagnostic, diagnostic); }
            throw;
        }
        int buildingId = AddNativeReceiverBuilding(bridge, world, islandId);
        FastBeltPathLane lane = GetLane(world, buildingId);
        int foreignCalls = 0;
        PostAcceptHookDelegate foreign = (IItemReceiver _, IBeltItem __) => foreignCalls++;
        lane.PostAcceptHook += foreign;
        Delegate[] baseline = lane.PostAcceptHook.GetInvocationList();

        JObject equivalence;
        try { equivalence = bridge.SendUnscoped("platform_equivalence_snapshot", new() { ["ids"] = islandId })["data"] as JObject; }
        catch {
            try { NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("BuildPlatformEquivalenceSnapshotJson", BindingFlags.Instance | BindingFlags.NonPublic), bridge.BridgeInstance, world.Session, new Dictionary<string, string> { ["ids"] = islandId }); }
            catch (Exception diagnostic) { throw new InvalidOperationException("direct platform-equivalence snapshot diagnostic: " + diagnostic, diagnostic); }
            throw;
        }
        JObject runtime = bridge.SendUnscoped("building_runtime_snapshot", new() { ["islandId"] = islandId, ["limit"] = "20" })["data"] as JObject;
        string formattedLane = (string)NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("FormatObservedLaneJson", BindingFlags.Instance | BindingFlags.NonPublic),
            bridge.BridgeInstance, "receiver", 0, lane, world.Model.Simulator.SimulationTime);
        JObject formattedLaneJson = JObject.Parse(formattedLane);
        Require(lane.PostAcceptHook.GetInvocationList().SequenceEqual(baseline), "read-only port, equivalence and runtime snapshots attach no hook");
        JObject equivalenceSummary = (JObject)equivalence["items"][0]["summary"];
        Require(equivalenceSummary["acceptedTotal"]?.Type == JTokenType.Null && (string)equivalenceSummary["acceptedCountStatus"] == "observer-not-active" && equivalenceSummary["acceptedShapes"]?.Type == JTokenType.Null,
            "unobserved equivalence counters and shape counts are explicitly unavailable");
        JArray runtimeHooks = (JArray)runtime["buildings"][0]["lanes"][0]["hooks"];
        JObject runtimePostAccept = runtimeHooks.Single(hook => (string)hook["name"] == "PostAcceptHook") as JObject;
        Require((int)runtimePostAccept["listenerCount"] == baseline.Length, "runtime lane formatting reports the existing foreign hook without attaching bridge callbacks");
        Require(formattedLaneJson["acceptedTotal"]?.Type == JTokenType.Null && (string)formattedLaneJson["countStatus"] == "observer-not-active" && formattedLaneJson["acceptedShapes"]?.Type == JTokenType.Null,
            "port-flow lane formatter reports unobserved counters as unavailable without attaching");
        Require(boundary != null, "port-flow snapshot remains available without observer ownership");

        string token = Guid.NewGuid().ToString("N");
        JObject started = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = token, ["islandIds"] = islandId, ["durationMs"] = "120000", ["allowWrite"] = "true" })["data"] as JObject;
        Require((string)started["state"] == "active" && (int)started["attachedReceiverCount"] == 1 && (int)started["attachedHookCount"] == 1, "explicit start attaches once to exact native receiver");
        Delegate[] attached = lane.PostAcceptHook.GetInvocationList();
        bridge.SendUnscoped("port_flow_snapshot", new() { ["islandId"] = islandId });
        bridge.SendUnscoped("platform_equivalence_snapshot", new() { ["ids"] = islandId });
        bridge.SendUnscoped("building_runtime_snapshot", new() { ["islandId"] = islandId, ["limit"] = "20" });
        Delegate[] afterSnapshots = lane.PostAcceptHook.GetInvocationList();
        JObject statusAfterSnapshots = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = token })["data"] as JObject;
        Require(afterSnapshots.SequenceEqual(attached) && (string)statusAfterSnapshots["state"] == "active", "repeated snapshots do not detach or duplicate observer callback; endReason=" + statusAfterSnapshots["endReason"] + "; attached=" + string.Join("|", attached.Select(value => value.Method.Name + "@" + value.Target?.GetType().Name)) + "; current=" + string.Join("|", afterSnapshots.Select(value => value.Method.Name + "@" + value.Target?.GetType().Name)));
        JObject activeSummary = ReadLaneEquivalenceSummary(bridge, world, lane);
        Require((long)activeSummary["acceptedTotal"] == 0 && activeSummary["acceptedPerSimulationSecond"]?.Type == JTokenType.Null && (string)activeSummary["acceptedPerSimulationSecondStatus"] == "native-simulation-time-not-advanced",
            "active observer aggregates real zero counts while keeping the unadvanced native-clock rate unavailable");
        lane.HandOverItem(world.Decode("CrRgSbWy"), Ticks.Zero);
        JObject observed = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = token })["data"] as JObject;
        Require((long)observed["receivers"][0]["acceptedTotal"] == 1 && foreignCalls == 1 && lane.ItemCount == 1, "passive callback records one native handoff and preserves native lane behavior");
        bridge.SendUnscoped("platform_equivalence_snapshot", new() { ["ids"] = islandId });
        JObject observedSummary = ReadLaneEquivalenceSummary(bridge, world, lane);
        Require((long)observedSummary["acceptedTotal"] == 1 && ((JObject)observedSummary["acceptedShapes"]).Count == 1,
            "equivalence counters aggregate actual passive receiver observations");
        string formattedObservedLane = (string)NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("FormatObservedLaneJson", BindingFlags.Instance | BindingFlags.NonPublic),
            bridge.BridgeInstance, "receiver", 0, lane, world.Model.Simulator.SimulationTime);
        JObject observedLaneJson = JObject.Parse(formattedObservedLane);
        Require(observedLaneJson["acceptedPerSimulationSecond"]?.Type == JTokenType.Null && (string)observedLaneJson["acceptedPerSimulationSecondStatus"] == "native-simulation-time-not-advanced",
            "simulation rate remains unavailable until the native simulation clock advances");
        Require((bool)observed["foreignHooksPreserved"], "foreign hook remains present while observer is attached");
        JObject stopped = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "stop", ["token"] = token, ["allowWrite"] = "true" })["data"] as JObject;
        Require((string)stopped["state"] == "stopped" && lane.PostAcceptHook.GetInvocationList().SequenceEqual(baseline), "stop removes only observer delegate and preserves exact foreign delegate");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "stop", ["token"] = token, ["allowWrite"] = "true" });
        Require(lane.PostAcceptHook.GetInvocationList().SequenceEqual(baseline), "repeated stop is idempotent");
        JObject reusedToken = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = token, ["islandIds"] = islandId, ["allowWrite"] = "true" }, expectedSuccess: false);
        Require(((string)reusedToken["message"]).Contains("token-already-used", StringComparison.Ordinal), "stopped observer token cannot be reused to authorize a later run");

        string expiryToken = Guid.NewGuid().ToString("N");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = expiryToken, ["islandIds"] = islandId, ["durationMs"] = "1000", ["allowWrite"] = "true" });
        Thread.Sleep(1100);
        JObject expired = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = expiryToken })["data"] as JObject;
        Require((string)expired["state"] == "expired" && lane.PostAcceptHook.GetInvocationList().SequenceEqual(baseline), "duration expiry detaches observer callbacks");

        string mutationToken = Guid.NewGuid().ToString("N");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = mutationToken, ["islandIds"] = islandId, ["allowWrite"] = "true" });
        JObject config = bridge.Send("building_configuration", new() { ["buildingId"] = buildingId.ToString() })["data"] as JObject;
        bridge.Send("edit_building", new() { ["action"] = "delete", ["buildingId"] = buildingId.ToString(), ["expectedEditToken"] = (string)config["building"]["editToken"], ["confirmEdit"] = "true", ["allowWrite"] = "true" });
        Require(lane.PostAcceptHook.GetInvocationList().SequenceEqual(baseline), "native building deletion releases observer before removing simulation");
        bridge.Send("undo_player_action", new() { ["allowWrite"] = "true" });
        bridge.Send("undo_player_action", new() { ["allowWrite"] = "true" });
        Require(world.Model.BuildingCount == 0, "observer scenario restores its native fixture building through two native undos");

        int replacedBuildingId = AddNativeReceiverBuilding(bridge, world, islandId);
        FastBeltPathLane replacedLane = GetLane(world, replacedBuildingId);
        int replacementForeignCalls = 0;
        PostAcceptHookDelegate replacementForeign = (IItemReceiver _, IBeltItem __) => replacementForeignCalls++;
        replacedLane.PostAcceptHook += replacementForeign;
        Delegate[] replacementBaseline = replacedLane.PostAcceptHook.GetInvocationList();
        string replacementToken = Guid.NewGuid().ToString("N");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = replacementToken, ["islandIds"] = islandId, ["allowWrite"] = "true" });
        FastBeltPathLane newLane = ReplaceSimulation(world, replacedBuildingId);
        JObject replacementStatus = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = replacementToken })["data"] as JObject;
        Require((string)replacementStatus["endReason"] == "simulation-membership-changed" && replacedLane.PostAcceptHook.GetInvocationList().SequenceEqual(replacementBaseline) && newLane.PostAcceptHook == null,
            "simulation identity replacement ends the run and detaches only the previous native receiver");
        DeleteAndUndo(bridge, world, replacedBuildingId);

        int islandCleanupBuildingId = AddNativeReceiverBuilding(bridge, world, islandId);
        FastBeltPathLane islandCleanupLane = GetLane(world, islandCleanupBuildingId);
        PostAcceptHookDelegate islandForeign = (IItemReceiver _, IBeltItem __) => { };
        islandCleanupLane.PostAcceptHook += islandForeign;
        Delegate[] islandBaseline = islandCleanupLane.PostAcceptHook.GetInvocationList();
        string islandToken = Guid.NewGuid().ToString("N");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = islandToken, ["islandIds"] = islandId, ["allowWrite"] = "true" });
        NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("EndPortFlowObservationForIslands", BindingFlags.Instance | BindingFlags.NonPublic),
            bridge.BridgeInstance, world.Session, new[] { (uint)OfflineBuildingWorld.Number(world.FirstIsland.Id) }, "island-deletion");
        JObject islandStatus = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = islandToken })["data"] as JObject;
        Require((string)islandStatus["endReason"] == "island-deletion" && islandCleanupLane.PostAcceptHook.GetInvocationList().SequenceEqual(islandBaseline),
            "island deletion lifecycle releases all observer callbacks for the exact island scope");

        string sessionToken = Guid.NewGuid().ToString("N");
        bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = sessionToken, ["islandIds"] = islandId, ["allowWrite"] = "true" });
        bridge.BridgeInstance.GetType().GetField("lastPortFlowObservationSweepUnixMs", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bridge.BridgeInstance, 0L);
        NativeBridgeHost.Invoke(bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!.GetMethod("TickPortFlowObservation", BindingFlags.Instance | BindingFlags.NonPublic), bridge.BridgeInstance, (object)null);
        JObject sessionStatus = bridge.SendUnscoped("port_flow_observation", new() { ["action"] = "status", ["token"] = sessionToken })["data"] as JObject;
        Require((string)sessionStatus["endReason"] == "session-changed" && islandCleanupLane.PostAcceptHook.GetInvocationList().SequenceEqual(islandBaseline),
            "session switch releases receiver delegates using the ordinary prune tick");
        DeleteAndUndo(bridge, world, islandCleanupBuildingId);

        int disposeBuildingId = AddNativeReceiverBuilding(bridge, world, islandId);
        FastBeltPathLane disposeLane = GetLane(world, disposeBuildingId);
        PostAcceptHookDelegate disposeForeign = (IItemReceiver _, IBeltItem __) => { };
        disposeLane.PostAcceptHook += disposeForeign;
        Delegate[] disposeBaseline = disposeLane.PostAcceptHook.GetInvocationList();
        using (var disposeHost = new NativeBridgeHost(world, Path.Combine(output, "dispose-observer"), bridge.Assembly.Location, beginAcceptanceScope: false)) {
            string disposeToken = Guid.NewGuid().ToString("N");
            disposeHost.SendUnscoped("port_flow_observation", new() { ["action"] = "start", ["token"] = disposeToken, ["islandIds"] = islandId, ["allowWrite"] = "true" });
        }
        Require(disposeLane.PostAcceptHook.GetInvocationList().SequenceEqual(disposeBaseline), "bridge Dispose removes observer delegates and leaves foreign hooks intact");
        DeleteAndUndo(bridge, world, disposeBuildingId);

        return new JObject { ["scenario"] = "native-port-flow-observation-v1", ["checks"] = checks, ["nativeCallback"] = "FastBeltPathLane.PostAcceptHook" };
    }

    private static void DeleteAndUndo(NativeBridgeHost bridge, OfflineBuildingWorld world, int buildingId)
    {
        JObject config = bridge.Send("building_configuration", new() { ["buildingId"] = buildingId.ToString() })["data"] as JObject;
        bridge.Send("edit_building", new() { ["action"] = "delete", ["buildingId"] = buildingId.ToString(), ["expectedEditToken"] = (string)config["building"]["editToken"], ["confirmEdit"] = "true", ["allowWrite"] = "true" });
        bridge.Send("undo_player_action", new() { ["allowWrite"] = "true" });
        bridge.Send("undo_player_action", new() { ["allowWrite"] = "true" });
        if (world.Model.BuildingCount != 0) throw new InvalidOperationException("native port-flow fixture layout was not restored");
    }

    private static int AddNativeReceiverBuilding(NativeBridgeHost bridge, OfflineBuildingWorld world, string islandId)
    {
        JObject added = bridge.Send("edit_building", new() {
            ["action"] = "add", ["islandId"] = islandId, ["definition"] = world.SourceDefinition.Id.ToString(),
            ["x"] = AcceptanceFixtureGeometry.FirstSourceX.ToString(), ["y"] = AcceptanceFixtureGeometry.FirstSourceY.ToString(), ["z"] = "0",
            ["confirmEdit"] = "true", ["allowWrite"] = "true"
        })["data"] as JObject;
        int id = (int)added["after"]["buildingId"];
        BuildingModel building = world.Model.Islands.SelectMany(island => island.Buildings).Single(candidate => OfflineBuildingWorld.Number(candidate.Id) == id);
        var rate = (StepRate)Activator.CreateInstance(typeof(StepRate), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { 37800 }, null);
        var simulation = new BeltPortTransferSimulation(new BeltPortSenderTransferSimulationState(), new BeltSpeed { StepsPerTick = rate });
        world.Routing.Sources[id] = new FixtureSimulationRouting.Source(building, simulation, null);
        return id;
    }

    private static FastBeltPathLane GetLane(OfflineBuildingWorld world, int buildingId)
        => ((BeltPortTransferSimulation)world.Routing.Sources[buildingId].Simulation).JumpLane;

    private static JObject ReadLaneEquivalenceSummary(NativeBridgeHost bridge, OfflineBuildingWorld world, FastBeltPathLane lane)
    {
        Type bridgeType = bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge")!;
        Type summaryType = bridgeType.GetNestedType("PlatformEquivalenceSummary", BindingFlags.NonPublic)!;
        object summary = Activator.CreateInstance(summaryType, nonPublic: true);
        NativeBridgeHost.Invoke(bridgeType.GetMethod("AddItemLaneEquivalenceSummary", BindingFlags.Instance | BindingFlags.NonPublic), bridge.BridgeInstance,
            world.Model.Simulator, lane, world.Model.Simulator.SimulationTime, summary);
        return JObject.Parse((string)summaryType.GetMethod("ToJson")!.Invoke(summary, Array.Empty<object>()));
    }

    private static FastBeltPathLane ReplaceSimulation(OfflineBuildingWorld world, int buildingId)
    {
        BuildingModel building = world.Model.Islands.SelectMany(island => island.Buildings).Single(candidate => OfflineBuildingWorld.Number(candidate.Id) == buildingId);
        var rate = (StepRate)Activator.CreateInstance(typeof(StepRate), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { 37800 }, null);
        var simulation = new BeltPortTransferSimulation(new BeltPortSenderTransferSimulationState(), new BeltSpeed { StepsPerTick = rate });
        world.Routing.Sources[buildingId] = new FixtureSimulationRouting.Source(building, simulation, null);
        return simulation.JumpLane;
    }
}
