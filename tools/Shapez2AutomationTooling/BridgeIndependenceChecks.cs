using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class BridgeIndependenceChecks
{
    internal static void Run(DirectoryInfo root)
    {
        ValidateProjectSourcePaths(root);
        BridgeArtifactProfile.VerifyReferencePolicyNegative();
        ProfileChecks();
        string runtime = File.ReadAllText(Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Modules", "AutomationBridge.MetaAndMenu.cs"));
        foreach (string method in new[] { "BuildStartupStateJson", "BuildMainMenuStateJson", "BuildStateJson" }) {
            string body = Regex.Match(runtime, @"private string " + method + @"\([^\n]*\).*?(?=\n    private |\z)", RegexOptions.Singleline).Value;
            ValidateProfileState(body);
            bool rejected = false;
            try { ValidateProfileState(body.Replace("\"requiredTestSaveName\"", "\"missing\"", StringComparison.Ordinal)); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("runtime state profile metadata regression not detected: " + method);
        }
        VerifyPathBoundaryNegative(root);
    }

    private static void ValidateProjectSourcePaths(DirectoryInfo root)
    {
        string[] projects = new[] { "src", "tools", "tests" }
            .Select(directory => Path.Combine(root.FullName, directory))
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(directory, "*.projitems", SearchOption.AllDirectories)))
            .Where(path => !Path.GetRelativePath(root.FullName, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();

        foreach (string projectPath in projects) {
            XDocument project = XDocument.Load(projectPath);
            foreach (XElement element in project.Descendants()) {
                string? attribute = element.Name.LocalName switch {
                    "ProjectReference" => "Include",
                    "Compile" => "Include",
                    "Import" => "Project",
                    _ => null,
                };
                if (attribute == null) continue;
                string? value = element.Attribute(attribute)?.Value;
                if (string.IsNullOrWhiteSpace(value)) {
                    if (element.Name.LocalName == "Import") throw new InvalidOperationException($"source boundary cannot resolve empty import in {Path.GetRelativePath(root.FullName, projectPath)}");
                    continue;
                }
                foreach (string item in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    ValidateSourcePath(root, projectPath, item, element.Name.LocalName);
            }
        }
    }

    private static void ValidateSourcePath(DirectoryInfo root, string projectPath, string value, string sourceKind)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        string resolvedValue = value.Replace("$(MSBuildThisFileDirectory)", directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (resolvedValue.Contains("$(", StringComparison.Ordinal))
            throw new InvalidOperationException($"source boundary cannot resolve dynamic {sourceKind} path: {Path.GetRelativePath(root.FullName, projectPath)}");
        string resolved = Path.GetFullPath(resolvedValue, directory);
        string rootPath = Path.GetFullPath(root.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string prefix = rootPath + Path.DirectorySeparatorChar;
        if (!resolved.Equals(rootPath, StringComparison.OrdinalIgnoreCase) && !resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"project source path escapes checkout: {Path.GetRelativePath(root.FullName, projectPath)} -> {value}");
    }

    private static void VerifyPathBoundaryNegative(DirectoryInfo root)
    {
        string exampleProject = Path.Combine(root.FullName, "src", "ExampleExtension", "Example.csproj");
        bool rejected = false;
        try { ValidateSourcePath(root, exampleProject, "../../../ExampleExtension/../outside/External.cs", "Compile"); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("source boundary accepted a path escaping the checkout");
    }

    private static void ValidateProfileState(string body)
    {
        if (!body.Contains("\"requiredTestSaveName\", RequiredTestSaveName", StringComparison.Ordinal))
            throw new InvalidOperationException("all runtime states must expose the configured test name");
    }

    private static void ProfileChecks()
    {
        var profile = TestSaveProfile.Parse("Automation Test\r\n");
        if (!profile.Matches("Automation Test") || profile.Matches("automation test") || profile.Matches("Other") || new TestSaveProfile("").Matches(""))
            throw new InvalidOperationException("test profile must fail closed and match exactly");
        foreach (string invalid in new[] { "", "  ", "A\nB", "A\0B" }) {
            bool rejected = false;
            try { TestSaveProfile.Parse(invalid); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("invalid test profile accepted");
        }
    }
}
