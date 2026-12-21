// <copyright file="DesktopInteropEmitter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PacketGenerator;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// Deterministically emits the 16 desktop <c>ClientLibrary</c> NativeAOT C# / C++ interop files and C++ wire-size map
/// (<c>SPEC.md</c> section 2.4) with zero XSLT dependencies.
/// </summary>
public static class DesktopInteropEmitter
{
    private static readonly string[] DesktopGroups = { "ClientToServer", "ChatServer", "ConnectServer" };
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Renders all 16 desktop client interop files in memory, keyed by file name.
    /// </summary>
    /// <param name="bundle">The validated packet specification bundle.</param>
    /// <returns>Ordered dictionary of generated file names to source contents.</returns>
    public static IReadOnlyDictionary<string, string> RenderAllFiles(ProtocolBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["PacketFunctions_CommonEnums.h"] = RenderCppEnumsHeader("PACKET_FUNCTIONS_COMMON_ENUMS_H", bundle.CommonEnums, packetScopedPrefix: false),
        };

        foreach (var groupName in DesktopGroups)
        {
            var shards = bundle.Groups[groupName];
            var groupNs = bundle.Manifest.Groups[groupName].CSharpNamespace;
            var groupPackets = shards.SelectMany(s => s.Packets).Where(p => p.DesktopBinding == "generated").ToList();

            var allGroupEnums = new List<(string? PacketPrefix, EnumBlueprint Spec)>();
            foreach (var ge in shards.SelectMany(s => s.Enums))
            {
                allGroupEnums.Add((null, ge));
            }

            foreach (var pkt in shards.SelectMany(s => s.Packets))
            {
                if (pkt.Enums is not null)
                {
                    foreach (var le in pkt.Enums)
                    {
                        allGroupEnums.Add((pkt.ContractName, le));
                    }
                }
            }

            var guardBase = ToMacroGuard(groupName);
            files[$"ConnectionManager.{groupName}Functions.cs"] = RenderCSharpFunctions(groupName, groupNs, groupPackets);
            files[$"PacketFunctions_{groupName}_Enums.h"] = RenderCppGroupEnumsHeader($"PACKET_FUNCTIONS_{guardBase}_ENUMS_H", allGroupEnums);
            files[$"PacketBindings_{groupName}.h"] = RenderCppBindingsHeader($"PACKET_BINDINGS_{guardBase}_H", groupName, groupPackets);
            files[$"PacketFunctions_{groupName}.h"] = RenderCppFunctionsHeader($"PACKET_FUNCTIONS_{guardBase}_H", groupName, groupPackets);
            files[$"PacketFunctions_{groupName}.cpp"] = RenderCppFunctionsSource(groupName, groupPackets);
        }

