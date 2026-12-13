using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Typed summary of a building within <see cref="IslandBatchItemSnapshot"/> or <see cref="BuildingConfigurationSnapshot"/>.</summary>
public sealed record IslandBatchBuildingSnapshot(
    long BuildingId,
    uint IslandId,
    string DefinitionId,
    int X,
    int Y,
    int Z,
    int Rotation,
    string RotationSpace,
    string EditToken,
    JsonObject Raw)
{
    /// <summary>Parse a building entry from an <c>island_batch_snapshot</c> or <c>building_configuration</c> response.</summary>
    public static IslandBatchBuildingSnapshot FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new IslandBatchBuildingSnapshot(
            SdkJsonReader.GetLong(row, "buildingId"),
            SdkJsonReader.GetUInt(row, "islandId"),
            SdkJsonReader.GetString(row, "definition"),
            SdkJsonReader.GetInt(row, "x"),
            SdkJsonReader.GetInt(row, "y"),
            SdkJsonReader.GetInt(row, "z"),
            SdkJsonReader.ParseRotation(row, "rotation"),
            SdkJsonReader.GetString(row, "rotationSpace"),
            SdkJsonReader.GetString(row, "editToken"),
            row);
    }
}

/// <summary>Normalized island-local building layout entry returned in <c>island_batch_snapshot</c>.</summary>
public sealed record IslandLayoutBuildingEntry(
    string DefinitionId,
    int X,
    int Y,
    int Z,
    int Rotation,
    string? ConfigurationBase64,
    JsonObject Raw)
{
    /// <summary>Parse a normalized layout building entry from <c>island_batch_snapshot</c>.</summary>
    public static IslandLayoutBuildingEntry FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new IslandLayoutBuildingEntry(
            SdkJsonReader.GetString(row, "definition"),
            SdkJsonReader.GetInt(row, "x"),
            SdkJsonReader.GetInt(row, "y"),
            SdkJsonReader.GetInt(row, "z"),
            SdkJsonReader.ParseRotation(row, "rotation"),
            SdkJsonReader.GetNullableString(row, "configurationBase64"),
            row);
    }
}

/// <summary>Per-island item returned by <c>island_batch_snapshot</c>.</summary>
public sealed record IslandBatchItemSnapshot(
    IslandSummary Island,
    IReadOnlyList<IslandBatchBuildingSnapshot> Buildings,
    IReadOnlyList<IslandLayoutBuildingEntry> Layout,
    string LocalLayoutSha256,
    string ConfigurationEncoding,
    JsonObject Raw)
{
    /// <summary>Parse a single island snapshot item from <c>island_batch_snapshot</c>.</summary>
    public static IslandBatchItemSnapshot FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        JsonObject islandObj = row["island"] as JsonObject ?? new JsonObject();
        var buildings = new List<IslandBatchBuildingSnapshot>();
        if (row["buildings"] is JsonArray bArr)
        {
            foreach (JsonObject b in bArr.OfType<JsonObject>())
                buildings.Add(IslandBatchBuildingSnapshot.FromJson(b));
        }

        var layout = new List<IslandLayoutBuildingEntry>();
        if (row["layout"] is JsonArray lArr)
        {
            foreach (JsonObject entry in lArr.OfType<JsonObject>())
                layout.Add(IslandLayoutBuildingEntry.FromJson(entry));
        }

        return new IslandBatchItemSnapshot(
            IslandSummary.FromJson(islandObj),
            buildings,
            layout,
            SdkJsonReader.GetString(row, "localLayoutSha256"),
            SdkJsonReader.GetString(row, "configurationEncoding"),
            row);
    }
}

