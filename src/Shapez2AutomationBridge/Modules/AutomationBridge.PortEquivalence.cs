using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.Features.SpacePaths.IslandIO;
using Game.Content.Features.Fluids;
using Game.Interaction;
using Game.Interaction.EntitiesPlacement;
using Unity.Mathematics;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static bool IsFluidBoundaryPortBuilding(IslandModel island, BuildingModel building)
    {
        if (building.Definition.Id.ToString()
                .IndexOf("FluidPort", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        return IsNotchTile(island, building.Tile_G);
    }

    private static bool IsExtractorPlatformDefinition(string platformDefinitionId)
    {
        return string.Equals(platformDefinitionId, "Layout_ShapeMiner", StringComparison.Ordinal) ||
               string.Equals(platformDefinitionId, "Layout_FluidMiner", StringComparison.Ordinal);
    }

    private static bool IsNotchTile(IslandModel island, GlobalTileCoordinate tile)
    {
        var query = new IslandLayoutQuery(
            island.ToDescriptor(),
            island.Map.MaxBuildingLayer);
        return query.GetNotchFlag_G(tile).HasValue;
    }


    private string BuildPortFlowSnapshotJson(
        GameSessionOrchestrator session,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        RefreshPortFlowObservation(session);
        IslandId islandId = new IslandId(GetUInt(command, "islandId", GetUInt(command, "id", 0)));
        bool includeInternalFluidPorts = GetBool(command, "includeInternalFluidPorts", fallback: false);
        if (!session.MapModel.TryGetIsland(islandId, out IslandModel island))
        {
            throw new InvalidOperationException($"island not found: {islandId}");
        }

        List<string> ports = island.Buildings
           .Select(building => FormatBoundaryPortFlowJson(
               session.MapModel.Simulator,
               island,
               building,
               includeInternalFluidPorts))
           .Where(json => json != null)
           .ToList();

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "capturedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);
        AppendJsonProperty(builder, "capturedSimulationTicks", session.MapModel.Simulator.SimulationTime.Value, trailingComma: true);
        AppendJsonProperty(builder, "includeInternalFluidPorts", includeInternalFluidPorts, trailingComma: true);
        builder.Append("\"island\":");
        builder.Append(FormatIslandJson(island));
        builder.Append(',');
        builder.Append("\"connectivity\":");
        builder.Append(FormatIslandConnectivityJson(session.MapModel, island));
        builder.Append(',');
        AppendJsonProperty(builder, "boundaryPortCount", ports.Count, trailingComma: true);
        builder.Append("\"ports\":[");
        AppendJoined(builder, ports);
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private string NotchPortPairProbe(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        RefreshPortFlowObservation(session);
        BuildingId buildingId = new BuildingId(checked((int)GetUInt(command, "buildingId", GetUInt(command, "id", 0))));
        if (!session.MapModel.TryGetBuilding(in buildingId, out BuildingModel building))
        {
            return BuildResponseJson(id, op, ok: false, message: $"building not found: {buildingId}", dataJson: "{}");
        }

        string definitionId = building.Definition.Id.ToString();
        bool isSender = definitionId.IndexOf("Sender", StringComparison.OrdinalIgnoreCase) >= 0;
        bool isReceiver = definitionId.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isSender && !isReceiver)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: $"building is not a sender/receiver port: {definitionId}",
                dataJson: "{}");
        }

        string senderId = isSender
            ? definitionId
            : ReplaceOrdinalIgnoreCase(definitionId, "Receiver", "Sender");
        string receiverId = isReceiver
            ? definitionId
            : ReplaceOrdinalIgnoreCase(definitionId, "Sender", "Receiver");
        Dictionary<string, IBuildingDefinition> definitions = GetAllBuildingDefinitions(session.Mode.Buildings)
            .GroupBy(info => info.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Definition, StringComparer.Ordinal);
        if (!definitions.TryGetValue(senderId, out IBuildingDefinition senderDefinition) ||
            !definitions.TryGetValue(receiverId, out IBuildingDefinition receiverDefinition))
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: $"paired port definitions not found: sender={senderId}, receiver={receiverId}",
                dataJson: "{}");
        }

        using var placementData = new Game.Placement.Data.FlatPlacementData(logger);
        placementData.AddBuildingPlacement(new Game.Placement.Processing.BuildingPlacement(
            building.ToDescriptor(),
            (PlacementAllowability)3,
            1));
        var errors = new Game.Interaction.EntitiesPlacement.PlacementErrors();
        var processor = new PathAtNotchesUpgradeToPortsProcessor(senderDefinition, receiverDefinition);
        IReadOnlyMapLayoutModel layoutModel = TryGetLayoutModel(session.MapModel);
        if (layoutModel == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "map layout model not available", dataJson: "{}");
        }

        processor.Process(
            placementData,
            default(PlacementInputHolder),
            session.MapModel,
            layoutModel,
            errors);

        var placements = new HashSet<Game.Placement.Processing.BuildingPlacement>();
        placementData.GetAllBuildings(placements);
        string[] placementJson = placements
            .OrderBy(placement => placement.PlacementIndex)
            .Select(placement =>
            {
                BuildingDescriptor descriptor = placement.Descriptor;
                return "{" +
                       "\"placementIndex\":" + placement.PlacementIndex.ToString(CultureInfo.InvariantCulture) + "," +
                       "\"definition\":" + Quote(descriptor.Definition.Id.ToString()) + "," +
                       "\"position\":" + Quote(descriptor.Transform.Position.ToString()) + "," +
                       "\"rotation\":" + Quote(descriptor.Transform.Rotation.ToString()) +
                       "}";
            })
            .ToArray();
        string[] extraRemovals = placementData.ExtraBuildingsToRemovePositions
            .Select(position => Quote(position.ToString()))
            .ToArray();
        bool hasSender = placements.Any(placement =>
            string.Equals(placement.Descriptor.Definition.Id.ToString(), senderId, StringComparison.Ordinal));
        bool hasReceiver = placements.Any(placement =>
            string.Equals(placement.Descriptor.Definition.Id.ToString(), receiverId, StringComparison.Ordinal));
        string dataJson =
            "{" +
            "\"sourceBuildingId\":" + building.Id.Id.ToString(CultureInfo.InvariantCulture) + "," +
            "\"sourceDefinition\":" + Quote(definitionId) + "," +
            "\"sourcePosition\":" + Quote(building.Tile_G.ToString()) + "," +
            "\"senderDefinition\":" + Quote(senderId) + "," +
            "\"receiverDefinition\":" + Quote(receiverId) + "," +
            "\"hasSenderPlacement\":" + (hasSender ? "true" : "false") + "," +
            "\"hasReceiverPlacement\":" + (hasReceiver ? "true" : "false") + "," +
            "\"processorErrorCount\":" + errors.FlaggedErrors.Count.ToString(CultureInfo.InvariantCulture) + "," +
            "\"placements\":[" + string.Join(",", placementJson) + "]," +
            "\"extraBuildingsToRemove\":[" + string.Join(",", extraRemovals) + "]" +
            "}";
        return BuildResponseJson(
            id,
            op,
            ok: hasSender && hasReceiver && !errors.HasFlaggedErrors,
            message: hasSender && hasReceiver
                ? "native notch processor produced a synchronized port pair"
                : "native notch processor did not produce a synchronized port pair",
            dataJson: dataJson);
    }

    private string BuildPlatformEquivalenceSnapshotJson(
        GameSessionOrchestrator session,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        bool includeInternalFluidPorts = GetBool(command, "includeInternalFluidPorts", fallback: true);
        List<EquivalenceSnapshotTarget> targets = ParseEquivalenceSnapshotTargets(command);
        if (targets.Count == 0)
        {
            throw new InvalidOperationException("platform equivalence snapshot requires ids=...");
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "capturedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);
        AppendJsonProperty(builder, "capturedSimulationTicks", session.MapModel.Simulator.SimulationTime.Value, trailingComma: true);
        AppendJsonProperty(builder, "includeInternalFluidPorts", includeInternalFluidPorts, trailingComma: true);
        AppendJsonProperty(builder, "targetCount", targets.Count, trailingComma: true);
        builder.Append("\"items\":[");
        AppendJoined(
            builder,
            targets.Select(target => FormatPlatformEquivalenceItemJson(
                session,
                target,
                includeInternalFluidPorts)));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private static List<EquivalenceSnapshotTarget> ParseEquivalenceSnapshotTargets(
        IReadOnlyDictionary<string, string> command)
    {
        string idsText = GetString(command, "ids", string.Empty);
        string labelsText = GetString(command, "labels", string.Empty);
        string[] idParts = idsText
           .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
           .Select(part => part.Trim())
           .ToArray();
        string[] labelParts = labelsText
           .Split(new[] { ',', ';' }, StringSplitOptions.None)
           .Select(part => part.Trim())
           .ToArray();

        var result = new List<EquivalenceSnapshotTarget>();
        for (int index = 0; index < idParts.Length; index++)
        {
            if (!uint.TryParse(idParts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
            {
                continue;
            }

            string label = index < labelParts.Length && !string.IsNullOrWhiteSpace(labelParts[index])
                ? labelParts[index]
                : $"island-{id}";
            result.Add(new EquivalenceSnapshotTarget(label, new IslandId(id)));
        }

        return result;
    }

    private string FormatPlatformEquivalenceItemJson(
        GameSessionOrchestrator session,
        EquivalenceSnapshotTarget target,
        bool includeInternalFluidPorts)
    {
        if (!session.MapModel.TryGetIsland(target.IslandId, out IslandModel island))
        {
            var missingBuilder = new StringBuilder();
            missingBuilder.Append('{');
            AppendJsonProperty(missingBuilder, "label", target.Label, trailingComma: true);
            AppendJsonProperty(missingBuilder, "id", target.IslandId.Id, trailingComma: true);
            AppendJsonProperty(missingBuilder, "found", false, trailingComma: true);
            missingBuilder.Append("\"warnings\":[\"island_not_found\"]");
            missingBuilder.Append('}');
            return missingBuilder.ToString();
        }

        PlatformEquivalenceSummary summary = BuildPlatformEquivalenceSummary(
            session.MapModel,
            session.MapModel.Simulator,
            island,
            includeInternalFluidPorts);
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "label", target.Label, trailingComma: true);
        AppendJsonProperty(builder, "found", true, trailingComma: true);
        builder.Append("\"island\":");
        builder.Append(FormatIslandJson(island));
        builder.Append(',');
        builder.Append("\"connectivity\":");
        builder.Append(FormatIslandConnectivityJson(session.MapModel, island));
        builder.Append(',');
        builder.Append("\"customDataTypes\":[");
        AppendJoined(builder, CollectCustomDataTypeNames(island.Definition?.CustomData).Select(Quote));
        builder.Append("],");
        builder.Append("\"customDataDetails\":[");
        AppendJoined(builder, CollectCustomDataDetails(island.Definition?.CustomData));
        builder.Append("],");
        builder.Append("\"summary\":");
        builder.Append(summary.ToJson());
        builder.Append('}');
        return builder.ToString();
    }

    private PlatformEquivalenceSummary BuildPlatformEquivalenceSummary(
        IMapModel mapModel,
        ISimulator simulator,
        IslandModel island,
        bool includeInternalFluidPorts)
    {
        var summary = new PlatformEquivalenceSummary();
        summary.ConnectedShapeMinerExtensionChainCount = CountConnectedExtensionChain(
            mapModel,
            island,
            "Layout_ShapeMinerExtension");
        summary.ConnectedFluidMinerExtensionChainCount = CountConnectedExtensionChain(
            mapModel,
            island,
            "Layout_FluidMinerExtension");
        summary.NativeConnectedShapeMinerExtensionChainCount = CountNativeConnectedExtensionChain(
            simulator,
            mapModel,
            island,
            "ShapeMiningSystem",
            "Layout_ShapeMinerExtension");
        summary.NativeConnectedFluidMinerExtensionChainCount = CountNativeConnectedExtensionChain(
            simulator,
            mapModel,
            island,
            "FluidExtractingSystem",
            "Layout_FluidMinerExtension");

        foreach (GlobalChunkCoordinate chunk in island.Chunks)
        {
            if (!simulator.TryFindChunkSimulation(chunk, out ILocalizedChunkSimulation localized))
            {
                summary.MissingChunkSimulationCount++;
                summary.AddChunkSimulation("<missing>");
                continue;
            }

            summary.LocalizedChunkSimulationCount++;
            summary.AddChunkSimulation(localized.Simulation?.GetType().Name ?? localized.GetType().Name);
            if (localized is IConnectableSimulation)
            {
                summary.ConnectableChunkSimulationCount++;
            }
        }

        foreach (BuildingModel building in island.Buildings)
        {
            AddAllFluidSimulationSummary(simulator, building, summary);
            AddPortEquivalenceSummary(simulator, island, building, includeInternalFluidPorts, summary);
        }

        summary.FinalizeWarnings(island.DefinitionId.ToString());
        return summary;
    }

    private static void AddAllFluidSimulationSummary(
        ISimulator simulator,
        BuildingModel building,
        PlatformEquivalenceSummary summary)
    {
        if (simulator == null ||
            building == null ||
            summary == null ||
            !simulator.TryFindTileSimulation(building.Tile_G, out ILocalizedTileSimulation localized) ||
            !(localized?.Simulation is IFluidSimulation fluidSimulation))
        {
            return;
        }

        summary.AllFluidSimulationCount++;
        string simulationType = localized.Simulation.GetType().Name;
        summary.AddAllFluidSimulationType(simulationType);
        for (int i = 0; i < fluidSimulation.NumFluidReceivers; i++)
        {
            IFluidReceiver receiver = fluidSimulation.GetFluidReceiver(i);
            IFluid fluid = receiver?.Fluid;
            FluidUnit demand = fluid == null
                ? FluidUnit.Zero
                : receiver.CurrentDemand(fluid, FluidObservationTicks, out _);
            summary.AllFluidReceiverLaneCount++;
            summary.AllFluidDemandLiters += demand.LitersApprox;
            summary.AddAllFluidDemandBySimulationType(simulationType, demand.LitersApprox);
            if (receiver is IFluidContainer receiverContainer)
            {
                summary.AllFluidStoredLiters += receiverContainer.Value.LitersApprox;
            }
        }

        for (int i = 0; i < fluidSimulation.NumFluidProviders; i++)
        {
            IFluidProvider provider = fluidSimulation.GetFluidProvider(i);
            IFluid fluid = provider?.Fluid;
            FluidUnit supply = fluid == null
                ? FluidUnit.Zero
                : provider.CurrentSupply(fluid, FluidObservationTicks, out _);
            summary.AllFluidProviderLaneCount++;
            summary.AllFluidSupplyLiters += supply.LitersApprox;
            summary.AddAllFluidSupplyBySimulationType(simulationType, supply.LitersApprox);
            if (provider is IFluidContainer providerContainer)
            {
                summary.AllFluidStoredLiters += providerContainer.Value.LitersApprox;
            }
        }
    }

    private static int CountConnectedExtensionChain(
        IMapModel mapModel,
        IslandModel island,
        string extensionDefinitionId)
    {
        if (mapModel?.Islands == null ||
            island == null ||
            string.IsNullOrWhiteSpace(extensionDefinitionId))
        {
            return 0;
        }

        var extensionByChunk = new Dictionary<string, IslandModel>(StringComparer.Ordinal);
        foreach (IslandModel other in mapModel.Islands)
        {
            if (other == null ||
                other.Id.Id == island.Id.Id ||
                !string.Equals(other.DefinitionId.ToString(), extensionDefinitionId, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (GlobalChunkCoordinate chunk in other.Chunks)
            {
                extensionByChunk[MakeGlobalChunkKey(chunk)] = other;
            }
        }

        int longestStraightChain = 0;
        foreach (GlobalChunkCoordinate chunk in island.Chunks)
        {
            foreach (GlobalChunkCoordinate neighbor in EnumerateCardinalNeighborChunks(chunk))
            {
                int stepX = neighbor.x - chunk.x;
                int stepY = neighbor.y - chunk.y;
                int stepZ = neighbor.z - chunk.z;
                int chainLength = 0;
                var visitedExtensions = new HashSet<uint>();
                GlobalChunkCoordinate cursor = neighbor;
                while (extensionByChunk.TryGetValue(MakeGlobalChunkKey(cursor), out IslandModel extension) &&
                       visitedExtensions.Add(extension.Id.Id))
                {
                    chainLength++;
                    cursor = new GlobalChunkCoordinate(
                        cursor.x + stepX,
                        cursor.y + stepY,
                        (short)(cursor.z + stepZ));
                }

                longestStraightChain = Math.Max(longestStraightChain, chainLength);
            }
        }

        return Math.Min(3, longestStraightChain);
    }

    private static int CountNativeConnectedExtensionChain(
        ISimulator simulator,
        IMapModel mapModel,
        IslandModel island,
        string extractionSystemTypeName,
        string extensionDefinitionId)
    {
        object extractionSystem = FindSimulationSystem(simulator, extractionSystemTypeName);
        MethodInfo isConnectedMethod = extractionSystem?.GetType().GetMethod(
            "IsChainAtThisPositionConnectedToAnExtractor",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (isConnectedMethod == null ||
            mapModel?.Islands == null ||
            island == null ||
            string.IsNullOrWhiteSpace(extensionDefinitionId))
        {
            return 0;
        }

        var extensionByChunk = new Dictionary<string, IslandModel>(StringComparer.Ordinal);
        foreach (IslandModel other in mapModel.Islands)
        {
            if (other == null ||
                other.Id.Id == island.Id.Id ||
                !string.Equals(other.DefinitionId.ToString(), extensionDefinitionId, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (GlobalChunkCoordinate chunk in other.Chunks)
            {
                extensionByChunk[MakeGlobalChunkKey(chunk)] = other;
            }
        }

        int longestStraightChain = 0;
        foreach (GlobalChunkCoordinate chunk in island.Chunks)
        {
            foreach (GlobalChunkCoordinate neighbor in EnumerateCardinalNeighborChunks(chunk))
            {
                int stepX = neighbor.x - chunk.x;
                int stepY = neighbor.y - chunk.y;
                int stepZ = neighbor.z - chunk.z;
                int chainLength = 0;
                var visitedExtensions = new HashSet<uint>();
                GlobalChunkCoordinate cursor = neighbor;
                while (extensionByChunk.TryGetValue(MakeGlobalChunkKey(cursor), out IslandModel extension) &&
                       visitedExtensions.Add(extension.Id.Id) &&
                       IsNativeChainConnected(isConnectedMethod, extractionSystem, cursor))
                {
                    chainLength++;
                    cursor = new GlobalChunkCoordinate(
                        cursor.x + stepX,
                        cursor.y + stepY,
                        (short)(cursor.z + stepZ));
                }

                longestStraightChain = Math.Max(longestStraightChain, chainLength);
            }
        }

        return Math.Min(3, longestStraightChain);
    }

    private static object FindSimulationSystem(ISimulator simulator, string typeName)
    {
        if (simulator == null || string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        try
        {
            return (simulator as Simulator)?.Systems?
               .FirstOrDefault(system => system != null &&
                                         string.Equals(system.GetType().Name, typeName, StringComparison.Ordinal));
        }
        catch
        {
            return null;
        }
    }

    private static bool IsNativeChainConnected(MethodInfo method, object target, GlobalChunkCoordinate chunk)
    {
        try
        {
            object result = method.Invoke(target, new object[] { chunk });
            return result is bool value && value;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<GlobalChunkCoordinate> EnumerateCardinalNeighborChunks(GlobalChunkCoordinate chunk)
    {
        yield return new GlobalChunkCoordinate(chunk.x + 1, chunk.y, chunk.z);
        yield return new GlobalChunkCoordinate(chunk.x - 1, chunk.y, chunk.z);
        yield return new GlobalChunkCoordinate(chunk.x, chunk.y + 1, chunk.z);
        yield return new GlobalChunkCoordinate(chunk.x, chunk.y - 1, chunk.z);
    }

    private static string MakeGlobalChunkKey(GlobalChunkCoordinate chunk)
    {
        return $"{chunk.x}:{chunk.y}:{chunk.z}";
    }

    private void AddPortEquivalenceSummary(
        ISimulator simulator,
        IslandModel island,
        BuildingModel building,
        bool includeInternalFluidPorts,
        PlatformEquivalenceSummary summary)
    {
        string definitionId = building.Definition.Id.ToString();
        bool isFluidPort = definitionId.IndexOf("FluidPort", StringComparison.OrdinalIgnoreCase) >= 0;
        bool isBoundaryPort = TryGetBoundaryNotchIndex(island, building, out _);
        bool isFluidBoundaryPort = isFluidPort && IsFluidBoundaryPortBuilding(island, building);
        if (!isBoundaryPort &&
            !isFluidBoundaryPort &&
            !(includeInternalFluidPorts && isFluidPort))
        {
            return;
        }

        summary.PortCount++;
        if (isBoundaryPort)
        {
            summary.BoundaryPortCount++;
        }
        if (isFluidBoundaryPort)
        {
            summary.FluidBoundaryPortCount++;
        }

        summary.AddPortDefinition(definitionId);
        bool found = simulator.TryFindTileSimulation(building.Tile_G, out ILocalizedTileSimulation localized);
        if (!found)
        {
            summary.MissingTileSimulationCount++;
            summary.AddPortSimulation("<missing>");
            return;
        }

        string simulationName = localized?.Simulation == null
            ? string.Empty
            : localized.Simulation.GetType().Name;
        summary.AddPortSimulation(simulationName);

        if (localized?.Simulation is IItemSimulation itemSimulation)
        {
            for (int i = 0; i < itemSimulation.NumItemReceivers; i++)
            {
                AddItemLaneEquivalenceSummary(
                    simulator,
                    itemSimulation.GetItemReceiver(i),
                    simulator.SimulationTime,
                    summary);
            }

            for (int i = 0; i < itemSimulation.NumItemProviders; i++)
            {
                AddItemLaneEquivalenceSummary(
                    simulator,
                    itemSimulation.GetItemProvider(i),
                    simulator.SimulationTime,
                    summary);
            }
        }

        if (localized?.Simulation is IFluidSimulation fluidSimulation)
        {
            for (int i = 0; i < fluidSimulation.NumFluidReceivers; i++)
            {
                IFluidReceiver receiver = fluidSimulation.GetFluidReceiver(i);
                IFluid fluid = receiver?.Fluid;
                FluidUnit demand = fluid == null
                    ? FluidUnit.Zero
                    : receiver.CurrentDemand(fluid, FluidObservationTicks, out _);
                summary.FluidReceiverLaneCount++;
                summary.FluidDemandLiters += demand.LitersApprox;
                if (receiver is IFluidContainer receiverContainer)
                {
                    summary.FluidStoredLiters += receiverContainer.Value.LitersApprox;
                }
                summary.AddFluidLaneType(receiver?.GetType().Name ?? string.Empty);
                summary.AddFluidName(fluid?.ToString() ?? string.Empty);
            }

            for (int i = 0; i < fluidSimulation.NumFluidProviders; i++)
            {
                IFluidProvider provider = fluidSimulation.GetFluidProvider(i);
                IFluid fluid = provider?.Fluid;
                FluidUnit supply = fluid == null
                    ? FluidUnit.Zero
                    : provider.CurrentSupply(fluid, FluidObservationTicks, out _);
                summary.FluidProviderLaneCount++;
                summary.FluidSupplyLiters += supply.LitersApprox;
                if (provider is IFluidContainer providerContainer)
                {
                    summary.FluidStoredLiters += providerContainer.Value.LitersApprox;
                }
                summary.AddFluidLaneType(provider?.GetType().Name ?? string.Empty);
                summary.AddFluidName(fluid?.ToString() ?? string.Empty);
            }
        }
    }

    private void AddItemLaneEquivalenceSummary(
        ISimulator simulator,
        object laneObject,
        Ticks simulationTime,
        PlatformEquivalenceSummary summary)
    {
        summary.ItemLaneCount++;
        summary.AddItemLaneType(laneObject?.GetType().Name ?? string.Empty);

        if (laneObject is IItemLane itemLane)
        {
            for (int itemIndex = 0; itemIndex < itemLane.ItemCount; itemIndex++)
            {
                IBeltItem item = itemLane.GetItem(itemIndex);
                if (item == null)
                {
                    continue;
                }

                summary.ResidentItemCount++;
                summary.AddResidentShape(GetItemCode(item));
            }
        }

        if (laneObject is IItemReceiver receiver)
        {
            PortFlowObservationEntry probe = GetPortFlowObservationEntry(receiver);
            if (probe == null)
            {
                summary.AcceptedCountsAvailable = false;
                summary.AcceptedCountStatus = PortFlowCountStatusForReceiver(receiver);
                return;
            }

            if (summary.AcceptedCountStatus == "observer-not-active") summary.AcceptedCountStatus = "observed";

            summary.ProbedItemReceiverCount++;
            summary.AcceptedTotal = (summary.AcceptedTotal ?? 0L) + probe.AcceptedTotal;
            float? wallRate = probe.AcceptedPerSecond();
            if (wallRate.HasValue && summary.AcceptedWallRateAvailable) summary.AcceptedPerSecond = (summary.AcceptedPerSecond ?? 0f) + wallRate.Value;
            else { summary.AcceptedWallRateAvailable = false; summary.AcceptedPerSecond = null; }
            float? simulationRate = probe.AcceptedPerSimulationSecond(simulationTime);
            if (simulationRate.HasValue && summary.AcceptedSimulationRateAvailable) summary.AcceptedPerSimulationSecond = (summary.AcceptedPerSimulationSecond ?? 0f) + simulationRate.Value;
            else { summary.AcceptedSimulationRateAvailable = false; summary.AcceptedPerSimulationSecond = null; }
            summary.AcceptedPerSimulationSecondStatus = simulationRate.HasValue ? "observed" : "native-simulation-time-not-advanced";
            foreach (KeyValuePair<string, long> pair in probe.AcceptedShapes)
            {
                summary.AddAcceptedShape(pair.Key, pair.Value);
            }
        }
    }

    private static IEnumerable<string> CollectCustomDataTypeNames(ICustomDataReader customData)
    {
        return customData?.All
           .Select(data => data?.GetType().FullName ?? string.Empty)
           .Where(type => !string.IsNullOrWhiteSpace(type))
           .Distinct(StringComparer.Ordinal)
           .OrderBy(type => type, StringComparer.Ordinal)
           .ToArray() ?? Array.Empty<string>();
    }

    private static IEnumerable<string> CollectCustomDataDetails(ICustomDataReader customData)
    {
        if (customData?.All == null)
        {
            return Array.Empty<string>();
        }

        return customData.All
           .Where(data => data != null)
           .Select(FormatCustomDataDetailJson)
           .OrderBy(json => json, StringComparer.Ordinal)
           .ToArray();
    }

    private static string FormatCustomDataDetailJson(object data)
    {
        Type type = data.GetType();
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "type", type.FullName ?? type.Name, trailingComma: true);
        builder.Append("\"fields\":[");
        AppendJoined(builder, CollectInspectableMemberDetails(data, type));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private static IEnumerable<string> CollectInspectableMemberDetails(object data, Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var entries = new List<string>();

        foreach (FieldInfo field in type.GetFields(flags))
        {
            entries.Add(FormatInspectableMemberDetailJson("field", field.Name, field.FieldType, SafeGetValue(() => field.GetValue(data))));
        }

        foreach (PropertyInfo property in type.GetProperties(flags))
        {
            if (property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            MethodInfo getter = property.GetGetMethod(nonPublic: true);
            if (getter == null)
            {
                continue;
            }

            entries.Add(FormatInspectableMemberDetailJson(
                "property",
                property.Name,
                property.PropertyType,
                SafeGetValue(() => property.GetValue(data, null))));
        }

        return entries
           .OrderBy(entry => entry, StringComparer.Ordinal)
           .Take(80)
           .ToArray();
    }

    private static object SafeGetValue(Func<object> getter)
    {
        try
        {
            return getter();
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }

    private static string FormatInspectableMemberDetailJson(string kind, string name, Type memberType, object value)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "kind", kind, trailingComma: true);
        AppendJsonProperty(builder, "name", name, trailingComma: true);
        AppendJsonProperty(builder, "memberType", memberType?.FullName ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "summary", SummarizeInspectableValue(value), trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static string SummarizeInspectableValue(object value)
    {
        if (value == null)
        {
            return "null";
        }

        if (value is string text)
        {
            return text.Length <= 120 ? text : text.Substring(0, 120);
        }

        if (value is Array array)
        {
            string elementType = value.GetType().GetElementType()?.FullName ?? "unknown";
            string[] samples = array
               .Cast<object>()
               .Take(6)
               .Select(SummarizeInspectableObjectIdentity)
               .Where(summary => !string.IsNullOrWhiteSpace(summary))
               .ToArray();
            return samples.Length == 0
                ? $"Array[{array.Length}] of {elementType}"
                : $"Array[{array.Length}] of {elementType}: {string.Join(" | ", samples)}";
        }

        if (value is System.Collections.ICollection collection)
        {
            return $"Collection[{collection.Count}] of {value.GetType().FullName}";
        }

        Type type = value.GetType();
        if (type.IsPrimitive || value is decimal || value is Enum)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        return type.FullName ?? type.Name;
    }

    private static string SummarizeInspectableObjectIdentity(object value)
    {
        if (value == null)
        {
            return "null";
        }

        var parts = new List<string>();
        Type type = value.GetType();
        parts.Add(type.Name);
        TryAppendUnityObjectName(parts, value);
        string lodMeshMaterialSummary = TrySummarizeLodMeshMaterialAsset(value);
        if (!string.IsNullOrWhiteSpace(lodMeshMaterialSummary))
        {
            parts.Add(lodMeshMaterialSummary);
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (FieldInfo field in type.GetFields(flags).Take(8))
        {
            object fieldValue = SafeGetValue(() => field.GetValue(value));
            string nestedName = TryGetUnityObjectName(fieldValue);
            if (!string.IsNullOrWhiteSpace(nestedName))
            {
                parts.Add($"{field.Name}={nestedName}");
            }
        }

        return string.Join(":", parts);
    }

    private static string TrySummarizeLodMeshMaterialAsset(object value)
    {
        if (value == null)
        {
            return string.Empty;
        }

        Type type = value.GetType();
        if (type.Name.IndexOf("LODMeshMaterial", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return string.Empty;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var parts = new List<string>();
        object meshAsset = type.GetField("MeshAsset", flags)?.GetValue(value);
        object materialAsset = type.GetField("MaterialAsset", flags)?.GetValue(value);
        string meshSummary = TrySummarizeLodMeshAsset(meshAsset);
        string materialSummary = TrySummarizeLodMaterialAsset(materialAsset);
        if (!string.IsNullOrWhiteSpace(meshSummary))
        {
            parts.Add(meshSummary);
        }

        if (!string.IsNullOrWhiteSpace(materialSummary))
        {
            parts.Add(materialSummary);
        }

        return string.Join(",", parts);
    }

    private static string TrySummarizeLodMeshAsset(object meshAsset)
    {
        if (meshAsset == null)
        {
            return string.Empty;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object meshes = meshAsset.GetType().GetField("Meshes", flags)?.GetValue(meshAsset);
        if (meshes == null)
        {
            return string.Empty;
        }

        var entries = new List<string>();
        foreach (FieldInfo field in meshes.GetType().GetFields(flags))
        {
            if (field.FieldType.Name.IndexOf("MeshReference", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            object meshReference = field.GetValue(meshes);
            Mesh mesh = TryGetUnityMesh(meshReference);
            if (mesh == null)
            {
                continue;
            }

            entries.Add($"{field.Name}={SummarizeUnityMesh(mesh)}");
        }

        return entries.Count == 0 ? string.Empty : $"meshes[{string.Join("; ", entries)}]";
    }

    private static string TrySummarizeLodMaterialAsset(object materialAsset)
    {
        if (materialAsset == null)
        {
            return string.Empty;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object materials = materialAsset.GetType().GetField("Materials", flags)?.GetValue(materialAsset);
        if (materials == null)
        {
            return string.Empty;
        }

        var entries = new List<string>();
        foreach (FieldInfo field in materials.GetType().GetFields(flags))
        {
            if (field.FieldType.Name.IndexOf("MaterialReference", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            object materialReference = field.GetValue(materials);
            Material material = TryGetUnityMaterial(materialReference);
            if (material == null)
            {
                continue;
            }

            entries.Add($"{field.Name}={material.name}");
        }

        return entries.Count == 0 ? string.Empty : $"materials[{string.Join("; ", entries)}]";
    }

    private static Mesh TryGetUnityMesh(object meshReference)
    {
        if (meshReference == null)
        {
            return null;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return meshReference.GetType().GetField("_Mesh", flags)?.GetValue(meshReference) as Mesh;
    }

    private static Material TryGetUnityMaterial(object materialReference)
    {
        if (materialReference == null)
        {
            return null;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return materialReference.GetType().GetField("_Material", flags)?.GetValue(materialReference) as Material;
    }

    private static string SummarizeUnityMesh(Mesh mesh)
    {
        if (mesh == null)
        {
            return string.Empty;
        }

        Bounds bounds = mesh.bounds;
        var submeshes = new List<string>();
        int subMeshCount = Math.Min(mesh.subMeshCount, 8);
        for (int i = 0; i < subMeshCount; i++)
        {
            try
            {
                submeshes.Add($"s{i}:indices={mesh.GetIndexCount(i)},start={mesh.GetIndexStart(i)},base={mesh.GetBaseVertex(i)}");
            }
            catch (Exception ex)
            {
                submeshes.Add($"s{i}:{ex.GetType().Name}");
            }
        }

        return
            $"{mesh.name},v={mesh.vertexCount},sub={mesh.subMeshCount}," +
            $"boundsCenter=({bounds.center.x:F2},{bounds.center.y:F2},{bounds.center.z:F2})," +
            $"boundsSize=({bounds.size.x:F2},{bounds.size.y:F2},{bounds.size.z:F2})," +
            $"submeshes={string.Join("/", submeshes)}";
    }

    private static void TryAppendUnityObjectName(List<string> parts, object value)
    {
        string name = TryGetUnityObjectName(value);
        if (!string.IsNullOrWhiteSpace(name))
        {
            parts.Add(name);
        }
    }

    private static string TryGetUnityObjectName(object value)
    {
        try
        {
            if (value is UnityEngine.Object unityObject)
            {
                return unityObject.name ?? string.Empty;
            }
        }
        catch
        {
            return string.Empty;
        }

        return string.Empty;
    }

    private static string FormatIslandConnectivityJson(IMapModel mapModel, IslandModel island)
    {
        int definitionConnectorCount = CountIslandConnectorDataConnections(island.Definition?.CustomData);
        int instanceModelConnectorCount = -1;
        int instanceModelConnectionCount = -1;
        string layoutModelType = string.Empty;

        try
        {
            IReadOnlyMapLayoutModel layoutModel = TryGetLayoutModel(mapModel);
            if (layoutModel != null)
            {
                layoutModelType = layoutModel.GetType().FullName ?? layoutModel.GetType().Name;
            }

            var instanceModel = island.Instance;
            instanceModelConnectorCount = instanceModel.NumConnectors;
            instanceModelConnectionCount = CountIslandInstanceModelConnections(instanceModel);
        }
        catch
        {
            instanceModelConnectorCount = -2;
            instanceModelConnectionCount = -2;
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "definitionConnectorCount", definitionConnectorCount, trailingComma: true);
        AppendJsonProperty(builder, "instanceModelConnectorCount", instanceModelConnectorCount, trailingComma: true);
        AppendJsonProperty(builder, "instanceModelConnectionCount", instanceModelConnectionCount, trailingComma: true);
        AppendJsonProperty(builder, "layoutModelType", layoutModelType, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static IReadOnlyMapLayoutModel TryGetLayoutModel(IMapModel mapModel)
    {
        if (mapModel is IReadOnlyMapLayoutModel direct)
        {
            return direct;
        }

        object layoutModel = mapModel?.GetType()
           .GetField("LayoutModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.GetValue(mapModel);
        return layoutModel as IReadOnlyMapLayoutModel;
    }

    private static int CountIslandConnectorDataConnections(ICustomDataReader customData)
    {
        if (customData == null)
        {
            return 0;
        }

        int total = 0;
        foreach (object data in customData.All)
        {
            if (data is IIslandConnectorData)
            {
                total += CountAllConnections(data);
            }
        }

        return total;
    }

    private static int CountIslandInstanceModelConnections(IslandInstanceModel instanceModel)
    {
        object connectorData = typeof(IslandInstanceModel)
           .GetField("ConnectorData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.GetValue(instanceModel);
        return CountAllConnections(connectorData);
    }

    private static int CountAllConnections(object connectorData)
    {
        object allConnections = connectorData?.GetType()
           .GetField("AllConnections", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.GetValue(connectorData);
        return allConnections is System.Collections.ICollection collection ? collection.Count : 0;
    }

    private static string ReplaceOrdinalIgnoreCase(string value, string oldValue, string newValue)
    {
        int index = value?.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase) ?? -1;
        return index < 0
            ? value
            : value.Substring(0, index) + newValue + value.Substring(index + oldValue.Length);
    }

    private string FormatBoundaryPortFlowJson(
        ISimulator simulator,
        IslandModel island,
        BuildingModel building,
        bool includeInternalFluidPorts)
    {
        string definitionId = building.Definition.Id.ToString();
        bool isFluidPort = definitionId.IndexOf("FluidPort", StringComparison.OrdinalIgnoreCase) >= 0;
        bool isBoundaryPort = TryGetBoundaryNotchIndex(island, building, out int notchIndex);
        bool isFluidBoundaryPort = isFluidPort && IsFluidBoundaryPortBuilding(island, building);
        if (!isBoundaryPort &&
            !isFluidBoundaryPort &&
            !(includeInternalFluidPorts && isFluidPort))
        {
            return null;
        }

        GlobalTileCoordinate tile = building.Tile_G;
        bool found = simulator.TryFindTileSimulation(tile, out ILocalizedTileSimulation localized);
        IItemSimulation itemSimulation = found ? localized?.Simulation as IItemSimulation : null;
        IFluidSimulation fluidSimulation = found ? localized?.Simulation as IFluidSimulation : null;

        var lanes = new List<string>();
        if (itemSimulation != null)
        {
            for (int i = 0; i < itemSimulation.NumItemReceivers; i++)
            {
                lanes.Add(FormatObservedLaneJson("receiver", i, itemSimulation.GetItemReceiver(i), simulator.SimulationTime));
            }

            for (int i = 0; i < itemSimulation.NumItemProviders; i++)
            {
                lanes.Add(FormatObservedLaneJson("provider", i, itemSimulation.GetItemProvider(i), simulator.SimulationTime));
            }
        }

        string portRole = definitionId.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0
            ? "input"
            : definitionId.IndexOf("Sender", StringComparison.OrdinalIgnoreCase) >= 0
                ? "output"
                : "unknown";

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "buildingId", building.Id.Id, trailingComma: true);
        AppendJsonProperty(builder, "definition", definitionId, trailingComma: true);
        AppendJsonProperty(builder, "portRole", portRole, trailingComma: true);
        AppendJsonProperty(builder, "notchIndex", notchIndex, trailingComma: true);
        AppendJsonProperty(builder, "isBoundaryPort", isBoundaryPort, trailingComma: true);
        AppendJsonProperty(builder, "isFluidBoundaryPort", isFluidBoundaryPort, trailingComma: true);
        AppendJsonProperty(builder, "tile", tile.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "localizedSimulationFound", found, trailingComma: true);
        AppendJsonProperty(
            builder,
            "simulation",
            localized?.Simulation == null ? string.Empty : localized.Simulation.GetType().Name,
            trailingComma: true);
        builder.Append("\"lanes\":[");
        AppendJoined(builder, lanes);
        builder.Append("],");
        builder.Append("\"fluidLanes\":[");
        AppendJoined(builder, FormatObservedFluidLanes(fluidSimulation, simulator.SimulationTime));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private static IEnumerable<string> FormatObservedFluidLanes(
        IFluidSimulation fluidSimulation,
        Ticks simulationTime)
    {
        if (fluidSimulation == null)
        {
            return Array.Empty<string>();
        }

        var lanes = new List<string>();
        for (int i = 0; i < fluidSimulation.NumFluidReceivers; i++)
        {
            lanes.Add(FormatObservedFluidReceiverJson(i, fluidSimulation.GetFluidReceiver(i), simulationTime));
        }

        for (int i = 0; i < fluidSimulation.NumFluidProviders; i++)
        {
            lanes.Add(FormatObservedFluidProviderJson(i, fluidSimulation.GetFluidProvider(i), simulationTime));
        }

        return lanes;
    }

    private static string FormatObservedFluidReceiverJson(
        int laneIndex,
        IFluidReceiver receiver,
        Ticks simulationTime)
    {
        IFluid fluid = receiver?.Fluid;
        FluidUnit demand = fluid == null
            ? FluidUnit.Zero
            : receiver.CurrentDemand(fluid, FluidObservationTicks, out _);
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "laneRole", "receiver", trailingComma: true);
        AppendJsonProperty(builder, "laneIndex", laneIndex, trailingComma: true);
        AppendJsonProperty(builder, "type", receiver?.GetType().Name ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "fluid", fluid?.ToString() ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "demandLiters", demand.LitersApprox, trailingComma: true);
        AppendFluidContainerJsonProperties(builder, receiver as IFluidContainer, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static string FormatObservedFluidProviderJson(
        int laneIndex,
        IFluidProvider provider,
        Ticks simulationTime)
    {
        IFluid fluid = provider?.Fluid;
        FluidUnit supply = fluid == null
            ? FluidUnit.Zero
            : provider.CurrentSupply(fluid, FluidObservationTicks, out _);
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "laneRole", "provider", trailingComma: true);
        AppendJsonProperty(builder, "laneIndex", laneIndex, trailingComma: true);
        AppendJsonProperty(builder, "type", provider?.GetType().Name ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "fluid", fluid?.ToString() ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "supplyLiters", supply.LitersApprox, trailingComma: true);
        AppendJsonProperty(builder, "nextType", provider?.Next?.GetType().Name ?? string.Empty, trailingComma: true);
        AppendFluidContainerJsonProperties(builder, provider as IFluidContainer, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static void AppendFluidContainerJsonProperties(
        StringBuilder builder,
        IFluidContainer container,
        bool trailingComma)
    {
        if (container == null)
        {
            AppendJsonProperty(builder, "containerValueLiters", 0, trailingComma: true);
            AppendJsonProperty(builder, "containerCapacityLiters", 0, trailingComma: true);
            AppendJsonProperty(builder, "containerLevel", 0, trailingComma: trailingComma);
            return;
        }

        AppendJsonProperty(builder, "containerValueLiters", container.Value.LitersApprox, trailingComma: true);
        AppendJsonProperty(builder, "containerCapacityLiters", container.Capacity.LitersApprox, trailingComma: true);
        AppendJsonProperty(builder, "containerLevel", container.Level, trailingComma: trailingComma);
    }

    private string FormatObservedLaneJson(string laneRole, int laneIndex, object laneObject, Ticks simulationTime)
    {
        IItemLane itemLane = laneObject as IItemLane;
        IItemReceiver receiver = laneObject as IItemReceiver;
        PortFlowObservationEntry probe = receiver == null ? null : GetPortFlowObservationEntry(receiver);
        IBeltItem[] residentItems = itemLane == null
            ? Array.Empty<IBeltItem>()
            : Enumerable.Range(0, itemLane.ItemCount).Select(itemLane.GetItem).Where(item => item != null).ToArray();

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "laneRole", laneRole, trailingComma: true);
        AppendJsonProperty(builder, "laneIndex", laneIndex, trailingComma: true);
        AppendJsonProperty(builder, "type", laneObject?.GetType().Name ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "residentItemCount", residentItems.Length, trailingComma: true);
        builder.Append("\"residentShapes\":");
        builder.Append(FormatShapeCountsJson(residentItems));
        builder.Append(',');
        AppendJsonProperty(builder, "probeAttached", probe?.OwnCallbackAttached ?? false, trailingComma: true);
        AppendJsonProperty(builder, "acceptedTotal", probe?.AcceptedTotal, trailingComma: true);
        AppendJsonProperty(builder, "acceptedPerSecond", probe?.AcceptedPerSecond(), trailingComma: true);
        float? acceptedPerSimulationSecond = probe?.AcceptedPerSimulationSecond(simulationTime);
        AppendJsonProperty(builder, "acceptedPerSimulationSecond", acceptedPerSimulationSecond, trailingComma: true);
        AppendJsonProperty(builder, "countStatus", probe == null ? PortFlowCountStatusForReceiver(receiver) : "observed", trailingComma: true);
        AppendJsonProperty(builder, "acceptedPerSimulationSecondStatus", probe == null ? "observer-not-active" : acceptedPerSimulationSecond.HasValue ? "observed" : "native-simulation-time-not-advanced", trailingComma: true);
        builder.Append("\"acceptedShapes\":");
        builder.Append(probe == null ? "null" : FormatShapeCountsJson(probe.AcceptedShapes));
        builder.Append('}');
        return builder.ToString();
    }

    private static string FormatShapeCountsJson(IEnumerable<IBeltItem> items)
    {
        return FormatShapeCountsJson(
            items
               .Select(GetItemCode)
               .GroupBy(code => code, StringComparer.Ordinal)
               .ToDictionary(group => group.Key, group => (long)group.Count(), StringComparer.Ordinal));
    }

    private static string FormatShapeCountsJson(IReadOnlyDictionary<string, long> counts)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJoined(
            builder,
            counts
               .OrderBy(entry => entry.Key, StringComparer.Ordinal)
               .Select(entry => Quote(entry.Key) + ":" + entry.Value.ToString(CultureInfo.InvariantCulture)));
        builder.Append('}');
        return builder.ToString();
    }

    private static string GetItemCode(IBeltItem item)
    {
        if (item is ShapeItem shapeItem && shapeItem.Definition != null)
        {
            return shapeItem.Definition.Hash ?? shapeItem.Definition.Id.ToString();
        }

        return item?.ToString() ?? string.Empty;
    }

    private static bool TryGetBoundaryNotchIndex(
        IslandModel island,
        BuildingModel building,
        out int notchIndex)
    {
        notchIndex = -1;
        if (building.Definition.Id.ToString().IndexOf("Port", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        if (!IsNotchTile(island, building.Tile_G))
        {
            return false;
        }

        GlobalTileTransform transform = building.Transform;
#pragma warning disable CS0618
        foreach (BuildingBaseIO connector in building.Definition.ConnectorData.AllBuildingConnectors.OfType<BuildingBaseIO>())
        {
            if (NotchDefinition.TryGetIndexOfNotchLocation(
                connector.Pivot(transform),
                island.Transform,
                island.Definition,
                out notchIndex))
            {
                return true;
            }
        }
#pragma warning restore CS0618

        return true;
    }


    private readonly struct EquivalenceSnapshotTarget
    {
        public EquivalenceSnapshotTarget(string label, IslandId islandId)
        {
            Label = label;
            IslandId = islandId;
        }

        public string Label { get; }

        public IslandId IslandId { get; }
    }

    private sealed class PlatformEquivalenceSummary
    {
        private readonly Dictionary<string, int> chunkSimulationTypes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> portSimulationTypes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> portDefinitions =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> itemLaneTypes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> fluidLaneTypes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> allFluidSimulationTypes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> allFluidDemandLitersBySimulationType =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> allFluidSupplyLitersBySimulationType =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> residentShapes =
            new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> acceptedShapes =
            new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> fluidNames =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> warnings =
            new List<string>();

        public int LocalizedChunkSimulationCount { get; set; }

        public int MissingChunkSimulationCount { get; set; }

        public int ConnectableChunkSimulationCount { get; set; }

        public int ConnectedShapeMinerExtensionChainCount { get; set; }

        public int ConnectedFluidMinerExtensionChainCount { get; set; }

        public int NativeConnectedShapeMinerExtensionChainCount { get; set; }

        public int NativeConnectedFluidMinerExtensionChainCount { get; set; }

        public int PortCount { get; set; }

        public int BoundaryPortCount { get; set; }

        public int FluidBoundaryPortCount { get; set; }

        public int MissingTileSimulationCount { get; set; }

        public int ItemLaneCount { get; set; }

        public int ProbedItemReceiverCount { get; set; }

        public int ResidentItemCount { get; set; }

        public long? AcceptedTotal { get; set; }

        public float? AcceptedPerSecond { get; set; }

        public float? AcceptedPerSimulationSecond { get; set; }

        public bool AcceptedCountsAvailable { get; set; } = true;

        public string AcceptedCountStatus { get; set; } = "observer-not-active";

        public string AcceptedPerSimulationSecondStatus { get; set; } = "observer-not-active";

        public bool AcceptedWallRateAvailable { get; set; } = true;

        public bool AcceptedSimulationRateAvailable { get; set; } = true;

        public int FluidReceiverLaneCount { get; set; }

        public int FluidProviderLaneCount { get; set; }

        public float FluidDemandLiters { get; set; }

        public float FluidSupplyLiters { get; set; }

        public float FluidStoredLiters { get; set; }

        public int AllFluidSimulationCount { get; set; }

        public int AllFluidReceiverLaneCount { get; set; }

        public int AllFluidProviderLaneCount { get; set; }

        public float AllFluidDemandLiters { get; set; }

        public float AllFluidSupplyLiters { get; set; }

        public float AllFluidStoredLiters { get; set; }

        public void AddChunkSimulation(string value) => Increment(chunkSimulationTypes, value);

        public void AddPortSimulation(string value) => Increment(portSimulationTypes, value);

        public void AddPortDefinition(string value) => Increment(portDefinitions, value);

        public void AddItemLaneType(string value) => Increment(itemLaneTypes, value);

        public void AddFluidLaneType(string value) => Increment(fluidLaneTypes, value);

        public void AddAllFluidSimulationType(string value) => Increment(allFluidSimulationTypes, value);

        public void AddAllFluidDemandBySimulationType(string value, float amount) =>
            Increment(allFluidDemandLitersBySimulationType, value, amount);

        public void AddAllFluidSupplyBySimulationType(string value, float amount) =>
            Increment(allFluidSupplyLitersBySimulationType, value, amount);

        public void AddResidentShape(string value) => Increment(residentShapes, value, 1);

        public void AddAcceptedShape(string value, long count) => Increment(acceptedShapes, value, count);

        public void AddFluidName(string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                fluidNames.Add(value);
            }
        }

        public void FinalizeWarnings(string islandDefinitionId)
        {
            if (MissingChunkSimulationCount > 0)
            {
                warnings.Add("missing_chunk_simulation");
            }
            if (MissingTileSimulationCount > 0)
            {
                warnings.Add("missing_tile_simulation");
            }
            if (PortCount == 0)
            {
                warnings.Add("no_observed_ports");
            }
            if (HasKeyContaining(portSimulationTypes, "SpaceBeltPortReceiverSimulation") &&
                !HasKeyContaining(portSimulationTypes, "BeltPortTransferSimulation"))
            {
                warnings.Add("shape_output_still_space_receiver");
            }
            if (HasKeyContaining(portSimulationTypes, "SpaceFluidPortReceiverSimulation") &&
                !HasKeyContaining(portSimulationTypes, "FluidPortTransferSimulation"))
            {
                warnings.Add("fluid_output_still_space_receiver");
            }
        }

        public string ToJson()
        {
            if (ProbedItemReceiverCount == 0) AcceptedCountsAvailable = false;
            var builder = new StringBuilder();
            builder.Append('{');
            AppendJsonProperty(builder, "localizedChunkSimulationCount", LocalizedChunkSimulationCount, trailingComma: true);
            AppendJsonProperty(builder, "missingChunkSimulationCount", MissingChunkSimulationCount, trailingComma: true);
            AppendJsonProperty(builder, "connectableChunkSimulationCount", ConnectableChunkSimulationCount, trailingComma: true);
            AppendJsonProperty(builder, "connectedShapeMinerExtensionChainCount", ConnectedShapeMinerExtensionChainCount, trailingComma: true);
            AppendJsonProperty(builder, "connectedFluidMinerExtensionChainCount", ConnectedFluidMinerExtensionChainCount, trailingComma: true);
            AppendJsonProperty(builder, "nativeConnectedShapeMinerExtensionChainCount", NativeConnectedShapeMinerExtensionChainCount, trailingComma: true);
            AppendJsonProperty(builder, "nativeConnectedFluidMinerExtensionChainCount", NativeConnectedFluidMinerExtensionChainCount, trailingComma: true);
            builder.Append("\"chunkSimulationTypes\":");
            builder.Append(FormatStringIntDictionaryJson(chunkSimulationTypes));
            builder.Append(',');
            AppendJsonProperty(builder, "portCount", PortCount, trailingComma: true);
            AppendJsonProperty(builder, "boundaryPortCount", BoundaryPortCount, trailingComma: true);
            AppendJsonProperty(builder, "fluidBoundaryPortCount", FluidBoundaryPortCount, trailingComma: true);
            AppendJsonProperty(builder, "missingTileSimulationCount", MissingTileSimulationCount, trailingComma: true);
            builder.Append("\"portSimulationTypes\":");
            builder.Append(FormatStringIntDictionaryJson(portSimulationTypes));
            builder.Append(',');
            builder.Append("\"portDefinitions\":");
            builder.Append(FormatStringIntDictionaryJson(portDefinitions));
            builder.Append(',');
            AppendJsonProperty(builder, "itemLaneCount", ItemLaneCount, trailingComma: true);
            AppendJsonProperty(builder, "probedItemReceiverCount", ProbedItemReceiverCount, trailingComma: true);
            AppendJsonProperty(builder, "residentItemCount", ResidentItemCount, trailingComma: true);
            builder.Append("\"itemLaneTypes\":");
            builder.Append(FormatStringIntDictionaryJson(itemLaneTypes));
            builder.Append(',');
            builder.Append("\"residentShapes\":");
            builder.Append(FormatShapeCountsJson(residentShapes));
            builder.Append(',');
            AppendJsonProperty(builder, "acceptedTotal", AcceptedCountsAvailable ? AcceptedTotal : null, trailingComma: true);
            AppendJsonProperty(builder, "acceptedPerSecond", AcceptedCountsAvailable && AcceptedWallRateAvailable ? AcceptedPerSecond : null, trailingComma: true);
            AppendJsonProperty(builder, "acceptedPerSimulationSecond", AcceptedCountsAvailable && AcceptedSimulationRateAvailable ? AcceptedPerSimulationSecond : null, trailingComma: true);
            AppendJsonProperty(builder, "acceptedCountStatus", AcceptedCountStatus, trailingComma: true);
            AppendJsonProperty(builder, "acceptedPerSimulationSecondStatus", AcceptedPerSimulationSecondStatus, trailingComma: true);
            builder.Append("\"acceptedShapes\":");
            builder.Append(AcceptedCountsAvailable ? FormatShapeCountsJson(acceptedShapes) : "null");
            builder.Append(',');
            AppendJsonProperty(builder, "fluidReceiverLaneCount", FluidReceiverLaneCount, trailingComma: true);
            AppendJsonProperty(builder, "fluidProviderLaneCount", FluidProviderLaneCount, trailingComma: true);
            AppendJsonProperty(builder, "fluidDemandLiters", FluidDemandLiters, trailingComma: true);
            AppendJsonProperty(builder, "fluidSupplyLiters", FluidSupplyLiters, trailingComma: true);
            AppendJsonProperty(builder, "fluidStoredLiters", FluidStoredLiters, trailingComma: true);
            builder.Append("\"fluidLaneTypes\":");
            builder.Append(FormatStringIntDictionaryJson(fluidLaneTypes));
            builder.Append(',');
            AppendJsonProperty(builder, "allFluidSimulationCount", AllFluidSimulationCount, trailingComma: true);
            AppendJsonProperty(builder, "allFluidReceiverLaneCount", AllFluidReceiverLaneCount, trailingComma: true);
            AppendJsonProperty(builder, "allFluidProviderLaneCount", AllFluidProviderLaneCount, trailingComma: true);
            AppendJsonProperty(builder, "allFluidDemandLiters", AllFluidDemandLiters, trailingComma: true);
            AppendJsonProperty(builder, "allFluidSupplyLiters", AllFluidSupplyLiters, trailingComma: true);
            AppendJsonProperty(builder, "allFluidStoredLiters", AllFluidStoredLiters, trailingComma: true);
            builder.Append("\"allFluidSimulationTypes\":");
            builder.Append(FormatStringIntDictionaryJson(allFluidSimulationTypes));
            builder.Append(',');
            builder.Append("\"allFluidDemandLitersBySimulationType\":");
            builder.Append(FormatStringFloatDictionaryJson(allFluidDemandLitersBySimulationType));
            builder.Append(',');
            builder.Append("\"allFluidSupplyLitersBySimulationType\":");
            builder.Append(FormatStringFloatDictionaryJson(allFluidSupplyLitersBySimulationType));
            builder.Append(',');
            builder.Append("\"fluidNames\":[");
            AppendJoined(builder, fluidNames.OrderBy(value => value, StringComparer.Ordinal).Select(Quote));
            builder.Append("],");
            builder.Append("\"warnings\":[");
            AppendJoined(builder, warnings.Select(Quote));
            builder.Append(']');
            builder.Append('}');
            return builder.ToString();
        }

        private static bool HasKeyContaining(Dictionary<string, int> values, string needle)
        {
            return values.Keys.Any(key => key.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void Increment(Dictionary<string, int> values, string key)
        {
            key = string.IsNullOrWhiteSpace(key) ? "<empty>" : key;
            values[key] = values.TryGetValue(key, out int count) ? count + 1 : 1;
        }

        private static void Increment(Dictionary<string, long> values, string key, long amount)
        {
            key = string.IsNullOrWhiteSpace(key) ? "<empty>" : key;
            values[key] = values.TryGetValue(key, out long count) ? count + amount : amount;
        }

        private static void Increment(Dictionary<string, float> values, string key, float amount)
        {
            key = string.IsNullOrWhiteSpace(key) ? "<empty>" : key;
            values[key] = values.TryGetValue(key, out float count) ? count + amount : amount;
        }

        private static string FormatStringIntDictionaryJson(Dictionary<string, int> values)
        {
            var builder = new StringBuilder();
            builder.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, int> pair in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!first)
                {
                    builder.Append(',');
                }

                builder.Append(Quote(pair.Key));
                builder.Append(':');
                builder.Append(pair.Value.ToString(CultureInfo.InvariantCulture));
                first = false;
            }

            builder.Append('}');
            return builder.ToString();
        }

        private static string FormatStringFloatDictionaryJson(Dictionary<string, float> values)
        {
            var builder = new StringBuilder();
            builder.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, float> pair in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!first)
                {
                    builder.Append(',');
                }

                builder.Append(Quote(pair.Key));
                builder.Append(':');
                builder.Append(pair.Value.ToString(CultureInfo.InvariantCulture));
                first = false;
            }

            builder.Append('}');
            return builder.ToString();
        }
    }


}
