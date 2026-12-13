using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shapez2Automation;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private JsonNode SendCommand(string op, Dictionary<string, string> values)
    {
        return new AutomationBridgeClient(root.FullName)
            .SendAsync(op, values, TimeSpan.FromSeconds(timeoutSeconds)).GetAwaiter().GetResult();
    }

    private void WaitForMainMenu()
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        JsonNode? lastResponse = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                JsonNode response = SendCommand("menu_status", new Dictionary<string, string>());
                lastResponse = response;
                if (!ReadBool(response, "ok", false))
                {
                    throw new CliException($"menu status failed: {ReadString(response, "message", "")}");
                }

                if (response["data"] is JsonObject data &&
                    ReadString(data, "currentMainMenuState", "") == "HUDMenuMainState")
                {
                    return;
                }
            }
            catch (CliException ex)
            {
                lastResponse = new JsonObject { ["waiting"] = ex.Message };
            }

            Thread.Sleep(1000);
        }

        throw new CliException($"Timed out waiting for HUDMenuMainState: {lastResponse?.ToJsonString(jsonOptions) ?? "<no response>"}");
    }

    private JsonNode FilterCapabilitiesResponse(JsonNode response, OptionBag options)
    {
        if (!ReadBool(response, "ok", false) ||
            response["data"] is not JsonObject data ||
            data["commands"] is not JsonArray commands)
        {
            return response;
        }

        string category = options.GetString("category", "");
        string stability = options.GetString("stability", "");
        bool summary = options.Has("summary");
        int limit = options.GetInt("limit", 0);

        var filtered = new JsonArray();
        foreach (JsonNode? node in commands)
        {
            if (node is not JsonObject command)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(category) && ReadString(command, "category", "") != category)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(stability) && ReadString(command, "stability", "") != stability)
            {
                continue;
            }

            filtered.Add(command.DeepClone());
        }

        int totalFiltered = filtered.Count;
        if (limit > 0 && filtered.Count > limit)
        {
            filtered = new JsonArray(filtered.Take(limit).Select(item => item!.DeepClone()).ToArray());
        }

        if (summary)
        {
            var compact = new JsonArray();
            foreach (JsonNode? node in filtered)
            {
                if (node is not JsonObject command)
                {
                    continue;
                }

                compact.Add(new JsonObject
                {
                    ["cli"] = ReadString(command, "cli", ""),
                    ["op"] = ReadString(command, "op", ""),
                    ["phase"] = ReadString(command, "phase", ""),
                    ["category"] = ReadString(command, "category", ""),
                    ["stability"] = ReadString(command, "stability", ""),
                    ["controlPath"] = ReadString(command, "controlPath", ""),
                    ["requiresWrite"] = ReadBool(command, "requiresWrite", false),
                    ["destructive"] = ReadBool(command, "destructive", false),
                });
            }

            filtered = compact;
        }

        JsonObject compactData = (JsonObject)data.DeepClone();
        compactData["commands"] = filtered;
        compactData["commandCount"] = commands.Count;
        compactData["filteredCommandCount"] = totalFiltered;
        compactData["returnedCommandCount"] = filtered.Count;
        if (!string.IsNullOrEmpty(category))
        {
            compactData["categoryFilter"] = category;
        }

        if (!string.IsNullOrEmpty(stability))
        {
            compactData["stabilityFilter"] = stability;
        }

        if (summary)
        {
            compactData["summary"] = true;
        }

        JsonObject compactResponse = response.DeepClone().AsObject();
        compactResponse["data"] = compactData;
        return compactResponse;
    }

    private static string? ReadOverlayEnabled(OptionBag options)
    {
        if (options.Has("enable"))
        {
            return "true";
        }

        if (options.Has("disable"))
        {
            return "false";
        }

        return null;
    }

    private static void RequireWrite(OptionBag options, string commandName)
    {
        if (!options.Has("allow-write"))
        {
            throw new CliException($"{commandName} changes game state; use --allow-write");
        }
    }

    private JsonObject TryJson(Func<JsonNode> action)
    {
        try
        {
            return action().DeepClone().AsObject();
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["ok"] = false,
                ["error"] = ex.Message,
            };
        }
    }

    private JsonObject TryJson(Func<JsonObject> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["ok"] = false,
                ["error"] = ex.Message,
            };
        }
    }

    private void PrintJson(JsonNode data)
    {
        outWriter.WriteLine(data.ToJsonString(jsonOptions));
    }

    private static void WriteJsonFile(string path, JsonNode data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, data.ToJsonString(jsonOptionsOptions) + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static readonly System.Text.Json.JsonSerializerOptions jsonOptionsOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static JsonObject ReadJsonObject(string path)
    {
        return ReadJsonNode(path).AsObject();
    }

    private static JsonNode ReadJsonNode(string path)
    {
        using FileStream stream = BridgeAtomicFile.OpenReadShared(path);
        return JsonNode.Parse(stream) ?? throw new CliException($"JSON file is empty: {path}");
    }

    private static JsonArray CommandArray(params string[] values)
    {
        var array = new JsonArray();
        foreach (string value in values)
        {
            array.Add(value);
        }

        return array;
    }

    private static JsonArray FileRecords(IEnumerable<string> files, string baseDirectory)
    {
        var records = new JsonArray();
        foreach (string path in files)
        {
            var info = new FileInfo(path);
            records.Add(new JsonObject
            {
                ["path"] = RelativeTo(path, baseDirectory),
                ["size"] = info.Length,
                ["modifiedUnixMs"] = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            });
        }

        return records;
    }

    private static JsonArray CopyLimited(IEnumerable<string> files, string destination, string baseDirectory)
    {
        Directory.CreateDirectory(destination);
        var copied = new JsonArray();
        int index = 1;
        foreach (string source in files)
        {
            string target = Path.Combine(destination, $"{index:000}-{Path.GetFileName(source)}");
            File.Copy(source, target, overwrite: true);
            var record = new JsonObject
            {
                ["path"] = RelativeTo(source, baseDirectory),
                ["size"] = new FileInfo(source).Length,
                ["modifiedUnixMs"] = new DateTimeOffset(File.GetLastWriteTimeUtc(source)).ToUnixTimeMilliseconds(),
                ["copiedTo"] = target,
            };
            copied.Add(record);
            index++;
        }

        return copied;
    }

    private static List<string> RecentFiles(string directory, string[] patterns, int limit)
    {
        if (!Directory.Exists(directory))
        {
            return new List<string>();
        }

        return patterns
            .SelectMany(pattern => Directory.GetFiles(directory, pattern, SearchOption.TopDirectoryOnly))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(limit)
            .ToList();
    }

    private static string SafeSlug(string value)
    {
        string slug = Regex.Replace(value.Trim(), @"[^A-Za-z0-9_.-]+", "-").Trim('-');
        return string.IsNullOrEmpty(slug) ? "failure-bundle" : slug;
    }

    private static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static string RelativeTo(string path, string baseDirectory)
    {
        try
        {
            return Path.GetRelativePath(baseDirectory, path);
        }
        catch
        {
            return path;
        }
    }

    private static DirectoryInfo DefaultRoot()
        => new DirectoryInfo(Shapez2AutomationPaths.ResolveDefaultBridgeRoot());

    private static DirectoryInfo FindRepoRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "README.md")) &&
                Directory.Exists(Path.Combine(directory.FullName, "docs")) &&
                Directory.Exists(Path.Combine(directory.FullName, "src")))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        return new DirectoryInfo(Directory.GetCurrentDirectory());
    }

    private static string RequireValue(List<string> tokens, ref int index, string option)
    {
        if (index + 1 >= tokens.Count)
        {
            throw new CliException($"{option} requires a value", 2);
        }

        index++;
        return tokens[index];
    }

    private static int ParseInt(string value, string option) => AutomationCliAccessor.ParseInt(value, option);
    private static double ParseDouble(string value, string option) => AutomationCliAccessor.ParseDouble(value, option);

    private static int ReadInt(JsonNode? node, string key, int fallback) =>
        node?[key] is JsonValue value && value.TryGetValue<int>(out int result) ? result : fallback;
    private static string ReadString(JsonNode? node, string key, string fallback) =>
        node?[key] is JsonValue value && value.TryGetValue<string>(out string? result) && result != null ? result : fallback;
    private static bool ReadBool(JsonNode? node, string key, bool fallback) =>
        node?[key] is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;

    private static void PrintUsage()
    {
        Console.WriteLine(
            "usage: shapez2-automation [--root PATH] [--timeout SECONDS] [--strict-exit-code] <command> [options]\n" +
            "Use COMMAND --help for accepted options. Strict exit codes: 3 rejected, 4 pending, 5 unknown completion.\n\n" +
            "Common commands:\n" +
            "  version | launch-status | next-step | doctor | capabilities | failure-bundle | screen-hit-probe\n" +
            "  status | runtime-conditions-snapshot [--policy focused|visible-unfocused|unrestricted] | menu-status | list-islands | island-origin-lookup | place-fixture-island | smoke | capture-screenshot\n" +
            "  island-batch-snapshot --island-ids IDS [--coordinate-space global|island-local]\n" +
            "  delete-islands --island-ids IDS --dry-run\n" +
            "  delete-islands --island-ids IDS --plan-token TOKEN --expected-count N --expected-fingerprint HASH --expected-bridge-instance-id INSTANCE --expected-savegame-uuid UUID --allow-write --confirm-delete [--wait-complete]\n" +
            "  island-operation-status --plan-token TOKEN\n" +
            "  create-fixture-batch --file FILE [--dry-run | --allow-write --confirm-create] [--wait-ready]\n" +
            "  fixture-batch-status --operation-id TOKEN\n" +
            "  ui-buttons [--filter PATH] [--include-inactive] [--limit N]\n" +
            "  ui-button-status | click-ui-button (--button-path PATH [--expected-instance-id ID] | --text TEXT) [--allow-write]\n" +
            "  building-runtime-snapshot (--definition-filter TEXT | --island-id ID) [--limit N]\n" +
            "  building-configuration --building-id ID\n" +
            "  building-acceptance-scope --action begin|end [--island-ids IDS | --token TOKEN] --allow-write --confirm-probe\n" +
            "  generator-quota-probe --item-building-id ID --second-item-building-id ID --fluid-building-id ID --allow-write --confirm-probe\n" +
            "  Fixture-scoped building commands accept --acceptance-token TOKEN.\n" +
            "  generator-quota --building-id ID --action set|status|clear [--quantity N --unit items|liters|fluid-units] [--dry-run | --allow-write]\n" +
            "  edit-building --action add|move|rotate|replace|delete [--building-id ID --expected-edit-token TOKEN] [--island-id ID --definition NAME --x X --y Y --z Z --rotation 0..3] [--dry-run | --allow-write --confirm-edit]\n" +
            "  set-building-configuration --building-id ID --property NAME --value TEXT --expected-value TEXT [--dry-run | --allow-write]\n" +
            "  viewport-snapshot | focus-position --x WORLD_X --y WORLD_Y | focus-chunk --x CHUNK_X --y CHUNK_Y\n" +
            "  player-action-history-snapshot\n" +
            "  graphics-settings-snapshot | graphics-settings-minimal --token TOKEN --allow-write\n" +
            "  graphics-settings-set --token TOKEN --option ID --value VALUE --allow-write\n" +
            "  graphics-settings-restore --token TOKEN --allow-write\n" +
            "  placement-observation-start --allow-write | placement-observation-read | placement-observation-stop --allow-write\n" +
            "  copy-selection --allow-write | paste-selection --token TOKEN --allow-write\n" +
            "  confirm-blueprint-placement-at-coordinate --x X --y Y --allow-write\n" +
            "  place-fixture-island ... [--building-resource-item INDEX:SHAPE_HASH]\n" +
            "  delete-building-action --id ID --allow-write --confirm-delete-building\n" +
            "Smoke modes:\n" +
            "  smoke\n" +
            "  mods-list | mods-snapshot --file ABS_PATH | mods-restore --file ABS_PATH --allow-write | mods-enable|mods-disable --mod ID_OR_NAME --allow-write  (offline; game must be closed to write; add --data-dir PATH, --workshop-dir PATH)\n" +
            "  mods-locate-state --action capture|compare --file ABS_PATH  (read-only diagnostic for Workshop enable state)\n" +
            "  smoke --allow-write --include-fixture");
        Console.WriteLine("\nWorkflows (use <command> --help):\n" + string.Join("\n", WorkflowOptions.Keys.OrderBy(name => name, StringComparer.Ordinal).Select(name => "  " + name)));
    }
}

