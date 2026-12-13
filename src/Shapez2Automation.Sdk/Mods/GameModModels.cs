using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Origin of a discovered Shapez 2 mod.</summary>
public enum ModSource
{
    /// <summary>Installed under the local persistent data directory (<c>mods\</c> or <c>disabled-mods\</c>).</summary>
    Local,
    /// <summary>Installed in a Steam Workshop content directory.</summary>
    Workshop
}

/// <summary>Observed enable state of a discovered mod.</summary>
public enum ModEnabledState
{
    /// <summary>Mod is currently located in an enabled directory.</summary>
    Enabled,
    /// <summary>Mod is currently located in <c>disabled-mods\</c>.</summary>
    Disabled,
    /// <summary>Enable state could not be determined (for example, Steam Workshop mods).</summary>
    Unknown
}

/// <summary>Dependency entry declared in a mod's <c>manifest.json</c>.</summary>
public sealed record ModDependency(string ModId, string? Title, string? Version);

/// <summary>
/// One mod found in a local mods directory or in the Steam Workshop content directory. <c>Id</c> is <c>local:&lt;folder&gt;</c>
/// or <c>steam:&lt;workshop id&gt;</c>; <c>StateReason</c> explains an <c>Unknown</c> state and is null otherwise.
/// </summary>
public sealed record ModEntry(
    string Id,
    ModSource Source,
    string FolderName,
    string Location,
    ModEnabledState State,
    string? StateReason,
    string? Name,
    string? Title,
    string? Version,
    IReadOnlyList<ModDependency> Dependencies,
    string ManifestSha256)
{
    /// <summary>Serialize this mod entry to a JSON object.</summary>
    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["source"] = Source.ToString().ToLowerInvariant(),
        ["folderName"] = FolderName,
        ["location"] = Location,
        ["state"] = State.ToString().ToLowerInvariant(),
        ["stateReason"] = StateReason,
        ["name"] = Name,
        ["title"] = Title,
        ["version"] = Version,
        ["dependencies"] = new JsonArray(Dependencies.Select(dependency => (JsonNode)new JsonObject
        {
            ["modId"] = dependency.ModId,
            ["title"] = dependency.Title,
            ["version"] = dependency.Version,
        }).ToArray()),
        ["manifestSha256"] = ManifestSha256,
    };
}

/// <summary>Result of scanning local and Steam Workshop mod directories.</summary>
public sealed record ModListResult(
    GameModLocations Locations,
    IReadOnlyList<ModEntry> Mods,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Explanatory note indicating that Steam Workshop mod enable state is listed read-only.</summary>
    public const string WorkshopStateNote =
        "Workshop mod enable state is unknown: its storage location is not verified, so Workshop mods are listed read-only.";

    /// <summary>Serialize the mod listing and warnings to a JSON object.</summary>
    public JsonObject ToJson() => new()
    {
        ["persistentDataDirectory"] = Locations.PersistentDataDirectory,
        ["workshopContentDirectories"] = new JsonArray(Locations.WorkshopContentDirectories.Select(path => (JsonNode)JsonValue.Create(path)!).ToArray()),
        ["workshopStateNote"] = WorkshopStateNote,
        ["mods"] = new JsonArray(Mods.Select(mod => (JsonNode)mod.ToJson()).ToArray()),
        ["warnings"] = StringArray(Warnings),
    };

    internal static JsonArray StringArray(IEnumerable<string> values) => new(values.Select(value => (JsonNode)JsonValue.Create(value)!).ToArray());
}

/// <summary>Result of moving one local mod between <c>mods\</c> and <c>disabled-mods\</c>.</summary>
public sealed record ModToggleResult(
    ModEntry Mod,
    ModEnabledState PreviousState,
    ModEnabledState CurrentState,
    bool Changed,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Serialize the toggle outcome and dependency warnings to a JSON object.</summary>
    public JsonObject ToJson() => new()
    {
        ["mod"] = Mod.ToJson(),
        ["previousState"] = PreviousState.ToString().ToLowerInvariant(),
        ["currentState"] = CurrentState.ToString().ToLowerInvariant(),
        ["changed"] = Changed,
        ["warnings"] = ModListResult.StringArray(Warnings),
    };
}

/// <summary>Outcome for one mod recorded in a snapshot: unchanged, restored, missing, manifest-changed or unmanaged-workshop.</summary>
public sealed record ModRestoreItem(string Id, string Outcome, ModEnabledState RecordedState, ModEnabledState? CurrentState);

/// <summary>Summary returned after capturing a mod state snapshot file.</summary>
public sealed record ModSnapshotResult(string SnapshotPath, string RunId, int LocalModCount, int WorkshopModCount)
{
    /// <summary>Serialize the snapshot summary to a JSON object.</summary>
    public JsonObject ToJson() => new()
    {
        ["snapshotPath"] = SnapshotPath,
        ["runId"] = RunId,
        ["localModCount"] = LocalModCount,
        ["workshopModCount"] = WorkshopModCount,
    };
}

/// <summary>Summary of restoring local mods from a previously captured snapshot file.</summary>
public sealed record ModRestoreResult(
    string SnapshotPath,
    bool FullyRestored,
    IReadOnlyList<ModRestoreItem> Items,
    IReadOnlyList<string> UntrackedLocalModIds)
{
    /// <summary>Serialize the restoration report to a JSON object.</summary>
    public JsonObject ToJson() => new()
    {
        ["snapshotPath"] = SnapshotPath,
        ["fullyRestored"] = FullyRestored,
        ["items"] = new JsonArray(Items.Select(item => (JsonNode)new JsonObject
        {
            ["id"] = item.Id,
            ["outcome"] = item.Outcome,
            ["recordedState"] = item.RecordedState.ToString().ToLowerInvariant(),
            ["currentState"] = item.CurrentState?.ToString().ToLowerInvariant(),
        }).ToArray()),
        ["untrackedLocalModIds"] = ModListResult.StringArray(UntrackedLocalModIds),
    };
}

/// <summary>Raised for refused mod operations; <see cref="Code"/> is a stable machine-readable reason.</summary>
public sealed class ModOperationException : InvalidOperationException
{
    /// <summary>Initialize a <see cref="ModOperationException"/> with a machine-readable reason code and message.</summary>
    public ModOperationException(string code, string message) : base(message) => Code = code;

    /// <summary>Stable machine-readable reason code for the refused mod operation.</summary>
    public string Code { get; }
}
