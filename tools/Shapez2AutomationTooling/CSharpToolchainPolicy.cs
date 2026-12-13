#nullable enable
using System.Text.RegularExpressions;
using System.Security.Cryptography;

// Shared source: each repository checks its own active tree, never its consumer.
internal static class CSharpToolchainPolicy
{
    static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase) { ".git", ".vs", "archive", "artifacts", "bin", "obj" };
    static readonly HashSet<string> Inputs = new(StringComparer.OrdinalIgnoreCase) { ".cs", ".csproj", ".props", ".targets", ".json", ".ps1", ".cmd", ".bat", ".sh", ".yml", ".yaml" };
    static readonly Regex Interpreter = new(@"(?i)(?:[""'](?:python(?:3|w)?(?:\.exe)?|py(?:\.exe)?|pypy(?:3)?(?:\.exe)?|pip(?:3)?(?:\.exe)?)[""']|\bpython(?:3|\.exe)?\s+[^\r\n]|\b[^\s""']+\.py(?:[""'\s]|$))",RegexOptions.CultureInvariant);
    static bool ForbiddenFile(string path) => Path.GetExtension(path).Equals(".py",StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".pyw",StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".pyc",StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".pyo",StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).Equals("Pipfile",StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).Equals("poetry.lock",StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).Equals("uv.lock",StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).Equals("pyproject.toml",StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).StartsWith("requirements",StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path)==".txt";
    static IEnumerable<string> Files(string directory)
    {
        foreach(string file in Directory.EnumerateFiles(directory)) yield return file;
        foreach(string child in Directory.EnumerateDirectories(directory)) if(!Excluded.Contains(Path.GetFileName(child))) foreach(string file in Files(child)) yield return file;
    }
    // Optional caller-owned, reviewed C# rejection guards. Exact bytes only:
    // changed, missing and unlisted sources remain failures. No extension-wide exclusions.
    internal static int Check(string root,IReadOnlyDictionary<string,string>? reviewedGuardSources=null)
    {
        var failures=new List<string>();
        var foundGuards=new HashSet<string>(StringComparer.Ordinal);
        foreach(string path in Files(root)) {
            string relative=Path.GetRelativePath(root,path);
            string normalized=relative.Replace('\\','/');bool reviewedGuard=false;
            if(reviewedGuardSources!=null&&reviewedGuardSources.TryGetValue(normalized,out string? expected)) {
                foundGuards.Add(normalized);
                reviewedGuard=Path.GetExtension(path)==".cs"&&string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),expected,StringComparison.OrdinalIgnoreCase);
                if(!reviewedGuard)failures.Add(relative+": reviewed rejection-guard source changed");
            }
            if(ForbiddenFile(path)) failures.Add(relative+": active Python input");
            else if(!reviewedGuard&&Inputs.Contains(Path.GetExtension(path)) && normalized!="tools/Shapez2AutomationTooling/CSharpToolchainPolicy.cs") {
                string source=File.ReadAllText(path);
                if(Interpreter.IsMatch(source)) failures.Add(relative+": Python invocation/reference in active tooling");
            }
        }
        if(reviewedGuardSources!=null)foreach(string missing in reviewedGuardSources.Keys.Except(foundGuards))failures.Add(missing+": reviewed rejection-guard source missing");
        if(!ForbiddenFile("new.py") || !ForbiddenFile("pyproject.toml") || !Interpreter.IsMatch("new ProcessStartInfo(\"python\")") || !Interpreter.IsMatch("python automation/probe.py") || Interpreter.IsMatch("pythonRequired = false")) throw new Exception("C# toolchain policy regression");
        if(failures.Count>0) throw new InvalidOperationException("C#-only toolchain boundary failed:\n"+string.Join("\n",failures));
        Console.WriteLine("PASS C#-only active toolchain boundary and negative fixtures");
        return 0;
    }
}
#nullable restore
