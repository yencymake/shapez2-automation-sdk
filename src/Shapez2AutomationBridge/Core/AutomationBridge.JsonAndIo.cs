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
    private static Dictionary<string, string> ReadCommandFile(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var commandStream = AtomicFilePublication.OpenReadShared(path);
        using var commandReader = new StreamReader(commandStream, Encoding.UTF8);
        string rawLine;
        while ((rawLine = commandReader.ReadLine()) != null)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator < 0)
            {
                result["op"] = line;
                continue;
            }

            result[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
        }

        return result;
    }

    private static void AppendJoined(StringBuilder builder, IEnumerable<string> entries)
    {
        bool first = true;
        foreach (string entry in entries)
        {
            if (!first)
            {
                builder.Append(',');
            }

            builder.Append(entry);
            first = false;
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, string value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(Quote(value));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, bool value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value ? "true" : "false");
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, int value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.ToString(CultureInfo.InvariantCulture));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, uint value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.ToString(CultureInfo.InvariantCulture));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, long value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.ToString(CultureInfo.InvariantCulture));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, long? value, bool trailingComma)
    {
        builder.Append(Quote(name)).Append(':');
        builder.Append(value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null");
        if (trailingComma) builder.Append(',');
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, float value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.ToString(CultureInfo.InvariantCulture));
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, float? value, bool trailingComma)
    {
        builder.Append(Quote(name)).Append(':');
        builder.Append(value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "null");
        if (trailingComma) builder.Append(',');
    }

    private static void AppendJsonProperty(StringBuilder builder, string name, bool? value, bool trailingComma)
    {
        builder.Append(Quote(name));
        builder.Append(':');
        builder.Append(value.HasValue ? (value.Value ? "true" : "false") : "null");
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static string Quote(string value)
    {
        if (value == null)
        {
            return "null";
        }

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u");
                        builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static string GetString(IReadOnlyDictionary<string, string> values, string key, string fallback)
    {
        return values.TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }

    private static int GetInt(IReadOnlyDictionary<string, string> values, string key, int fallback)
    {
        if (!values.TryGetValue(key, out string value)) return fallback;
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
        throw BridgeCommandFailures.InvalidParameter(key + " must be a signed integer");
    }

    private static uint GetUInt(IReadOnlyDictionary<string, string> values, string key, uint fallback)
    {
        return values.TryGetValue(key, out string value) &&
               uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)
            ? parsed
            : fallback;
    }

    private static long GetLong(IReadOnlyDictionary<string, string> values, string key, long fallback)
    {
        return values.TryGetValue(key, out string value) &&
               long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            ? parsed
            : fallback;
    }

    private static float GetFloat(IReadOnlyDictionary<string, string> values, string key, float fallback)
    {
        return values.TryGetValue(key, out string value) &&
               float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            ? parsed
            : fallback;
    }

    private static bool GetBool(IReadOnlyDictionary<string, string> values, string key, bool fallback)
    {
        if (!values.TryGetValue(key, out string value) || string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("1", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("y", StringComparison.OrdinalIgnoreCase);
    }

    private static GridRotation ParseRotation(int value)
    {
        switch (((value % 4) + 4) % 4)
        {
            case 1:
                return GridRotation.RotateCW;
            case 2:
                return GridRotation.Rotate180;
            case 3:
                return GridRotation.RotateCCW;
            default:
                return GridRotation.NoRotate;
        }
    }

    private static void WriteTextAtomic(string path, string text)
    {
        AtomicFilePublication.WriteTextAtomic(path, text);
    }

    private void MoveProcessed(string path, string id)
    {
        string target = Path.Combine(
            processedDirectory,
            id + "-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) + ".cmd");

        if (File.Exists(target))
        {
            File.Delete(target);
        }

        File.Move(path, target);
    }


    private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

        private ReferenceEqualityComparer()
        {
        }

        public new bool Equals(object x, object y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }


}
