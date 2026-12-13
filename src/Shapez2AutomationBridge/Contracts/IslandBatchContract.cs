using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Shapez2AutomationBridge;

internal static class IslandBatchContract
{
    // A single native action must reach a terminal observation within this bound.
    // This is not a retry or a per-island timeout; callers may explicitly choose another bound.
    internal const int DefaultCompletionTimeoutMs = 30000;
    internal const int MaximumCompletionTimeoutMs = 300000;
    internal static uint[] Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("islandIds must be nonempty");
        var ids = new HashSet<uint>();
        foreach (string part in value.Split(','))
            if (!uint.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) || !ids.Add(id))
                throw new ArgumentException("islandIds must contain distinct unsigned IDs");
        return ids.OrderBy(id => id).ToArray();
    }
    internal static string Hash(string value)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
    }
    internal static string Fingerprint(IEnumerable<uint> ids) => Hash(string.Join(",", ids.OrderBy(id => id)));
    internal static void RequireSelection(uint[] expected, IEnumerable<uint> actual)
    {
        if (!expected.SequenceEqual(actual.OrderBy(id => id))) throw new InvalidOperationException("batch/selection-mismatch");
    }
    internal static void RequireConfirmation(uint[] ids, int count, string fingerprint, bool confirmed)
    {
        if (!confirmed) throw new InvalidOperationException("batch/confirm-delete-required");
        if (ids.Length != count || Fingerprint(ids) != fingerprint) throw new InvalidOperationException("batch/target-confirmation-mismatch");
    }
    internal static void Dispatch(uint[] ids, IEnumerable<uint> selection, int count, string fingerprint, bool confirmed, Action invokeNative)
    {
        RequireConfirmation(ids, count, fingerprint, confirmed);
        RequireSelection(ids, selection);
        invokeNative();
    }
}
