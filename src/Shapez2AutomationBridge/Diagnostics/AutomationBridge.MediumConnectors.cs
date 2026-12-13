using System;
using System.Linq;
using System.Text;
using Game.Content.Features.Fluids;
using Game.Content.Features.Signals.Connections;
using Game.Core.Map.Simulation;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static void AttachMediumConnectorBinding(RuntimeBuildingObservation observation, object simulation,
        string medium, string role, int endpointCount, object endpoint, JObject row)
    {
        row["endpointReadStatus"] = endpoint == null ? "native-endpoint-unavailable" : "available";
        ConnectorMatch match;
        try { match = MapMediumConnector(observation, simulation, medium, role, endpointCount, endpoint); }
        catch (Exception error) { row["geometryError"] = error.ToString(); match = ConnectorMatch.Unavailable("native-connector-read-failed"); }
        row["connectorMappingStatus"] = match.Status;
        row["globalPivot"] = JValue.CreateNull(); row["islandPivot"] = JValue.CreateNull();
        if (!match.IsConfirmed) return;
        row["connectorOrdinal"] = match.Ordinal.Value; row["connectorType"] = match.ConnectorType;
        var global = new StringBuilder(); AppendRuntimePivot(global, match.GlobalPivot); row["globalPivot"] = JObject.Parse(global.ToString());
        var local = new StringBuilder(); AppendRuntimePivot(local, match.IslandPivot); row["islandPivot"] = JObject.Parse(local.ToString());
        row["physicalObservation"] = new JObject { ["buildingId"] = observation.Building.Id.Id, ["islandId"] = observation.Island.Id.Id,
            ["globalPivot"] = row["globalPivot"].DeepClone(), ["islandPivot"] = row["islandPivot"].DeepClone() };
    }

    private static ConnectorMatch MapMediumConnector(RuntimeBuildingObservation observation, object simulation,
        string medium, string role, int count, object endpoint)
    {
        if (endpoint == null) return ConnectorMatch.Unavailable("native-endpoint-unavailable");
        var localized = observation.LocalizedSimulation;
        if (localized == null || !ReferenceEquals(localized.Simulation, simulation)) return ConnectorMatch.Unavailable("localized-inner-simulation-identity-mismatch");
        if (!NativeConnectorAuthority.IsAuditedBuildingWrapper(localized.GetType())) return ConnectorMatch.Unavailable("localized-native-connector-wrapper-unrecognized");
        var wrapper = (ConnectableBuildingSimulation)localized;
        if (!NativeBuildingMatchesModel(wrapper.Building, observation)) return ConnectorMatch.Unavailable("stale-native-building-instance");
        var all = observation.Building.Definition.ConnectorData.AllBuildingConnectors;
        bool Wanted(IBuildingIO io) => medium == "fluid"
            ? role == "receiver" ? io is BuildingFluidInput : io is BuildingFluidOutput
            : role == "receiver" ? io is BuildingSignalInput : io is BuildingSignalOutput;
        IBuildingIO[] definitions = all.Where(Wanted).ToArray();
        if (definitions.Length != count) return ConnectorMatch.Unavailable("simulation-endpoint-count-does-not-match-definition-io-count");
        var candidates = Enumerable.Range(0, wrapper.NumConnectors).Select(wrapper.GetConnector)
            .Where(connector => NativeConnectorAuthority.IsAuditedMediumConnector(connector, medium, role) &&
                (medium == "fluid" ? role == "receiver" ? ReferenceEquals(((IFluidReceiverConnector)connector).Receiver, endpoint) : ReferenceEquals(((IFluidProviderConnector)connector).Provider, endpoint)
                : role == "receiver" ? ReferenceEquals(((ISignalReceiverConnector)connector).Receiver, endpoint) : ReferenceEquals(((ISignalProviderConnector)connector).Provider, endpoint))).ToArray();
        if (candidates.Length != 1) return ConnectorMatch.Unavailable("native-localized-endpoint-reference-not-unique");
        var pivot = ((ITileSimulationConnector)candidates[0]).Pivot;
        var matches = definitions.Where(io => io is BuildingBaseIO buildingIo && buildingIo.Pivot(observation.Building.Transform).Equals(pivot)).ToArray();
        if (matches.Length != 1) return ConnectorMatch.Unavailable("native-connector-pivot-not-unique-in-building-definition");
        int[] indices = all.Select((value, index) => new { value, index }).Where(item => ReferenceEquals(item.value, matches[0])).Select(item => item.index).ToArray();
        if (indices.Length != 1) return ConnectorMatch.Unavailable("definition-connector-reference-is-not-unique");
        return new ConnectorMatch("confirmed-native-localized-connector-reference-and-pivot", indices[0], matches[0].GetType().Name,
            pivot, pivot.ToIsland(observation.Island.Transform), true);
    }
}
