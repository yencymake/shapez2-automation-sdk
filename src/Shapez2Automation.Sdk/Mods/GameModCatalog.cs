using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>
/// Lists local and Steam Workshop mods and toggles local mods by moving their folder between <c>mods\</c> and
/// <c>disabled-mods\</c>. Workshop mods are read-only because their enable state storage is not verified.
/// Writes are refused while the game runs, never overwrite an existing destination, and never touch mod contents.
/// </summary>
public sealed partial class GameModCatalog
{
    private const string LockFileName = ".shapez2-automation-mods.lock";
    private const string WorkshopStateUnverified = "workshop-enable-state-location-unverified";
    private readonly Func<bool> gameRunning;

    /// <summary>Initialize a catalog targeting <paramref name="locations"/> (or resolved defaults) and an optional game-running probe.</summary>
    public GameModCatalog(GameModLocations? locations = null, Func<bool>? gameRunningProbe = null)
    {
        Locations = locations ?? GameModLocations.Resolve();
        gameRunning = gameRunningProbe ?? IsGameProcessRunning;
    }

    /// <summary>Resolved filesystem directories inspected by this catalog.</summary>
    public GameModLocations Locations { get; }

    /// <summary>List all local and Workshop mods with manifest metadata and enable state (<c>unknown</c> for Workshop mods).</summary>
    public ModListResult List()
    {
        var mods = new List<ModEntry>();
        var warnings = new List<string>();
        ScanLocal(Locations.EnabledLocalDirectory, ModEnabledState.Enabled, mods, warnings);
        ScanLocal(Locations.DisabledLocalDirectory, ModEnabledState.Disabled, mods, warnings);
        foreach (IGrouping<string, ModEntry> duplicate in mods.Where(mod => mod.Source == ModSource.Local).GroupBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            warnings.Add($"duplicate local mod folder '{duplicate.Key}' exists in both mods and disabled-mods; toggling it is refused until resolved");
        if (Locations.WorkshopContentDirectories.Count == 0)
            warnings.Add("no Steam Workshop content directory was found; Workshop mods are not listed");
        foreach (string workshop in Locations.WorkshopContentDirectories) ScanWorkshop(workshop, mods, warnings);
        return new ModListResult(Locations, mods.OrderBy(mod => mod.Source).ThenBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase).ToArray(), warnings);
    }

    /// <summary>Move one local mod into <c>mods\</c>. Requires <paramref name="allowWrite"/>, a stopped game and a free destination.</summary>
    public ModToggleResult Enable(string selector, bool allowWrite) => SetEnabled(selector, true, allowWrite);

    /// <summary>Move one local mod into <c>disabled-mods\</c>. Requires <paramref name="allowWrite"/>, a stopped game and a free destination.</summary>
    public ModToggleResult Disable(string selector, bool allowWrite) => SetEnabled(selector, false, allowWrite);

    /// <summary>Move a local mod folder into <c>mods\</c> or <c>disabled-mods\</c> according to <paramref name="enabled"/>.</summary>
    public ModToggleResult SetEnabled(string selector, bool enabled, bool allowWrite)
    {
        RequireAllowWrite(allowWrite);
        using FileStream operationLock = AcquireLock();
        RequireGameStopped();
        ModListResult listing = List();
        ModEntry mod = Resolve(listing.Mods, selector);
        if (mod.Source == ModSource.Workshop)
            throw new ModOperationException(WorkshopStateUnverified, $"{mod.Id} is a Steam Workshop mod; its enable state storage is not verified, so it cannot be changed (list is read-only).");

        ModEnabledState target = enabled ? ModEnabledState.Enabled : ModEnabledState.Disabled;
        List<string> warnings = DependencyWarnings(listing.Mods, mod, enabled);
        if (mod.State == target) return new ModToggleResult(mod, mod.State, mod.State, false, warnings);

        MoveLocal(mod, target);
        ModEntry moved = List().Mods.Single(candidate => candidate.Source == ModSource.Local && candidate.FolderName == mod.FolderName && candidate.State == target);
        if (moved.ManifestSha256 != mod.ManifestSha256)
            throw new ModOperationException("verification-failed", $"{mod.Id} manifest changed during the move; inspect {moved.Location}.");
        return new ModToggleResult(moved, mod.State, target, true, warnings);
    }

    internal static ModEntry Resolve(IReadOnlyList<ModEntry> mods, string selector)
    {
        if (string.IsNullOrWhiteSpace(selector)) throw new ArgumentException("A mod id or name is required.", nameof(selector));
        string text = selector.Trim();
        bool Same(string? value) => string.Equals(value, text, StringComparison.OrdinalIgnoreCase);
        List<ModEntry> matches = mods.Where(mod => Same(mod.Id)).ToList();
        if (matches.Count == 0) matches = mods.Where(mod => Same(mod.FolderName) || Same(mod.Name) || Same(mod.Title)).ToList();
        if (matches.Count == 0) throw new ModOperationException("mod-not-found", $"no mod matches '{text}'");
        if (matches.Count > 1)
            throw new ModOperationException("mod-ambiguous", $"'{text}' matches several mods: {string.Join(", ", matches.Select(mod => mod.Id + " @ " + mod.Location))}; use an exact id");
        return matches[0];
    }