/// <summary>Strongly typed snapshot returned by <c>island_batch_snapshot</c>.</summary>
public sealed record IslandBatchSnapshot(
    string CoordinateSpace,
    int Count,
    string Fingerprint,
    string LayoutSha256,
    string BridgeInstanceId,
    string SavegameInternalUuid,
    IReadOnlyList<IslandBatchItemSnapshot> Items,
    JsonObject Raw)
{
    /// <summary>Parse an <c>island_batch_snapshot</c> response payload.</summary>
    public static IslandBatchSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var items = new List<IslandBatchItemSnapshot>();
        if (data["items"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                items.Add(IslandBatchItemSnapshot.FromJson(row));
        }

        return new IslandBatchSnapshot(
            SdkJsonReader.GetString(data, "coordinateSpace"),
            SdkJsonReader.GetInt(data, "count", items.Count),
            SdkJsonReader.GetString(data, "fingerprint"),
            SdkJsonReader.GetString(data, "layoutSha256"),
            SdkJsonReader.GetString(data, "bridgeInstanceId"),
            SdkJsonReader.GetString(data, "savegameInternalUuid"),
            items,
            data);
    }
}

/// <summary>OS window observation details inside <see cref="RuntimeConditionsSnapshot"/>.</summary>
public sealed record RuntimeWindowSnapshot(
    bool Observable,
    string Reason,
    long? Handle,
    uint? OwnerProcessId,
    bool? Visible,
    bool? Minimized,
    bool? Foreground)
{
    /// <summary>Parse a <c>window</c> sub-object from <c>runtime_conditions_snapshot</c>.</summary>
    public static RuntimeWindowSnapshot FromJson(JsonObject? obj)
    {
        if (obj == null) return new RuntimeWindowSnapshot(false, string.Empty, null, null, null, null, null);
        return new RuntimeWindowSnapshot(
            SdkJsonReader.GetBool(obj, "observable"),
            SdkJsonReader.GetString(obj, "reason"),
            SdkJsonReader.GetNullableLong(obj, "handle"),
            SdkJsonReader.GetNullableUInt(obj, "ownerProcessId"),
            SdkJsonReader.GetNullableBool(obj, "visible"),
            SdkJsonReader.GetNullableBool(obj, "minimized"),
            SdkJsonReader.GetNullableBool(obj, "foreground"));
    }
}

/// <summary>Frame and Unity graphics rate telemetry inside <see cref="RuntimeConditionsSnapshot"/>.</summary>
public sealed record RuntimeFrameSnapshot(
    int Count,
    long MonotonicTimestamp,
    long MonotonicFrequency,
    int? VSyncCount,
    int? TargetFrameRate)
{
    /// <summary>Parse frame and graphics-rate sub-objects from <c>runtime_conditions_snapshot</c>.</summary>
    public static RuntimeFrameSnapshot FromJson(JsonObject? frameObj, JsonObject? graphicsActualObj)
    {
        return new RuntimeFrameSnapshot(
            frameObj == null ? 0 : SdkJsonReader.GetInt(frameObj, "count"),
            frameObj == null ? 0L : SdkJsonReader.GetLong(frameObj, "monotonicTimestamp"),
            frameObj == null ? 0L : SdkJsonReader.GetLong(frameObj, "monotonicFrequency"),
            graphicsActualObj == null ? null : SdkJsonReader.GetNullableInt(graphicsActualObj, "vSyncCount"),
            graphicsActualObj == null ? null : SdkJsonReader.GetNullableInt(graphicsActualObj, "targetFrameRate"));
    }
}

/// <summary>Simulation tick telemetry inside <see cref="RuntimeConditionsSnapshot"/>.</summary>
public sealed record RuntimeSimulationSnapshot(
    bool Available,
    long? Ticks,
    long? TicksPerSecond)
{
    /// <summary>Parse a <c>simulation</c> sub-object from <c>runtime_conditions_snapshot</c>.</summary>
    public static RuntimeSimulationSnapshot FromJson(JsonObject? obj)
    {
        if (obj == null) return new RuntimeSimulationSnapshot(false, null, null);
        return new RuntimeSimulationSnapshot(
            SdkJsonReader.GetBool(obj, "available"),
            SdkJsonReader.GetNullableLong(obj, "ticks"),
            SdkJsonReader.GetNullableLong(obj, "ticksPerSecond"));
    }
}

