using System.Globalization;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

internal static class SdkJsonReader
{
    public static string GetString(JsonObject obj, string key, string fallback = "")
        => obj[key] is JsonValue val && val.TryGetValue<string>(out string? s) ? s ?? fallback : fallback;

    public static string? GetNullableString(JsonObject obj, string key)
        => obj[key] is JsonValue val && val.TryGetValue<string>(out string? s) && !string.IsNullOrEmpty(s) ? s : null;

    public static int GetInt(JsonObject obj, string key, int fallback = 0)
    {
        if (obj[key] is not JsonValue val) return fallback;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<long>(out long l) && l >= int.MinValue && l <= int.MaxValue) return (int)l;
        if (val.TryGetValue<string>(out string? s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
        return fallback;
    }

    public static uint GetUInt(JsonObject obj, string key, uint fallback = 0)
    {
        if (obj[key] is not JsonValue val) return fallback;
        if (val.TryGetValue<uint>(out uint u)) return u;
        if (val.TryGetValue<int>(out int i) && i >= 0) return (uint)i;
        if (val.TryGetValue<long>(out long l) && l >= 0 && l <= uint.MaxValue) return (uint)l;
        if (val.TryGetValue<string>(out string? s) && uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)) return parsed;
        return fallback;
    }

    public static long GetLong(JsonObject obj, string key, long fallback = 0L)
    {
        if (obj[key] is not JsonValue val) return fallback;
        if (val.TryGetValue<long>(out long l)) return l;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<string>(out string? s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)) return parsed;
        return fallback;
    }

    public static int? GetNullableInt(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return null;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<long>(out long l) && l >= int.MinValue && l <= int.MaxValue) return (int)l;
        if (val.TryGetValue<string>(out string? s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
        return null;
    }

    public static uint? GetNullableUInt(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return null;
        if (val.TryGetValue<uint>(out uint u)) return u;
        if (val.TryGetValue<int>(out int i) && i >= 0) return (uint)i;
        if (val.TryGetValue<long>(out long l) && l >= 0 && l <= uint.MaxValue) return (uint)l;
        if (val.TryGetValue<string>(out string? s) && uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)) return parsed;
        return null;
    }

    public static long? GetNullableLong(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return null;
        if (val.TryGetValue<long>(out long l)) return l;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<string>(out string? s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)) return parsed;
        return null;
    }

    public static double GetDouble(JsonObject obj, string key, double fallback = 0d)
    {
        if (obj[key] is not JsonValue val) return fallback;
        if (val.TryGetValue<double>(out double d)) return d;
        if (val.TryGetValue<float>(out float f)) return f;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<long>(out long l)) return l;
        return fallback;
    }

    public static double? GetNullableDouble(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return null;
        if (val.TryGetValue<double>(out double d)) return d;
        if (val.TryGetValue<float>(out float f)) return f;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<long>(out long l)) return l;
        return null;
    }

    public static bool GetBool(JsonObject obj, string key, bool fallback = false)
        => obj[key] is JsonValue val && val.TryGetValue<bool>(out bool b) ? b : fallback;

    public static bool? GetNullableBool(JsonObject obj, string key)
        => obj[key] is JsonValue val && val.TryGetValue<bool>(out bool b) ? b : null;

    public static int ParseRotation(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return 0;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<string>(out string? s) && !string.IsNullOrWhiteSpace(s))
        {
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
            return s.Trim().ToLowerInvariant() switch
            {
                "east" or "0" or "rot0" => 0,
                "south" or "1" or "rot90" or "90" => 1,
                "west" or "2" or "rot180" or "180" => 2,
                "north" or "3" or "rot270" or "270" => 3,
                _ => 0,
            };
        }
        return 0;
    }

    public static IReadOnlyList<string> GetStringArray(JsonObject obj, string key)
    {
        if (obj[key] is not JsonArray arr) return Array.Empty<string>();
        var list = new List<string>(arr.Count);
        foreach (JsonNode? item in arr)
        {
            if (item is JsonValue val && val.TryGetValue<string>(out string? s) && s != null)
                list.Add(s);
        }
        return list;
    }

    public static IReadOnlyList<uint> GetUIntArray(JsonObject obj, string key)
    {
        if (obj[key] is not JsonArray arr) return Array.Empty<uint>();
        var list = new List<uint>(arr.Count);
        foreach (JsonNode? item in arr)
        {
            if (item is not JsonValue val) continue;
            if (val.TryGetValue<uint>(out uint u)) list.Add(u);
            else if (val.TryGetValue<int>(out int i) && i >= 0) list.Add((uint)i);
            else if (val.TryGetValue<long>(out long l) && l >= 0 && l <= uint.MaxValue) list.Add((uint)l);
            else if (val.TryGetValue<string>(out string? s) && uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)) list.Add(parsed);
        }
        return list;
    }
}

