namespace Shapez2Automation;

/// <summary>
/// Validation for caller-supplied game launch arguments. The SDK does not interpret them: they are forwarded to the game
/// verbatim, in order, and recorded in the session manifest and Runner status for reproduction.
/// </summary>
public static class GameLaunchArguments
{
    /// <summary>Command-line flag passed to the game to skip the main menu background map and load the configured test save directly.</summary>
    public const string DirectLoadTestSaveFlag = "--spz2-direct-load-test-save";
    /// <summary>Maximum number of custom game launch arguments accepted by the SDK.</summary>
    public const int MaxCount = 32;
    /// <summary>Maximum character length allowed for a single game launch argument.</summary>
    public const int MaxLength = 1024;

    /// <summary>Append <see cref="DirectLoadTestSaveFlag"/> when <paramref name="skipMainMenu"/> is true and the flag is not already present.</summary>
    public static string[] WithDirectLoadTestSave(IEnumerable<string>? arguments, bool skipMainMenu)
    {
        string[] validated = Validate(arguments);
        if (!skipMainMenu) return validated;
        if (validated.Any(arg => string.Equals(arg.Trim(), DirectLoadTestSaveFlag, StringComparison.OrdinalIgnoreCase)))
            return validated;
        return Validate(validated.Concat(new[] { DirectLoadTestSaveFlag }));
    }

    /// <summary>Return a defensive copy of <paramref name="arguments"/> or throw <see cref="ArgumentException"/> for an unusable value.</summary>
    public static string[] Validate(IEnumerable<string>? arguments)
    {
        string[] values = arguments?.ToArray() ?? Array.Empty<string>();
        if (values.Length > MaxCount) throw new ArgumentException($"at most {MaxCount} game arguments are allowed", nameof(arguments));
        foreach (string value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("game arguments must not be empty", nameof(arguments));
            if (value.Length > MaxLength) throw new ArgumentException($"a game argument exceeds {MaxLength} characters", nameof(arguments));
            if (value.Any(char.IsControl)) throw new ArgumentException("game arguments must not contain control characters", nameof(arguments));
        }

        return values;
    }

    /// <summary>Quote one argument for a Windows command line using the standard <c>CommandLineToArgvW</c> rules.</summary>
    public static string QuoteForWindowsCommandLine(string argument)
    {
        if (argument.Length != 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return argument;
        var quoted = new System.Text.StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') quoted.Append('\\', backslashes * 2 + 1).Append('"');
            else quoted.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