/// <summary>Performance delta comparison against the previous runtime condition sample.</summary>
public sealed record RuntimePerformanceSnapshot(
    string Status,
    string Policy,
    string Reason,
    double? WallSeconds,
    long? FrameDelta,
    double? FramesPerSecond,
    double? SimulationSeconds,
    double? SimulationTicksPerWallSecond,
    string FrameRateReason,
    string SimulationRateReason)
{
    /// <summary>Parse a <c>performance</c> delta sub-object from <c>runtime_conditions_snapshot</c>.</summary>
    public static RuntimePerformanceSnapshot FromJson(JsonObject? obj)
    {
        if (obj == null)
        {
            return new RuntimePerformanceSnapshot(
                string.Empty, string.Empty, string.Empty,
                null, null, null, null, null,
                string.Empty, string.Empty);
        }

        return new RuntimePerformanceSnapshot(
            SdkJsonReader.GetString(obj, "status"),
            SdkJsonReader.GetString(obj, "policy"),
            SdkJsonReader.GetString(obj, "reason"),
            SdkJsonReader.GetNullableDouble(obj, "wallSeconds"),
            SdkJsonReader.GetNullableLong(obj, "frameDelta"),
            SdkJsonReader.GetNullableDouble(obj, "framesPerSecond"),
            SdkJsonReader.GetNullableDouble(obj, "simulationSeconds"),
            SdkJsonReader.GetNullableDouble(obj, "simulationTicksPerWallSecond"),
            SdkJsonReader.GetString(obj, "frameRateReason"),
            SdkJsonReader.GetString(obj, "simulationRateReason"));
    }
}

/// <summary>Strongly typed snapshot returned by <c>runtime_conditions_snapshot</c>.</summary>
public sealed record RuntimeConditionsSnapshot(
    string ObservationStatus,
    string BridgeInstanceId,
    int BridgeProcessId,
    string SavegameInternalUuid,
    long SampledUnixMs,
    bool? ApplicationFocused,
    RuntimeWindowSnapshot Window,
    RuntimeFrameSnapshot Frame,
    RuntimeSimulationSnapshot Simulation,
    RuntimePerformanceSnapshot Performance,
    JsonObject Raw)
{
    /// <summary>Parse a <c>runtime_conditions_snapshot</c> response payload.</summary>
    public static RuntimeConditionsSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new RuntimeConditionsSnapshot(
            SdkJsonReader.GetString(data, "observationStatus"),
            SdkJsonReader.GetString(data, "bridgeInstanceId"),
            SdkJsonReader.GetInt(data, "bridgeProcessId"),
            SdkJsonReader.GetString(data, "savegameInternalUuid"),
            SdkJsonReader.GetLong(data, "sampledUnixMs"),
            SdkJsonReader.GetNullableBool(data, "applicationFocused"),
            RuntimeWindowSnapshot.FromJson(data["window"] as JsonObject),
            RuntimeFrameSnapshot.FromJson(data["frame"] as JsonObject, data["graphicsActual"] as JsonObject),
            RuntimeSimulationSnapshot.FromJson(data["simulation"] as JsonObject),
            RuntimePerformanceSnapshot.FromJson(data["performance"] as JsonObject),
            data);
    }
}

/// <summary>Single origin bucket returned by <c>island_origin_lookup</c>.</summary>
public sealed record IslandOriginMatchBucket(
    ChunkCoordinate Origin,
    int MatchCount,
    IReadOnlyList<IslandSummary> Matches,
    JsonObject Raw)
{
    /// <summary>Parse a single origin bucket from <c>island_origin_lookup</c>.</summary>
    public static IslandOriginMatchBucket FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var matches = new List<IslandSummary>();
        if (row["matches"] is JsonArray arr)
        {
            foreach (JsonObject match in arr.OfType<JsonObject>())
                matches.Add(IslandSummary.FromJson(match));
        }

        return new IslandOriginMatchBucket(
            new ChunkCoordinate(SdkJsonReader.GetInt(row, "x"), SdkJsonReader.GetInt(row, "y"), SdkJsonReader.GetInt(row, "z")),
            SdkJsonReader.GetInt(row, "matchCount", matches.Count),
            matches,
            row);
    }
}

