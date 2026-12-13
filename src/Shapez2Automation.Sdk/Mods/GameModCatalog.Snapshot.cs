using System.Text.Json.Nodes;

namespace Shapez2Automation;

public sealed partial class GameModCatalog
{
    private const int SnapshotSchemaVersion = 1;
    private const string SnapshotKind = "mod-snapshot";

    /// <summary>
    /// Record the exact local mod identities and enable states in a fresh run-scoped file (an existing file is never overwritten).
    /// Workshop mods are recorded as <c>unknown</c> and are never changed by <see cref="Restore"/>.
    /// </summary>
    public ModSnapshotResult CreateSnapshot(string snapshotPath)
    {
        string path = RequireSnapshotPath(snapshotPath);
        if (File.Exists(path) || Directory.Exists(path))
            throw new ModOperationException("snapshot-exists", $"snapshot file already exists; choose a fresh run-scoped path: {path}");
        ModListResult listing = List();
        string runId = Guid.NewGuid().ToString("N");
        var document = new JsonObject
        {
            ["schemaVersion"] = SnapshotSchemaVersion,
            ["kind"] = SnapshotKind,
            ["runId"] = runId,
            ["state"] = "captured",
            ["createdUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["owner_pid"] = Environment.ProcessId,
            ["persistentDataDirectory"] = Locations.PersistentDataDirectory,
            ["entries"] = new JsonArray(listing.Mods.Select(mod => (JsonNode)new JsonObject
            {
                ["id"] = mod.Id,
                ["source"] = mod.Source.ToString().ToLowerInvariant(),
                ["folderName"] = mod.FolderName,
                ["state"] = mod.State.ToString().ToLowerInvariant(),
                ["manifestSha256"] = mod.ManifestSha256,
                ["name"] = mod.Name,
                ["version"] = mod.Version,
            }).ToArray()),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        BridgeAtomicFile.WriteTextAtomic(path, document.ToJsonString(new() { WriteIndented = true }));
        return new ModSnapshotResult(path, runId, listing.Mods.Count(mod => mod.Source == ModSource.Local), listing.Mods.Count(mod => mod.Source == ModSource.Workshop));
    }

    /// <summary>
    /// Return recorded local mods to their snapshot state. Preflight is all-or-nothing: if any move is blocked nothing is moved,
    /// and a failure during the moves rolls back the moves already made. Mods that are missing, whose manifest changed, or that are
    /// not in the snapshot are reported and left untouched.
    /// </summary>
    public ModRestoreResult Restore(string snapshotPath, bool allowWrite)
    {
        RequireAllowWrite(allowWrite);
        string path = RequireSnapshotPath(snapshotPath);
        JsonObject snapshot = LoadSnapshot(path);
        using FileStream operationLock = AcquireLock();
        RequireGameStopped();

        ModListResult listing = List();
        var items = new List<ModRestoreItem>();
        var plan = new List<(ModEntry Mod, ModEnabledState Target)>();
        var recordedLocalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonObject recorded in snapshot["entries"]!.AsArray().OfType<JsonObject>())
        {
            string id = SdkJsonReader.GetString(recorded, "id");
            string source = SdkJsonReader.GetString(recorded, "source");
            ModEnabledState recordedState = ParseState(SdkJsonReader.GetString(recorded, "state"));
            if (source != "local")
            {
                items.Add(new ModRestoreItem(id, "unmanaged-workshop", recordedState, null));
                continue;
            }
            if (recordedState == ModEnabledState.Unknown) throw new InvalidDataException($"snapshot entry {id} has no known state");
            recordedLocalIds.Add(id);
            ModEntry[] current = listing.Mods.Where(mod => mod.Source == ModSource.Local && string.Equals(mod.FolderName, SdkJsonReader.GetString(recorded, "folderName"), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (current.Length == 0) items.Add(new ModRestoreItem(id, "missing", recordedState, null));
            else if (current.Length > 1) throw new ModOperationException("mod-ambiguous", $"{id} exists in both mods and disabled-mods; resolve manually before restoring");
            else if (current[0].ManifestSha256 != SdkJsonReader.GetString(recorded, "manifestSha256")) items.Add(new ModRestoreItem(id, "manifest-changed", recordedState, current[0].State));
            else if (current[0].State == recordedState) items.Add(new ModRestoreItem(id, "unchanged", recordedState, recordedState));
            else plan.Add((current[0], recordedState));
        }

        foreach ((ModEntry mod, ModEnabledState target) in plan)
        {
            string destination = Path.Combine(target == ModEnabledState.Enabled ? Locations.EnabledLocalDirectory : Locations.DisabledLocalDirectory, mod.FolderName);
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new ModOperationException("destination-exists", $"restore blocked, nothing was moved; destination already exists: {destination}");
        }

        var moved = new List<(ModEntry Mod, ModEnabledState Target)>();
        try
        {
            foreach ((ModEntry mod, ModEnabledState target) in plan)
            {
                MoveLocal(mod, target);
                moved.Add((mod, target));
            }
        }
        catch
        {
            for (int index = moved.Count - 1; index >= 0; index--)
            {
                (ModEntry mod, ModEnabledState target) = moved[index];
                string current = Path.Combine(target == ModEnabledState.Enabled ? Locations.EnabledLocalDirectory : Locations.DisabledLocalDirectory, mod.FolderName);
                if (Directory.Exists(current) && !Directory.Exists(mod.Location)) Directory.Move(current, mod.Location);
            }
            throw;
        }

        ModListResult after = List();
        foreach ((ModEntry mod, ModEnabledState target) in plan)
        {
            ModEntry? now = after.Mods.SingleOrDefault(candidate => candidate.Source == ModSource.Local && candidate.FolderName == mod.FolderName);
            bool verified = now != null && now.State == target && now.ManifestSha256 == mod.ManifestSha256;
            items.Add(new ModRestoreItem(mod.Id, verified ? "restored" : "verification-failed", target, now?.State));
        }

        bool fullyRestored = items.Where(item => item.Outcome != "unmanaged-workshop").All(item => item.Outcome is "unchanged" or "restored");
        string[] untracked = after.Mods.Where(mod => mod.Source == ModSource.Local && !recordedLocalIds.Contains(mod.Id)).Select(mod => mod.Id).ToArray();
        snapshot["state"] = fullyRestored ? "restored" : "restore-incomplete";
        snapshot["lastRestoreUtc"] = DateTimeOffset.UtcNow.ToString("O");
        BridgeAtomicFile.WriteTextAtomic(path, snapshot.ToJsonString(new() { WriteIndented = true }));
        return new ModRestoreResult(path, fullyRestored, items, untracked);
    }

    private string RequireSnapshotPath(string snapshotPath)
    {
        if (string.IsNullOrWhiteSpace(snapshotPath) || !Path.IsPathFullyQualified(snapshotPath))
            throw new ArgumentException("An absolute snapshot file path is required.", nameof(snapshotPath));
        return Path.GetFullPath(snapshotPath);
    }

    private JsonObject LoadSnapshot(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("mod snapshot file was not found", path);
        JsonObject snapshot = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException("mod snapshot must be a JSON object");
        if (SdkJsonReader.GetInt(snapshot, "schemaVersion") != SnapshotSchemaVersion || SdkJsonReader.GetString(snapshot, "kind") != SnapshotKind ||
            string.IsNullOrWhiteSpace(SdkJsonReader.GetString(snapshot, "runId")) || snapshot["entries"] is not JsonArray)
            throw new InvalidDataException("file is not a complete mod snapshot (schemaVersion 1)");
        if (!GameModLocations.SamePath(SdkJsonReader.GetString(snapshot, "persistentDataDirectory"), Locations.PersistentDataDirectory))
            throw new ModOperationException("snapshot-directory-mismatch", "snapshot was captured for a different persistent data directory");
        return snapshot;
    }

    private static ModEnabledState ParseState(string text) => text switch
    {
        "enabled" => ModEnabledState.Enabled,
        "disabled" => ModEnabledState.Disabled,
        "unknown" => ModEnabledState.Unknown,
        _ => throw new InvalidDataException($"unknown snapshot state '{text}'"),
    };
}
