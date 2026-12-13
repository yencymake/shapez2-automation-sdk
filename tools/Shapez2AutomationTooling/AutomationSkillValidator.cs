using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class AutomationSkillValidator
{
    internal static int Backup(string source, string output)
    {
        source = Path.GetFullPath(source); output = Path.GetFullPath(output);
        if (Directory.Exists(output)) throw new ArgumentException("fresh skill backup directory required");
        Directory.CreateDirectory(output);
        var files = new Dictionary<string, string>();
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories)) {
            string relative = Path.GetRelativePath(source, file), target = Path.Combine(output, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target);
            files.Add(relative, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(target))).ToLowerInvariant());
        }
        File.WriteAllText(Path.Combine(output, "backup-manifest.json"), JsonSerializer.Serialize(new { source, owner_pid = Environment.ProcessId, files }));
        Console.WriteLine("Skill backup: " + files.Count + " files; " + output); return 0;
    }

    internal static int Verify(string directory)
    {
        directory = Path.GetFullPath(directory);
        string text = File.ReadAllText(Path.Combine(directory, "SKILL.md")).Replace("\r\n", "\n");
        Match frontmatter = Regex.Match(text, @"\A---\n(?<body>.*?)\n---(?:\n|$)", RegexOptions.Singleline);
        if (!frontmatter.Success) throw new InvalidDataException("skill YAML frontmatter missing");
        var fields = new Dictionary<string, string>();
        foreach (Match field in Regex.Matches(frontmatter.Groups["body"].Value, @"^(?<key>[a-z][a-z-]*):(?<value>.*)$", RegexOptions.Multiline))
            if (!fields.TryAdd(field.Groups["key"].Value, field.Groups["value"].Value.Trim().Trim('"', '\''))) throw new InvalidDataException("duplicate frontmatter key");
        foreach (string key in fields.Keys)
            if (!new[] { "name", "description", "license", "allowed-tools", "metadata" }.Contains(key)) throw new InvalidDataException("unsupported skill frontmatter key: " + key);
        if (!fields.TryGetValue("name", out string? name) || name.Length > 64 || !Regex.IsMatch(name, @"^[a-z0-9]+(?:-[a-z0-9]+)*$")) throw new InvalidDataException("skill name invalid");
        if (!fields.TryGetValue("description", out string? description) || string.IsNullOrWhiteSpace(description) || description.Length > 1024 || description.IndexOfAny(['<', '>']) >= 0)
            throw new InvalidDataException("skill description invalid");
        int links = 0;
        foreach (string file in Directory.GetFiles(directory, "*.md", SearchOption.AllDirectories)) {
            string body = File.ReadAllText(file);
            if (body.Contains("[TODO", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("unfinished skill scaffold: " + file);
            foreach (Match link in Regex.Matches(body, @"\[[^\]]*\]\((?<target>[^)]+)\)")) {
                string target = link.Groups["target"].Value.Trim('<', '>');
                if (target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith('#')) continue;
                target = target.Split('#')[0];
                string resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target));
                if (!File.Exists(resolved) && !Directory.Exists(resolved)) throw new FileNotFoundException("skill reference unresolved", resolved);
                links++;
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, skill = name, localReferences = links, validation = "frontmatter, identity, scaffold and local reference integrity; C# only" }));
        return 0;
    }
}