/// <summary>Strongly typed result returned by <c>island_origin_lookup</c>.</summary>
public sealed record IslandOriginLookupResult(
    int ScannedIslandCount,
    int ScannedBuildingCount,
    IReadOnlyList<IslandOriginMatchBucket> Origins,
    JsonObject Raw)
{
    /// <summary>Parse an <c>island_origin_lookup</c> response payload.</summary>
    public static IslandOriginLookupResult FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var origins = new List<IslandOriginMatchBucket>();
        if (data["origins"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                origins.Add(IslandOriginMatchBucket.FromJson(row));
        }

        return new IslandOriginLookupResult(
            SdkJsonReader.GetInt(data, "scannedIslandCount"),
            SdkJsonReader.GetInt(data, "scannedBuildingCount"),
            origins,
            data);
    }
}

/// <summary>Strongly typed snapshot returned by <c>building_configuration</c>.</summary>
public sealed record BuildingConfigurationSnapshot(
    long BuildingId,
    string DefinitionId,
    IslandBatchBuildingSnapshot Building,
    JsonObject State,
    JsonObject Before,
    JsonObject? After,
    bool Applied,
    bool DryRun,
    string? RequestedValue,
    JsonObject Raw)
{
    /// <summary>Parse a <c>building_configuration</c> or <c>set_building_configuration</c> response payload.</summary>
    public static BuildingConfigurationSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        JsonObject buildingObj = data["building"] as JsonObject ?? new JsonObject();
        return new BuildingConfigurationSnapshot(
            SdkJsonReader.GetLong(data, "buildingId"),
            SdkJsonReader.GetString(data, "definition"),
            IslandBatchBuildingSnapshot.FromJson(buildingObj),
            data["state"] as JsonObject ?? new JsonObject(),
            data["before"] as JsonObject ?? new JsonObject(),
            data["after"] as JsonObject,
            SdkJsonReader.GetBool(data, "applied"),
            SdkJsonReader.GetBool(data, "dryRun"),
            SdkJsonReader.GetNullableString(data, "requestedValue"),
            data);
    }
}

/// <summary>Per-receiver flow counter returned inside <see cref="PortFlowObservationStatus"/>.</summary>
public sealed record PortFlowReceiverCount(
    long BuildingId,
    int ReceiverIndex,
    long AcceptedTotal,
    IReadOnlyDictionary<string, long> AcceptedShapes,
    int ForeignHookCountBefore,
    bool OwnHookAttached,
    JsonObject Raw)
{
    /// <summary>Parse a per-receiver count row from <c>port_flow_observation</c>.</summary>
    public static PortFlowReceiverCount FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var shapes = new Dictionary<string, long>(StringComparer.Ordinal);
        if (row["acceptedShapes"] is JsonObject shapesObj)
        {
            foreach (KeyValuePair<string, JsonNode?> pair in shapesObj)
            {
                if (pair.Value is JsonValue val && val.TryGetValue<long>(out long count))
                    shapes[pair.Key] = count;
            }
        }

        return new PortFlowReceiverCount(
            SdkJsonReader.GetLong(row, "buildingId"),
            SdkJsonReader.GetInt(row, "receiverIndex"),
            SdkJsonReader.GetLong(row, "acceptedTotal"),
            shapes,
            SdkJsonReader.GetInt(row, "foreignHookCountBefore"),
            SdkJsonReader.GetBool(row, "ownHookAttached"),
            row);
    }
}

