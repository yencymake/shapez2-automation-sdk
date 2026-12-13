using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Newtonsoft.Json.Linq;

internal static class FixtureExtensionBoundary
{
    private static readonly string[] QuotaTypes = {
        "NativeGeneratorQuota", "NativeGeneratorQuotaHooks", "NativeGeneratorQuotaContract"
    };

    internal static void VerifyAssemblies(string defaultBridge, string fixtureBridge)
    {
        BridgeArtifactProfile.RequireProduction(defaultBridge);
        bool rejected = false;
        try { BridgeArtifactProfile.RequireProduction(fixtureBridge); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("test-build-not-installable-or-publishable:", StringComparison.Ordinal)) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("fixture bridge passed production installation/package gate");
        HashSet<string> productionTypes = ReadTypeNames(defaultBridge);
        HashSet<string> fixtureTypes = ReadTypeNames(fixtureBridge);
        if (productionTypes.Contains("ForceScheduledAutomationAction") || fixtureTypes.Contains("ForceScheduledAutomationAction"))
            throw new InvalidOperationException("removed forced fixture action was reintroduced");
        foreach (string name in QuotaTypes) {
            if (productionTypes.Contains(name)) throw new InvalidOperationException("default bridge contains fixture quota type: " + name);
            if (!fixtureTypes.Contains(name)) throw new InvalidOperationException("fixture bridge is missing quota type: " + name);
        }
        if (ContainsUtf16(defaultBridge, "Test-build-only behavior extension")) throw new InvalidOperationException("default bridge exposes generator quota capability descriptor");
        if (!ContainsUtf16(fixtureBridge, "Test-build-only behavior extension")) throw new InvalidOperationException("fixture bridge is missing generator quota capability descriptor");
        if (productionTypes.Contains("AutomationBridge+QuotaEntry")) throw new InvalidOperationException("default bridge contains quota entry type");
        Console.WriteLine("PASS fixture extension assembly boundary: quota types absent from default and present in fixture build");
    }

    internal static void VerifyDefaultGate(OfflineBuildingWorld world, string output, string defaultBridge)
    {
        using var host = new NativeBridgeHost(world, Path.Combine(output, "fixture-boundary"), defaultBridge);
        string capabilities = host.SendUnscoped("capabilities", new Dictionary<string, string>()).ToString();
        if (capabilities.Contains("generator_quota", StringComparison.Ordinal) || capabilities.Contains("generator_quota_probe", StringComparison.Ordinal))
            throw new InvalidOperationException("default capabilities expose generator quota handlers: " + capabilities);
        foreach (string operation in new[] { "generator_quota", "generator-quota", "generator_quota_probe", "generator-quota-probe" }) {
            JObject response = host.Send(operation, new Dictionary<string, string>(), expectedSuccess: false);
            string serialized = response.ToString();
            if (!serialized.Contains("test-build-required", StringComparison.Ordinal))
                throw new InvalidOperationException(operation + " did not fail with the test-build-required gate: " + serialized);
        }
        Console.WriteLine("PASS default bridge quota handlers fail closed with test-build-required");
    }

    private static bool ContainsUtf16(string path, string value)
    {
        byte[] contents = File.ReadAllBytes(Path.GetFullPath(path));
        byte[] search = System.Text.Encoding.Unicode.GetBytes(value);
        for (int i = 0; i <= contents.Length - search.Length; i++) {
            int j = 0;
            while (j < search.Length && contents[i + j] == search[j]) j++;
            if (j == search.Length) return true;
        }
        return false;
    }

    private static HashSet<string> ReadTypeNames(string path)
    {
        using FileStream stream = File.OpenRead(Path.GetFullPath(path));
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions) {
            TypeDefinition definition = reader.GetTypeDefinition(handle);
            result.Add(reader.GetString(definition.Name));
        }
        return result;
    }
}
