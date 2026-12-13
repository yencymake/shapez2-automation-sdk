using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

internal static class BridgeArtifactProfile
{
    internal static void RequireProduction(string path)
    {
        ArtifactAudit audit = Inspect(path);
        if (audit.QuotaProfile != "production") throw new InvalidOperationException("test-build-not-installable-or-publishable: " + path);
        if (audit.UnexpectedAssemblyReferences.Length != 0)
            throw new InvalidOperationException("bridge artifact references undeclared assemblies: " + string.Join(",", audit.UnexpectedAssemblyReferences));
    }

    internal static ArtifactAudit Inspect(string path)
    {
        path = Path.GetFullPath(path);
        string projectPath = FindBridgeProject(Environment.CurrentDirectory);
        var declaredReferences = DeclaredReferences(projectPath);
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        string[] references = metadata.AssemblyReferences.Select(handle => {
            AssemblyReference reference = metadata.GetAssemblyReference(handle);
            return $"{metadata.GetString(reference.Name)}, Version={reference.Version}";
        }).OrderBy(value => value, StringComparer.Ordinal).ToArray();
        string[] referenceNames = metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).ToArray();
        string[] unexpected = FindUnexpectedAssemblyReferences(referenceNames, declaredReferences);
        string[] types = metadata.TypeDefinitions.Select(handle => {
            TypeDefinition type = metadata.GetTypeDefinition(handle);
            string ns = metadata.GetString(type.Namespace), name = metadata.GetString(type.Name);
            return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        }).ToArray();
        bool hasQuotaTypes = types.Any(name => name.Contains("NativeGeneratorQuota", StringComparison.Ordinal));
        string quotaProfile = hasQuotaTypes ? "fixture-extension" : "production";
        string sha;
        using (var hashStream = File.OpenRead(path)) sha = Convert.ToHexString(SHA256.HashData(hashStream)).ToLowerInvariant();
        return new ArtifactAudit(path, sha, references, unexpected, quotaProfile);
    }

    internal static void VerifyReferencePolicyNegative()
    {
        string[] result = FindUnexpectedAssemblyReferences(["System.Core", "Declared.Dependency", "Example.Dependency"], ["Declared.Dependency"]);
        if (!result.SequenceEqual(["Example.Dependency"], StringComparer.Ordinal))
            throw new InvalidOperationException("undeclared assembly reference policy negative did not reject an external dependency");
    }

    private static string[] FindUnexpectedAssemblyReferences(IEnumerable<string> actual, IEnumerable<string> declared)
    {
        var known = new HashSet<string>(declared, StringComparer.OrdinalIgnoreCase);
        return actual.Where(name => !IsFrameworkReference(name) && !known.Contains(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsFrameworkReference(string name) => name.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) || name.Equals("System", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || name.Equals("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase) || name.Equals("Microsoft.VisualBasic.Core", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Microsoft.Win32.Primitives", StringComparison.OrdinalIgnoreCase) || name.Equals("Microsoft.Win32.Registry", StringComparison.OrdinalIgnoreCase);

    private static string[] DeclaredReferences(string projectPath)
    {
        XDocument project = XDocument.Load(projectPath);
        return project.Descendants().Where(element => element.Name.LocalName == "Reference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Split(',')[0].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string FindBridgeProject(string start)
    {
        DirectoryInfo? directory = new(Path.GetFullPath(start));
        while (directory != null) {
            string candidate = Path.Combine(directory.FullName, "src", "Shapez2AutomationBridge", "Shapez2AutomationBridge.csproj");
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("bridge source project was not found from the current checkout directory");
    }

    internal static int WriteAudit(string path, string output)
    {
        ArtifactAudit audit = Inspect(path);
        RequireProduction(path);
        var result = new { audit.Candidate, audit.Sha256, audit.AssemblyReferences, audit.UnexpectedAssemblyReferences,
            audit.QuotaProfile, requireProductionPassed = true };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS bridge artifact metadata: SHA256={audit.Sha256}; references={audit.AssemblyReferences.Length}; unexpected={audit.UnexpectedAssemblyReferences.Length}; quota={audit.QuotaProfile}; report={Path.GetFullPath(output)}");
        return 0;
    }

    internal sealed record ArtifactAudit(string Candidate, string Sha256, string[] AssemblyReferences, string[] UnexpectedAssemblyReferences, string QuotaProfile);
}
