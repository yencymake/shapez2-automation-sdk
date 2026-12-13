using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using Newtonsoft.Json;

internal static class NativeSdkAudit
{
    internal sealed record AssemblyFingerprint(
        [property: JsonProperty("name")] string Name,
        [property: JsonProperty("mvid")] Guid Mvid,
        [property: JsonProperty("loadedSha256")] string LoadedSha256,
        [property: JsonProperty("installedSha256")] string InstalledSha256);

    internal static IReadOnlyList<AssemblyFingerprint> ValidateOfflineSdk()
    {
        string root = Environment.GetEnvironmentVariable("SPZ2_PATH");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new InvalidOperationException("SPZ2_PATH required and must point to the installed game's Managed directory");

        var fingerprints = new List<AssemblyFingerprint>();
        foreach (var expected in new[] {
            (Module: typeof(Game.Core.Simulation.Ticks).Module, Mvid: "125e0717-716b-482b-9ca7-9396452f5901", Sha: "436526e2211cbafd0ed1c7dc5345ac0fe49079a14e0d7ceeb5524f945acaffe2"),
            (Module: typeof(RotatorSimulation).Module, Mvid: "5f628619-12c5-4b3f-a02f-bb266ad3bc91", Sha: "c8883c7d0448c3c312c13b5530104f595e63445c6b7c6727e821b2bfb956c823"),
            (Module: typeof(DelayBeltLane).Module, Mvid: "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", Sha: "c93f84ebe219d974b4aa778a73311c5d776ff6d5f90e48337671e0ee480bca07"),
            (Module: typeof(Game.Core.Map.Simulation.Clustering.SimulationGraph).Module, Mvid: "2a27d110-1f87-472c-bf68-6632cdb99e55", Sha: "81bfef0b46c0e24c86f0ebb546f7f4edab6f623f48d5cccab16b7450a4a0194e") })
        {
            string moduleId = expected.Module.ModuleVersionId.ToString("D");
            Require(moduleId == expected.Mvid,
                $"offline SDK module changed; re-audit required: {expected.Module.Name} (expected MVID {expected.Mvid}, loaded {moduleId})");

            string installedPath = Path.Combine(root, expected.Module.Name);
            string installedHash = FileSha256(installedPath);
            Require(installedHash == expected.Sha,
                $"offline installed SDK code changed; re-audit required: {installedPath} (expected SHA-256 {expected.Sha}, found {installedHash})");

            fingerprints.Add(Fingerprint(expected.Module, installedHash));
        }

        return fingerprints;
    }