        return files;
    }

    /// <summary>
    /// Extracts fixed wire sizes (<c>contractName -&gt; fixedLength</c>) for all fixed-size <c>ServerToClient</c> catalog packets
    /// (<c>SPEC.md</c> section 2.4.5).
    /// </summary>
    /// <param name="bundle">The validated packet specification bundle.</param>
    /// <returns>Ordered dictionary mapping S2C contract name to fixed wire byte count.</returns>
    public static IReadOnlyDictionary<string, int> ExtractServerToClientFixedSizes(ProtocolBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var map = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pkt in bundle.Groups["ServerToClient"].SelectMany(s => s.Packets))
        {
            if (pkt.Source == "catalog" && pkt.FixedLength is int fixedLen)
            {
                map[pkt.ContractName] = fixedLen;
            }
        }

        return map;
    }

    /// <summary>
    /// Writes all 16 desktop interop files to <paramref name="outputDirectory"/>.
    /// </summary>
    /// <param name="bundle">The validated packet specification bundle.</param>
    /// <param name="outputDirectory">Target output directory.</param>
    public static void EmitToDirectory(ProtocolBundle bundle, string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        foreach (var (fileName, content) in RenderAllFiles(bundle))
        {
            File.WriteAllText(Path.Combine(outputDirectory, fileName), content, Utf8NoBom);
        }
    }

    /// <summary>
    /// Orders fields per mandatory ABI invariant (<c>SPEC.md</c> section 2.4.3):
    /// fields without <c>defaultValue</c> precede fields with <c>defaultValue</c>, preserving declaration order in each bucket.
    /// </summary>
    internal static IReadOnlyList<WireFieldSpec> OrderFieldsForAbi(IReadOnlyList<WireFieldSpec> fields)
    {
        var required = fields.Where(f => f.DefaultValue is null);
        var optional = fields.Where(f => f.DefaultValue is not null);
        return required.Concat(optional).ToList();
    }

    private static string RenderCSharpFunctions(string groupName, string groupNs, IReadOnlyList<PacketBlueprint> packets)
    {
        var fileName = $"ConnectionManager.{groupName}Functions.cs";
        var sb = new StringBuilder(16 * 1024);
        sb.Append("// <copyright file=\"").Append(fileName).Append("\" company=\"HNMO\">\n");
        sb.Append("// Licensed under the MIT License. See LICENSE file in the project root for full license information.\n");
        sb.Append("// </copyright>\n");
        sb.Append("// <auto-generated />\n\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("namespace HNMO.Client.Library;\n\n");
        sb.Append("using System;\n");
        sb.Append("using System.Diagnostics;\n");
        sb.Append("using System.Runtime.InteropServices;\n");
        sb.Append("using System.Text;\n");
        sb.Append("using HNMO.Network;\n");
        sb.Append("using HNMO.Network.Packets;\n");
        sb.Append("using ").Append(groupNs).Append(";\n\n");

        sb.Append("/// <summary>Generated NativeAOT outbound packet entry points for <c>").Append(groupName).Append("</c>.</summary>\n");
        sb.Append("public unsafe partial class ConnectionManager\n");
        sb.Append("{\n");

        for (int i = 0; i < packets.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            var pkt = packets[i];
            var localEnums = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            var orderedFields = OrderFieldsForAbi(pkt.Fields);

            sb.Append("    /// <summary>Stages and sends <see cref=\"").Append(pkt.ContractName).Append("\"/> on connection <paramref name=\"handle\"/>.</summary>\n");
            sb.Append("    [UnmanagedCallersOnly(EntryPoint = \"Send").Append(pkt.ContractName).Append("\")]\n");
            sb.Append("    public static void Send").Append(pkt.ContractName).Append("(int handle");
            foreach (var field in orderedFields)
            {
                AppendCSharpInteropParam(sb, field, pkt.ContractName, localEnums);
            }

            sb.Append(")\n");
            sb.Append("    {\n");
            sb.Append("        if (!Connections.TryGetValue(handle, out var connection))\n");
            sb.Append("        {\n");
            sb.Append("            return;\n");
            sb.Append("        }\n\n");
            sb.Append("        try\n");
            sb.Append("        {\n");

            // Pre-convert IntPtr wide strings outside the span lambda
            foreach (var field in pkt.Fields)
            {
                if (field.Type == "string")
                {
                    var pName = IdentifierFormatting.ToCSharpParamName(field.Name);
                    var strVar = IdentifierFormatting.ToCamelCase(field.Name) + "Text";
                    sb.Append("            var ").Append(strVar).Append(" = NativeInterop.PtrToWideString(").Append(pName).Append(") ?? string.Empty;\n");
                }
            }

            sb.Append("            connection.CreateAndSend(pipeWriter =>\n");
            sb.Append("            {\n");

            var refType = pkt.ContractName + "Ref";
            if (pkt.FixedLength is not null)
            {
                sb.Append("                var length = ").Append(refType).Append(".Length;\n");
            }
            else
            {
                var lastField = pkt.Fields[^1];
                if (lastField.Type == "string")
                {
                    var strVar = IdentifierFormatting.ToCamelCase(lastField.Name) + "Text";
                    sb.Append("                var length = ").Append(refType).Append(".GetRequiredSize(").Append(strVar).Append(");\n");
                }
                else
                {
                    var lenParam = IdentifierFormatting.ToCamelCase(lastField.Name) + "ByteLength";
                    sb.Append("                var length = ").Append(refType).Append(".GetRequiredSize((int)").Append(lenParam).Append(");\n");
                }
            }

            sb.Append("                var packet = new ").Append(refType).Append("(pipeWriter.GetSpan(length)[..length]);\n");

            foreach (var field in pkt.Fields)
            {
                var pName = IdentifierFormatting.ToCSharpParamName(field.Name);
                switch (field.Type)
                {
                    case "bool":
                        sb.Append("                packet.").Append(field.Name).Append(" = ").Append(pName).Append(" != 0;\n");
                        break;
                    case "string":
                    {
                        var strVar = IdentifierFormatting.ToCamelCase(field.Name) + "Text";
                        sb.Append("                packet.").Append(field.Name).Append(" = ").Append(strVar).Append(";\n");
                        break;
                    }

                    case "bytes":
                    {
                        var lenParam = IdentifierFormatting.ToCamelCase(field.Name) + "ByteLength";
                        sb.Append("                if (").Append(pName).Append(" != null && ").Append(lenParam).Append(" > 0)\n");
                        sb.Append("                {\n");
                        sb.Append("                    var copyCount = Math.Min((int)").Append(lenParam).Append(", packet.").Append(field.Name).Append(".Length);\n");
                        sb.Append("                    new ReadOnlySpan<byte>(").Append(pName).Append(", copyCount).CopyTo(packet.").Append(field.Name).Append(");\n");
                        sb.Append("                }\n");
                        break;
                    }

                    default:
                        sb.Append("                packet.").Append(field.Name).Append(" = ").Append(pName).Append(";\n");
                        break;
                }
            }

            sb.Append("                return length;\n");
            sb.Append("            });\n");
            sb.Append("        }\n");
            sb.Append("        catch (Exception ex)\n");
            sb.Append("        {\n");
            sb.Append("            Debug.WriteLine(ex);\n");
            sb.Append("            ManagedLog.Write(ManagedLog.Level.Error, $\"NET: Send failed, handle={handle}: {ex}\");\n");
            sb.Append("        }\n");
            sb.Append("    }\n");
        }

        sb.Append("}\n");
        return sb.ToString();
    }

    private static void AppendCSharpInteropParam(StringBuilder sb, WireFieldSpec field, string packetName, IReadOnlySet<string> localEnums)
    {
        var paramName = IdentifierFormatting.ToCSharpParamName(field.Name);
        if (field.Type == "bytes")
        {
            var lenParam = IdentifierFormatting.ToCamelCase(field.Name) + "ByteLength";
            sb.Append(", byte* ").Append(paramName).Append(", uint ").Append(lenParam);
            return;
        }

        var csType = field.Type switch
        {
            "bool" or "u8" => "byte",
            "u16" => "ushort",
            "u32" => "uint",
            "u64" => "ulong",
            "f32" => "float",
            "f64" => "double",
            "string" => "IntPtr",
            "enum" => ResolveCSharpInteropEnumType(field.EnumRef!, packetName, localEnums),
            _ => throw new InvalidOperationException($"Unsupported desktop interop field type '{field.Type}'."),
        };

        sb.Append(", ").Append(csType).Append(' ').Append(paramName);
    }

    private static string ResolveCSharpInteropEnumType(string enumRef, string packetName, IReadOnlySet<string> localEnums)
    {
        if (enumRef.Contains('.', StringComparison.Ordinal))
        {
            return $"HNMO.Network.Packets.{enumRef}";
        }

        return localEnums.Contains(enumRef) ? $"{packetName}.{enumRef}" : enumRef;
    }

    private static string RenderCppEnumsHeader(string guardName, IReadOnlyList<EnumBlueprint> enums, bool packetScopedPrefix)
    {
        var sb = new StringBuilder(4096);
        sb.Append("#ifndef ").Append(guardName).Append('\n');
        sb.Append("#define ").Append(guardName).Append("\n\n");
        sb.Append("#include <cstdint>\n\n");

        foreach (var e in enums)
        {
            var cppName = packetScopedPrefix && e.Scope != "group" && e.Scope != "CommonEnums"
                ? $"{e.Scope}_{e.Name}"
                : e.Name;
            AppendCppEnumClass(sb, cppName, e.Values);
            sb.Append('\n');
        }

        sb.Append("#endif // ").Append(guardName).Append('\n');
        return sb.ToString();
    }

    private static string RenderCppGroupEnumsHeader(string guardName, IReadOnlyList<(string? PacketPrefix, EnumBlueprint Spec)> enums)
    {
        var sb = new StringBuilder(4096);
        sb.Append("#ifndef ").Append(guardName).Append('\n');
        sb.Append("#define ").Append(guardName).Append("\n\n");
        sb.Append("#include <cstdint>\n");
        sb.Append("#include \"PacketFunctions_CommonEnums.h\"\n\n");

        var duplicateShortNames = enums
            .GroupBy(x => x.Spec.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (pktPrefix, spec) in enums)
        {
            var cppName = pktPrefix is not null && duplicateShortNames.Contains(spec.Name)
                ? $"{pktPrefix}_{spec.Name}"
                : spec.Name;
            AppendCppEnumClass(sb, cppName, spec.Values);
            sb.Append('\n');
        }

        sb.Append("#endif // ").Append(guardName).Append('\n');
        return sb.ToString();
    }

    private static void AppendCppEnumClass(StringBuilder sb, string cppName, IReadOnlyList<EnumEntrySpec> values)
    {
        sb.Append("enum class ").Append(cppName).Append(" : uint32_t\n");
        sb.Append("{\n");
        foreach (var entry in values)
        {
            sb.Append("    ").Append(entry.Name).Append(" = ").Append(entry.Value.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        }

        sb.Append("};\n");
    }

    private static string RenderCppBindingsHeader(string guardName, string groupName, IReadOnlyList<PacketBlueprint> packets)
    {
        var duplicateEnumNames = FindDuplicateLocalEnumNames(packets);
        var sb = new StringBuilder(8192);
        sb.Append("#ifndef ").Append(guardName).Append('\n');
        sb.Append("#define ").Append(guardName).Append("\n\n");
        sb.Append("#include <cstdint>\n");
        sb.Append("#include \"PacketFunctions_CommonEnums.h\"\n");
        sb.Append("#include \"PacketFunctions_").Append(groupName).Append("_Enums.h\"\n\n");

        foreach (var pkt in packets)
        {
            var localEnums = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            var ordered = OrderFieldsForAbi(pkt.Fields);

            sb.Append("typedef void(CORECLR_DELEGATE_CALLTYPE* Send").Append(pkt.ContractName).Append(")(int32_t");
            foreach (var field in ordered)
            {
                AppendCppParamDeclaration(sb, field, pkt.ContractName, localEnums, duplicateEnumNames, includeNames: false);
            }

            sb.Append(");\n");
        }

        sb.Append("\n#endif // ").Append(guardName).Append('\n');
        return sb.ToString();
    }

    private static string RenderCppFunctionsHeader(string guardName, string groupName, IReadOnlyList<PacketBlueprint> packets)
    {
        var duplicateEnumNames = FindDuplicateLocalEnumNames(packets);
        var sb = new StringBuilder(8192);
        sb.Append("#ifndef ").Append(guardName).Append('\n');
        sb.Append("#define ").Append(guardName).Append("\n\n");
        sb.Append("#include <cstdint>\n");
        sb.Append("#include \"PacketFunctions_CommonEnums.h\"\n");
        sb.Append("#include \"PacketFunctions_").Append(groupName).Append("_Enums.h\"\n\n");
        sb.Append("class PacketFunctions_").Append(groupName).Append("\n{\npublic:\n");

        foreach (var pkt in packets)
        {
            var localEnums = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            var ordered = OrderFieldsForAbi(pkt.Fields);

            sb.Append("    void Send").Append(pkt.ContractName).Append('(');
            for (int i = 0; i < ordered.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                AppendCppSingleParam(sb, ordered[i], pkt.ContractName, localEnums, duplicateEnumNames, includeNames: true);
            }

            sb.Append(");\n");
        }

        sb.Append("};\n\n#endif // ").Append(guardName).Append('\n');
        return sb.ToString();
    }

    private static string RenderCppFunctionsSource(string groupName, IReadOnlyList<PacketBlueprint> packets)
    {
        var duplicateEnumNames = FindDuplicateLocalEnumNames(packets);
        var sb = new StringBuilder(16 * 1024);
        sb.Append("#include \"PacketFunctions_").Append(groupName).Append(".h\"\n");
        sb.Append("#include \"PacketBindings_").Append(groupName).Append(".h\"\n\n");

        foreach (var pkt in packets)
        {
            var localEnums = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            var ordered = OrderFieldsForAbi(pkt.Fields);

            sb.Append("void Connection::Send").Append(pkt.ContractName).Append('(');
            for (int i = 0; i < ordered.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                AppendCppSingleParam(sb, ordered[i], pkt.ContractName, localEnums, duplicateEnumNames, includeNames: true);
            }

            sb.Append(")\n{\n");
            sb.Append("    dotnet_Send").Append(pkt.ContractName).Append("(this->_handle");
            foreach (var field in ordered)
            {
                var pName = IdentifierFormatting.ToCppParamName(field.Name);
                sb.Append(", ").Append(pName);
                if (field.Type == "bytes")
                {
                    sb.Append(", ").Append(IdentifierFormatting.ToCamelCase(field.Name)).Append("ByteLength");
                }
            }

            sb.Append(");\n}\n\n");
        }

        return sb.ToString();
    }

    private static void AppendCppParamDeclaration(
        StringBuilder sb,
        WireFieldSpec field,
        string packetName,
        IReadOnlySet<string> localEnums,
        IReadOnlySet<string> duplicateEnumNames,
        bool includeNames)
    {
        sb.Append(", ");
        AppendCppSingleParam(sb, field, packetName, localEnums, duplicateEnumNames, includeNames);
    }

    private static void AppendCppSingleParam(
        StringBuilder sb,
        WireFieldSpec field,
        string packetName,
        IReadOnlySet<string> localEnums,
        IReadOnlySet<string> duplicateEnumNames,
        bool includeNames)
    {
        var pName = IdentifierFormatting.ToCppParamName(field.Name);
        if (field.Type == "bytes")
        {
            if (includeNames)
            {
                var lenName = IdentifierFormatting.ToCamelCase(field.Name) + "ByteLength";
                sb.Append("const BYTE* ").Append(pName).Append(", uint32_t ").Append(lenName);
            }
            else
            {
                sb.Append("const BYTE*, uint32_t");
            }

            return;
        }

        var cppType = field.Type switch
        {
            "bool" or "u8" => "BYTE",
            "u16" => "uint16_t",
            "u32" => "uint32_t",
            "u64" => "uint64_t",
            "f32" => "float32_t",
            "f64" => "float64_t",
            "string" => "const char16_t*",
            "enum" => ResolveCppEnumType(field.EnumRef!, packetName, localEnums, duplicateEnumNames),
            _ => throw new InvalidOperationException($"Unsupported C++ field type '{field.Type}'."),
        };

        sb.Append(cppType);
        if (includeNames)
        {
            sb.Append(' ').Append(pName);
        }
    }

    private static string ResolveCppEnumType(
        string enumRef,
        string packetName,
        IReadOnlySet<string> localEnums,
        IReadOnlySet<string> duplicateEnumNames)
    {
        if (enumRef.Contains('.', StringComparison.Ordinal))
        {
            return "uint32_t";
        }

        if (localEnums.Contains(enumRef) && duplicateEnumNames.Contains(enumRef))
        {
            return $"{packetName}_{enumRef}";
        }

        return enumRef;
    }

    private static HashSet<string> FindDuplicateLocalEnumNames(IReadOnlyList<PacketBlueprint> packets)
    {
        return packets
            .SelectMany(p => p.Enums ?? Enumerable.Empty<EnumBlueprint>())
            .GroupBy(e => e.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string ToMacroGuard(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 4);
        for (int i = 0; i < pascal.Length; i++)
        {
            var ch = pascal[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(pascal[i - 1]))
            {
                sb.Append('_');
            }

            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }
}