internal sealed class BridgeRequest
{
    public BridgeRequest(string op, params (string Key, object? Value)[] values)
    {
        Op = op;
        Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, object? value) in values)
        {
            if (value != null)
            {
                Values[key] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }
    }

    public string Op { get; }
    public Dictionary<string, string> Values { get; }
}

internal sealed class OptionBag
{
    private readonly Dictionary<string, List<string>> values = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> KnownOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "service-id", "expected-service-instance-id", "confirm-action",
        "acceptance-token", "action", "allow-write", "angle", "building", "building-id", "building-ids", "building-resource-item", "button-path", "category", "completion-timeout-ms", "confirm-cleanup", "confirm-create", "confirm-delete", "confirm-delete-building", "confirm-edit", "confirm-research-fixture", "confirm-probe", "coordinate-space", "definition", "definition-filter", "disable", "dry-run", "duration-ms", "enable", "exclude-internal-fluid-ports", "expected-bridge-instance-id", "expected-count", "expected-edit-token", "expected-fingerprint", "expected-instance-id", "expected-savegame-uuid", "expected-value", "file", "filter", "fluid-building-id", "id", "ids", "include-fixture", "include-inactive", "include-internal-fluid-ports", "include-nonselectable", "island-id", "island-ids", "item-building-id", "label", "labels", "level", "limit", "max-age-hours", "max-events", "max-labels", "name", "native-zoom", "observe-only", "offset", "operation-id", "option", "origins", "output-dir", "path", "plan-token", "platform-definition", "property", "quantity", "required-complete-windows", "research-id", "rotation", "rotation-degrees", "scope", "second-item-building-id", "stability", "summary", "super-size", "text", "token", "unit", "value", "view-preset", "wait-complete", "wait-ready", "x", "y", "z", "zoom", "strict-exit-code",
        "run-dir", "launch", "launch-mode", "handoff", "code", "confirm-place", "interval-ms", "kind", "launch-timeout", "value-json", "expected-value-json", "policy", "probe", "skip-main-menu"
    };
    private static readonly HashSet<string> FlagOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "confirm-action",
        "allow-write", "confirm-cleanup", "confirm-create", "confirm-delete", "confirm-delete-building", "confirm-edit", "confirm-research-fixture", "confirm-probe", "disable", "dry-run", "enable", "exclude-internal-fluid-ports", "include-fixture", "include-inactive", "include-internal-fluid-ports", "include-nonselectable", "observe-only", "summary", "wait-complete", "wait-ready", "strict-exit-code", "launch", "handoff", "confirm-place", "skip-main-menu"
    };

    public static OptionBag Parse(IEnumerable<string> tokens)
    {
        var bag = new OptionBag();
        string? currentOption = null;
        foreach (string token in tokens)
        {
            if (token.StartsWith("--", StringComparison.Ordinal) && currentOption != "game-arg")
            {
                if (currentOption != null)
                    throw new CliException($"--{currentOption} requires a value", 2);
                currentOption = token[2..];
                if (!KnownOptions.Contains(currentOption) && !AutomationCliWorkflowOptionCatalog.Contains(currentOption))
                    throw new CliException($"Unknown option: --{currentOption}", 2);
                bag.values.TryAdd(currentOption, new List<string>());
                if (FlagOptions.Contains(currentOption)) currentOption = null;
                continue;
            }

            if (currentOption == null)
            {
                throw new CliException($"Unexpected positional argument: {token}", 2);
            }

            bag.values[currentOption].Add(token);
            currentOption = null;
        }

        if (currentOption != null) throw new CliException($"--{currentOption} requires a value", 2);
        return bag;
    }

    public bool Has(string name) => values.ContainsKey(name);
    public IEnumerable<string> Names => values.Keys;

    public string RequireString(string name)
    {
        if (!values.TryGetValue(name, out List<string>? entries) || entries.Count == 0)
        {
            throw new CliException($"--{name} is required", 2);
        }

        return entries[^1];
    }

    public int RequireInt(string name) => AutomationCliAccessor.ParseInt(RequireString(name), $"--{name}");
    public double RequireDouble(string name) => AutomationCliAccessor.ParseDouble(RequireString(name), $"--{name}");

    public string GetString(string name, string fallback)
        => values.TryGetValue(name, out List<string>? entries) && entries.Count > 0 ? entries[^1] : fallback;

    public int GetInt(string name, int fallback)
        => values.TryGetValue(name, out List<string>? entries) && entries.Count > 0
            ? AutomationCliAccessor.ParseInt(entries[^1], $"--{name}")
            : fallback;

    public int? GetNullableInt(string name)
        => values.TryGetValue(name, out List<string>? entries) && entries.Count > 0
            ? AutomationCliAccessor.ParseInt(entries[^1], $"--{name}")
            : null;

    public uint? GetNullableUInt(string name)
    {
        if (!values.TryGetValue(name, out List<string>? entries) || entries.Count == 0)
        {
            return null;
        }

        if (!uint.TryParse(entries[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint value))
        {
            throw new CliException($"--{name} must be an unsigned integer", 2);
        }

        return value;
    }

    public double GetDouble(string name, double fallback)
        => values.TryGetValue(name, out List<string>? entries) && entries.Count > 0
            ? AutomationCliAccessor.ParseDouble(entries[^1], $"--{name}")
            : fallback;

    public double? GetNullableDouble(string name)
        => values.TryGetValue(name, out List<string>? entries) && entries.Count > 0
            ? AutomationCliAccessor.ParseDouble(entries[^1], $"--{name}")
            : null;

    public IReadOnlyList<string> GetValues(string name)
        => values.TryGetValue(name, out List<string>? entries) ? entries : Array.Empty<string>();
}

internal static class AutomationCliWorkflowOptionCatalog
{
    public static bool Contains(string option) =>
        AutomationCli.WorkflowOptions.Values.Concat(AutomationCli.ModsOptions.Values).Any(names => names.Contains(option, StringComparer.OrdinalIgnoreCase));
}

internal static class AutomationCliAccessor
{
    public static int ParseInt(string value, string option)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : throw new CliException($"{option} must be an integer", 2);
    }

    public static double ParseDouble(string value, string option)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            ? parsed
            : throw new CliException($"{option} must be a number", 2);
    }
}

internal sealed class CliException : Exception
{
    public CliException(string message, int exitCode = 1)
        : base(message)
    {
        ExitCode = exitCode;
    }

    public int ExitCode { get; }
}
