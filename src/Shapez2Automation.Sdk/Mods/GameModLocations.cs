using System.Text.RegularExpressions;

namespace Shapez2Automation;

/// <summary>
/// Filesystem locations used to list and toggle Shapez 2 mods: the persistent data directory with <c>mods\</c> and
/// <c>disabled-mods\</c>, plus the Steam Workshop content directories of app 2162800.
/// </summary>
public sealed class GameModLocations
{
    /// <summary>Steam App ID for Shapez 2 (<c>2162800</c>).</summary>
    public const string WorkshopAppId = "2162800";
    /// <summary>Subdirectory name containing enabled local mods.</summary>
    public const string EnabledLocalDirectoryName = "mods";
    /// <summary>Subdirectory name containing disabled local mods.</summary>
    public const string DisabledLocalDirectoryName = "disabled-mods";
    /// <summary>Environment variable overriding the persistent data directory.</summary>
    public const string PersistentEnvironmentVariable = "SPZ2_PERSISTENT";
    /// <summary>Environment variable overriding the Steam Workshop content directory.</summary>
    public const string WorkshopContentEnvironmentVariable = "SPZ2_WORKSHOP_CONTENT";

    /// <summary>Initialize mod discovery locations from a persistent data directory and optional Workshop content directories.</summary>
    public GameModLocations(string persistentDataDirectory, IEnumerable<string>? workshopContentDirectories = null)
    {
        if (string.IsNullOrWhiteSpace(persistentDataDirectory))
            throw new ArgumentException("Persistent data directory is required.", nameof(persistentDataDirectory));
        PersistentDataDirectory = Path.GetFullPath(persistentDataDirectory);
        WorkshopContentDirectories = (workshopContentDirectories ?? Array.Empty<string>())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToArray();
    }

    /// <summary>Resolved Shapez 2 persistent data directory.</summary>
    public string PersistentDataDirectory { get; }
    /// <summary>Directory path for enabled local mods (<c>mods\</c>).</summary>
    public string EnabledLocalDirectory => Path.Combine(PersistentDataDirectory, EnabledLocalDirectoryName);
    /// <summary>Directory path for disabled local mods (<c>disabled-mods\</c>).</summary>
    public string DisabledLocalDirectory => Path.Combine(PersistentDataDirectory, DisabledLocalDirectoryName);
    /// <summary>Resolved Steam Workshop content directories for Shapez 2.</summary>
    public IReadOnlyList<string> WorkshopContentDirectories { get; }

    internal static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static bool SamePath(string left, string right) =>
        PathComparer.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)));

    /// <summary>
    /// Resolve locations. Persistent directory: explicit argument, then <c>SPZ2_PERSISTENT</c>, then the OS default folder.
    /// Workshop directories: explicit list, then <c>SPZ2_WORKSHOP_CONTENT</c>, then Steam libraries discovered from
    /// <see cref="GameInstallationPaths.FindWorkshopContentDirectories"/>.
    /// </summary>
    public static GameModLocations Resolve(string? persistentDataDirectory = null, IEnumerable<string>? workshopContentDirectories = null)
    {
        string persistent = GameInstallationPaths.ResolveDefaultPersistentDataDirectory(persistentDataDirectory);
        IReadOnlyList<string> workshop = GameInstallationPaths.FindWorkshopContentDirectories(workshopContentDirectories);
        return new GameModLocations(persistent, workshop);
    }

    /// <summary>Find existing <c>steamapps\workshop\content\2162800</c> directories in known Steam libraries.</summary>
    public static IReadOnlyList<string> DiscoverWorkshopContentDirectories()
        => GameInstallationPaths.FindWorkshopContentDirectories();
}
