#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace Shapez2AutomationModGate
{
    /// <summary>
    /// Pure BCL policy for resolving disabled mod identifiers from a persistent
    /// list file and per-launch command-line overrides without touching mod folders.
    /// </summary>
    internal static class ModGatePolicy
    {
        internal const string DisableArgPrefix = "--spz2-disable-mod";
        internal const string EnableArgPrefix = "--spz2-enable-mod";

        private static readonly HashSet<string> ProtectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "local:Shapez2AutomationModGate",
            "Shapez2AutomationModGate",
            "local.Shapez2AutomationModGate",
            "Shapez 2 Automation Mod Gate",
            "steam:3542712030",
            "3542712030"
        };

        internal static HashSet<string> BuildDisabledSet(
            IEnumerable<string>? fileLines,
            IEnumerable<string>? commandLineArgs)
        {
            var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (fileLines != null)
            {
                foreach (string rawLine in fileLines)
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;

                    string line = rawLine.Trim();
                    if (line.StartsWith("#", StringComparison.Ordinal))
                        continue;

                    AddTokens(disabled, line);
                }
            }

            if (commandLineArgs != null)
            {
                string[] args = commandLineArgs as string[] ?? new List<string>(commandLineArgs).ToArray();
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.IsNullOrWhiteSpace(arg))
                        continue;

                    if (TryReadArgValue(args, ref i, DisableArgPrefix, out string? disableValue))
                    {
                        AddTokens(disabled, disableValue);
                    }
                    else if (TryReadArgValue(args, ref i, EnableArgPrefix, out string? enableValue))
                    {
                        RemoveTokens(disabled, enableValue);
                    }
                }
            }

            disabled.ExceptWith(ProtectedIds);
            return disabled;
        }

        internal static bool IsDisabled(
            IReadOnlyCollection<string>? disabledSet,
            string? canonicalId,
            string? rawId,
            string? modTitle)
        {
            if (disabledSet == null || disabledSet.Count == 0)
                return false;

            if (IsProtected(canonicalId) || IsProtected(rawId) || IsProtected(modTitle))
                return false;

            if (!string.IsNullOrWhiteSpace(canonicalId) && Contains(disabledSet, canonicalId!))
                return true;

            if (!string.IsNullOrWhiteSpace(rawId) && Contains(disabledSet, rawId!))
                return true;

            if (!string.IsNullOrWhiteSpace(modTitle) && Contains(disabledSet, modTitle!))
                return true;

            return false;
        }

        internal static string BuildCanonicalId(string? modIdTypeName, string? rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                return string.Empty;

            if (string.Equals(modIdTypeName, "SteamModId", StringComparison.Ordinal))
                return "steam:" + rawId;

            if (string.Equals(modIdTypeName, "LocalModId", StringComparison.Ordinal))
                return "local:" + rawId;

            return rawId!;
        }

        private static bool TryReadArgValue(string[] args, ref int index, string prefix, out string? value)
        {
            string current = args[index];
            if (string.Equals(current, prefix, StringComparison.Ordinal))
            {
                if (index + 1 < args.Length)
                {
                    index++;
                    value = args[index];
                    return true;
                }

                value = null;
                return false;
            }

            string prefixWithEq = prefix + "=";
            if (current.StartsWith(prefixWithEq, StringComparison.Ordinal))
            {
                value = current.Substring(prefixWithEq.Length);
                return true;
            }

            value = null;
            return false;
        }

        private static void AddTokens(HashSet<string> set, string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;

            foreach (string part in raw!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                    set.Add(trimmed);
            }
        }

        private static void RemoveTokens(HashSet<string> set, string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;

            foreach (string part in raw!.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length == 0)
                    continue;

                set.Remove(trimmed);
                if (trimmed.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
                    set.Remove(trimmed.Substring("steam:".Length));
                else if (trimmed.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
                    set.Remove(trimmed.Substring("local:".Length));
                else
                {
                    set.Remove("steam:" + trimmed);
                    set.Remove("local:" + trimmed);
                }
            }
        }

        internal static bool IsProtected(string? value)
        {
            return !string.IsNullOrWhiteSpace(value) && ProtectedIds.Contains(value!.Trim());
        }

        internal static bool IsProtectedMod(string? canonicalId, string? rawId, string? modTitle)
        {
            return IsProtected(canonicalId) || IsProtected(rawId) || IsProtected(modTitle);
        }

        internal static string[] UpdateDisabledFileLines(
            IEnumerable<string>? existingLines,
            string canonicalId,
            string? rawId,
            string? modTitle,
            bool shouldDisable)
        {
            var output = new List<string>();
            var tokensToRemove = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectVariants(tokensToRemove, canonicalId);
            CollectVariants(tokensToRemove, rawId);
            if (!string.IsNullOrWhiteSpace(modTitle))
                tokensToRemove.Add(modTitle!.Trim());

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasHeaderComment = false;

            if (existingLines != null)
            {
                foreach (string rawLine in existingLines)
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;

                    string trimmed = rawLine.Trim();
                    if (trimmed.StartsWith("#", StringComparison.Ordinal))
                    {
                        hasHeaderComment = true;
                        output.Add(rawLine);
                        continue;
                    }

                    var kept = new List<string>();
                    foreach (string part in trimmed.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string token = part.Trim();
                        if (token.Length == 0 || tokensToRemove.Contains(token))
                            continue;
                        if (seen.Add(token))
                            kept.Add(token);
                    }

                    if (kept.Count > 0)
                        output.Add(string.Join(", ", kept));
                }
            }

            if (!hasHeaderComment)
            {
                output.Insert(0, "# Listed mods are skipped before assembly load by Shapez2AutomationModGate.");
                output.Insert(1, "# Override per-launch via --spz2-enable-mod=<id> or --spz2-disable-mod=<id>.");
            }

            if (shouldDisable &&
                !IsProtectedMod(canonicalId, rawId, modTitle) &&
                !string.IsNullOrWhiteSpace(canonicalId))
            {
                string trimmedCanonical = canonicalId.Trim();
                if (seen.Add(trimmedCanonical))
                    output.Add(trimmedCanonical);
            }

            return output.ToArray();
        }

        internal static void WriteDisabledFileAtomically(string configPath, IEnumerable<string> lines)
        {
            if (string.IsNullOrWhiteSpace(configPath))
                throw new ArgumentException("configPath is required", nameof(configPath));

            string? directory = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory!);

            string tempPath = configPath + ".tmp";
            var utf8NoBom = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllLines(tempPath, lines ?? Array.Empty<string>(), utf8NoBom);

            if (File.Exists(configPath))
            {
                try
                {
                    File.Replace(tempPath, configPath, destinationBackupFileName: null);
                    return;
                }
                catch
                {
                    File.Delete(configPath);
                }
            }

            File.Move(tempPath, configPath);
        }

        private static void CollectVariants(HashSet<string> set, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            string trimmed = value!.Trim();
            set.Add(trimmed);
            if (trimmed.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
            {
                set.Add(trimmed.Substring("steam:".Length));
            }
            else if (trimmed.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
            {
                set.Add(trimmed.Substring("local:".Length));
            }
            else
            {
                set.Add("steam:" + trimmed);
                set.Add("local:" + trimmed);
            }
        }

        private static bool Contains(IReadOnlyCollection<string> set, string value)
        {
            if (set is HashSet<string> hs)
                return hs.Contains(value);

            foreach (string item in set)
            {
                if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
#nullable restore
