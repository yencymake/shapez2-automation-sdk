using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Core.Simulation;
using Game.Core.Map.Simulation;
using Game.Content.Features.Fluids;
using Game.Content.Features.Signals.Simulation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string BuildingIoSnapshot(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        FinalizeBuildingEdit(session);
        uint[] ids = IslandBatchContract.Parse(GetString(command, "islandIds", ""));
        int limit = GetInt(command, "limit", RuntimeBuildingSnapshotDefaultLimit);
        if (limit < 1 || limit > RuntimeBuildingSnapshotMaximumLimit) throw new ArgumentException("io-limit-must-be-1-to-2000");
        var observations = new List<RuntimeBuildingObservation>();
        foreach (uint value in ids) {
            if (!session.MapModel.TryGetIsland(new IslandId(value), out IslandModel island)) throw new ArgumentException("island-not-found:" + value);
            foreach (BuildingModel building in island.Buildings.OrderBy(b => b.Id.Id)) {
                if (observations.Count >= limit) throw new ArgumentException("io-building-limit-exceeded; narrow-explicit-island-group");
                observations.Add(CaptureRuntimeBuildingObservation(session.MapModel.Simulator, island, building));
            }
        }
        var laneIds = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        string LaneId(object lane) {
            if (lane == null) return null;
            if (!laneIds.TryGetValue(lane, out string key)) { key = "lane-" + laneIds.Count.ToString(CultureInfo.InvariantCulture); laneIds.Add(lane, key); }
            return key;
        }
        var lanes = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var observation in observations) foreach (var lane in observation.Lanes) { lanes.Add(lane); LaneId(lane); }
        var buildings = new JArray();
        var endpoints = new JArray();
        var receiverByLane = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var signalReceivers = new Dictionary<object, List<string>>(ReferenceEqualityComparer.Instance);
        var signalConnections = new List<Tuple<JObject, object>>();
        var fluidReceivers = new Dictionary<object, List<string>>(ReferenceEqualityComparer.Instance);
        var fluidConnections = new List<Tuple<JObject, object>>();
        bool readComplete = true, topologyComplete = true;
        foreach (var observation in observations) {
            JObject row = JObject.Parse(FormatRuntimeBuildingObservation(observation, LaneId, laneIds, lanes));
            buildings.Add(row);
            object nativeSimulation = observation.LocalizedSimulation?.Simulation;
            bool recognizedMedium = nativeSimulation is IItemSimulation || nativeSimulation is IFluidSimulation || nativeSimulation is ISignalSimulation;
            if (((JArray)row["errors"]).Count != 0 || (!recognizedMedium && observation.Building.Definition.ConnectorData.AllBuildingConnectors.Length != 0)) readComplete = false;
            foreach (string bindings in new[] { "receiverBindings", "providerBindings" }) foreach (JObject binding in (JArray)row[bindings]) {
                JObject endpoint = (JObject)binding.DeepClone();
                string key = row["buildingId"] + ":item:" + binding["role"] + ":" + binding["simulationIndex"];
                endpoint["key"] = key; endpoint["medium"] = "item";
                endpoint["buildingId"] = row["buildingId"]; endpoint["islandId"] = row["islandId"];
                endpoint["definition"] = row["definition"];
                endpoint["physicalObservation"] = new JObject { ["buildingId"] = row["buildingId"], ["islandId"] = row["islandId"], ["globalPivot"] = binding["globalPivot"]?.DeepClone(), ["islandPivot"] = binding["islandPivot"]?.DeepClone() };
                if ((string)binding["endpointReadStatus"] != "available" || string.IsNullOrEmpty((string)binding["endpointType"])) readComplete = false;
                string laneId = (string)binding["runtimeLaneId"];
                if (laneId != null && (string)binding["role"] == "receiver" && ((string)binding["connectorMappingStatus"] ?? "").StartsWith("confirmed-", StringComparison.Ordinal)) {
                    if (!receiverByLane.TryGetValue(laneId, out var keys)) receiverByLane[laneId] = keys = new List<string>();
                    keys.Add(key);
                }
                if (laneId != null) endpoint["runtime"] = ((JArray)row["lanes"]).OfType<JObject>().FirstOrDefault(lane => (string)lane["runtimeLaneId"] == laneId)?.DeepClone();
                endpoint["valueReadStatus"] = endpoint["runtime"]?["residentItemCount"]?.Type == JTokenType.Integer ? "available-inventory" : "inventory-unavailable";
                endpoints.Add(endpoint);
            }
            if (session.MapModel.Simulator.TryFindTileSimulation(observation.Building.Tile_G, out var localized) && localized?.Simulation is IFluidSimulation fluid) {
                foreach (string json in FormatObservedFluidLanes(fluid, session.MapModel.Simulator.SimulationTime)) {
                    JObject endpoint = JObject.Parse(json);
                    endpoint["key"] = row["buildingId"] + ":fluid:" + endpoint["laneRole"] + ":" + endpoint["laneIndex"];
                    endpoint["role"] = endpoint["laneRole"]?.DeepClone(); endpoint["simulationIndex"] = endpoint["laneIndex"]?.DeepClone();
                    endpoint["medium"] = "fluid"; endpoint["buildingId"] = row["buildingId"]; endpoint["islandId"] = row["islandId"];
                    endpoint["physicalObservation"] = new JObject { ["buildingId"] = row["buildingId"], ["tile"] = row["tile"] };
                    int index = (int)endpoint["laneIndex"];
                    object native = (string)endpoint["laneRole"] == "receiver" ? fluid.GetFluidReceiver(index) : fluid.GetFluidProvider(index);
                    string role = (string)endpoint["role"];
                    AttachMediumConnectorBinding(observation, fluid, "fluid", role, role == "receiver" ? fluid.NumFluidReceivers : fluid.NumFluidProviders, native, endpoint);
                    endpoint["valueReadStatus"] = native == null ? "native-endpoint-unavailable" : "available-native-demand-or-offer";
                    if (native == null) readComplete = false;
                    if (role == "provider" && native is IFluidProvider provider) fluidConnections.Add(Tuple.Create(endpoint, (object)provider.Next));
                    else if (role == "receiver" && native != null && ((string)endpoint["connectorMappingStatus"]).StartsWith("confirmed-", StringComparison.Ordinal)) {
                        if (!fluidReceivers.TryGetValue(native, out var keys)) fluidReceivers[native] = keys = new List<string>();
                        keys.Add((string)endpoint["key"]);
                    }
                    endpoint["containerAvailable"] = native is IFluidContainer;
                    if (native is not IFluidContainer) { endpoint.Remove("containerValueLiters"); endpoint.Remove("containerCapacityLiters"); endpoint.Remove("containerLevel"); }
                    endpoints.Add(endpoint);
                }
            }
            if (localized?.Simulation is ISignalSimulation signals) CaptureSignalEndpoints(signals, observation, endpoints, signalReceivers, signalConnections);
        }
        foreach (JObject endpoint in endpoints) {
            if ((string)endpoint["medium"] != "item") continue;
            string next = (string)endpoint["runtime"]?["nextLaneRuntimeId"];
            bool provider = (string)endpoint["medium"] == "item" && (string)endpoint["role"] == "provider";
            if (provider && next != null && receiverByLane.TryGetValue(next, out var targets)) {
                endpoint["connectedEndpointKeys"] = new JArray(targets);
                endpoint["connectionReadStatus"] = "matched-native-receiver-reference";
            } else {
                endpoint["connectedEndpointKeys"] = new JArray();
                if (provider && next != null) { endpoint["connectionReadStatus"] = "connected-outside-observation-scope"; topologyComplete = false; }
                else if (!provider) endpoint["connectionReadStatus"] = "receiver-only; inspect observed provider edges";
                else endpoint["connectionReadStatus"] = (string)endpoint["runtime"]?["nextLaneReadStatus"] == "available" ?
                    JValue.CreateString("disconnected") : endpoint["runtime"]?["nextLaneReadStatus"]?.DeepClone() ?? JValue.CreateString("unavailable");
            }
        }
        foreach (var connection in signalConnections) {
            JObject row = connection.Item1;
            row["connectedEndpointKeys"] = connection.Item2 != null && signalReceivers.TryGetValue(connection.Item2, out var keys) ? new JArray(keys) : new JArray();
            row["connectionReadStatus"] = connection.Item2 == null ? "disconnected" : signalReceivers.ContainsKey(connection.Item2) ? "matched-native-receiver" : "connected-outside-observation-scope";
        }
        foreach (var connection in fluidConnections) {
            JObject endpoint = connection.Item1;
            endpoint["connectedEndpointKeys"] = connection.Item2 != null && fluidReceivers.TryGetValue(connection.Item2, out var keys) ? new JArray(keys) : new JArray();
            endpoint["connectionReadStatus"] = connection.Item2 == null ? "disconnected" : fluidReceivers.ContainsKey(connection.Item2) ? "matched-native-receiver" : "connected-outside-observation-scope";
        }
        foreach (JObject endpoint in endpoints) {
            if ((string)endpoint["endpointReadStatus"] != "available") readComplete = false;
            if ((string)endpoint["role"] == "receiver" && endpoint["connectionReadStatus"] == null)
                endpoint["connectionReadStatus"] = "receiver-only; inspect observed provider edges";
            if ((string)endpoint["role"] == "provider" && !new[] { "matched-native-receiver-reference", "matched-native-receiver", "disconnected" }.Contains((string)endpoint["connectionReadStatus"])) topologyComplete = false;
        }
        bool geometryComplete = endpoints.All(endpoint => ((string)endpoint["connectorMappingStatus"] ?? "").StartsWith("confirmed-", StringComparison.Ordinal));
        bool valuesComplete = endpoints.All(endpoint => (string)endpoint["medium"] == "signal" ? (bool?)endpoint["signalValueAvailable"] == true :
            ((string)endpoint["valueReadStatus"] ?? "").StartsWith("available-", StringComparison.Ordinal));
        bool complete = readComplete && geometryComplete && topologyComplete;
        var data = new JObject { ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid,
            ["capturedUnixMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["capturedSimulationTicks"] = session.MapModel.Simulator.SimulationTime.Value,
            ["identityScope"] = "building:medium:role:native-index; lifetime is this session and building instance",
            ["complete"] = complete, ["controlPath"] = "read-only", ["endpoints"] = endpoints, ["buildings"] = buildings,
            ["endpointReadComplete"] = readComplete, ["geometryComplete"] = geometryComplete, ["topologyComplete"] = topologyComplete, ["valueReadComplete"] = valuesComplete,
            ["topologyScope"] = "outgoing edges of observed providers; outside-scope receiver ingress is not enumerated",
            ["completeScope"] = "endpoint references, geometry and observed outgoing topology; inspect valueReadComplete separately",
            ["supportedMedia"] = new JArray("item", "fluid", "signal"), ["virtualPortMapping"] = "feature-service-required",
            ["countsAreInventoryNotThroughput"] = true };
        return BuildResponseJson(id, op, true, "logical item I/O snapshot; inspect completeness and unsupported media", data.ToString(Formatting.None));
    }
}