/// <summary>Catalog entry describing a single command supported by the bridge.</summary>
public sealed record BridgeCommandDescriptor(
    string Op,
    string Cli,
    string Phase,
    string Category,
    string Stability,
    string ControlPath,
    bool RequiresWrite,
    bool Destructive,
    string Summary,
    IReadOnlyList<string> Parameters)
{
    /// <summary>Parse a single command entry from a <c>capabilities</c> response.</summary>
    public static BridgeCommandDescriptor FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new BridgeCommandDescriptor(
            SdkJsonReader.GetString(row, "op"),
            SdkJsonReader.GetString(row, "cli"),
            SdkJsonReader.GetString(row, "phase"),
            SdkJsonReader.GetString(row, "category"),
            SdkJsonReader.GetString(row, "stability"),
            SdkJsonReader.GetString(row, "controlPath"),
            SdkJsonReader.GetBool(row, "requiresWrite"),
            SdkJsonReader.GetBool(row, "destructive"),
            SdkJsonReader.GetString(row, "summary"),
            SdkJsonReader.GetStringArray(row, "parameters"));
    }
}

/// <summary>Typed capabilities catalog returned by <c>capabilities</c>.</summary>
public sealed record CapabilityCatalog(
    int ProtocolVersion,
    IReadOnlyList<BridgeCommandDescriptor> Commands,
    JsonObject Raw)
{
    /// <summary>Find a command descriptor by operation name (case-insensitive), or return <see langword="null"/>.</summary>
    public BridgeCommandDescriptor? Find(string op)
        => Commands.FirstOrDefault(c => string.Equals(c.Op, op, StringComparison.OrdinalIgnoreCase));

    /// <summary>Parse a <c>capabilities</c> response payload into a typed <see cref="CapabilityCatalog"/>.</summary>
    public static CapabilityCatalog FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var commands = new List<BridgeCommandDescriptor>();
        if (data["commands"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                commands.Add(BridgeCommandDescriptor.FromJson(row));
        }
        return new CapabilityCatalog(SdkJsonReader.GetInt(data, "protocolVersion", 1), commands, data);
    }
}

/// <summary>Typed health and write-gate summary returned by <c>doctor</c>.</summary>
public sealed record DoctorReport(
    string Phase,
    bool TargetTestSaveLoaded,
    bool WriteCommandsAllowed,
    string RecommendedNextStep,
    JsonObject Raw)
{
    /// <summary>Parse a <c>doctor</c> response payload into a typed <see cref="DoctorReport"/>.</summary>
    public static DoctorReport FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string next = SdkJsonReader.GetString(data, "recommendedNextStep");
        if (string.IsNullOrEmpty(next))
        {
            IReadOnlyList<string> recs = SdkJsonReader.GetStringArray(data, "recommendations");
            if (recs.Count > 0) next = recs[0];
        }
        return new DoctorReport(
            SdkJsonReader.GetString(data, "phase"),
            SdkJsonReader.GetBool(data, "targetTestSaveLoaded"),
            SdkJsonReader.GetBool(data, "writeCommandsAllowed"),
            next,
            data);
    }
}

/// <summary>Summary of a single island returned by <c>list_islands</c> or island inventory queries.</summary>
public sealed record IslandSummary(
    uint Id,
    string DefinitionId,
    ChunkCoordinate Origin,
    int Rotation,
    int BuildingCount,
    JsonObject Raw)
{
    /// <summary>Parse an island summary entry from <c>list_islands</c> or island lookup payloads.</summary>
    public static IslandSummary FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string def = SdkJsonReader.GetString(row, "definition");
        if (string.IsNullOrEmpty(def)) def = SdkJsonReader.GetString(row, "definitionId");
        int buildings = row["buildings"] is JsonValue ? SdkJsonReader.GetInt(row, "buildings") : SdkJsonReader.GetInt(row, "buildingCount");
        return new IslandSummary(
            SdkJsonReader.GetUInt(row, "id"),
            def,
            new ChunkCoordinate(SdkJsonReader.GetInt(row, "x"), SdkJsonReader.GetInt(row, "y"), SdkJsonReader.GetInt(row, "z")),
            SdkJsonReader.ParseRotation(row, "rotation"),
            buildings,
            row);
    }
}

