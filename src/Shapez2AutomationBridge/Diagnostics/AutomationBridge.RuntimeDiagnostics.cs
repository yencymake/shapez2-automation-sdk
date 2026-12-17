using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Game.Core;
using Game.Core.Content.Buildings;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Simulation;
using Game.Content.Features;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private const string RuntimeLaneModuleVersionId = "620d9886-07b7-4052-af05-21327d681c30";
    private const string RuntimeFastBeltPathLaneFullName = "Game.Core.Belts.BeltPath.FastBeltPathLane";
    private const int RuntimeBuildingSnapshotDefaultLimit = 200;
    private const int RuntimeBuildingSnapshotMaximumLimit = 2000;
    private const int RuntimeConfigurationFieldMaximum = 48;
    private const int RuntimeContextFieldMaximum = 80;
    private const int RuntimeContextFieldPerRootMaximum = 16;
    // Four object hops reach GameMode.Parameters.ModeDefinition.Id.Id and CurrentLevel.Id.Id.
    private const int RuntimeContextFieldMaximumDepth = 4;
    private const int RuntimeContextCollectionItemMaximum = 8;
    private const int RuntimeLaneFieldMaximum = 24;

    private string BuildingRuntimeSnapshot(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        FinalizeBuildingEdit(session);

        string definitionFilter = GetString(command, "definitionFilter", string.Empty).Trim();
        bool hasIslandId = command.TryGetValue("islandId", out string islandIdText) &&
                           !string.IsNullOrWhiteSpace(islandIdText);
        uint requestedIslandId = 0;
        if (hasIslandId && !uint.TryParse(islandIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out requestedIslandId))
        {
            return BuildResponseJson(id, op, ok: false, message: "islandId must be an unsigned integer", dataJson: "{}");
        }

        if (!hasIslandId && definitionFilter.Length < 3)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: "provide islandId or a definitionFilter with at least three characters",
                dataJson: "{}");
        }

        int requestedLimit = GetInt(command, "limit", RuntimeBuildingSnapshotDefaultLimit);
        if (requestedLimit < 1 || requestedLimit > RuntimeBuildingSnapshotMaximumLimit)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: $"limit must be between 1 and {RuntimeBuildingSnapshotMaximumLimit}",
                dataJson: "{}");
        }

        IslandModel[] islands = session.MapModel.Islands
            .Where(island => !hasIslandId || island.Id.Id == requestedIslandId)
            .OrderBy(island => island.Id.Id)
            .ToArray();
        if (hasIslandId && islands.Length == 0)
        {
            return BuildResponseJson(id, op, ok: false, message: $"island not found: {requestedIslandId}", dataJson: "{}");
        }

        List<RuntimeBuildingObservation> matches = new List<RuntimeBuildingObservation>();
        foreach (IslandModel island in islands)
        {
            foreach (BuildingModel building in island.Buildings
                         .OrderBy(item => item.Id.Id)
                         .ThenBy(item => item.Tile_G.ToString(), StringComparer.Ordinal))
            {
                string definitionId = building.Definition?.Id.ToString() ?? string.Empty;
                if (!string.IsNullOrEmpty(definitionFilter) &&
                    definitionId.IndexOf(definitionFilter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                matches.Add(CaptureRuntimeBuildingObservation(session.MapModel.Simulator, island, building));
            }
        }

        RuntimeBuildingObservation[] returned = matches.Take(requestedLimit).ToArray();
        var laneIds = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        int nextLaneId = 0;
        Func<object, string> getLaneId = lane =>
        {
            if (lane == null)
            {
                return null;
            }

            if (!laneIds.TryGetValue(lane, out string laneId))
            {
                nextLaneId++;
                laneId = "runtime-lane-" + nextLaneId.ToString("D5", CultureInfo.InvariantCulture);
                laneIds.Add(lane, laneId);
            }

            return laneId;
        };

        var lanesInResponse = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (RuntimeBuildingObservation observation in returned)
        {
            foreach (IItemLane lane in observation.Lanes)
            {
                if (lane != null)
                {
                    lanesInResponse.Add(lane);
                    getLaneId(lane);
                }
            }
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "capturedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);
        AppendJsonProperty(builder, "capturedSimulationTicks", session.MapModel.Simulator.SimulationTime.Value, trailingComma: true);
        AppendJsonProperty(builder, "identityScope", "runtimeLaneId values are reference-equality identities scoped to this response", trailingComma: true);
        AppendJsonProperty(builder, "laneTraversalOrderIsUpdateOrder", false, trailingComma: true);
        builder.Append("\"modeObject\":");
        AppendRuntimeObjectIdentity(builder, session.Mode);
        builder.Append(',');
        builder.Append("\"interactionModeObject\":");
        AppendRuntimeObjectIdentity(builder, session.InteractionMode);
        builder.Append(',');
        builder.Append("\"simulatorObject\":");
        AppendRuntimeObjectIdentity(builder, session.MapModel.Simulator);
        builder.Append(',');
        builder.Append("\"modeOrResearchFieldObservations\":[");
        AppendJoined(builder, CaptureModeOrResearchFields(session));
        builder.Append("],");
        AppendJsonProperty(builder, "definitionFilter", definitionFilter, trailingComma: true);
        if (hasIslandId)
        {
            AppendJsonProperty(builder, "islandIdFilter", requestedIslandId, trailingComma: true);
        }
        else
        {
            builder.Append("\"islandIdFilter\":null,");
        }
        AppendJsonProperty(builder, "matchedBuildingCount", matches.Count, trailingComma: true);
        AppendJsonProperty(builder, "returnedBuildingCount", returned.Length, trailingComma: true);
        AppendJsonProperty(builder, "limit", requestedLimit, trailingComma: true);
        AppendJsonProperty(builder, "truncated", matches.Count > returned.Length, trailingComma: true);
        builder.Append("\"buildings\":[");
        AppendJoined(
            builder,
                returned.Select(observation => FormatRuntimeBuildingObservation(observation, getLaneId, laneIds, lanesInResponse)));
        builder.Append("]}");
        return BuildResponseJson(id, op, ok: true, message: "read-only runtime snapshot captured", dataJson: builder.ToString());
    }

    private static RuntimeBuildingObservation CaptureRuntimeBuildingObservation(
        ISimulator simulator,
        IslandModel island,
        BuildingModel building)
    {
        var observation = new RuntimeBuildingObservation(island, building);
        try
        {
            observation.Configuration = building.Configuration;
            observation.ConfigurationType = observation.Configuration?.GetType().FullName ?? string.Empty;
            observation.ConfigurationFields = CaptureConfigurationScalarFields(observation.Configuration);
        }
        catch (Exception exception)
        {
            observation.Errors.Add("configuration-read-failed:" + exception.GetType().Name);
        }

        if (simulator == null || !simulator.TryFindTileSimulation(building.Tile_G, out ILocalizedTileSimulation localized))
        {
            observation.SimulationStatus = "tile-simulation-not-found";
            return observation;
        }

        observation.Simulation = localized?.Simulation as IItemSimulation;
        observation.LocalizedSimulation = localized as ILocalizedSimulation;
        observation.SimulationType = localized?.Simulation?.GetType().FullName ?? string.Empty;
        observation.SimulationModuleVersionId = localized?.Simulation?.GetType().Module.ModuleVersionId.ToString("D") ?? string.Empty;
        if (observation.Simulation == null)
        {
            observation.SimulationStatus = "item-simulation-unavailable";
            return observation;
        }

        observation.SimulationStatus = "available";
        var collector = new RuntimeLaneCollector();
        try
        {
            observation.Simulation.TraverseLanes(collector);
            observation.TraversalComplete = true;
            observation.Lanes = collector.Lanes;
        }
        catch (Exception exception)
        {
            observation.TraversalComplete = false;
            observation.Errors.Add("lane-traversal-failed:" + exception.GetType().Name);
            observation.Lanes = collector.Lanes;
        }

        observation.LaneMemberPaths = CaptureRuntimeSimulationMemberPaths(
            localized.Simulation,
            observation.Lanes,
            out bool memberEnumerationComplete);
        observation.SimulationMemberPaths = observation.LaneMemberPaths.Values
            .SelectMany(paths => paths)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        observation.SimulationMemberEnumerationComplete = memberEnumerationComplete;
        if (!memberEnumerationComplete)
        {
            observation.Errors.Add("simulation-member-enumeration-incomplete");
        }

        return observation;
    }

    private static string FormatRuntimeBuildingObservation(
        RuntimeBuildingObservation observation,
        Func<object, string> getLaneId,
        IReadOnlyDictionary<object, string> laneIds,
        ISet<object> lanesInResponse)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "buildingId", observation.Building.Id.Id, trailingComma: true);
        AppendJsonProperty(builder, "islandId", observation.Island.Id.Id, trailingComma: true);
        AppendJsonProperty(builder, "islandDefinition", observation.Island.DefinitionId.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "definition", observation.Building.Definition?.Id.ToString() ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "tile", observation.Building.Tile_G.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "localX", observation.Building.Transform_I.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "localY", observation.Building.Transform_I.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "localZ", observation.Building.Transform_I.Position.z, trailingComma: true);
        AppendJsonProperty(builder, "rotation", observation.Building.Transform_I.Rotation.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "configurationType", observation.ConfigurationType, trailingComma: true);
        builder.Append("\"configurationScalarFields\":[");
        AppendJoined(builder, observation.ConfigurationFields);
        builder.Append("],");
        AppendJsonProperty(builder, "simulationStatus", observation.SimulationStatus, trailingComma: true);
        AppendJsonProperty(builder, "simulationType", observation.SimulationType, trailingComma: true);
        AppendJsonProperty(builder, "simulationModuleVersionId", observation.SimulationModuleVersionId, trailingComma: true);
        builder.Append("\"simulationTypeHierarchy\":[");
        AppendJoined(builder, CaptureRuntimeTypeHierarchy(observation.Simulation?.GetType()));
        builder.Append("],");
        AppendJsonProperty(builder, "laneTraversalComplete", observation.TraversalComplete, trailingComma: true);
        AppendJsonProperty(builder, "simulationMemberEnumerationComplete", observation.SimulationMemberEnumerationComplete, trailingComma: true);
        builder.Append("\"simulationMemberPaths\":[");
        AppendJoined(builder, observation.SimulationMemberPaths.Select(Quote));
        builder.Append("],");
        AppendRuntimeEndpointBindings(builder, observation, getLaneId);
        builder.Append(',');
        builder.Append("\"lanes\":[");
        var laneRows = new List<string>();
        for (int index = 0; index < observation.Lanes.Count; index++)
        {
            IItemLane lane = observation.Lanes[index];
            try
            {
                laneRows.Add(FormatRuntimeLane(observation, lane, index, getLaneId, laneIds, lanesInResponse));
            }
            catch (Exception exception)
            {
                observation.Errors.Add("lane-observation-failed-at-" + index.ToString(CultureInfo.InvariantCulture) + ":" + exception.GetType().Name);
                laneRows.Add(FormatRuntimeLaneFailure(lane, index, getLaneId, exception));
            }
        }
        AppendJoined(builder, laneRows);
        builder.Append("],\"errors\":[");
        AppendJoined(builder, observation.Errors.Select(Quote));
        builder.Append("]}");
        return builder.ToString();
    }

    private static void AppendRuntimeEndpointBindings(
        StringBuilder builder,
        RuntimeBuildingObservation observation,
        Func<object, string> getLaneId)
    {
        IItemSimulation simulation = observation.Simulation;
        builder.Append("\"receiverBindings\":[");
        if (simulation != null)
        {
            AppendJoined(builder, CaptureRuntimeEndpoints(observation, simulation, "receiver", getLaneId));
        }
        builder.Append("],\"providerBindings\":[");
        if (simulation != null)
        {
            AppendJoined(builder, CaptureRuntimeEndpoints(observation, simulation, "provider", getLaneId));
        }
        builder.Append(']');
    }

    private static List<string> CaptureRuntimeEndpoints(
        RuntimeBuildingObservation observation,
        IItemSimulation simulation,
        string role,
        Func<object, string> getLaneId)
    {
        int count = SafeEndpointCount(simulation, receiver: role == "receiver", observation.Errors);
        var rows = new List<string>(count);
        for (int index = 0; index < count; index++)
        {
            try
            {
                object endpoint = role == "receiver"
                    ? simulation.GetItemReceiver(index)
                    : simulation.GetItemProvider(index);
                rows.Add(FormatRuntimeEndpoint(observation, role, index, endpoint, getLaneId));
            }
            catch (Exception exception)
            {
                observation.Errors.Add(role + "-endpoint-read-failed-at-" + index.ToString(CultureInfo.InvariantCulture) + ":" + exception.GetType().Name);
                rows.Add(FormatRuntimeEndpointFailure(role, index, exception));
            }
        }
        return rows;
    }

    private static string FormatRuntimeEndpointFailure(string role, int index, Exception exception)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "role", role, trailingComma: true);
        AppendJsonProperty(builder, "simulationIndex", index, trailingComma: true);
        AppendJsonProperty(builder, "endpointReadStatus", "failed", trailingComma: true);
        AppendJsonProperty(builder, "readError", exception.GetType().Name, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static int SafeEndpointCount(IItemSimulation simulation, bool receiver, ICollection<string> errors)
    {
        try
        {
            return Math.Max(0, receiver ? simulation.NumItemReceivers : simulation.NumItemProviders);
        }
        catch (Exception exception)
        {
            errors.Add((receiver ? "receiver" : "provider") + "-count-read-failed:" + exception.GetType().Name);
            return 0;
        }
    }

    private static string FormatRuntimeEndpoint(
        RuntimeBuildingObservation observation,
        string role,
        int simulationIndex,
        object endpoint,
        Func<object, string> getLaneId)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "role", role, trailingComma: true);
        AppendJsonProperty(builder, "simulationIndex", simulationIndex, trailingComma: true);
        AppendJsonProperty(builder, "endpointReadStatus", "available", trailingComma: true);
        AppendJsonProperty(builder, "endpointType", endpoint?.GetType().FullName ?? string.Empty, trailingComma: true);
        IItemLane lane = endpoint as IItemLane;
        AppendNullableJsonProperty(builder, "runtimeLaneId", lane == null ? null : getLaneId(lane), trailingComma: true);
        int[] traversalIndices = lane == null
            ? Array.Empty<int>()
            : observation.Lanes.Select((candidate, index) => new { candidate, index })
                .Where(item => ReferenceEquals(item.candidate, lane))
                .Select(item => item.index)
                .ToArray();
        builder.Append("\"matchingTraversalIndices\":[");
        AppendJoined(builder, traversalIndices.Select(index => index.ToString(CultureInfo.InvariantCulture)));
        builder.Append("],");

        ConnectorMatch connector = TryMapRuntimeEndpointConnector(observation, role, simulationIndex, endpoint, lane);
        AppendJsonProperty(builder, "connectorMappingStatus", connector.Status, trailingComma: true);
        if (connector.IsConfirmed)
        {
            AppendJsonProperty(builder, "connectorOrdinal", connector.Ordinal.Value, trailingComma: true);
            AppendJsonProperty(builder, "connectorType", connector.ConnectorType, trailingComma: true);
            builder.Append("\"globalPivot\":");
            AppendRuntimePivot(builder, connector.GlobalPivot);
            builder.Append(',');
            builder.Append("\"islandPivot\":");
            AppendRuntimePivot(builder, connector.IslandPivot);
        }
        else
        {
            AppendNullableJsonProperty(builder, "connectorOrdinal", null, trailingComma: true);
            AppendJsonProperty(builder, "connectorType", string.Empty, trailingComma: true);
            builder.Append("\"globalPivot\":null,\"islandPivot\":null,");
            if (connector.Ordinal.HasValue)
            {
                AppendJsonProperty(builder, "connectorOrdinalCandidate", connector.Ordinal.Value, trailingComma: true);
            }
            else
            {
                builder.Append("\"connectorOrdinalCandidate\":null,");
            }
            AppendJsonProperty(builder, "connectorTypeCandidate", connector.ConnectorType, trailingComma: true);
            if (connector.Ordinal.HasValue)
            {
                builder.Append("\"candidateGlobalPivot\":");
                AppendRuntimePivot(builder, connector.GlobalPivot);
                builder.Append(',');
                builder.Append("\"candidateIslandPivot\":");
                AppendRuntimePivot(builder, connector.IslandPivot);
            }
            else
            {
                builder.Append("\"candidateGlobalPivot\":null,\"candidateIslandPivot\":null");
            }
        }
        builder.Append('}');
        return builder.ToString();
    }

    private static ConnectorMatch TryMapRuntimeEndpointConnector(
        RuntimeBuildingObservation observation,
        string role,
        int simulationIndex,
        object endpoint,
        IItemLane lane)
    {
        if (!(observation.Simulation is IItemSimulation simulation))
        {
            return ConnectorMatch.Unavailable("item-simulation-unavailable");
        }

        try
        {
#pragma warning disable CS0618
            IBuildingIO[] all = observation.Building.Definition.ConnectorData?.AllBuildingConnectors;
            IReadOnlyList<BuildingItemInput> inputs = observation.Building.Definition.ConnectorData?.BuildingConnectorsOfType<BuildingItemInput>();
            IReadOnlyList<BuildingItemOutput> outputs = observation.Building.Definition.ConnectorData?.BuildingConnectorsOfType<BuildingItemOutput>();
#pragma warning restore CS0618
            if (all == null || inputs == null || outputs == null)
            {
                return ConnectorMatch.Unavailable("building-connector-data-unavailable");
            }

            IBuildingIO[] roleConnectors = role == "receiver" ? inputs.Cast<IBuildingIO>().ToArray() : outputs.Cast<IBuildingIO>().ToArray();
            int endpointCount = role == "receiver" ? simulation.NumItemReceivers : simulation.NumItemProviders;
            if (endpointCount != roleConnectors.Length)
            {
                return ConnectorMatch.Unavailable("simulation-endpoint-count-does-not-match-definition-io-count");
            }
            if (lane == null)
            {
                return ConnectorMatch.Unavailable("endpoint-is-not-an-item-lane");
            }

            int traversalMatches = observation.Lanes.Count(candidate => ReferenceEquals(candidate, lane));
            if (traversalMatches != 1)
            {
                return ConnectorMatch.Unavailable("endpoint-lane-reference-is-not-unique-in-traversal");
            }

            if (observation.LocalizedSimulation == null || !ReferenceEquals(observation.LocalizedSimulation.Simulation, observation.Simulation))
                return ConnectorMatch.Unavailable("localized-inner-simulation-identity-mismatch");
            GlobalTilePivot nativePivot = default(GlobalTilePivot);
            if (NativeConnectorAuthority.IsAuditedBuildingWrapper(observation.LocalizedSimulation.GetType())) {
                var wrapper = (ConnectableBuildingSimulation)observation.LocalizedSimulation;
                if (!NativeBuildingMatchesModel(wrapper.Building, observation)) return ConnectorMatch.Unavailable("stale-native-building-instance");
                if (!ReferenceEquals(wrapper.Simulation, observation.Simulation)) return ConnectorMatch.Unavailable("localized-inner-simulation-identity-mismatch");
                var connectable = (IConnectableSimulation)wrapper;
                var matches = new List<ITileSimulationConnector>();
                for (int index = 0; index < connectable.NumConnectors; index++) {
                    object connector = connectable.GetConnector(index);
                    if (role == "receiver" && NativeConnectorAuthority.IsAuditedReceiverConnector(connector) && ReferenceEquals(((IItemReceiverConnector)connector).Receiver, endpoint)) matches.Add((ITileSimulationConnector)connector);
                    if (role == "provider" && NativeConnectorAuthority.IsAuditedProviderConnector(connector) && ReferenceEquals(((IItemProviderConnector)connector).Provider, endpoint)) matches.Add((ITileSimulationConnector)connector);
                }
                if (matches.Count != 1) return ConnectorMatch.Unavailable("native-localized-endpoint-reference-not-unique");
                nativePivot = matches[0].Pivot;
            }
            else if (NativeConnectorAuthority.IsAuditedConveyorWrapper(observation.LocalizedSimulation.GetType())) {
                var wrapper = (ConnectableConveyorSimulation)observation.LocalizedSimulation;
                if (!ReferenceEquals(wrapper.Simulation, observation.Simulation)) return ConnectorMatch.Unavailable("localized-inner-simulation-identity-mismatch");
                var path = (IConnectablePathSimulation)wrapper;
                int[] exactMembership = path.Buildings.Select((item, index) => new { item, index }).Where(item => NativeBuildingMatchesModel(item.item, observation)).Select(item => item.index).ToArray();
                int membership = exactMembership.Length == 1 ? path.IndexOf(path.Buildings[exactMembership[0]]) : -1;
                if (membership < 0 || exactMembership.Length != 1 || membership != exactMembership[0]) return ConnectorMatch.Unavailable("native-building-not-uniquely-present-in-path");
                if ((role == "receiver" && membership != 0) || (role == "provider" && membership != path.Buildings.Count - 1))
                    return ConnectorMatch.Unavailable("path-interior-building-endpoint-not-exposed");
                int connectorIndex = role == "receiver" ? 0 : 1;
                object connector = ((IConnectableSimulation)wrapper).GetConnector(connectorIndex);
                bool endpointMatches = role == "receiver"
                    ? NativeConnectorAuthority.IsAuditedReceiverConnector(connector) && ReferenceEquals(((IItemReceiverConnector)connector).Receiver, endpoint)
                    : NativeConnectorAuthority.IsAuditedProviderConnector(connector) && ReferenceEquals(((IItemProviderConnector)connector).Provider, endpoint);
                if (!endpointMatches) return ConnectorMatch.Unavailable("native-path-endpoint-reference-mismatch");
                nativePivot = ((ITileSimulationConnector)connector).Pivot;
            }
            else return ConnectorMatch.Unavailable("localized-native-connector-wrapper-unrecognized");

            IBuildingIO[] matchingDefinitions = roleConnectors.Where(connector => connector is BuildingBaseIO io && io.Pivot(observation.Building.Transform).Equals(nativePivot)).ToArray();
            if (matchingDefinitions.Length != 1) return ConnectorMatch.Unavailable("native-connector-pivot-not-unique-in-building-definition");
            IBuildingIO expectedConnector = matchingDefinitions[0];
            int[] ordinals = all.Select((connector, index) => new { connector, index }).Where(item => ReferenceEquals(item.connector, expectedConnector)).Select(item => item.index).ToArray();
            if (ordinals.Length != 1) return ConnectorMatch.Unavailable("definition-connector-reference-is-not-unique");
            IslandTilePivot islandPivot = nativePivot.ToIsland(observation.Island.Transform);
            return new ConnectorMatch(
                "confirmed-native-localized-connector-reference-and-pivot",
                ordinals[0],
                expectedConnector.GetType().Name,
                nativePivot,
                islandPivot,
                true);
        }
        catch (Exception exception)
        {
            return ConnectorMatch.Unavailable("connector-mapping-read-failed:" + exception.GetType().Name);
        }
    }

    private static bool NativeBuildingMatchesModel(BuildingInstance native, RuntimeBuildingObservation observation)
    {
        return ReferenceEquals(native.Definition, observation.Building.Definition) &&
               ReferenceEquals(native.State, observation.Building.State) && native.Transform.Equals(observation.Building.Transform);
    }

    private static void AppendRuntimePivot(StringBuilder builder, GlobalTilePivot pivot)
    {
        builder.Append('{');
        AppendJsonProperty(builder, "x", pivot.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "y", pivot.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "z", pivot.Position.z, trailingComma: true);
        AppendJsonProperty(builder, "direction", pivot.Direction.ToString(), trailingComma: false);
        builder.Append('}');
    }

    private static void AppendRuntimePivot(StringBuilder builder, IslandTilePivot pivot)
    {
        builder.Append('{');
        AppendJsonProperty(builder, "x", pivot.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "y", pivot.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "z", pivot.Position.z, trailingComma: true);
        AppendJsonProperty(builder, "direction", pivot.Direction.ToString(), trailingComma: false);
        builder.Append('}');
    }

    private static string FormatRuntimeLane(
        RuntimeBuildingObservation observation,
        IItemLane lane,
        int traversalIndex,
        Func<object, string> getLaneId,
        IReadOnlyDictionary<object, string> laneIds,
        ISet<object> lanesInResponse)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "runtimeLaneId", getLaneId(lane), trailingComma: true);
        AppendJsonProperty(builder, "traversalIndex", traversalIndex, trailingComma: true);
        AppendJsonProperty(builder, "laneType", lane?.GetType().FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "laneModuleVersionId", lane?.GetType().Module.ModuleVersionId.ToString("D") ?? string.Empty, trailingComma: true);
        AppendRuntimeNextLaneIdentity(builder, lane, laneIds, lanesInResponse);
        builder.Append(',');
        builder.Append("\"simulationMemberPaths\":[");
        observation.LaneMemberPaths.TryGetValue(lane, out List<string> lanePaths);
        AppendJoined(builder, (lanePaths ?? new List<string>()).Select(Quote));
        builder.Append("],");

        builder.Append("\"laneScalarFields\":[");
        var laneScalarFields = new List<string>();
        CaptureScalarFields(
            lane,
            "lane",
            0,
            laneScalarFields,
            new HashSet<object>(ReferenceEqualityComparer.Instance),
            RuntimeLaneFieldMaximum,
            includeAllDirectFields: true);
        AppendJoined(builder, laneScalarFields);
        builder.Append("],");

        FieldInfo maxStepField = FindInstanceField(lane?.GetType(), "_MaxStep_S");
        AppendRuntimeMember(builder, "cachedMaxStepField", lane, maxStepField, trailingComma: true);
        object maxStep = null;
        string maxStepReadError = string.Empty;
        string maxStepReadPath = "unavailable";
        if (IsAuditedLaneType(lane))
        {
            maxStep = ReadAuditedLaneProperty(lane, "MaxStep_S");
            maxStepReadPath = maxStep == null ? "audited-property-unavailable" : "audited-read-only-property";
        }
        else if (maxStepField != null)
        {
            try
            {
                maxStep = maxStepField.GetValue(lane);
                maxStepReadPath = "cached-field-only-unrecognized-lane-version";
            }
            catch (Exception exception)
            {
                maxStepReadError = exception.GetType().Name;
                maxStepReadPath = "cached-field-read-failed-unrecognized-lane-version";
            }
        }
        AppendJsonProperty(builder, "maxStepReadPath", maxStepReadPath, trailingComma: true);
        AppendJsonProperty(builder, "maxStepReadError", maxStepReadError, trailingComma: true);
        AppendNullableJsonProperty(builder, "currentMaxStepS", FormatScalarOrWrappedValue(maxStep), trailingComma: true);

        int? beltPathPhysicalSlotCount = ReadAuditedBeltPathPhysicalSlotCount(lane, out string beltPathSlotCountReadStatus);
        AppendJsonProperty(builder, "beltPathSlotCountReadStatus", beltPathSlotCountReadStatus, trailingComma: true);
        builder.Append("\"beltPathPhysicalSlotCount\":");
        builder.Append(beltPathPhysicalSlotCount.HasValue
            ? beltPathPhysicalSlotCount.Value.ToString(CultureInfo.InvariantCulture)
            : "null");
        builder.Append(',');

        AppendRuntimeNamedField(builder, lane, "Duration_T", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "Length_S", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "SlotLength_S", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "ItemCapacity", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "Delay", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "StepsPerTick_", trailingComma: true);
        AppendRuntimeNamedField(builder, lane, "StepsPerTick_S", trailingComma: true);

        object speed = ReadInstanceField(lane, "Speed") ?? ReadInstanceField(lane, "BeltSpeed");
        AppendJsonProperty(builder, "speedProviderType", speed?.GetType().FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "speedProviderModuleVersionId", speed?.GetType().Module.ModuleVersionId.ToString("D") ?? string.Empty, trailingComma: true);
        object stepsPerTick = ReadAuditedStepsPerTick(lane, speed);
        AppendNullableJsonProperty(builder, "effectiveStepsPerTick", FormatScalarOrWrappedValue(stepsPerTick), trailingComma: true);

        AppendJsonProperty(builder, "hookInspectionAuthority", "delegate fields only; no hook property getters invoked", trailingComma: true);
        builder.Append("\"hooks\":[");
        string[] hookNames = { "PreAcceptHook", "AcceptHook", "PostAcceptHook", "PostHandoverHook", "MaxStepClampHook" };
        AppendJoined(builder, hookNames.Select(name => FormatRuntimeHook(lane, name)));
        builder.Append("],");

        AppendRuntimeLaneItems(builder, lane);
        builder.Append('}');
        return builder.ToString();
    }

    private static void AppendRuntimeNextLaneIdentity(
        StringBuilder builder,
        IItemLane lane,
        IReadOnlyDictionary<object, string> laneIds,
        ISet<object> lanesInResponse)
    {
        string status = string.Empty;
        string receiverType = string.Empty;
        string runtimeLaneId = null;
        if (lane == null)
        {
            status = "lane-unavailable";
        }
        else if (!IsAuditedNextLaneSourceType(lane))
        {
            status = "unrecognized-lane-version-or-type";
        }
        else
        {
            IItemReceiver receiver = null;
            bool readSucceeded;
            string moduleVersionId = lane.GetType().Module.ModuleVersionId.ToString("D");
            bool fastLane = IsAuditedFastLaneIdentity(lane.GetType().FullName, moduleVersionId);
            if (fastLane)
            {
                readSucceeded = TryReadFastLaneNextReceiver(lane, out receiver);
            }
            else
            {
                string expectedGetterDeclaringType = lane.GetType().Name == "BeltPathLane"
                    ? "BeltPathLane"
                    : "SingleItemLane";
                PropertyInfo property = FindInstanceProperty(lane.GetType(), "NextLane");
                MethodInfo getter = property?.GetMethod;
                bool getterAudited = property != null &&
                    property.GetIndexParameters().Length == 0 &&
                    getter != null &&
                    !getter.IsStatic &&
                    getter.DeclaringType?.Name == expectedGetterDeclaringType &&
                    getter.ReturnType == typeof(IItemReceiver) &&
                    string.Equals(getter.Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase);
                if (getterAudited)
                {
                    try
                    {
                        receiver = getter.Invoke(lane, null) as IItemReceiver;
                        readSucceeded = true;
                    }
                    catch (Exception exception)
                    {
                        status = "read-failed:" + exception.GetType().Name;
                        readSucceeded = false;
                    }
                }
                else
                {
                    status = "unaudited-next-lane-getter";
                    readSucceeded = false;
                }
            }

            if (!readSucceeded && string.IsNullOrEmpty(status))
            {
                status = "unaudited-next-lane-getter";
            }
            else if (readSucceeded)
            {
                receiverType = receiver?.GetType().FullName ?? string.Empty;
                if (receiver == null)
                {
                    status = "null";
                }
                else if (!(receiver is IItemLane receiverLane))
                {
                    status = "receiver-not-item-lane";
                }
                else if (!lanesInResponse.Contains(receiverLane) || !laneIds.TryGetValue(receiverLane, out runtimeLaneId))
                {
                    status = "target-not-in-response";
                }
                else
                {
                    status = "matched-response-lane";
                }
            }
        }

        AppendJsonProperty(builder, "nextLaneReadStatus", status, trailingComma: true);
        AppendJsonProperty(builder, "nextLaneReceiverType", receiverType, trailingComma: true);
        AppendNullableJsonProperty(builder, "nextLaneRuntimeId", runtimeLaneId, trailingComma: false);
    }

    private static bool IsAuditedNextLaneSourceType(IItemLane lane)
    {
        if (lane == null ||
            !string.Equals(lane.GetType().Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string typeName = lane.GetType().Name;
        return typeName == "BeltLane" || typeName == "DelayBeltLane" || typeName == "BeltPathLane" ||
               IsAuditedFastLaneIdentity(
                   lane.GetType().FullName,
                   lane.GetType().Module.ModuleVersionId.ToString("D"));
    }

    private static bool IsAuditedFastLaneIdentity(string fullName, string moduleVersionId)
    {
        return string.Equals(fullName, RuntimeFastBeltPathLaneFullName, StringComparison.Ordinal) &&
               string.Equals(moduleVersionId, RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryReadFastLaneNextReceiver(IItemLane lane, out IItemReceiver receiver)
    {
        receiver = null;
        if (lane == null)
        {
            return false;
        }

        Type laneType = lane.GetType();
        if (!IsAuditedFastLaneIdentity(laneType.FullName, laneType.Module.ModuleVersionId.ToString("D")))
        {
            return false;
        }

        PropertyInfo property = FindInstanceProperty(laneType, "NextLane");
        MethodInfo getter = property?.GetMethod;
        if (property == null ||
            property.GetIndexParameters().Length != 0 ||
            getter == null ||
            getter.IsStatic ||
            getter.DeclaringType != laneType ||
            getter.ReturnType != typeof(IItemReceiver) ||
            !string.Equals(getter.Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            receiver = property.GetValue(lane, null) as IItemReceiver;
            return true;
        }
        catch
        {
            receiver = null;
            return false;
        }
    }

    private static int? ReadAuditedBeltPathPhysicalSlotCount(IItemLane lane, out string readStatus)
    {
        if (lane == null)
        {
            readStatus = "lane-unavailable";
            return null;
        }

        Type laneType = lane.GetType();
        if (!string.Equals(laneType.Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase))
        {
            readStatus = "unrecognized-lane-version";
            return null;
        }

        if (laneType.Name != "BeltPathLane")
        {
            readStatus = "not-belt-path-lane";
            return null;
        }

        PropertyInfo slotsProperty = FindInstanceProperty(laneType, "Slots");
        MethodInfo getter = slotsProperty?.GetMethod;
        Type slotsInterface = getter?.ReturnType;
        Type slotType = slotsInterface != null && slotsInterface.IsGenericType
            ? slotsInterface.GetGenericArguments().FirstOrDefault()
            : null;
        if (slotsProperty == null ||
            slotsProperty.GetIndexParameters().Length != 0 ||
            slotsProperty.SetMethod != null ||
            getter == null ||
            getter.IsStatic ||
            getter.DeclaringType != laneType ||
            !string.Equals(getter.Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase) ||
            slotsInterface == null ||
            !slotsInterface.IsGenericType ||
            slotsInterface.GetGenericTypeDefinition() != typeof(IReadOnlyList<>) ||
            slotType == null ||
            slotType.Name != "BeltSlotState" ||
            !string.Equals(slotType.Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase))
        {
            readStatus = "unaudited-slots-getter";
            return null;
        }

        try
        {
            object slots = getter.Invoke(lane, null);
            if (slots == null)
            {
                readStatus = "slots-null";
                return null;
            }

            Type slotsType = slots.GetType();
            Type[] slotTypeArguments = slotsType.IsGenericType ? slotsType.GetGenericArguments() : Type.EmptyTypes;
            if (!slotsType.IsGenericType ||
                slotsType.GetGenericTypeDefinition() != typeof(List<>) ||
                slotTypeArguments.Length != 1 ||
                slotTypeArguments[0] != slotType ||
                !(slots is ICollection slotCollection))
            {
                readStatus = "unrecognized-slot-collection";
                return null;
            }

            readStatus = "audited-read-only-slot-count";
            return slotCollection.Count;
        }
        catch (Exception exception)
        {
            readStatus = "read-failed:" + exception.GetType().Name;
            return null;
        }
    }

    private static string FormatRuntimeLaneFailure(IItemLane lane, int traversalIndex, Func<object, string> getLaneId, Exception exception)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendNullableJsonProperty(builder, "runtimeLaneId", lane == null ? null : getLaneId(lane), trailingComma: true);
        AppendJsonProperty(builder, "traversalIndex", traversalIndex, trailingComma: true);
        AppendJsonProperty(builder, "laneType", lane?.GetType().FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "laneModuleVersionId", lane?.GetType().Module.ModuleVersionId.ToString("D") ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "observationReadStatus", "failed", trailingComma: true);
        AppendJsonProperty(builder, "readError", exception.GetType().Name, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static List<string> CaptureRuntimeTypeHierarchy(Type type)
    {
        var rows = new List<string>();
        for (Type current = type; current != null; current = current.BaseType)
        {
            var builder = new StringBuilder();
            builder.Append('{');
            AppendJsonProperty(builder, "type", current.FullName ?? current.Name, trailingComma: true);
            AppendJsonProperty(builder, "moduleVersionId", current.Module.ModuleVersionId.ToString("D"), trailingComma: false);
            builder.Append('}');
            rows.Add(builder.ToString());
        }
        return rows;
    }

    private static bool IsAuditedLaneType(IItemLane lane)
    {
        if (lane == null || !string.Equals(lane.GetType().Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string typeName = lane.GetType().Name;
        return typeName == "BeltLane" || typeName == "DelayBeltLane" || typeName == "FastBeltPathLane";
    }

    private static object ReadAuditedLaneProperty(IItemLane lane, string name)
    {
        if (!IsAuditedLaneType(lane))
        {
            return null;
        }

        try
        {
            PropertyInfo property = FindInstanceProperty(lane.GetType(), name);
            if (property == null || property.GetIndexParameters().Length != 0 || property.GetMethod == null || property.SetMethod != null)
            {
                return null;
            }
            return property.GetValue(lane, null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static object ReadAuditedStepsPerTick(IItemLane lane, object speed)
    {
        if (!IsAuditedLaneType(lane) || speed == null ||
            !string.Equals(speed.GetType().Module.ModuleVersionId.ToString("D"), RuntimeLaneModuleVersionId, StringComparison.OrdinalIgnoreCase) ||
            (speed.GetType().Name != "BeltSpeed" && speed.GetType().Name != "BuffableBeltSpeed") ||
            !(speed is IBeltSpeed beltSpeed))
        {
            return null;
        }

        try
        {
            return beltSpeed.StepsPerTick;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void AppendRuntimeNamedField(StringBuilder builder, object target, string name, bool trailingComma)
    {
        FieldInfo field = FindInstanceField(target?.GetType(), name);
        AppendRuntimeMember(builder, "member_" + name, target, field, trailingComma);
    }

    private static void AppendRuntimeMember(StringBuilder builder, string key, object target, FieldInfo field, bool trailingComma)
    {
        if (field == null)
        {
            AppendNullableJsonProperty(builder, key, null, trailingComma);
            return;
        }

        object value = null;
        string error = string.Empty;
        try
        {
            value = field.GetValue(target);
        }
        catch (Exception exception)
        {
            error = exception.GetType().Name;
        }

        string scalar = FormatScalarOrWrappedValue(value);
        builder.Append(Quote(key));
        builder.Append(":{");
        AppendJsonProperty(builder, "declaringType", field.DeclaringType?.FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "field", field.Name, trailingComma: true);
        AppendJsonProperty(builder, "valueType", field.FieldType.FullName ?? field.FieldType.Name, trailingComma: true);
        AppendNullableJsonProperty(builder, "value", scalar, trailingComma: true);
        AppendJsonProperty(builder, "readError", error, trailingComma: false);
        builder.Append('}');
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static string FormatRuntimeHook(object lane, string hookName)
    {
        FieldInfo[] fields = FindInstanceFields(lane?.GetType())
            .Where(field => IsHookFieldName(field.Name, hookName))
            .ToArray();
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "name", hookName, trailingComma: true);
        AppendJsonProperty(builder, "fieldInspectionComplete", fields.Length == 1, trailingComma: true);
        if (fields.Length == 1 && typeof(Delegate).IsAssignableFrom(fields[0].FieldType))
        {
            try
            {
                Delegate value = fields[0].GetValue(lane) as Delegate;
                AppendJsonProperty(builder, "listenerCount", value?.GetInvocationList().Length ?? 0, trailingComma: true);
                AppendJsonProperty(builder, "sourceField", fields[0].DeclaringType?.FullName + "::" + fields[0].Name, trailingComma: false);
            }
            catch (Exception exception)
            {
                AppendJsonProperty(builder, "listenerCount", -1, trailingComma: true);
                AppendJsonProperty(builder, "readError", exception.GetType().Name, trailingComma: false);
            }
        }
        else
        {
            builder.Append("\"listenerCount\":null,");
            AppendJsonProperty(builder, "sourceField", string.Empty, trailingComma: false);
        }
        builder.Append('}');
        return builder.ToString();
    }

    private static bool IsHookFieldName(string fieldName, string hookName)
    {
        return string.Equals(fieldName, hookName, StringComparison.Ordinal) ||
               fieldName.EndsWith("." + hookName, StringComparison.Ordinal) ||
               string.Equals(fieldName, "<" + hookName + ">k__BackingField", StringComparison.Ordinal);
    }

    private static void AppendRuntimeLaneItems(StringBuilder builder, IItemLane lane)
    {
        IItemLane itemLane = lane;
        if (itemLane == null)
        {
            AppendJsonValueProperty(builder, "itemStateReadStatus", "lane-not-an-item-lane", trailingComma: false);
            return;
        }

        int itemCount;
        try
        {
            itemCount = Math.Max(0, itemLane.ItemCount);
        }
        catch (Exception exception)
        {
            AppendJsonValueProperty(builder, "itemStateReadStatus", "read-failed", trailingComma: true);
            AppendJsonProperty(builder, "itemStateReadError", exception.GetType().Name, trailingComma: false);
            return;
        }

        int capturedCount = Math.Min(itemCount, 64);
        var itemRows = new List<string>(capturedCount);
        var itemReadErrors = new List<string>();
        for (int index = 0; index < capturedCount; index++)
        {
            try
            {
                IBeltItem item = itemLane.GetItem(index);
                itemRows.Add("{\"index\":" + index.ToString(CultureInfo.InvariantCulture) +
                             ",\"itemType\":" + Quote(item?.GetType().FullName ?? string.Empty) +
                             ",\"token\":" + Quote(item == null ? string.Empty : GetItemCode(item)) + "}");
            }
            catch (Exception exception)
            {
                itemReadErrors.Add(index.ToString(CultureInfo.InvariantCulture) + ":" + exception.GetType().Name);
                itemRows.Add("{\"index\":" + index.ToString(CultureInfo.InvariantCulture) +
                             ",\"readError\":" + Quote(exception.GetType().Name) + "}");
            }
        }

        AppendJsonValueProperty(builder, "itemStateReadStatus", itemReadErrors.Count == 0 ? "available" : "partial-read-failed", trailingComma: true);
        AppendJsonProperty(builder, "residentItemCount", itemCount, trailingComma: true);
        builder.Append("\"residentItems\":[");
        AppendJoined(builder, itemRows);
        builder.Append("],");
        AppendJsonProperty(builder, "residentItemsTruncated", itemCount > capturedCount, trailingComma: true);
        builder.Append("\"itemStateReadErrors\":[");
        AppendJoined(builder, itemReadErrors.Select(Quote));
        builder.Append(']');
    }

    private static void AppendJsonValueProperty(StringBuilder builder, string name, string value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(Quote(value));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendRuntimeObjectIdentity(StringBuilder builder, object value)
    {
        builder.Append('{');
        AppendJsonProperty(builder, "type", value?.GetType().FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "moduleVersionId", value?.GetType().Module.ModuleVersionId.ToString("D") ?? string.Empty, trailingComma: false);
        builder.Append('}');
    }

    private static List<string> CaptureConfigurationScalarFields(object configuration)
    {
        var result = new List<string>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        CaptureScalarFields(configuration, "configuration", 0, result, visited, RuntimeConfigurationFieldMaximum, includeAllDirectFields: true);
        return result;
    }

    private static void CaptureScalarFields(
        object value,
        string path,
        int depth,
        ICollection<string> result,
        ISet<object> visited,
        int maximum,
        bool includeAllDirectFields)
    {
        if (value == null || depth > 2 || result.Count >= maximum ||
            value is IEnumerable || value is Delegate || value is UnityEngine.Object)
        {
            return;
        }
        if (!value.GetType().IsValueType && !visited.Add(value))
        {
            return;
        }

        foreach (FieldInfo field in FindInstanceFields(value.GetType()))
        {
            if (result.Count >= maximum)
            {
                return;
            }

            object fieldValue;
            try
            {
                fieldValue = field.GetValue(value);
            }
            catch (Exception exception)
            {
                result.Add(FormatScalarFieldJson(path + "." + field.Name, field.FieldType, null, exception.GetType().Name));
                continue;
            }

            string fieldPath = path + "." + field.Name;
            if (fieldValue is ShapeItem shapeItem)
            {
                string hash = string.Empty;
                string readError = string.Empty;
                try
                {
                    var definition = shapeItem.Definition;
                    if (definition == null)
                    {
                        readError = "shape-definition-null";
                    }
                    else
                    {
                        hash = definition.Hash ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(hash))
                        {
                            readError = "shape-hash-empty";
                        }
                    }
                }
                catch (Exception exception)
                {
                    readError = exception.GetType().Name;
                }

                result.Add(FormatScalarFieldJson(
                    fieldPath,
                    field.FieldType,
                    hash,
                    readError,
                    fieldValue.GetType().FullName));
                continue;
            }

            if (TryFormatScalarValue(fieldValue, out string scalar))
            {
                result.Add(FormatScalarFieldJson(fieldPath, field.FieldType, scalar, string.Empty, fieldValue?.GetType().FullName ?? string.Empty));
                continue;
            }

            bool relevantNestedValue = fieldValue != null &&
                                       (field.FieldType.IsValueType || IsRelevantRuntimeMember(field.Name) || IsRelevantRuntimeMember(field.FieldType.Name));
            if (depth < 2 && relevantNestedValue && (includeAllDirectFields || IsRelevantRuntimeMember(field.Name) || IsRelevantRuntimeMember(field.FieldType.Name)))
            {
                CaptureScalarFields(fieldValue, fieldPath, depth + 1, result, visited, maximum, includeAllDirectFields: false);
            }
        }
    }

    private static string FormatScalarFieldJson(string path, Type type, string value, string error, string runtimeType = "")
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "path", path, trailingComma: true);
        AppendJsonProperty(builder, "type", type?.FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "runtimeType", runtimeType ?? string.Empty, trailingComma: true);
        AppendNullableJsonProperty(builder, "value", value, trailingComma: true);
        AppendJsonProperty(builder, "readError", error ?? string.Empty, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static List<string> CaptureModeOrResearchFields(GameSessionOrchestrator session)
    {
        var result = new List<string>();
        (string Path, object Value)[] roots =
        {
            ("session", session),
            ("mode", session.Mode),
            ("interactionMode", session.InteractionMode),
            ("localPlayer", session.LocalPlayer),
            ("simulator", session.MapModel.Simulator)
        };
        foreach ((string path, object value) in roots)
        {
            var rootRows = new List<string>();
            CaptureNamedRuntimeFields(
                value,
                path,
                0,
                rootRows,
                new HashSet<object>(ReferenceEqualityComparer.Instance),
                RuntimeContextFieldPerRootMaximum);
            result.AddRange(rootRows);
        }
        return result;
    }

    private static void CaptureNamedRuntimeFields(
        object value,
        string path,
        int depth,
        ICollection<string> result,
        ISet<object> visited,
        int maximum)
    {
        if (value == null || depth > RuntimeContextFieldMaximumDepth || result.Count >= maximum ||
            value is IEnumerable || value is Delegate || value is UnityEngine.Object)
        {
            return;
        }
        if (!value.GetType().IsValueType && !visited.Add(value))
        {
            return;
        }

        foreach (FieldInfo field in FindInstanceFields(value.GetType())
                     .OrderBy(field => Math.Min(
                         RuntimeContextFieldPriority(field.Name),
                         RuntimeContextFieldPriority(field.FieldType.Name)))
                     .ThenBy(field => field.Name, StringComparer.Ordinal))
        {
            if (result.Count >= maximum)
            {
                return;
            }

            bool relevant = IsRelevantRuntimeMember(field.Name) || IsRelevantRuntimeMember(field.FieldType.Name);
            if (!relevant && depth == 0)
            {
                continue;
            }

            object fieldValue;
            try
            {
                fieldValue = field.GetValue(value);
            }
            catch (Exception exception)
            {
                result.Add(FormatScalarFieldJson(path + "." + field.Name, field.FieldType, null, exception.GetType().Name));
                continue;
            }

            string fieldPath = path + "." + field.Name;
            if (TryFormatScalarValue(fieldValue, out string scalar))
            {
                result.Add(FormatScalarFieldJson(fieldPath, field.FieldType, scalar, string.Empty, fieldValue?.GetType().FullName ?? string.Empty));
            }
            else if (relevant && fieldValue is IList list)
            {
                result.Add(FormatScalarFieldJson(fieldPath, field.FieldType, null, string.Empty, fieldValue.GetType().FullName));
                CaptureNamedListItems(list, fieldPath, depth, result, visited, maximum);
            }
            else if (relevant && fieldValue != null)
            {
                result.Add(FormatScalarFieldJson(fieldPath, field.FieldType, null, string.Empty, fieldValue.GetType().FullName));
                CaptureNamedRuntimeFields(fieldValue, fieldPath, depth + 1, result, visited, maximum);
            }
        }
    }

    private static void CaptureNamedListItems(
        IList list,
        string path,
        int depth,
        ICollection<string> result,
        ISet<object> visited,
        int maximum)
    {
        int count;
        try
        {
            count = list.Count;
        }
        catch (Exception exception)
        {
            result.Add(FormatScalarFieldJson(path + ".Count", typeof(int), null, exception.GetType().Name, list.GetType().FullName));
            return;
        }

        int capturedCount = Math.Min(count, RuntimeContextCollectionItemMaximum);
        for (int index = 0; index < capturedCount && result.Count < maximum; index++)
        {
            string itemPath = path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";
            object item;
            try
            {
                item = list[index];
            }
            catch (Exception exception)
            {
                result.Add(FormatScalarFieldJson(itemPath, typeof(object), null, exception.GetType().Name));
                continue;
            }

            if (TryFormatScalarValue(item, out string scalar))
            {
                result.Add(FormatScalarFieldJson(itemPath, item?.GetType() ?? typeof(object), scalar, string.Empty, item?.GetType().FullName ?? string.Empty));
            }
            else if (item != null)
            {
                result.Add(FormatScalarFieldJson(itemPath, item.GetType(), null, string.Empty, item.GetType().FullName));
                CaptureNamedRuntimeFields(item, itemPath, depth + 1, result, visited, maximum);
            }
        }

        if (count > capturedCount && result.Count < maximum)
        {
            result.Add(FormatScalarFieldJson(path + "[truncated]", list.GetType(), null, "collection-truncated", list.GetType().FullName));
        }
    }

    private static int RuntimeContextFieldPriority(string name)
    {
        string lower = (name ?? string.Empty).ToLowerInvariant();
        if (lower == "parameters" || lower.Contains("modedefinition")) return -3;
        if (lower == "research" || lower.Contains("levelmanager") || lower.Contains("currentlevel")) return -2;
        if (lower.Contains("uniqueid") || lower.Contains("<id>")) return -1;
        if (lower.Contains("scenario")) return 0;
        if (lower.Contains("research") || lower.Contains("level")) return 1;
        if (lower.Contains("mode")) return 2;
        if (lower.Contains("upgrade")) return 3;
        if (lower.Contains("progress")) return 4;
        if (lower.Contains("speed") || lower.Contains("duration") || lower.Contains("step") || lower.Contains("tick")) return 5;
        if (lower.Contains("simulat")) return 6;
        return 7;
    }

    private static bool IsRelevantRuntimeMember(string value)
    {
        string lower = (value ?? string.Empty).ToLowerInvariant();
        return lower.Contains("mode") || lower.Contains("research") || lower.Contains("upgrade") ||
               lower.Contains("level") || lower.Contains("scenario") || lower.Contains("progress") || lower.Contains("simulat") ||
               lower.Contains("parameter") || lower.Contains("step") || lower.Contains("speed") || lower.Contains("duration") ||
               lower.Contains("tick");
    }

    private static Dictionary<IItemLane, List<string>> CaptureRuntimeSimulationMemberPaths(
        object simulation,
        IReadOnlyList<IItemLane> lanes,
        out bool enumerationComplete)
    {
        var result = new Dictionary<IItemLane, List<string>>(ReferenceEqualityComparer.Instance);
        enumerationComplete = simulation != null;
        if (simulation == null)
        {
            return result;
        }

        foreach (IItemLane lane in lanes ?? Array.Empty<IItemLane>())
        {
            if (lane == null)
            {
                continue;
            }

            var lanePaths = new List<string>();
            for (Type declaringType = simulation.GetType(); declaringType != null; declaringType = declaringType.BaseType)
            {
                FieldInfo[] fields;
                try
                {
                    fields = declaringType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                }
                catch (Exception)
                {
                    enumerationComplete = false;
                    continue;
                }

                foreach (FieldInfo field in fields)
                {
                    object fieldValue;
                    try
                    {
                        fieldValue = field.GetValue(simulation);
                    }
                    catch (Exception)
                    {
                        enumerationComplete = false;
                        continue;
                    }

                    string declaringName = field.DeclaringType?.FullName ?? declaringType.FullName ?? declaringType.Name;
                    if (ReferenceEquals(fieldValue, lane))
                    {
                        lanePaths.Add(declaringName + "::" + field.Name);
                        continue;
                    }

                    if (!(fieldValue is Array array) || array.Rank != 1 ||
                        !typeof(IItemLane).IsAssignableFrom(field.FieldType.GetElementType()))
                    {
                        continue;
                    }

                    for (int index = array.GetLowerBound(0); index <= array.GetUpperBound(0); index++)
                    {
                        try
                        {
                            if (ReferenceEquals(array.GetValue(index), lane))
                            {
                                lanePaths.Add(declaringName + "::" + field.Name + "[" + index.ToString(CultureInfo.InvariantCulture) + "]");
                            }
                        }
                        catch (Exception)
                        {
                            enumerationComplete = false;
                        }
                    }
                }
            }

            result[lane] = lanePaths.Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
        }

        return result;
    }

    private static FieldInfo FindInstanceField(Type type, string name)
    {
        return FindInstanceFields(type).FirstOrDefault(field => string.Equals(field.Name, name, StringComparison.Ordinal));
    }

    private static FieldInfo[] FindInstanceFields(Type type)
    {
        var result = new List<FieldInfo>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (Type declaringType = type; declaringType != null; declaringType = declaringType.BaseType)
        {
            result.AddRange(declaringType.GetFields(flags).OrderBy(field => field.Name, StringComparer.Ordinal));
        }
        return result.ToArray();
    }

    private static PropertyInfo FindInstanceProperty(Type type, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (Type declaringType = type; declaringType != null; declaringType = declaringType.BaseType)
        {
            PropertyInfo property = declaringType.GetProperties(flags).FirstOrDefault(candidate =>
                candidate.GetIndexParameters().Length == 0 &&
                (string.Equals(candidate.Name, name, StringComparison.Ordinal) || candidate.Name.EndsWith("." + name, StringComparison.Ordinal)));
            if (property != null)
            {
                return property;
            }
        }
        return null;
    }

    private static object ReadInstanceField(object value, string name)
    {
        FieldInfo field = FindInstanceField(value?.GetType(), name);
        try
        {
            return field?.GetValue(value);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TryFormatScalarValue(object value, out string formatted)
    {
        formatted = null;
        if (value == null)
        {
            return true;
        }

        Type type = value.GetType();
        if (type.IsEnum)
        {
            formatted = value.ToString();
            return true;
        }
        if (value is string || value is char || value is bool || value is decimal || type.IsPrimitive)
        {
            formatted = Convert.ToString(value, CultureInfo.InvariantCulture);
            return true;
        }
        return false;
    }

    private static string FormatScalarOrWrappedValue(object value)
    {
        if (TryFormatScalarValue(value, out string scalar))
        {
            return scalar;
        }

        object current = value;
        for (int depth = 0; depth < 3 && current != null; depth++)
        {
            FieldInfo field = FindInstanceField(current.GetType(), "Value") ??
                              FindInstanceField(current.GetType(), "<Value>k__BackingField");
            if (field == null)
            {
                return null;
            }

            try
            {
                current = field.GetValue(current);
            }
            catch (Exception)
            {
                return null;
            }
            if (TryFormatScalarValue(current, out scalar))
            {
                return scalar;
            }
        }

        return null;
    }

    private static void AppendNullableJsonProperty(StringBuilder builder, string name, string value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value == null ? "null" : Quote(value));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendNullableJsonIntegerProperty(StringBuilder builder, string name, int? value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null");
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private sealed class RuntimeLaneCollector : IItemLaneTraverser
    {
        public List<IItemLane> Lanes { get; } = new List<IItemLane>();

        public void Traverse(IItemLane lane)
        {
            if (lane != null)
            {
                Lanes.Add(lane);
            }
        }
    }

    private sealed class RuntimeBuildingObservation
    {
        public RuntimeBuildingObservation(IslandModel island, BuildingModel building)
        {
            Island = island;
            Building = building;
        }

        public IslandModel Island { get; }
        public BuildingModel Building { get; }
        public object Configuration { get; set; }
        public string ConfigurationType { get; set; } = string.Empty;
        public List<string> ConfigurationFields { get; set; } = new List<string>();
        public ILocalizedSimulation LocalizedSimulation { get; set; }
        public IItemSimulation Simulation { get; set; }
        public string SimulationStatus { get; set; } = "unavailable";
        public string SimulationType { get; set; } = string.Empty;
        public string SimulationModuleVersionId { get; set; } = string.Empty;
        public List<IItemLane> Lanes { get; set; } = new List<IItemLane>();
        public Dictionary<IItemLane, List<string>> LaneMemberPaths { get; set; } =
            new Dictionary<IItemLane, List<string>>(ReferenceEqualityComparer.Instance);
        public bool TraversalComplete { get; set; }
        public bool SimulationMemberEnumerationComplete { get; set; }
        public List<string> SimulationMemberPaths { get; set; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    private sealed class ConnectorMatch
    {
        public ConnectorMatch(
            string status,
            int? ordinal,
            string connectorType,
            GlobalTilePivot globalPivot,
            IslandTilePivot islandPivot,
            bool isConfirmed = false)
        {
            Status = status;
            Ordinal = ordinal;
            ConnectorType = connectorType ?? string.Empty;
            GlobalPivot = globalPivot;
            IslandPivot = islandPivot;
            IsConfirmed = isConfirmed;
        }

        public string Status { get; }
        public int? Ordinal { get; }
        public string ConnectorType { get; }
        public GlobalTilePivot GlobalPivot { get; }
        public IslandTilePivot IslandPivot { get; }
        public bool IsConfirmed { get; }

        public static ConnectorMatch Unavailable(string status)
        {
            return new ConnectorMatch(status, null, string.Empty, default(GlobalTilePivot), default(IslandTilePivot));
        }
    }
}
