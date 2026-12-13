using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Game.Core.Content.Islands;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private const int MaxIslandOriginLookupCoordinates = 8;
    private const int MaxIslandOriginLookupMatchesPerCoordinate = 2;

    private string LookupIslandsByOrigin(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        if (!command.TryGetValue("origins", out string encodedOrigins))
        {
            return BuildResponseJson(id, op, ok: false, message: "origins is required; use x,y,z entries separated by semicolons", dataJson: "{}");
        }
        if (!TryParseIslandOriginCoordinates(encodedOrigins, out List<(int X, int Y, int Z)> origins, out string error))
        {
            return BuildResponseJson(id, op, ok: false, message: error, dataJson: "{}");
        }

        var buckets = new Dictionary<(int X, int Y, int Z), IslandOriginMatchBucket>();
        foreach ((int X, int Y, int Z) origin in origins)
            buckets.Add(origin, new IslandOriginMatchBucket());

        int scannedIslandCount = 0;
        int scannedBuildingCount = 0;
        foreach (IslandModel island in session.MapModel.Islands)
        {
            scannedIslandCount++;
            scannedBuildingCount += island.BuildingsCount;
            var origin = ((int)island.Position.x, (int)island.Position.y, (int)island.Position.z);
            if (!buckets.TryGetValue(origin, out IslandOriginMatchBucket bucket))
                continue;

            bucket.MatchCount++;
            if (bucket.Matches.Count < MaxIslandOriginLookupMatchesPerCoordinate)
                bucket.Matches.Add(island);
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "scannedIslandCount", scannedIslandCount, trailingComma: true);
        AppendJsonProperty(builder, "scannedBuildingCount", scannedBuildingCount, trailingComma: true);
        builder.Append("\"origins\":[");
        for (int index = 0; index < origins.Count; index++)
        {
            if (index > 0) builder.Append(',');
            (int X, int Y, int Z) origin = origins[index];
            IslandOriginMatchBucket bucket = buckets[origin];
            builder.Append('{');
            AppendJsonProperty(builder, "x", origin.X, trailingComma: true);
            AppendJsonProperty(builder, "y", origin.Y, trailingComma: true);
            AppendJsonProperty(builder, "z", origin.Z, trailingComma: true);
            AppendJsonProperty(builder, "matchCount", bucket.MatchCount, trailingComma: true);
            builder.Append("\"matches\":[");
            for (int matchIndex = 0; matchIndex < bucket.Matches.Count; matchIndex++)
            {
                if (matchIndex > 0) builder.Append(',');
                builder.Append(FormatIslandOriginMatchJson(bucket.Matches[matchIndex]));
            }
            builder.Append("]}");
        }
        builder.Append("]}");

        return BuildResponseJson(id, op, ok: true, message: "ok", dataJson: builder.ToString());
    }

    private static bool TryParseIslandOriginCoordinates(
        string encodedOrigins,
        out List<(int X, int Y, int Z)> origins,
        out string error)
    {
        origins = new List<(int X, int Y, int Z)>();
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(encodedOrigins))
        {
            error = "origins cannot be empty";
            return false;
        }

        string[] entries = encodedOrigins.Split(';');
        if (entries.Length > MaxIslandOriginLookupCoordinates)
        {
            error = $"origins accepts at most {MaxIslandOriginLookupCoordinates} coordinates";
            return false;
        }

        var seen = new HashSet<(int X, int Y, int Z)>();
        foreach (string entry in entries)
        {
            string[] components = entry.Split(',');
            if (components.Length != 3 ||
                !int.TryParse(components[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(components[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ||
                !int.TryParse(components[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z))
            {
                error = "each origin must contain exactly three signed 32-bit integers: x,y,z";
                return false;
            }

            var origin = (x, y, z);
            if (!seen.Add(origin))
            {
                error = $"duplicate origin coordinate: {x},{y},{z}";
                return false;
            }
            origins.Add(origin);
        }

        return origins.Count > 0;
    }

    private static string FormatIslandOriginMatchJson(IslandModel island)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "id", island.Id.Id, trailingComma: true);
        AppendJsonProperty(builder, "definition", island.DefinitionId.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "x", island.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "y", island.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "z", island.Position.z, trailingComma: true);
        AppendJsonProperty(builder, "rotation", island.Rotation.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "buildings", island.BuildingsCount, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private sealed class IslandOriginMatchBucket
    {
        internal int MatchCount { get; set; }
        internal List<IslandModel> Matches { get; } = new List<IslandModel>(MaxIslandOriginLookupMatchesPerCoordinate);
    }
}
