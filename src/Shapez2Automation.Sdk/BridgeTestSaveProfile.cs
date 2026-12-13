using System.Text;

namespace Shapez2Automation;

/// <summary>
/// Public reader and validator for the bridge's local <c>test-save.txt</c> authorization profile.
/// Allows external test harnesses to inspect or validate test-save configuration via <c>Shapez2Automation.Sdk</c>
/// without source-linking internal bridge files.
/// </summary>
public sealed class BridgeTestSaveProfile
{
    /// <summary>Expected file name of the fixed test-save profile under the bridge root directory.</summary>
    public const string FileName = "test-save.txt";

    /// <summary>Initialize a profile with an authorized save name.</summary>
    public BridgeTestSaveProfile(string name)
    {
        Name = name ?? string.Empty;
    }

    /// <summary>Authorized target save name, or an empty string when no profile is configured.</summary>
    public string Name { get; }

    /// <summary>Load and parse <c>test-save.txt</c> from <paramref name="bridgeRoot"/>, returning an empty profile when absent.</summary>
    public static BridgeTestSaveProfile Load(string bridgeRoot)
    {
        if (string.IsNullOrWhiteSpace(bridgeRoot))
            throw new ArgumentException("Bridge root directory is required.", nameof(bridgeRoot));

        string path = Path.Combine(Path.GetFullPath(bridgeRoot), FileName);
        if (!File.Exists(path))
            return new BridgeTestSaveProfile(string.Empty);

        return Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    /// <summary>Parse a single non-empty save name line from <paramref name="value"/> or throw <see cref="InvalidOperationException"/>.</summary>
    public static BridgeTestSaveProfile Parse(string value)
    {
        string name = (value ?? string.Empty).Trim();
        if (name.Length == 0 || name.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new InvalidOperationException("test-save-profile-invalid: expected one nonempty save name");

        return new BridgeTestSaveProfile(name);
    }

    /// <summary>Return <see langword="true"/> when <paramref name="saveName"/> matches the configured authorized save name.</summary>
    public bool Matches(string? saveName)
        => Name.Length > 0 && string.Equals(Name, saveName, StringComparison.Ordinal);
}
