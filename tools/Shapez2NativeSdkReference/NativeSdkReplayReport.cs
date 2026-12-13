using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

internal static class NativeSdkReplayReport
{
    internal static JObject Run(string specPath, IReadOnlyList<NativeSdkAudit.AssemblyFingerprint> auditedAssemblies,
        Func<JObject, JObject> replay)
    {
        byte[] specBytes = File.ReadAllBytes(specPath);
        using var reader = new StreamReader(new MemoryStream(specBytes));
        JObject result = replay(JObject.Parse(reader.ReadToEnd()));
        result["provenance"] = new JObject
        {
            ["specSha256"] = Convert.ToHexStringLower(SHA256.HashData(specBytes)),
            ["auditedAssemblies"] = JArray.FromObject(auditedAssemblies),
        };
        return result;
    }
}