/// <summary>Strongly typed status returned by <c>port_flow_observation</c>.</summary>
public sealed record PortFlowObservationStatus(
    string Token,
    string State,
    string? EndReason,
    long StartedUnixMs,
    long ExpiresUnixMs,
    long? EndedUnixMs,
    int DurationMs,
    IReadOnlyList<uint> IslandIds,
    int AttachedReceiverCount,
    bool HooksRemain,
    int AttachedHookCount,
    bool ForeignHooksPreserved,
    string? Diagnostic,
    IReadOnlyList<PortFlowReceiverCount> Receivers,
    JsonObject Raw)
{
    /// <summary>Parse a <c>port_flow_observation</c> status or stop payload.</summary>
    public static PortFlowObservationStatus FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var receivers = new List<PortFlowReceiverCount>();
        if (data["receivers"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                receivers.Add(PortFlowReceiverCount.FromJson(row));
        }

        return new PortFlowObservationStatus(
            SdkJsonReader.GetString(data, "token"),
            SdkJsonReader.GetString(data, "state"),
            SdkJsonReader.GetNullableString(data, "endReason"),
            SdkJsonReader.GetLong(data, "startedUnixMs"),
            SdkJsonReader.GetLong(data, "expiresUnixMs"),
            SdkJsonReader.GetNullableLong(data, "endedUnixMs"),
            SdkJsonReader.GetInt(data, "durationMs"),
            SdkJsonReader.GetUIntArray(data, "islandIds"),
            SdkJsonReader.GetInt(data, "attachedReceiverCount"),
            SdkJsonReader.GetBool(data, "hooksRemain"),
            SdkJsonReader.GetInt(data, "attachedHookCount"),
            SdkJsonReader.GetBool(data, "foreignHooksPreserved"),
            SdkJsonReader.GetNullableString(data, "diagnostic"),
            receivers,
            data);
    }
}

/// <summary>Boundary port entry inside <see cref="PortFlowSnapshot"/>.</summary>
public sealed record PortFlowBoundaryPort(
    long BuildingId,
    string DefinitionId,
    string PortRole,
    int NotchIndex,
    bool IsBoundaryPort,
    bool IsFluidBoundaryPort,
    string Tile,
    bool LocalizedSimulationFound,
    string SimulationType,
    JsonArray Lanes,
    JsonArray FluidLanes,
    JsonObject Raw)
{
    /// <summary>Parse a boundary port item from <c>port_flow_snapshot</c>.</summary>
    public static PortFlowBoundaryPort FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PortFlowBoundaryPort(
            SdkJsonReader.GetLong(row, "buildingId"),
            SdkJsonReader.GetString(row, "definition"),
            SdkJsonReader.GetString(row, "portRole"),
            SdkJsonReader.GetInt(row, "notchIndex"),
            SdkJsonReader.GetBool(row, "isBoundaryPort"),
            SdkJsonReader.GetBool(row, "isFluidBoundaryPort"),
            SdkJsonReader.GetString(row, "tile"),
            SdkJsonReader.GetBool(row, "localizedSimulationFound"),
            SdkJsonReader.GetString(row, "simulation"),
            row["lanes"] as JsonArray ?? new JsonArray(),
            row["fluidLanes"] as JsonArray ?? new JsonArray(),
            row);
    }
}

/// <summary>Strongly typed boundary port snapshot returned by <c>port_flow_snapshot</c>.</summary>
public sealed record PortFlowSnapshot(
    long CapturedUnixMs,
    long CapturedSimulationTicks,
    bool IncludeInternalFluidPorts,
    IslandSummary? Island,
    JsonObject Connectivity,
    int BoundaryPortCount,
    IReadOnlyList<PortFlowBoundaryPort> Ports,
    JsonObject Raw)
{
    /// <summary>Parse a <c>port_flow_snapshot</c> response payload.</summary>
    public static PortFlowSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var ports = new List<PortFlowBoundaryPort>();
        if (data["ports"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                ports.Add(PortFlowBoundaryPort.FromJson(row));
        }

        IslandSummary? island = data["island"] is JsonObject islandObj ? IslandSummary.FromJson(islandObj) : null;
        return new PortFlowSnapshot(
            SdkJsonReader.GetLong(data, "capturedUnixMs"),
            SdkJsonReader.GetLong(data, "capturedSimulationTicks"),
            SdkJsonReader.GetBool(data, "includeInternalFluidPorts"),
            island,
            data["connectivity"] as JsonObject ?? new JsonObject(),
            SdkJsonReader.GetInt(data, "boundaryPortCount", ports.Count),
            ports,
            data);
    }
}
