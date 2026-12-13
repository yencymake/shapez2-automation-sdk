using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;

internal static class NativeQuotaCallSiteAudit
{
    private static readonly Dictionary<ushort, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .GroupBy(c => unchecked((ushort)c.Value)).ToDictionary(g => g.Key, g => g.First());

    internal static int Run(PEReader pe, MetadataReader metadata, string assembly, string output)
    {
        var rows = new List<object>();
        var unsupported = new List<string>();
        string TypeName(EntityHandle handle) => handle.Kind switch {
            HandleKind.TypeDefinition => metadata.GetString(metadata.GetTypeDefinition((TypeDefinitionHandle)handle).Name),
            HandleKind.TypeReference => metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Name),
            _ => handle.Kind.ToString()
        };
        (string Type, string Name) Target(EntityHandle handle) {
            if (handle.Kind == HandleKind.MethodSpecification) return Target(metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method);
            if (handle.Kind == HandleKind.MethodDefinition) { var m = metadata.GetMethodDefinition((MethodDefinitionHandle)handle); return (TypeName(m.GetDeclaringType()), metadata.GetString(m.Name)); }
            if (handle.Kind == HandleKind.MemberReference) { var m = metadata.GetMemberReference((MemberReferenceHandle)handle); return (TypeName(m.Parent), metadata.GetString(m.Name)); }
            return ("", "");
        }
        foreach (var handle in metadata.MethodDefinitions) {
            var method = metadata.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            byte[] il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!;
            for (int cursor = 0; cursor < il.Length;) {
                int offset = cursor; ushort code = il[cursor++];
                if (code == 0xfe) code = (ushort)(0xfe00 | il[cursor++]);
                OpCode opcode = Codes[code];
                int size = opcode.OperandType switch {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => checked(4 + BitConverter.ToInt32(il, cursor) * 4),
                    _ => 4
                };
                if (opcode == OpCodes.Call || opcode == OpCodes.Callvirt) {
                    var target = Target(MetadataTokens.EntityHandle(BitConverter.ToInt32(il, cursor)));
                    if ((target.Type == "FluidProducerSimulation" || target.Type == "IFluidProvider") && target.Name == "CurrentSupply") {
                        rows.Add(new { callerType = TypeName(method.GetDeclaringType()), callerMethod = metadata.GetString(method.Name), ilOffset = offset, opcode = opcode.Name, targetType = target.Type, targetMethod = target.Name });
                        if (target.Type == "FluidProducerSimulation" && TypeName(method.GetDeclaringType()) != "FluidProducerSimulation")
                            unsupported.Add(TypeName(method.GetDeclaringType()) + "." + metadata.GetString(method.Name));
                    }
                }
                cursor += size;
            }
        }
        string path = Path.Combine(output, Path.GetFileNameWithoutExtension(assembly) + ".quota-call-sites.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { assembly = Path.GetFileName(assembly), mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid), callSites = rows, unsupportedConcreteCallers = unsupported }, new JsonSerializerOptions { WriteIndented = true }));
        if (unsupported.Count != 0) throw new InvalidOperationException("unreviewed concrete fluid supply callers can inline before quota hooks: " + string.Join(",", unsupported));
        if (rows.Count > 0) Console.WriteLine(Path.GetFileName(assembly) + ": " + rows.Count + " fluid supply call sites; " + path);
        return rows.Count;
    }
}