    private static List<string> DependencyWarnings(IReadOnlyList<ModEntry> mods, ModEntry mod, bool enabling)
    {
        var warnings = new List<string>();
        bool Refers(ModDependency dependency, ModEntry target) =>
            string.Equals(dependency.ModId, target.Id, StringComparison.OrdinalIgnoreCase) ||
            (target.Name != null && string.Equals(dependency.ModId, target.Name, StringComparison.OrdinalIgnoreCase));

        if (enabling)
        {
            foreach (ModDependency dependency in mod.Dependencies)
            {
                ModEntry[] providers = mods.Where(candidate => Refers(dependency, candidate)).ToArray();
                if (providers.Length == 0) warnings.Add($"{mod.Id} depends on {dependency.ModId} which was not found");
                else if (providers.All(provider => provider.State == ModEnabledState.Disabled)) warnings.Add($"{mod.Id} depends on {dependency.ModId} which is disabled");
            }
        }
        else
        {
            foreach (ModEntry other in mods.Where(candidate => candidate.Id != mod.Id && candidate.State != ModEnabledState.Disabled))
                if (other.Dependencies.Any(dependency => Refers(dependency, mod)))
                    warnings.Add($"{other.Id} ({other.State.ToString().ToLowerInvariant()}) depends on {mod.Id}");
        }

        return warnings;
    }

    private void MoveLocal(ModEntry mod, ModEnabledState target)
    {
        string destinationRoot = target == ModEnabledState.Enabled ? Locations.EnabledLocalDirectory : Locations.DisabledLocalDirectory;
        string destination = Path.Combine(destinationRoot, mod.FolderName);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new ModOperationException("destination-exists", $"destination already exists, nothing was moved: {destination}");
        Directory.CreateDirectory(destinationRoot);
        RequireGameStopped();
        Directory.Move(mod.Location, destination);
    }

    private void ScanLocal(string directory, ModEnabledState state, List<ModEntry> mods, List<string> warnings)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string folder in Directory.GetDirectories(directory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            string folderName = Path.GetFileName(folder);
            ModEntry? entry = TryReadEntry($"local:{folderName}", ModSource.Local, folderName, folder, state, null, warnings);
            if (entry != null) mods.Add(entry);
        }
    }

    private static void ScanWorkshop(string contentDirectory, List<ModEntry> mods, List<string> warnings)
    {
        if (!Directory.Exists(contentDirectory)) return;
        foreach (string folder in Directory.GetDirectories(contentDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            string folderName = Path.GetFileName(folder);
            if (folderName.Length == 0 || !folderName.All(char.IsAsciiDigit)) continue;
            string id = $"steam:{folderName}";
            if (mods.Any(mod => mod.Id == id))
            {
                warnings.Add($"{id} appears in several Workshop content directories; only the first is listed");
                continue;
            }
            ModEntry? entry = TryReadEntry(id, ModSource.Workshop, folderName, folder, ModEnabledState.Unknown, WorkshopStateUnverified, warnings);
            if (entry != null) mods.Add(entry);
        }
    }

    private static ModEntry? TryReadEntry(string id, ModSource source, string folderName, string folder, ModEnabledState state, string? stateReason, List<string> warnings)
    {
        string manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            warnings.Add($"{id}: manifest.json is missing in {folder}; folder ignored");
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(manifestPath);
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            JsonObject manifest = ParseLenientJson(bytes)?.AsObject() ?? throw new JsonException("manifest must be a JSON object");
            var dependencies = new List<ModDependency>();
            if (manifest["Dependencies"] is JsonArray array)
                foreach (JsonObject dependency in array.OfType<JsonObject>())
                {
                    string? modId = SdkJsonReader.GetNullableString(dependency, "ModId");
                    if (modId != null) dependencies.Add(new ModDependency(modId, SdkJsonReader.GetNullableString(dependency, "ModTitle"), SdkJsonReader.GetNullableString(dependency, "Version")));
                }
            return new ModEntry(id, source, folderName, Path.GetFullPath(folder), state, stateReason,
                SdkJsonReader.GetNullableString(manifest, "Name"), SdkJsonReader.GetNullableString(manifest, "Title"),
                SdkJsonReader.GetNullableString(manifest, "Version"), dependencies, hash);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"{id}: manifest.json could not be read ({error.Message}); folder ignored");
            return null;
        }
    }

    /// <summary>Parse UTF-8 JSON bytes as the game's manifests are written: optional BOM, comments and trailing commas allowed.</summary>
    internal static JsonNode? ParseLenientJson(byte[] bytes)
    {
        ReadOnlySpan<byte> utf8 = bytes;
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) utf8 = utf8[3..];
        return JsonNode.Parse(utf8, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    }

    private static void RequireAllowWrite(bool allowWrite)
    {
        if (!allowWrite) throw new ModOperationException("write-not-allowed", "changing mod state requires explicit allowWrite (--allow-write)");
    }

    private void RequireGameStopped()
    {
        if (gameRunning()) throw new ModOperationException("game-running", "Shapez 2 is running; close the game before changing mod state");
    }

    private FileStream AcquireLock()
    {
        if (!Directory.Exists(Locations.PersistentDataDirectory))
            throw new ModOperationException("data-directory-missing", $"persistent data directory does not exist: {Locations.PersistentDataDirectory}");
        try
        {
            return new FileStream(Path.Combine(Locations.PersistentDataDirectory, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException error)
        {
            throw new ModOperationException("mods-operation-active", "another mod toggle or restore is active: " + error.Message);
        }
    }

    private static bool IsGameProcessRunning()
    {
        Process[] processes = Process.GetProcessesByName("shapez 2");
        try { return processes.Length != 0; }
        finally { foreach (Process process in processes) process.Dispose(); }
    }
}