/// <summary>Single page of islands returned by <c>list_islands</c>.</summary>
public sealed record IslandListPage(
    IReadOnlyList<IslandSummary> Items,
    int Total,
    int Offset,
    int Limit,
    JsonObject Raw)
{
    /// <summary>Parse a paged island list response from <c>list_islands</c>.</summary>
    public static IslandListPage FromJson(JsonObject data, int requestedOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        var items = new List<IslandSummary>();
        if (data["items"] is JsonArray arr)
        {
            foreach (JsonObject row in arr.OfType<JsonObject>())
                items.Add(IslandSummary.FromJson(row));
        }
        int offset = data["offset"] != null ? SdkJsonReader.GetInt(data, "offset") : requestedOffset;
        return new IslandListPage(
            items,
            SdkJsonReader.GetInt(data, "total", items.Count),
            offset,
            SdkJsonReader.GetInt(data, "limit", items.Count),
            data);
    }
}

/// <summary>Typed summary returned by <c>blueprint_inspect</c>.</summary>
public sealed record BlueprintInspection(
    string Kind,
    int IslandCount,
    int BuildingCount,
    JsonObject Raw)
{
    /// <summary>Parse a <c>blueprint_inspect</c> response payload into a typed <see cref="BlueprintInspection"/>.</summary>
    public static BlueprintInspection FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string kind = SdkJsonReader.GetString(data, "blueprintType");
        if (string.IsNullOrEmpty(kind)) kind = SdkJsonReader.GetString(data, "kind");
        return new BlueprintInspection(
            kind,
            SdkJsonReader.GetInt(data, "islandCount"),
            SdkJsonReader.GetInt(data, "buildingCount"),
            data);
    }
}

/// <summary>Typed summary returned by <c>blueprint_export</c>.</summary>
public sealed record BlueprintExportResult(
    string Code,
    int IslandCount,
    int BuildingCount,
    JsonObject Raw)
{
    /// <summary>Parse a <c>blueprint_export</c> response payload into a typed <see cref="BlueprintExportResult"/>.</summary>
    public static BlueprintExportResult FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new BlueprintExportResult(
            SdkJsonReader.GetString(data, "code"),
            SdkJsonReader.GetInt(data, "islandCount"),
            SdkJsonReader.GetInt(data, "buildingCount"),
            data);
    }
}

/// <summary>Typed outcome returned by the composite native blueprint placement workflow.</summary>
public sealed record BlueprintPlacementResult(
    IReadOnlyList<uint> CreatedIslandIds,
    string State,
    JsonObject Inspection,
    JsonObject Snapshot,
    JsonObject Completion,
    JsonObject Raw)
{
    /// <summary>Parse a composite blueprint placement result into a typed <see cref="BlueprintPlacementResult"/>.</summary>
    public static BlueprintPlacementResult FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new BlueprintPlacementResult(
            SdkJsonReader.GetUIntArray(data, "createdIslandIds"),
            SdkJsonReader.GetString(data, "state"),
            data["inspection"] as JsonObject ?? new JsonObject(),
            data["snapshot"] as JsonObject ?? new JsonObject(),
            data["completion"] as JsonObject ?? new JsonObject(),
            data);
    }
}

/// <summary>Typed read-only camera viewport snapshot returned by <c>viewport_snapshot</c>.</summary>
public sealed record ViewportSnapshot(
    double CenterX,
    double CenterY,
    double CameraX,
    double CameraY,
    int LayerZ,
    double Zoom,
    double TargetZoom,
    double Angle,
    double RotationDegrees,
    bool CaptureWithinTolerance,
    JsonObject Raw)
{
    /// <summary>Parse a <c>viewport_snapshot</c> response payload into a typed <see cref="ViewportSnapshot"/>.</summary>
    public static ViewportSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new ViewportSnapshot(
            SdkJsonReader.GetDouble(data, "centerX"),
            SdkJsonReader.GetDouble(data, "centerY"),
            SdkJsonReader.GetDouble(data, "cameraX"),
            SdkJsonReader.GetDouble(data, "cameraY"),
            SdkJsonReader.GetInt(data, "z"),
            SdkJsonReader.GetDouble(data, "zoom"),
            SdkJsonReader.GetDouble(data, "targetZoom"),
            SdkJsonReader.GetDouble(data, "angle"),
            SdkJsonReader.GetDouble(data, "rotationDegrees"),
            SdkJsonReader.GetBool(data, "captureWithinTolerance"),
            data);
    }
}

/// <summary>Typed graphics settings snapshot returned by <c>graphics_settings_snapshot</c>.</summary>
public sealed record GraphicsSettingsSnapshot(
    string? SnapshotToken,
    JsonObject Raw)
{
    /// <summary>Parse a <c>graphics_settings_snapshot</c> response payload into a typed <see cref="GraphicsSettingsSnapshot"/>.</summary>
    public static GraphicsSettingsSnapshot FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new GraphicsSettingsSnapshot(
            SdkJsonReader.GetNullableString(data, "snapshotToken"),
            data);
    }
}

