using System.Globalization;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Structured launch warning recorded in <c>session.json</c> when window protection or focus checks reported an issue.</summary>
public sealed record SessionLaunchWarning(string Code, string Message);

/// <summary>Strongly typed read-only view of a prepared automation session manifest (<c>session.json</c>).</summary>
public sealed record SessionSnapshot(
    string State,
    string BridgeRoot,
    bool OwnsGame,
    string? LaunchMode,
    int? GameOwnerPid,
    string? GameStartedUtc,
    int? RunnerPid,
    string? RunnerStartedUtc,
    string? BridgeInstanceId,
    string? SavegameInternalUuid,
    string? ProbeState,
    DateTimeOffset? ProbeObservationDeadlineUtc,
    IReadOnlyList<SessionLaunchWarning> LaunchWarnings,
    int CommandCount,
    int ResourceCount,
    int ActiveRestorationCount,
    JsonObject Raw)
{
    /// <summary>Verified game owner OS process ID recorded for a launched probe, if present.</summary>
    public int? ProbeGamePid => TryReadPositiveInt(Raw, "probeGamePid");
    /// <summary>Whether the prepared probe was authorized with <c>--allow-write</c>.</summary>
    public bool ProbeAllowWrite => SdkJsonReader.GetBool(Raw, "probeAllowWrite");

    /// <summary>Launch arguments passed through verbatim to the game by <c>session-prepare --launch</c>; empty when none were given.</summary>
    public IReadOnlyList<string> GameArgs => Raw["gameArgs"] is JsonArray array
        ? array.Select(item => item is JsonValue value && value.TryGetValue<string>(out string? text) ? text : null).OfType<string>().ToArray()
        : Array.Empty<string>();

    /// <summary>Parse a <c>session.json</c> manifest object into a typed <see cref="SessionSnapshot"/>.</summary>
    public static SessionSnapshot FromJson(JsonObject manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var warnings = new List<SessionLaunchWarning>();
        if (manifest["launchWarnings"] is JsonArray warningArray)
        {
            foreach (JsonNode? item in warningArray)
            {
                if (item is JsonObject obj)
                {
                    warnings.Add(new SessionLaunchWarning(
                        SdkJsonReader.GetString(obj, "code"),
                        SdkJsonReader.GetString(obj, "message")));
                }
                else if (item is JsonValue strVal && strVal.TryGetValue<string>(out string? text) && !string.IsNullOrWhiteSpace(text))
                {
                    warnings.Add(new SessionLaunchWarning("warning", text));
                }
            }
        }

        int? gameOwnerPid = TryReadPositiveInt(manifest, "gameOwnerPid");
        int? runnerPid = TryReadPositiveInt(manifest, "runnerPid");

        DateTimeOffset? probeDeadline = null;
        string? deadlineText = SdkJsonReader.GetNullableString(manifest, "probeObservationDeadlineUtc");
        if (!string.IsNullOrWhiteSpace(deadlineText) &&
            DateTimeOffset.TryParse(deadlineText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedDeadline))
        {
            probeDeadline = parsedDeadline;
        }

        int commandCount = manifest["commands"] is JsonArray cmdArray ? cmdArray.Count : 0;
        int resourceCount = manifest["resources"] is JsonArray resArray ? resArray.Count : 0;
        int activeRestorations = manifest["restorations"] is JsonArray restArray
            ? restArray.OfType<JsonObject>().Count(row => row["released"]?.GetValue<bool>() != true)
            : 0;

        return new SessionSnapshot(
            SdkJsonReader.GetString(manifest, "state"),
            SdkJsonReader.GetString(manifest, "bridgeRoot"),
            SdkJsonReader.GetBool(manifest, "ownsGame"),
            SdkJsonReader.GetNullableString(manifest, "launchMode"),
            gameOwnerPid,
            SdkJsonReader.GetNullableString(manifest, "gameStartedUtc"),
            runnerPid,
            SdkJsonReader.GetNullableString(manifest, "runnerStartedUtc"),
            SdkJsonReader.GetNullableString(manifest, "bridgeInstanceId"),
            SdkJsonReader.GetNullableString(manifest, "savegameInternalUuid"),
            SdkJsonReader.GetNullableString(manifest, "probeState"),
            probeDeadline,
            warnings,
            commandCount,
            resourceCount,
            activeRestorations,
            manifest);
    }

    private static int? TryReadPositiveInt(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue val) return null;
        int value = SdkJsonReader.GetInt(obj, key, 0);
        return value > 0 ? value : null;
    }
}
