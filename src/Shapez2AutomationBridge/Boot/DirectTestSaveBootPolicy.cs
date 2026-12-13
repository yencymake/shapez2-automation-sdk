#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Shapez2AutomationBridge;

internal static class DirectTestSaveBootPolicy
{
    internal const string DirectLoadFlag = "--spz2-direct-load-test-save";
    internal const string StartingLogPrefix = "Shapez2AutomationBridge: direct_load_test_save_starting ";
    internal const string RejectedLogPrefix = "Shapez2AutomationBridge: direct_load_test_save_rejected ";
    internal const string FailedLogPrefix = "Shapez2AutomationBridge: direct_load_test_save_failed ";

    private const string NameSegment = "Name=";
    private const string UidSegment = " | Uid=";
    private const string SnapshotSegment = " | SnapshotIndex=";
    private const string PathSegment = " | Path=";

    internal static bool IsRequested(IEnumerable<string>? commandLineArgs)
    {
        if (commandLineArgs == null)
        {
            return false;
        }

        foreach (string? arg in commandLineArgs)
        {
            if (arg != null && string.Equals(arg.Trim(), DirectLoadFlag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsVersionSupported(int savegameVersion, int minimumSupportedVersion)
    {
        return savegameVersion >= minimumSupportedVersion;
    }

    internal static string FormatStartingLog(string saveName, string uid, int snapshotIndex, string fullPath)
    {
        return string.Concat(
            StartingLogPrefix,
            NameSegment, saveName ?? string.Empty,
            UidSegment, uid ?? string.Empty,
            SnapshotSegment, snapshotIndex.ToString(CultureInfo.InvariantCulture),
            PathSegment, fullPath ?? string.Empty);
    }

    internal static bool TryParseStartingLog(
        string? line,
        out string saveName,
        out string uid,
        out string fullPath)
    {
        saveName = string.Empty;
        uid = string.Empty;
        fullPath = string.Empty;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        int prefixIndex = line.IndexOf(StartingLogPrefix, StringComparison.Ordinal);
        if (prefixIndex < 0)
        {
            return false;
        }

        int nameStart = prefixIndex + StartingLogPrefix.Length;
        if (line.Length < nameStart + NameSegment.Length ||
            string.Compare(line, nameStart, NameSegment, 0, NameSegment.Length, StringComparison.Ordinal) != 0)
        {
            return false;
        }

        nameStart += NameSegment.Length;
        int uidSep = line.IndexOf(UidSegment, nameStart, StringComparison.Ordinal);
        if (uidSep < 0)
        {
            return false;
        }

        int uidStart = uidSep + UidSegment.Length;
        int snapshotSep = line.IndexOf(SnapshotSegment, uidStart, StringComparison.Ordinal);
        if (snapshotSep < 0)
        {
            return false;
        }

        int snapshotStart = snapshotSep + SnapshotSegment.Length;
        int pathSep = line.IndexOf(PathSegment, snapshotStart, StringComparison.Ordinal);
        if (pathSep < 0)
        {
            return false;
        }

        int pathStart = pathSep + PathSegment.Length;
        string parsedName = line.Substring(nameStart, uidSep - nameStart);
        string parsedUid = line.Substring(uidStart, snapshotSep - uidStart);
        string parsedPath = line.Substring(pathStart).TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(parsedName) || string.IsNullOrWhiteSpace(parsedPath))
        {
            return false;
        }

        saveName = parsedName;
        uid = parsedUid;
        fullPath = parsedPath;
        return true;
    }
}
#nullable restore
