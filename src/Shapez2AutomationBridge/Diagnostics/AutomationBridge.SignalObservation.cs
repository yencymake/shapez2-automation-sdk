using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Content.Features.Signals;
using Game.Content.Features.Signals.Connections;
using Game.Content.Features.Signals.Simulation;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static void CaptureSignalEndpoints(ISignalSimulation simulation, RuntimeBuildingObservation observation, JArray endpoints,
        Dictionary<object, List<string>> receivers, List<Tuple<JObject, object>> connections)
    {
        BuildingModel building = observation.Building;
        for (int roleIndex = 0; roleIndex < 2; roleIndex++) {
            string role = roleIndex == 0 ? "receiver" : "provider";
            int count = roleIndex == 0 ? simulation.NumSignalReceivers : simulation.NumSignalProviders;
            for (int index = 0; index < count; index++) {
                object native = roleIndex == 0 ? simulation.GetSignalReceiver(index) : simulation.GetSignalProvider(index);
                string key = building.Id.Id + ":signal:" + role + ":" + index;
                var row = new JObject { ["key"] = key, ["medium"] = "signal", ["role"] = role, ["simulationIndex"] = index,
                    ["buildingId"] = building.Id.Id, ["islandId"] = building.Island.Id.Id, ["endpointType"] = native?.GetType().FullName ?? "",
                    ["physicalObservation"] = new JObject { ["buildingId"] = building.Id.Id, ["tile"] = building.Tile_G.ToString() },
                    ["signalValueAvailable"] = false, ["valueReadStatus"] = "native-interface-has-no-value-reader",
                    ["connectorMappingStatus"] = "native-semantic-index; geometry-not-qualified" };
                AttachMediumConnectorBinding(observation, simulation, "signal", role, count, native, row);
                if (roleIndex == 0 && native != null && ((string)row["connectorMappingStatus"]).StartsWith("confirmed-", StringComparison.Ordinal)) {
                    if (!receivers.TryGetValue(native, out var keys)) receivers[native] = keys = new List<string>();
                    keys.Add(key);
                }
                if (native is ISignalProvider provider) {
                    connections.Add(Tuple.Create(row, (object)provider.Next));
                    // Only this audited pass-through provider publishes its last emitted signal.
                    Type type = native.GetType();
                    if (type.FullName == "Game.Content.Features.Signals.Conductor.SignalConductorOutput" && type.Module.ModuleVersionId.ToString("D") == RuntimeLaneModuleVersionId) {
                        FieldInfo field = type.GetField("Last", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (field?.FieldType == typeof(ISignal)) {
                            object value = field.GetValue(native);
                            row["valueReadStatus"] = value == null ? "not-emitted-yet" : value is NullSignal ?
                                "null-signal-or-not-emitted; no-emission-witness" : "audited-last-emitted-signal";
                            if (value is ISignal signal && value is not NullSignal) { row["lastEmittedSignal"] = NativeBuildingConfigurationEditor.FormatSignal(signal); row["signalValueAvailable"] = true; }
                        }
                    }
                }
                endpoints.Add(row);
            }
        }
    }
}
