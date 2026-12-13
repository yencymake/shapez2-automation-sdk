using System.Text.RegularExpressions;

namespace Shapez2Automation;

/// <summary>Validated Shapez 2 build and modding environment directories.</summary>
/// <param name="ManagedDirectory">Directory containing Shapez 2 managed game assemblies (<c>SPZGameAssembly.dll</c>).</param>
/// <param name="PersistentDataDirectory">Shapez 2 persistent data directory containing <c>mods\</c> and bridge data.</param>
/// <param name="ShapezShifterDllPath">Full path to <c>ShapezShifter.dll</c>.</param>
/// <param name="WorkshopContentDirectory">Steam Workshop content directory for App ID <c>2162800</c>.</param>
public sealed record Shapez2EnvironmentPaths(
    string ManagedDirectory,
    string PersistentDataDirectory,
    string ShapezShifterDllPath,
    string WorkshopContentDirectory);

/// <summary>
/// Centralized discovery and environment resolution for Shapez 2 installation, persistent data,
/// and Steam Workshop modding paths across SDK, CLI, Runner, and Tooling.
/// </summary>
public static class GameInstallationPaths
{
    /// <summary>Steam App ID for Shapez 2 (<c>2162800</c>).</summary>
    public const string SteamAppId = "2162800";
    /// <summary>Steam Workshop ID for Shapez Shifter (<c>3542611357</c>).</summary>
    public const string ShapezShifterWorkshopId = "3542611357";
    /// <summary>Steam Workshop ID for MonoMod.RuntimeDetour (<c>3542712030</c>).</summary>
    public const string MonoModDetourWorkshopId = "3542712030";
    /// <summary>Environment variable overriding the Shapez 2 managed assemblies directory.</summary>
    public const string GamePathEnvironmentVariable = "SPZ2_PATH";
    /// <summary>Environment variable overriding the Shapez 2 persistent data directory.</summary>
    public const string PersistentEnvironmentVariable = "SPZ2_PERSISTENT";
    /// <summary>Environment variable overriding the full path to <c>ShapezShifter.dll</c>.</summary>
    public const string ShifterEnvironmentVariable = "SPZ2_SHIFTER";
    /// <summary>Environment variable overriding the Steam Workshop content directory for App ID <c>2162800</c>.</summary>
    public const string WorkshopContentEnvironmentVariable = "SPZ2_WORKSHOP_CONTENT";

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Return the default OS-specific Shapez 2 persistent data directory without reading environment overrides.</summary>
    public static string GetDefaultPersistentDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData",
                "LocalLow",
                "tobspr Games",
                "shapez 2"));
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support",
                "tobspr Games",
                "shapez 2"));
        }

        return Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".config",
            "unity3d",
            "tobspr Games",
            "shapez 2"));
    }

    /// <summary>
    /// Resolve the Shapez 2 persistent data directory in order:
    /// <paramref name="explicitPath"/> -> <c>SPZ2_PERSISTENT</c> -> OS default folder.
    /// </summary>
    public static string ResolveDefaultPersistentDataDirectory(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Path.GetFullPath(explicitPath);

        string? fromEnv = Environment.GetEnvironmentVariable(PersistentEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return Path.GetFullPath(fromEnv);

        return GetDefaultPersistentDataDirectory();
    }

    /// <summary>Discover existing Steam library root directories using registry, known folders, drives, and <c>libraryfolders.vdf</c>.</summary>
    public static IReadOnlyList<string> DiscoverSteamLibraryRoots()
    {
        var steamRoots = new List<string>();
        void AddRoot(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                steamRoots.Add(Path.GetFullPath(path));
        }

        if (OperatingSystem.IsWindows())
        {
            AddRoot(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
            AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                AddRoot(Path.Combine(drive.Name, "SteamLibrary"));
                AddRoot(Path.Combine(drive.Name, "Steam"));
                AddRoot(Path.Combine(drive.Name, "Program Files (x86)", "Steam"));
            }
        }
        else
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            AddRoot(Path.Combine(home, ".steam", "steam"));
            AddRoot(Path.Combine(home, ".local", "share", "Steam"));
            AddRoot(Path.Combine(home, "Library", "Application Support", "Steam"));
        }

        var libraries = new List<string>(steamRoots);
        foreach (string root in steamRoots)
        {
            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libraries.Add(Path.GetFullPath(match.Groups[1].Value.Replace("\\\\", "\\")));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Unreadable library metadata only narrows discovery; explicit overrides remain available.
            }
        }

        return libraries.Distinct(PathComparer).ToArray();
    }

    /// <summary>Find existing Steam Workshop content directories for Shapez 2 (App ID <c>2162800</c>).</summary>
    public static IReadOnlyList<string> FindWorkshopContentDirectories(IEnumerable<string>? explicitDirectories = null)
    {
        string[] explicitList = (explicitDirectories ?? Array.Empty<string>())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToArray();
        if (explicitList.Length != 0)
            return explicitList;

        string? fromEnv = Environment.GetEnvironmentVariable(WorkshopContentEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return [Path.GetFullPath(fromEnv)];

        return DiscoverSteamLibraryRoots()
            .Select(library => Path.Combine(library, "steamapps", "workshop", "content", SteamAppId))
            .Where(Directory.Exists)
            .Distinct(PathComparer)
            .ToArray();
    }

    /// <summary>Find the Shapez 2 <c>Managed</c> assemblies directory, or return <see langword="null"/> when not found.</summary>
    public static string? FindGameManagedDirectory(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Path.GetFullPath(explicitPath);

        string? fromEnv = Environment.GetEnvironmentVariable(GamePathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return Path.GetFullPath(fromEnv);

        foreach (string library in DiscoverSteamLibraryRoots())
        {
            string candidate = Path.Combine(library, "steamapps", "common", "shapez 2", "shapez 2_Data", "Managed");
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>Find <c>ShapezShifter.dll</c> via explicit path, <c>SPZ2_SHIFTER</c>, or Steam Workshop discovery.</summary>
    public static string? FindShapezShifterDll(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Path.GetFullPath(explicitPath);

        string? fromEnv = Environment.GetEnvironmentVariable(ShifterEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return Path.GetFullPath(fromEnv);

        foreach (string workshopDir in FindWorkshopContentDirectories())
        {
            string candidate = Path.Combine(workshopDir, ShapezShifterWorkshopId, "ShapezShifter.dll");
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>Find <c>MonoMod.RuntimeDetour.dll</c> under the provided or discovered Workshop content directories.</summary>
    public static string? FindMonoModDetourDll(string? workshopContentDirectory = null)
    {
        IEnumerable<string> dirs = string.IsNullOrWhiteSpace(workshopContentDirectory)
            ? FindWorkshopContentDirectories()
            : [Path.GetFullPath(workshopContentDirectory)];

        foreach (string workshopDir in dirs)
        {
            string candidate = Path.Combine(workshopDir, MonoModDetourWorkshopId, "MonoMod.RuntimeDetour.dll");
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>Find the Shapez 2 executable (<c>shapez 2.exe</c> on Windows) via <c>SPZ2_PATH</c> or Steam library discovery.</summary>
    public static string? FindGameExecutable()
    {
        string executableName = OperatingSystem.IsWindows() ? "shapez 2.exe" : "shapez 2";
        string? managedPath = FindGameManagedDirectory();
        if (!string.IsNullOrWhiteSpace(managedPath))
        {
            try
            {
                string candidate = Path.GetFullPath(Path.Combine(managedPath, "..", "..", executableName));
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Fall back to Steam library discovery if SPZ2_PATH cannot resolve to a game root.
            }
        }

        foreach (string library in DiscoverSteamLibraryRoots())
        {
            string candidate = Path.Combine(library, "steamapps", "common", "shapez 2", executableName);
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    /// <summary>
    /// Resolve, validate, and apply <c>SPZ2_PATH</c>, <c>SPZ2_PERSISTENT</c>, <c>SPZ2_SHIFTER</c>,
    /// and <c>SPZ2_WORKSHOP_CONTENT</c> into the current process environment.
    /// </summary>
    public static Shapez2EnvironmentPaths ResolveAndApplyBuildEnvironment()
    {
        string managed = FindGameManagedDirectory()
            ?? throw new InvalidOperationException($"Missing {GamePathEnvironmentVariable}");
        string persistent = ResolveDefaultPersistentDataDirectory();
        string shifter = FindShapezShifterDll()
            ?? throw new InvalidOperationException($"Missing {ShifterEnvironmentVariable}");
        string workshop = FindWorkshopContentDirectories().FirstOrDefault()
            ?? throw new InvalidOperationException($"Missing {WorkshopContentEnvironmentVariable}");

        string gameAssembly = Path.Combine(managed, "SPZGameAssembly.dll");
        if (!File.Exists(gameAssembly))
            throw new InvalidOperationException($"Invalid {GamePathEnvironmentVariable}: {gameAssembly}");
        if (!Directory.Exists(persistent))
            throw new InvalidOperationException($"Invalid {PersistentEnvironmentVariable}: {persistent}");
        if (!File.Exists(shifter))
            throw new InvalidOperationException($"Invalid {ShifterEnvironmentVariable}: {shifter}");

        string monoMod = Path.Combine(workshop, MonoModDetourWorkshopId, "MonoMod.RuntimeDetour.dll");
        if (!File.Exists(monoMod))
            throw new InvalidOperationException($"Invalid {WorkshopContentEnvironmentVariable}: {monoMod}");

        Environment.SetEnvironmentVariable(GamePathEnvironmentVariable, managed);
        Environment.SetEnvironmentVariable(PersistentEnvironmentVariable, persistent);
        Environment.SetEnvironmentVariable(ShifterEnvironmentVariable, shifter);
        Environment.SetEnvironmentVariable(WorkshopContentEnvironmentVariable, workshop);
        return new Shapez2EnvironmentPaths(managed, persistent, shifter, workshop);
    }
}