/// <summary>Advertised action on an optional Mod feature service.</summary>
public sealed record FeatureActionInfo(
    string Id,
    bool RequiresWrite,
    bool Destructive,
    bool SupportsDryRun,
    string Summary)
{
    /// <summary>Parse an action descriptor entry advertised by an optional feature service.</summary>
    public static FeatureActionInfo FromJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new FeatureActionInfo(
            SdkJsonReader.GetString(row, "id"),
            SdkJsonReader.GetBool(row, "requiresWrite"),
            SdkJsonReader.GetBool(row, "destructive"),
            SdkJsonReader.GetBool(row, "supportsDryRun"),
            SdkJsonReader.GetString(row, "summary"));
    }
}

/// <summary>Discovered optional Mod feature service descriptor (valid or invalid).</summary>
public sealed record FeatureServiceInfo(
    string Id,
    string InstanceId,
    string Assembly,
    string ModuleVersionId,
    bool Valid,
    string? Error,
    IReadOnlyList<FeatureActionInfo> Actions,
    JsonObject Raw)
{
    /// <summary>Parse a valid feature service registration entry.</summary>
    public static FeatureServiceInfo FromValidJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string id = SdkJsonReader.GetString(row, "serviceId");
        if (string.IsNullOrEmpty(id)) id = SdkJsonReader.GetString(row, "id");
        string inst = SdkJsonReader.GetString(row, "serviceInstanceId");
        if (string.IsNullOrEmpty(inst)) inst = SdkJsonReader.GetString(row, "instanceId");
        var actions = new List<FeatureActionInfo>();
        if (row["actions"] is JsonArray arr)
        {
            foreach (JsonObject a in arr.OfType<JsonObject>())
                actions.Add(FeatureActionInfo.FromJson(a));
        }
        return new FeatureServiceInfo(
            id,
            inst,
            SdkJsonReader.GetString(row, "assembly"),
            SdkJsonReader.GetString(row, "moduleVersionId"),
            Valid: true,
            Error: null,
            actions,
            row);
    }

    /// <summary>Parse an invalid feature service registration entry.</summary>
    public static FeatureServiceInfo FromInvalidJson(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new FeatureServiceInfo(
            SdkJsonReader.GetString(row, "serviceId"),
            SdkJsonReader.GetString(row, "serviceInstanceId"),
            SdkJsonReader.GetString(row, "assembly"),
            SdkJsonReader.GetString(row, "moduleVersionId"),
            Valid: false,
            Error: SdkJsonReader.GetNullableString(row, "message") ?? SdkJsonReader.GetNullableString(row, "errorCode"),
            Array.Empty<FeatureActionInfo>(),
            row);
    }
}

/// <summary>Typed discovery result returned by <c>feature_services</c>.</summary>
public sealed record FeatureServiceDiscoveryResult(
    IReadOnlyList<FeatureServiceInfo> Services,
    JsonObject Raw)
{
    /// <summary>Find a valid registered service by exact <paramref name="serviceId"/>, or return <see langword="null"/>.</summary>
    public FeatureServiceInfo? FindValid(string serviceId)
        => Services.FirstOrDefault(s => s.Valid && string.Equals(s.Id, serviceId, StringComparison.Ordinal));

    /// <summary>Parse a <c>feature_services</c> response payload into a typed <see cref="FeatureServiceDiscoveryResult"/>.</summary>
    public static FeatureServiceDiscoveryResult FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var list = new List<FeatureServiceInfo>();
        if (data["services"] is JsonArray valid)
        {
            foreach (JsonObject row in valid.OfType<JsonObject>())
                list.Add(FeatureServiceInfo.FromValidJson(row));
        }
        if (data["invalidServices"] is JsonArray invalid)
        {
            foreach (JsonObject row in invalid.OfType<JsonObject>())
                list.Add(FeatureServiceInfo.FromInvalidJson(row));
        }
        return new FeatureServiceDiscoveryResult(list, data);
    }
}

/// <summary>Typed status/terminal payload for asynchronous bridge operations.</summary>
public sealed record AsyncOperationResult(
    string State,
    string? Token,
    string? OperationId,
    IReadOnlyList<uint> CreatedIslandIds,
    JsonObject Raw)
{
    /// <summary>Parse an asynchronous operation status or completion payload into an <see cref="AsyncOperationResult"/>.</summary>
    public static AsyncOperationResult FromJson(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new AsyncOperationResult(
            SdkJsonReader.GetString(data, "state"),
            SdkJsonReader.GetNullableString(data, "planToken") ?? SdkJsonReader.GetNullableString(data, "token"),
            SdkJsonReader.GetNullableString(data, "operationId"),
            SdkJsonReader.GetUIntArray(data, "createdIslandIds"),
            data);
    }
}

/// <summary>Parameters for the native blueprint placement workflow.</summary>
public sealed record BlueprintPlacementRequest(string? Path, string? Code, int X, int Y, int Z, int Rotation = 0);