    internal static void OfflineContractAudit(string path, IReadOnlyList<AssemblyFingerprint> fingerprints)
    {
        string root = Environment.GetEnvironmentVariable("SPZ2_PATH");
        var auditedByName = fingerprints.ToDictionary(fingerprint => fingerprint.Name);
        var modules = new[] { typeof(RotatorSimulation).Module, typeof(DelayBeltLane).Module,
            typeof(Game.Core.Map.Simulation.Clustering.SimulationGraph).Module,typeof(Game.Core.Simulation.Ticks).Module,
            Assembly.Load("Game.Content").ManifestModule }.Distinct().ToArray();
        var types = modules.SelectMany(m => m.Assembly.GetTypes()).Where(t =>
            t == typeof(RotatorSimulation) || t == typeof(DelayBeltLane) || t == typeof(BeltLane) ||
            t.Name.Contains("SplitterSimulation") || t.Name.Contains("Splitter1To2Simulation") || t.Name.Contains("SplittingItemDistributor") ||
            t.Name.Contains("MergerSimulation") || t.Name.Contains("MergingItem") ||
            t.Name.Contains("DistributionBehaviour") || t.Name is "IMergerConfiguration" or "ISplitterConfiguration" ||
            t.Name is "BeltLaneState" or "BeltPathLaneState" or "BeltSlotState" or "DelayBeltLaneState" or "RotatorSimulationState" or "FastBeltPathLane" or "FastBeltPathLaneState" ||
            t.Name is "SingleItemLane" or "BeltPathLane" or "SimulationGraph" or "SimulationCluster" or "Ticks" or "Steps" or "StepRate" or "ProcessingUpdateStrategy" or "IBeltItem" ||
            t.FullName == "Game.Content.BuildingPath.Simulation.ConveyorPathSimulation").Distinct().ToArray();
        var evidence = types.Select(t => new {
            type = t.FullName, module = t.Module.ModuleVersionId, abstractType = t.IsAbstract, baseType = t.BaseType?.FullName,
            effectiveUpdates = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == "Update").Select(m => new { signature = m.ToString(), declaringType = m.DeclaringType?.FullName }).ToArray(),
            interfaces = t.GetInterfaces().Select(i => i.ToString()).ToArray(),
            constructors = t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Select(c => c.ToString()).ToArray(),
            properties = t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(p => p.ToString()).ToArray(),
            fields = t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Select(f => new { name = f.Name, type = f.FieldType.ToString(), readOnly = f.IsInitOnly }).ToArray(),
            methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name.Contains("Update") || m.Name.Contains("Accept") || m.Name.Contains("HandOver") || m.Name.Contains("MaxStep") || m.Name.Contains("MoveItem") || m.Name == "get_NextLane" || m.Name.StartsWith("op_") || m.Name.StartsWith("From"))
                .Select(m => new { method = m.ToString(), token = m.MetadataToken,
                    ilSha256 = m.GetMethodBody() is {} body ? Convert.ToHexString(SHA256.HashData(body.GetILAsByteArray()!)).ToLowerInvariant() : null,
                    references = NativeMethodReferences(m) }).ToArray()
        }).ToArray();
        var result = new {
            schemaVersion = 1, scope = "version-bound code evidence; references are not a control-flow or whole-game equivalence proof",
            modules = modules.Select(m => auditedByName.TryGetValue(m.Name, out var fingerprint)
                ? fingerprint
                : Fingerprint(m, FileSha256(Path.Combine(root, m.Name)))).ToArray(),
            types = evidence
        };
        File.WriteAllText(path, JsonConvert.SerializeObject(result, Formatting.Indented));
        Console.WriteLine($"PASS native contract audit: {modules.Length} modules, {types.Length} types; {path}");
    }

    private static AssemblyFingerprint Fingerprint(Module module, string installedSha256) =>
        new(module.Name, module.ModuleVersionId, FileSha256(module.FullyQualifiedName), installedSha256);

    private static string FileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void Require(bool value,string message) { if(!value) throw new InvalidOperationException(message); }

    private static object[] NativeMethodReferences(MethodInfo method)
    {
        byte[] bytes = method.GetMethodBody()?.GetILAsByteArray();
        if (bytes == null) return Array.Empty<object>();
        var codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
            .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => unchecked((ushort)c.Value));
        var rows = new List<object>();
        int at = 0;
        while (at < bytes.Length)
        {
            int offset = at;
            ushort value = bytes[at++] == 0xfe ? (ushort)(0xfe00 | bytes[at++]) : bytes[offset];
            if (!codes.TryGetValue(value, out var code)) throw new InvalidOperationException("Unknown IL opcode");
            int length = code.OperandType switch {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => checked(4 + 4 * BitConverter.ToInt32(bytes, at)),
                _ => 4
            };
            if (code.OperandType is OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineType or OperandType.InlineTok)
            {
                int token = BitConverter.ToInt32(bytes, at);
                var member = method.Module.ResolveMember(token, method.DeclaringType?.GetGenericArguments(), method.GetGenericArguments());
                rows.Add(new { offset, opcode = code.Name, owner = member?.DeclaringType?.FullName, member = member?.ToString() });
            }
            else if (code.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget)
            {
                int displacement = code.OperandType == OperandType.ShortInlineBrTarget
                    ? (sbyte)bytes[at]
                    : BitConverter.ToInt32(bytes, at);
                rows.Add(new { offset, opcode = code.Name, target = checked(at + length + displacement) });
            }
            else if (code.OperandType == OperandType.InlineSwitch)
            {
                int count = BitConverter.ToInt32(bytes, at);
                int targetsStart = checked(at + 4 + count * 4);
                for (int i = 0; i < count; i++)
                {
                    int displacement = BitConverter.ToInt32(bytes, at + 4 + i * 4);
                    rows.Add(new { offset, opcode = code.Name, target = checked(targetsStart + displacement) });
                }
            }
            at = checked(at + length);
            if (at > bytes.Length) throw new InvalidOperationException("Invalid IL operand extent");
        }
        return rows.ToArray();
    }
}
