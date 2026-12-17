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
            (Module: typeof(Game.Core.Simulation.Ticks).Module, Mvid: "3d3dfc93-a856-480b-8859-2966c91d00b5", Sha: "20df49d4e1ccd48890a2f713b498d9a14cc9adf758cfb7a1a3e00536bc151263"),
            (Module: typeof(RotatorSimulation).Module, Mvid: "bf489bf4-be05-445d-812a-5dae97f7b832", Sha: "868b24c55ef3d34f73d79cae63657552a52a3e9cd7c0613153f29dcbc107655e"),
            (Module: typeof(DelayBeltLane).Module, Mvid: "620d9886-07b7-4052-af05-21327d681c30", Sha: "2e762081876a5148f61b5547ccbe9bc5d68058183b66fb59a50ebdd01d258b6c"),
            (Module: typeof(Game.Core.Map.Simulation.Clustering.SimulationGraph).Module, Mvid: "00acb5a1-77ee-4e18-b3c9-6e26124e0d89", Sha: "70e755896d444b34fea134ed584f51a6f1b57e1a8730fcbe5e74f479e2104616") })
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
