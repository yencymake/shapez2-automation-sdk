using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>
/// Read-only diagnostic that locates where the game stores Workshop mod enable state: capture the persistent data
/// directory, change the mod state once by hand in the game menu, quit, then compare. JSON files are compared leaf by leaf.
/// </summary>
public static class ModStateProbe
{
    private const int SchemaVersion = 1;
    private const string Kind = "mod-state-capture";
    private const long MaxJsonBytes = 1_048_576;
    private const int MaxLeavesPerFile = 4000;
    private const int MaxReportedLeafChanges = 200;
    private const int MaxValueChars = 160;
    private static readonly string[] ExcludedTopLevelFiles = { "Player.log", "Player-prev.log" };
    private static readonly string[] RecursiveDirectories = { "Local", "Shared" };

    /// <summary>Write a fresh capture file (never overwritten) of top-level data files, <c>Local\</c>, <c>Shared\</c> and the local mod folder names.</summary>
    public static JsonObject Capture(string persistentDataDirectory, string capturePath)
    {
        string path = RequireAbsolute(capturePath, nameof(capturePath));
        if (File.Exists(path) || Directory.Exists(path)) throw new ModOperationException("capture-exists", $"capture file already exists; choose a fresh path: {path}");
        JsonObject capture = Scan(persistentDataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        BridgeAtomicFile.WriteTextAtomic(path, capture.ToJsonString(new() { WriteIndented = true }));
        return new JsonObject { ["capturePath"] = path, ["fileCount"] = capture["files"]!.AsObject().Count };
    }

    /// <summary>Compare the current directory with an earlier capture and report added, removed and changed files plus changed JSON leaves.</summary>
    public static JsonObject Compare(string persistentDataDirectory, string capturePath)
    {
        string path = RequireAbsolute(capturePath, nameof(capturePath));
        if (!File.Exists(path)) throw new FileNotFoundException("mod state capture was not found", path);
        JsonObject before = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException("capture must be a JSON object");
        if (SdkJsonReader.GetInt(before, "schemaVersion") != SchemaVersion || SdkJsonReader.GetString(before, "kind") != Kind || before["files"] is not JsonObject)
            throw new InvalidDataException("file is not a complete mod state capture (schemaVersion 1)");
        if (!GameModLocations.SamePath(SdkJsonReader.GetString(before, "persistentDataDirectory"), persistentDataDirectory))
            throw new ModOperationException("capture-directory-mismatch", "capture was taken for a different persistent data directory");

        JsonObject after = Scan(persistentDataDirectory);
        JsonObject oldFiles = before["files"]!.AsObject(), newFiles = after["files"]!.AsObject();
        var added = new JsonArray();
        var removed = new JsonArray();
        var changed = new JsonArray();
        foreach (KeyValuePair<string, JsonNode?> file in newFiles)
        {
            if (!oldFiles.TryGetPropertyValue(file.Key, out JsonNode? previous)) { added.Add(file.Key); continue; }
            if (SdkJsonReader.GetString(previous!.AsObject(), "sha256") == SdkJsonReader.GetString(file.Value!.AsObject(), "sha256")) continue;
            var entry = new JsonObject { ["path"] = file.Key, ["leafChanges"] = LeafChanges(previous.AsObject(), file.Value.AsObject()) };
            changed.Add(entry);
        }
        foreach (KeyValuePair<string, JsonNode?> file in oldFiles)
            if (!newFiles.ContainsKey(file.Key)) removed.Add(file.Key);

        return new JsonObject
        {
            ["capturePath"] = path,
            ["addedFiles"] = added,
            ["removedFiles"] = removed,
            ["changedFiles"] = changed,
            ["localModFolders"] = new JsonObject { ["before"] = before["directories"]?.DeepClone(), ["after"] = after["directories"]!.DeepClone() },
            ["note"] = "Look for a changed or added file whose leaves mention the toggled mod id; unrelated files (for example eventcache) can change on every run.",
        };
    }

    private static JsonObject Scan(string persistentDataDirectory)
    {
        string root = Path.GetFullPath(persistentDataDirectory);
        if (!Directory.Exists(root)) throw new ModOperationException("data-directory-missing", $"persistent data directory does not exist: {root}");
        var files = new JsonObject();
        foreach (string file in Directory.GetFiles(root).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            if (!ExcludedTopLevelFiles.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)) files[Path.GetFileName(file)] = Describe(file);
        foreach (string directory in RecursiveDirectories)
        {
            string full = Path.Combine(root, directory);
            if (!Directory.Exists(full)) continue;
            foreach (string file in Directory.GetFiles(full, "*", SearchOption.AllDirectories).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                files[Path.GetRelativePath(root, file).Replace('\\', '/')] = Describe(file);
        }

        JsonArray Names(string name) => new(Directory.Exists(Path.Combine(root, name))
            ? Directory.GetDirectories(Path.Combine(root, name)).Select(path => (JsonNode)JsonValue.Create(Path.GetFileName(path))!).OrderBy(node => (string)node!, StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<JsonNode>());

        return new JsonObject
        {
            ["schemaVersion"] = SchemaVersion,
            ["kind"] = Kind,
            ["capturedUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["persistentDataDirectory"] = root,
            ["scope"] = new JsonObject { ["topLevelFiles"] = "all except logs", ["recursiveDirectories"] = ModListResult.StringArray(RecursiveDirectories) },
            ["directories"] = new JsonObject { [GameModLocations.EnabledLocalDirectoryName] = Names(GameModLocations.EnabledLocalDirectoryName), [GameModLocations.DisabledLocalDirectoryName] = Names(GameModLocations.DisabledLocalDirectoryName) },
            ["files"] = files,
        };
    }

    private static JsonObject Describe(string file)
    {
        byte[] bytes;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        var description = new JsonObject { ["length"] = bytes.LongLength, ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && bytes.LongLength <= MaxJsonBytes)
        {
            try
            {
                JsonNode? parsed = GameModCatalog.ParseLenientJson(bytes);
                var leaves = new JsonObject();
                Flatten(parsed, "$", leaves);
                if (leaves.Count <= MaxLeavesPerFile) description["leaves"] = leaves;
            }
            catch (JsonException) { /* not valid JSON: the file hash still reports the change */ }
        }

        return description;
    }

    private static void Flatten(JsonNode? node, string path, JsonObject leaves)
    {
        if (leaves.Count > MaxLeavesPerFile) return;
        switch (node)
        {
            case JsonObject obj:
                foreach (KeyValuePair<string, JsonNode?> property in obj) Flatten(property.Value, $"{path}.{property.Key}", leaves);
                break;
            case JsonArray array:
                for (int index = 0; index < array.Count; index++) Flatten(array[index], $"{path}[{index}]", leaves);
                break;
            default:
                string text = node?.ToJsonString() ?? "null";
                leaves[path] = text.Length > MaxValueChars ? text[..MaxValueChars] + "..." : text;
                break;
        }
    }

    private static JsonArray LeafChanges(JsonObject previous, JsonObject current)
    {
        var changes = new JsonArray();
        if (previous["leaves"] is not JsonObject oldLeaves || current["leaves"] is not JsonObject newLeaves) return changes;
        foreach (string key in oldLeaves.Select(pair => pair.Key).Concat(newLeaves.Select(pair => pair.Key)).Distinct())
        {
            string? was = oldLeaves[key]?.GetValue<string>(), now = newLeaves[key]?.GetValue<string>();
            if (was == now) continue;
            if (changes.Count >= MaxReportedLeafChanges) break;
            changes.Add(new JsonObject { ["path"] = key, ["before"] = was, ["after"] = now });
        }

        return changes;
    }

    private static string RequireAbsolute(string path, string parameter)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new ArgumentException("An absolute file path is required.", parameter);
        return Path.GetFullPath(path);
    }
}
