namespace Shapez2Automation;

/// <summary>Default filesystem path discovery helpers for Shapez 2 Automation Bridge.</summary>
public static class Shapez2AutomationPaths
{
    /// <summary>Default directory name for the in-game bridge transport and mod folder.</summary>
    public const string BridgeDirectoryName = "Shapez2AutomationBridge";
    /// <summary>Environment variable name overriding the bridge transport root directory.</summary>
    public const string BridgeRootEnvironmentVariable = "SHAPEZ2_AUTOMATION_ROOT";
    /// <summary>Environment variable name overriding the <c>shapez2-automation-sdk</c> checkout root directory.</summary>
    public const string SdkRepoRootEnvironmentVariable = "SHAPEZ2_AUTOMATION_SDK_ROOT";

    /// <summary>
    /// Resolve the bridge root directory in order:
    /// explicit path argument -> <c>SHAPEZ2_AUTOMATION_ROOT</c> environment variable -> Shapez 2 LocalLow folder.
    /// </summary>
    public static string ResolveDefaultBridgeRoot(string? explicitRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return Path.GetFullPath(explicitRoot);
        }

        string? fromEnv = Environment.GetEnvironmentVariable(BridgeRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv);
        }

        string persistent = Path.Combine(
            GameInstallationPaths.GetDefaultPersistentDataDirectory(),
            BridgeDirectoryName);
        return Path.GetFullPath(persistent);
    }

    /// <summary>
    /// Attempt to locate the <c>shapez2-automation-sdk</c> checkout root in order:
    /// explicit argument -> <c>SHAPEZ2_AUTOMATION_SDK_ROOT</c> environment variable -> ancestor search from cwd, <see cref="AppContext.BaseDirectory"/>, and assembly directory.
    /// Returns <see langword="null"/> when no checkout root is found.
    /// </summary>
    public static string? TryResolveSdkRepoRoot(string? explicitRepoRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRepoRoot))
        {
            return Path.GetFullPath(explicitRepoRoot);
        }

        string? fromEnv = Environment.GetEnvironmentVariable(SdkRepoRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv);
        }

        string? assemblyDir = Path.GetDirectoryName(typeof(Shapez2AutomationPaths).Assembly.Location);
        foreach (string? candidate in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory, assemblyDir })
        {
            string? found = FindSdkRepoRootUpwards(candidate);
            if (found != null)
                return found;
        }

        return null;
    }

    /// <summary>
    /// Resolve the <c>shapez2-automation-sdk</c> checkout root, falling back to <see cref="Directory.GetCurrentDirectory"/> if no checkout marker is found.
    /// </summary>
    public static string ResolveSdkRepoRoot(string? explicitRepoRoot = null)
        => TryResolveSdkRepoRoot(explicitRepoRoot) ?? Directory.GetCurrentDirectory();

    /// <summary>
    /// Resolve a built .NET assembly under <paramref name="projectDirectory"/> across <c>Release</c> and <c>Debug</c>
    /// configurations for <paramref name="targetFramework"/>. When both exist, prefers the newer timestamp (breaking ties in favor of <c>Release</c>).
    /// </summary>
    public static string ResolveBuiltAssembly(string projectDirectory, string assemblyFileName, string targetFramework = "net9.0")
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            throw new ArgumentException("Project directory is required.", nameof(projectDirectory));
        if (string.IsNullOrWhiteSpace(assemblyFileName))
            throw new ArgumentException("Assembly file name is required.", nameof(assemblyFileName));

        string fullProjectDir = Path.GetFullPath(projectDirectory);
        string releasePath = Path.Combine(fullProjectDir, "bin", "Release", targetFramework, assemblyFileName);
        string debugPath = Path.Combine(fullProjectDir, "bin", "Debug", targetFramework, assemblyFileName);
        bool hasRelease = File.Exists(releasePath);
        bool hasDebug = File.Exists(debugPath);
        if (hasRelease && hasDebug)
        {
            return File.GetLastWriteTimeUtc(releasePath) >= File.GetLastWriteTimeUtc(debugPath)
                ? releasePath
                : debugPath;
        }

        if (hasRelease) return releasePath;
        return debugPath;
    }

    private static string? FindSdkRepoRootUpwards(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory)) return null;
        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(startDirectory));
            while (current != null)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "tools", "Shapez2AutomationRunner")) &&
                    Directory.Exists(Path.Combine(current.FullName, "tools", "Shapez2AutomationTooling")))
                {
                    return current.FullName;
                }
                current = current.Parent;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
