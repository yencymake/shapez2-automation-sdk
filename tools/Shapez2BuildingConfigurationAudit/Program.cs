using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

if (args.Length < 2) throw new ArgumentException("SDK_DIRECTORY_OR_ASSEMBLY OUTPUT_DIRECTORY [TYPE_FILTER|--inventory|--verify|--quota-call-sites]");
Directory.CreateDirectory(args[1]);
string filter = args.Length > 2 ? args[2] : "Configuration";
int verified = 0;
int editingVerified = 0;
int quotaCallSites = 0;
int connectorMethodsVerified = 0;
string[] assemblyFiles = File.Exists(args[0]) ? new[] { Path.GetFullPath(args[0]) } :
    Directory.GetFiles(args[0], "*.dll").Where(p => Path.GetFileName(p).StartsWith("Game.") || Path.GetFileName(p) == "SPZGameAssembly.dll" || Path.GetFileName(p) == "Unity.Core.dll" || Path.GetFileName(p) == "Core.dll").ToArray();
foreach (string file in assemblyFiles)
{
    var decompiler = new CSharpDecompiler(file, new DecompilerSettings());
    using var pe = new PEReader(File.OpenRead(file));
    var metadata = pe.GetMetadataReader();
    if (filter == "--quota-call-sites") {
        quotaCallSites += NativeQuotaCallSiteAudit.Run(pe, metadata, file, args[1]);
        continue;
    }
    if (filter == "--verify") {
        foreach (var type in decompiler.TypeSystem.MainModule.TypeDefinitions.Where(t => NativeBuildingEditCompatibility.Methods.Any(c => c.TypeName == t.Name))) {
            foreach (var contract in NativeBuildingEditCompatibility.Methods.Where(c => c.TypeName == type.Name)) {
                if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D") != contract.Module) throw new InvalidOperationException("native building edit module drift");
                var method = type.Methods.Single(m => m.Name == contract.Method && m.Parameters.Count == contract.ParameterCount);
                if (!method.HasBody) throw new InvalidOperationException("native building edit implementation missing");
                editingVerified++;
            }
            if (type.Name == "PlayerActionManager" && type.Fields.Single(f => f.Name == "InteractionMode").Type.Name != "IInteractionMode") throw new InvalidOperationException("native interaction mode field drift");
        }
        var contracts = NativeGeneratorQuotaContract.Methods;
        foreach (var type in decompiler.TypeSystem.MainModule.TypeDefinitions.Where(t => contracts.Any(c => c.Type == t.FullName))) {
            if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D") != NativeGeneratorQuotaContract.SimulationModule) throw new InvalidOperationException("native quota module drift");
            foreach (var contract in contracts.Where(c => c.Type == type.FullName)) {
                var method = type.Methods.Single(m => m.Name == contract.Method && m.Parameters.Count == contract.ParameterCount);
                byte[] il = pe.GetMethodBody(metadata.GetMethodDefinition((MethodDefinitionHandle)method.MetadataToken).RelativeVirtualAddress).GetILBytes()!;
                if (Convert.ToHexString(SHA256.HashData(il)).ToLowerInvariant() != contract.Sha256) throw new InvalidOperationException("native quota IL drift:" + type.FullName + "." + method.Name);
                verified++;
            }
        }
        foreach (NativeConnectorTypeContract contract in NativeConnectorContract.Types.Where(item => item.Assembly == Path.GetFileName(file))) {
            var type = decompiler.TypeSystem.MainModule.TypeDefinitions.SingleOrDefault(item => item.FullName == contract.FullName || item.FullName.StartsWith(contract.FullName + "`", StringComparison.Ordinal));
            if (type == null) continue;
            if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D") != contract.ModuleVersionId) throw new InvalidOperationException("native connector module drift: " + contract.FullName);
            foreach (NativeConnectorMethodContract methodContract in contract.Methods) {
                var method = type.Methods.SingleOrDefault(m => m.Name == methodContract.Name && m.Parameters.Count == methodContract.ParameterCount && m.HasBody);
                if (method == null) throw new InvalidOperationException("native connector method missing: " + contract.FullName + "." + methodContract.Name);
                byte[] il = pe.GetMethodBody(metadata.GetMethodDefinition((MethodDefinitionHandle)method.MetadataToken).RelativeVirtualAddress).GetILBytes()!;
                if (Convert.ToHexString(SHA256.HashData(il)).ToLowerInvariant() != methodContract.IlSha256)
                    throw new InvalidOperationException("native connector IL drift: " + contract.FullName + "." + methodContract.Name);
                connectorMethodsVerified++;
            }
        }
        continue;
    }
    var types = decompiler.TypeSystem.MainModule.TypeDefinitions.Where(t => t.DeclaringTypeDefinition == null &&
        (filter == "--inventory" ? t.Kind == TypeKind.Class && t.GetAllBaseTypes().Any(b => b.Name == "IBuildingConfiguration") :
        System.Text.RegularExpressions.Regex.IsMatch(t.FullName, filter, System.Text.RegularExpressions.RegexOptions.IgnoreCase))).ToArray();
    foreach (var type in types)
    {
        string assemblyOutput = Path.Combine(args[1], Path.GetFileNameWithoutExtension(file));
        Directory.CreateDirectory(assemblyOutput);
        string output = Path.Combine(assemblyOutput, type.FullName.Replace('+', '.') + ".cs.txt");
        File.WriteAllText(output, decompiler.DecompileAsString(type.MetadataToken));
        File.WriteAllText(output + ".identity.json", JsonSerializer.Serialize(new {
            assembly = Path.GetFileName(file), type = type.FullName,
            mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid),
            methods = type.Methods.Where(m => m.HasBody).Select(m => new {
                name = m.Name,
                ilSha256 = Convert.ToHexString(SHA256.HashData(pe.GetMethodBody(metadata.GetMethodDefinition((MethodDefinitionHandle)m.MetadataToken).RelativeVirtualAddress).GetILBytes()!)).ToLowerInvariant()
            })
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(type.FullName);
    }
}
if (filter == "--quota-call-sites") {
    if (quotaCallSites == 0) throw new InvalidOperationException("native fluid supply consumer audit found no call sites");
    Console.WriteLine($"PASS native fluid supply consumer call-site audit: {quotaCallSites}");
}
if (filter == "--verify") {
    int expectedConnectorMethods = NativeConnectorContract.Types.Sum(item => item.Methods.Length);
    if (verified != NativeGeneratorQuotaContract.Methods.Length || editingVerified != NativeBuildingEditCompatibility.Methods.Length || connectorMethodsVerified != expectedConnectorMethods) throw new InvalidOperationException("native building edit/quota/connector audit incomplete");
    File.WriteAllText(Path.Combine(args[1], "quota-native-contract.json"), JsonSerializer.Serialize(new { methods = verified, editingMethods = editingVerified, connectorMethods = connectorMethodsVerified, module = NativeGeneratorQuotaContract.SimulationModule, layer = "offline-native-IL", hooksExecuted = false }));
    Console.WriteLine($"PASS original native generator/building-edit/connector contract: {verified} quota, {editingVerified} editing, {connectorMethodsVerified} connector methods");
}
