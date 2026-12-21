// <copyright file="CSharpPacketEmitter.cs" company="HNMO">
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
/// Deterministically emits C# 13 / .NET 10 packet structs, span ref structs, enumerations, and connection extensions
/// from a validated <see cref="ProtocolBundle"/>.
/// </summary>
public static class CSharpPacketEmitter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Generates all C# source files for <c>HNMO.Core.Packets</c> in memory, keyed by relative file name.
    /// </summary>
    /// <param name="bundle">The validated packet specification bundle.</param>
    /// <returns>An ordered read-only dictionary mapping file name to deterministic UTF-8 source text.</returns>
    public static IReadOnlyDictionary<string, string> RenderAllFiles(ProtocolBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["PacketHeaders.g.cs"] = RenderHeadersFile(bundle.Headers),
            ["CommonEnums.g.cs"] = RenderEnumsFile("CommonEnums.g.cs", "HNMO.Network.Packets", bundle.CommonEnums),
            ["ServerToClientSharedTypes.g.cs"] = RenderSharedTypesFile("ServerToClientSharedTypes.g.cs", bundle.ServerToClientShared),
        };

        var s2cSharedStructMap = bundle.ServerToClientShared.Structures.ToDictionary(s => s.Name, StringComparer.Ordinal);

        foreach (var (groupName, shards) in bundle.Groups.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var groupNs = bundle.Manifest.Groups[groupName].CSharpNamespace;
            var groupEnums = shards.SelectMany(s => s.Enums).ToList();
            if (groupEnums.Count > 0)
            {
                var enumFileName = $"{groupName}Enums.g.cs";
                files[enumFileName] = RenderEnumsFile(enumFileName, groupNs, groupEnums);
            }

            var groupStructLookup = groupName == "ServerToClient"
                ? new Dictionary<string, StructureBlueprint>(s2cSharedStructMap, StringComparer.Ordinal)
                : new Dictionary<string, StructureBlueprint>(StringComparer.Ordinal);

            foreach (var topStruct in shards.SelectMany(s => s.Structures))
            {
                groupStructLookup[topStruct.Name] = topStruct;
            }

            foreach (var shard in shards)
            {
                var suffix = string.IsNullOrEmpty(shard.Domain)
                    ? string.Empty
                    : "." + ToPascalSegment(shard.Domain!);
                var packetFileName = $"{groupName}Packets{suffix}.g.cs";
                files[packetFileName] = RenderPacketShardFile(packetFileName, groupNs, shard, bundle.Headers, groupStructLookup);
            }

            var extFileName = $"{groupName}ConnectionExtensions.g.cs";
            files[extFileName] = RenderConnectionExtensionsFile(extFileName, groupNs, shards);
        }

        return files;
    }

    /// <summary>
    /// Writes all generated C# files to <paramref name="outputDirectory"/>, removing stale <c>*.g.cs</c> files.
    /// </summary>
    /// <param name="bundle">The validated packet specification bundle.</param>
    /// <param name="outputDirectory">Destination directory (for example, <c>server/src/Core/Packets/Generated</c>).</param>
    public static void EmitToDirectory(ProtocolBundle bundle, string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        var rendered = RenderAllFiles(bundle);
        var expectedNames = rendered.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var existing in Directory.GetFiles(outputDirectory, "*.g.cs"))
        {
            if (!expectedNames.Contains(Path.GetFileName(existing)))
            {
                File.Delete(existing);
            }
        }

        foreach (var (fileName, content) in rendered)
        {
            var fullPath = Path.Combine(outputDirectory, fileName);
            if (File.Exists(fullPath))
            {
                var current = File.ReadAllText(fullPath, Utf8NoBom);
                if (string.Equals(current, content, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            File.WriteAllText(fullPath, content, Utf8NoBom);
        }
    }

    private static string RenderHeadersFile(IReadOnlyList<HeaderLayoutSpec> headers)
    {
        var sb = CreateFileHeader("PacketHeaders.g.cs", "HNMO.Network.Packets", includeBinaryPrimitives: true, includeText: false, includeConnection: false);

        for (int i = 0; i < headers.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            AppendHeaderPair(sb, headers[i]);
        }

        return sb.ToString();
    }

    private static void AppendHeaderPair(StringBuilder sb, HeaderLayoutSpec header)
    {
        AppendSingleHeaderStruct(sb, header, isRef: false);
        sb.Append('\n');
        AppendSingleHeaderStruct(sb, header, isRef: true);
    }

    private static void AppendSingleHeaderStruct(StringBuilder sb, HeaderLayoutSpec header, bool isRef)
    {
        var typeName = isRef ? header.Name + "Ref" : header.Name;
        var backingType = isRef ? "Span<byte>" : "Memory<byte>";
        var structMods = isRef ? "public readonly ref struct" : "public readonly struct";
        var spanAccess = isRef ? "this._buffer" : "this._buffer.Span";
        var maxCap = header.LengthFieldWidth == 1 ? "byte.MaxValue" : "ushort.MaxValue";
        var lenCast = header.LengthFieldWidth == 1 ? "(byte)" : "(ushort)";

        sb.Append("/// <summary>Framing layout for <c>").Append(header.Name).Append("</c> (").Append(header.FixedLength.ToString(CultureInfo.InvariantCulture)).Append(" bytes).</summary>\n");
        sb.Append(structMods).Append(' ').Append(typeName).Append('\n');
        sb.Append("{\n");
        sb.Append("    private readonly ").Append(backingType).Append(" _buffer;\n\n");

        sb.Append("    /// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct and writes framing defaults.</summary>\n");
        sb.Append("    /// <param name=\"data\">Underlying wire slice.</param>\n");
        sb.Append("    public ").Append(typeName).Append('(').Append(backingType).Append(" data)\n");
        sb.Append("        : this(data, true)\n");
        sb.Append("    {\n");
        sb.Append("    }\n\n");

        sb.Append("    /// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct.</summary>\n");
        sb.Append("    /// <param name=\"data\">Underlying wire slice.</param>\n");
        sb.Append("    /// <param name=\"initialize\">Whether to write frame marker and length.</param>\n");
        sb.Append("    public ").Append(typeName).Append('(').Append(backingType).Append(" data, bool initialize)\n");
        sb.Append("    {\n");
        sb.Append("        this._buffer = data;\n");
        sb.Append("        if (initialize)\n");
        sb.Append("        {\n");
        sb.Append("            if (data.Length > ").Append(maxCap).Append(")\n");
        sb.Append("            {\n");
        sb.Append("                throw new ArgumentOutOfRangeException(nameof(data), data.Length, \"Frame length exceeds ").Append(header.Frame).Append(" capacity.\");\n");
        sb.Append("            }\n\n");
        sb.Append("            this.Type = ").Append(header.FrameByte).Append(";\n");
        sb.Append("            this.Length = ").Append(lenCast).Append("data.Length;\n");
        sb.Append("        }\n");
        sb.Append("    }\n");

        foreach (var field in header.Fields)
        {
            sb.Append('\n');
            AppendFieldProperty(sb, field, "    ", spanAccess, isRef, owningPacketName: null, localEnumNames: null);
        }

        sb.Append('\n');
        sb.Append("    /// <summary>Wraps an existing slice without overwriting bytes.</summary>\n");
        sb.Append("    public static implicit operator ").Append(typeName).Append('(').Append(backingType).Append(" packet) => new(packet, false);\n\n");
        sb.Append("    /// <summary>Unwraps the underlying slice.</summary>\n");
        sb.Append("    public static implicit operator ").Append(backingType).Append('(').Append(typeName).Append(" header) => header._buffer;\n");
        sb.Append("}\n");
    }

    private static string RenderEnumsFile(string fileName, string targetNamespace, IReadOnlyList<EnumBlueprint> enums)
    {
        var sb = CreateFileHeader(fileName, targetNamespace, includeBinaryPrimitives: false, includeText: false, includeConnection: false);

        for (int i = 0; i < enums.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            AppendEnum(sb, enums[i], string.Empty);
        }

        return sb.ToString();
    }

    private static string RenderSharedTypesFile(string fileName, SharedTypesDocument sharedDoc)
    {
        var sb = CreateFileHeader(fileName, sharedDoc.CSharpNamespace, includeBinaryPrimitives: true, includeText: true, includeConnection: false);
        var sharedStructLookup = sharedDoc.Structures.ToDictionary(s => s.Name, StringComparer.Ordinal);

        bool firstItem = true;
        foreach (var enumSpec in sharedDoc.Enums)
        {
            if (!firstItem)
            {
                sb.Append('\n');
            }

            firstItem = false;
            AppendEnum(sb, enumSpec, string.Empty);
        }

        foreach (var structSpec in sharedDoc.Structures)
        {
            if (!firstItem)
            {
                sb.Append('\n');
            }

            firstItem = false;
            AppendStructurePair(sb, structSpec, string.Empty, owningPacket: null, sharedStructLookup);
        }

        return sb.ToString();
    }

    private static string RenderPacketShardFile(
        string fileName,
        string targetNamespace,
        PacketShardDocument shard,
        IReadOnlyList<HeaderLayoutSpec> headers,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        var sb = CreateFileHeader(fileName, targetNamespace, includeBinaryPrimitives: true, includeText: true, includeConnection: false);
        var headerMap = headers.ToDictionary(h => h.Name, StringComparer.Ordinal);

        bool firstItem = true;
        foreach (var topStruct in shard.Structures)
        {
            if (!firstItem)
            {
                sb.Append('\n');
            }

            firstItem = false;
            AppendStructurePair(sb, topStruct, string.Empty, owningPacket: null, groupStructLookup);
        }

        foreach (var pkt in shard.Packets)
        {
            if (pkt.CodegenMode == "raw-only")
            {
                continue;
            }

            if (!firstItem)
            {
                sb.Append('\n');
            }

            firstItem = false;
            AppendPacketPair(sb, pkt, headerMap[pkt.HeaderType], groupStructLookup);
        }

        return sb.ToString();
    }

    private static void AppendEnum(StringBuilder sb, EnumBlueprint enumSpec, string indent)
    {
        sb.Append(indent).Append("/// <summary>Protocol enumeration <c>").Append(enumSpec.Name).Append("</c>.</summary>\n");
        sb.Append(indent).Append("public enum ").Append(enumSpec.Name).Append('\n');
        sb.Append(indent).Append("{\n");
        foreach (var entry in enumSpec.Values)
        {
            sb.Append(indent).Append("    /// <summary>Wire value ").Append(entry.Value.ToString(CultureInfo.InvariantCulture)).Append(".</summary>\n");
            sb.Append(indent).Append("    ").Append(entry.Name).Append(" = ").Append(entry.Value.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        }

        sb.Append(indent).Append("}\n");
    }

    private static void AppendStructurePair(
        StringBuilder sb,
        StructureBlueprint structure,
        string indent,
        PacketBlueprint? owningPacket,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        AppendSingleStructure(sb, structure, indent, isRef: false, owningPacket, groupStructLookup);
        sb.Append('\n');
        AppendSingleStructure(sb, structure, indent, isRef: true, owningPacket, groupStructLookup);
    }

    private static void AppendSingleStructure(
        StringBuilder sb,
        StructureBlueprint structure,
        string indent,
        bool isRef,
        PacketBlueprint? owningPacket,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        var typeName = isRef ? structure.Name + "Ref" : structure.Name;
        var backingType = isRef ? "Span<byte>" : "Memory<byte>";
        var structMods = isRef ? "public readonly ref struct" : "public readonly struct";
        var spanAccess = isRef ? "this._buffer" : "this._buffer.Span";
        var memberIndent = indent + "    ";
        var localEnumNames = (owningPacket?.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var localStructMap = (owningPacket?.Structures ?? Enumerable.Empty<StructureBlueprint>()).ToDictionary(s => s.Name, StringComparer.Ordinal);

        sb.Append(indent).Append("/// <summary>Wire sub-structure <c>").Append(typeName).Append("</c>.</summary>\n");
        sb.Append(indent).Append(structMods).Append(' ').Append(typeName).Append('\n');
        sb.Append(indent).Append("{\n");
        sb.Append(memberIndent).Append("private readonly ").Append(backingType).Append(" _buffer;\n\n");

        sb.Append(memberIndent).Append("/// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct.</summary>\n");
        sb.Append(memberIndent).Append("public ").Append(typeName).Append('(').Append(backingType).Append(" data)\n");
        sb.Append(memberIndent).Append("    : this(data, true)\n");
        sb.Append(memberIndent).Append("{\n");
        sb.Append(memberIndent).Append("}\n\n");

        sb.Append(memberIndent).Append("/// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct.</summary>\n");
        sb.Append(memberIndent).Append("public ").Append(typeName).Append('(').Append(backingType).Append(" data, bool initialize)\n");
        sb.Append(memberIndent).Append("{\n");
        sb.Append(memberIndent).Append("    this._buffer = data;\n");
        sb.Append(memberIndent).Append("    if (initialize)\n");
        sb.Append(memberIndent).Append("    {\n");
        if (structure.FixedLength is int fixedLen)
        {
            sb.Append(memberIndent).Append("        ").Append(spanAccess).Append("[..Math.Min(data.Length, ").Append(fixedLen.ToString(CultureInfo.InvariantCulture)).Append(")].Clear();\n");
        }
        else
        {
            sb.Append(memberIndent).Append("        ").Append(spanAccess).Append(".Clear();\n");
        }

        AppendDefaultFieldInitializers(sb, structure.Fields, memberIndent + "        ", isVariableOwner: structure.FixedLength is null, isRef, owningPacket?.ContractName, localEnumNames);
        sb.Append(memberIndent).Append("    }\n");
        sb.Append(memberIndent).Append("}\n");

        if (structure.FixedLength is int structLen)
        {
            sb.Append('\n');
            sb.Append(memberIndent).Append("/// <summary>Gets the fixed byte length of this structure.</summary>\n");
            sb.Append(memberIndent).Append("public static int Length => ").Append(structLen.ToString(CultureInfo.InvariantCulture)).Append(";\n");
        }

        // For variable-stride scope structures (CharacterData / SummonedMonsterData), expose FinalSize on the element struct too.
        if (structure.FixedLength is null)
        {
            var effectArrayField = structure.Fields.FirstOrDefault(f => f.Type == "struct[]" && f.Array?.CountField == "EffectCount");
            if (effectArrayField is not null)
            {
                sb.Append('\n');
                sb.Append(memberIndent).Append("/// <summary>Gets the byte size of this variable-length element including active effects.</summary>\n");
                sb.Append(memberIndent).Append("public int FinalSize => ").Append(effectArrayField.Offset.ToString(CultureInfo.InvariantCulture)).Append(" + this.EffectCount;\n");
            }
        }

        foreach (var field in structure.Fields)
        {
            if (field.Type == "struct[]" || field.CustomIndexer == true)
            {
                continue;
            }

            sb.Append('\n');
            AppendFieldProperty(sb, field, memberIndent, spanAccess, isRef, owningPacket?.ContractName, localEnumNames);
        }

        AppendArrayAccessors(sb, structure.Fields, memberIndent, isRef, localStructMap, groupStructLookup);
        AppendRequiredSizeMethods(sb, structure.Fields, memberIndent, isRef, skipStructArray: false, localStructMap, groupStructLookup);

        sb.Append('\n');
        sb.Append(memberIndent).Append("/// <summary>Wraps an existing slice without overwriting bytes.</summary>\n");
        sb.Append(memberIndent).Append("public static implicit operator ").Append(typeName).Append('(').Append(backingType).Append(" data) => new(data, false);\n\n");
        sb.Append(memberIndent).Append("/// <summary>Unwraps the underlying slice.</summary>\n");
        sb.Append(memberIndent).Append("public static implicit operator ").Append(backingType).Append('(').Append(typeName).Append(" item) => item._buffer;\n");
        sb.Append(indent).Append("}\n");
    }

    private static void AppendPacketPair(
        StringBuilder sb,
        PacketBlueprint pkt,
        HeaderLayoutSpec header,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        AppendSinglePacket(sb, pkt, header, isRef: false, groupStructLookup);
        sb.Append('\n');
        AppendSinglePacket(sb, pkt, header, isRef: true, groupStructLookup);
    }

    private static void AppendSinglePacket(
        StringBuilder sb,
        PacketBlueprint pkt,
        HeaderLayoutSpec header,
        bool isRef,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        var typeName = isRef ? pkt.ContractName + "Ref" : pkt.ContractName;
        var backingType = isRef ? "Span<byte>" : "Memory<byte>";
        var isPartial = pkt.CodegenMode == "custom-partial";
        var structMods = isRef
            ? (isPartial ? "public readonly ref partial struct" : "public readonly ref struct")
            : (isPartial ? "public readonly partial struct" : "public readonly struct");
        var headerStructName = isRef ? pkt.HeaderType + "Ref" : pkt.HeaderType;
        var spanAccess = isRef ? "this._buffer" : "this._buffer.Span";
        var localEnumNames = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var localStructMap = (pkt.Structures ?? Enumerable.Empty<StructureBlueprint>()).ToDictionary(s => s.Name, StringComparer.Ordinal);
        var maxCap = header.LengthFieldWidth == 1 ? "byte.MaxValue" : "ushort.MaxValue";
        var lenCast = header.LengthFieldWidth == 1 ? "(byte)" : "(ushort)";

        sb.Append("/// <summary>Packet <c>").Append(pkt.ContractName).Append("</c> (<c>").Append(pkt.Frame).Append(' ').Append(pkt.WireKey).Append("</c>).</summary>\n");
        sb.Append(structMods).Append(' ').Append(typeName).Append('\n');
        sb.Append("{\n");
        sb.Append("    private readonly ").Append(backingType).Append(" _buffer;\n\n");

        sb.Append("    /// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct and writes header and field defaults.</summary>\n");
        sb.Append("    public ").Append(typeName).Append('(').Append(backingType).Append(" data)\n");
        sb.Append("        : this(data, true)\n");
        sb.Append("    {\n");
        sb.Append("    }\n\n");

        sb.Append("    /// <summary>Initializes a new instance of the <see cref=\"").Append(typeName).Append("\"/> struct.</summary>\n");
        sb.Append("    public ").Append(typeName).Append('(').Append(backingType).Append(" data, bool initialize)\n");
        sb.Append("    {\n");
        sb.Append("        this._buffer = data;\n");
        sb.Append("        if (initialize)\n");
        sb.Append("        {\n");
        if (pkt.FixedLength is not null)
        {
            sb.Append("            var boundedLength = Math.Min(data.Length, Length);\n");
            sb.Append("            ").Append(spanAccess).Append("[..boundedLength].Clear();\n");
            sb.Append("            var header = this.Header;\n");
            sb.Append("            header.Type = HeaderType;\n");
            sb.Append("            header.Code = Code;\n");
            if (pkt.Subcode is not null)
            {
                sb.Append("            header.SubCode = SubCode;\n");
            }

            sb.Append("            header.Length = ").Append(lenCast).Append("boundedLength;\n");
        }
        else
        {
            sb.Append("            if (data.Length > ").Append(maxCap).Append(")\n");
            sb.Append("            {\n");
            sb.Append("                throw new ArgumentOutOfRangeException(nameof(data), data.Length, \"Packet length exceeds ").Append(pkt.Frame).Append(" frame capacity.\");\n");
            sb.Append("            }\n\n");
            sb.Append("            ").Append(spanAccess).Append(".Clear();\n");
            sb.Append("            var header = this.Header;\n");
            sb.Append("            header.Type = HeaderType;\n");
            sb.Append("            header.Code = Code;\n");
            if (pkt.Subcode is not null)
            {
                sb.Append("            header.SubCode = SubCode;\n");
            }

            sb.Append("            header.Length = ").Append(lenCast).Append("data.Length;\n");
        }

        AppendDefaultFieldInitializers(sb, pkt.Fields, "            ", isVariableOwner: pkt.FixedLength is null, isRef, pkt.ContractName, localEnumNames);
        sb.Append("        }\n");
        sb.Append("    }\n\n");

        sb.Append("    /// <summary>Gets the frame type marker byte.</summary>\n");
        sb.Append("    public static byte HeaderType => ").Append(header.FrameByte).Append(";\n\n");

        sb.Append("    /// <summary>Gets the packet opcode byte.</summary>\n");
        sb.Append("    public static byte Code => ").Append(pkt.Opcode).Append(";\n");

        if (pkt.Subcode is not null)
        {
            sb.Append('\n');
            sb.Append("    /// <summary>Gets the packet subcode byte.</summary>\n");
            sb.Append("    public static byte SubCode => ").Append(pkt.Subcode).Append(";\n");
        }

        if (pkt.FixedLength is int fixedPacketLength)
        {
            sb.Append('\n');
            sb.Append("    /// <summary>Gets the fixed wire byte length of this packet.</summary>\n");
            sb.Append("    public static int Length => ").Append(fixedPacketLength.ToString(CultureInfo.InvariantCulture)).Append(";\n");
        }

        sb.Append('\n');
        sb.Append("    /// <summary>Gets the packet framing header view.</summary>\n");
        sb.Append("    public ").Append(headerStructName).Append(" Header => new(this._buffer, false);\n");

        foreach (var field in pkt.Fields)
        {
            if (field.Type == "struct[]" || field.CustomIndexer == true)
            {
                continue;
            }

            sb.Append('\n');
            AppendFieldProperty(sb, field, "    ", spanAccess, isRef, pkt.ContractName, localEnumNames);
        }

        AppendArrayAccessors(sb, pkt.Fields, "    ", isRef, localStructMap, groupStructLookup);
        AppendRequiredSizeMethods(
            sb,
            pkt.Fields,
            "    ",
            isRef,
            skipStructArray: pkt.ContractName == "LegacyQuestStateList",
            localStructMap,
            groupStructLookup);

        sb.Append('\n');
        sb.Append("    /// <summary>Wraps an incoming packet buffer without overwriting bytes.</summary>\n");
        sb.Append("    public static implicit operator ").Append(typeName).Append('(').Append(backingType).Append(" packet) => new(packet, false);\n\n");
        sb.Append("    /// <summary>Unwraps the underlying packet buffer.</summary>\n");
        sb.Append("    public static implicit operator ").Append(backingType).Append('(').Append(typeName).Append(" packet) => packet._buffer;\n");

        if (!isRef && pkt.Enums is { Count: > 0 })
        {
            foreach (var localEnum in pkt.Enums)
            {
                sb.Append('\n');
                AppendEnum(sb, localEnum, "    ");
            }
        }

        if (pkt.Structures is { Count: > 0 })
        {
            foreach (var localStruct in pkt.Structures)
            {
                sb.Append('\n');
                AppendSingleStructure(sb, localStruct, "    ", isRef, pkt, groupStructLookup);
            }
        }

        sb.Append("}\n");
    }

    private static void AppendDefaultFieldInitializers(
        StringBuilder sb,
        IReadOnlyList<WireFieldSpec> fields,
        string indent,
        bool isVariableOwner,
        bool isRef,
        string? owningPacketName,
        IReadOnlySet<string> localEnumNames)
    {
        foreach (var field in fields)
        {
            if (field.DefaultValue is null || field.CustomIndexer == true || field.Type == "struct[]")
            {
                continue;
            }

            var resolvedType = ResolveCSharpPropertyType(field, isRef, owningPacketName, localEnumNames);
            var literal = IdentifierFormatting.FormatCSharpDefaultLiteral(field, resolvedType);
            int minBytes = GetScalarByteWidth(field.Type);

            if (isVariableOwner)
            {
                sb.Append(indent).Append("if (this._buffer.Length >= ").Append((field.Offset + minBytes).ToString(CultureInfo.InvariantCulture)).Append(")\n");
                sb.Append(indent).Append("{\n");
                sb.Append(indent).Append("    this.").Append(field.Name).Append(" = ").Append(literal).Append(";\n");
                sb.Append(indent).Append("}\n");
            }
            else
            {
                sb.Append(indent).Append("this.").Append(field.Name).Append(" = ").Append(literal).Append(";\n");
            }
        }
    }

    private static void AppendFieldProperty(
        StringBuilder sb,
        WireFieldSpec field,
        string indent,
        string spanAccess,
        bool isRef,
        string? owningPacketName,
        IReadOnlySet<string>? localEnumNames)
    {
        var propType = ResolveCSharpPropertyType(field, isRef, owningPacketName, localEnumNames);
        var offsetStr = field.Offset.ToString(CultureInfo.InvariantCulture);

        sb.Append(indent).Append("/// <summary>Gets").Append(field.Type == "bytes" ? string.Empty : " or sets").Append(" wire field <c>").Append(field.Name).Append("</c> at byte offset ").Append(offsetStr).Append(".</summary>\n");

        if (field.Type == "bytes")
        {
            if (field.LengthBytes is int fixedBytes)
            {
                sb.Append(indent).Append("public Span<byte> ").Append(field.Name).Append(" => ").Append(spanAccess).Append(".Slice(").Append(offsetStr).Append(", ").Append(fixedBytes.ToString(CultureInfo.InvariantCulture)).Append(");\n");
            }
            else
            {
                sb.Append(indent).Append("public Span<byte> ").Append(field.Name).Append(" => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..];\n");
            }

            return;
        }

        sb.Append(indent).Append("public ").Append(propType).Append(' ').Append(field.Name).Append('\n');
        sb.Append(indent).Append("{\n");

        switch (field.Type)
        {
            case "bool":
            {
                int bitShift = field.Bitfield?.BitOffset ?? 0;
                var shiftStr = bitShift.ToString(CultureInfo.InvariantCulture);
                sb.Append(indent).Append("    get => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].GetBoolean(").Append(shiftStr).Append(");\n");
                sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].SetBoolean(value, ").Append(shiftStr).Append(");\n");
                break;
            }

            case "u8":
            {
                if (field.Bitfield is { } bf)
                {
                    var widthStr = bf.BitWidth.ToString(CultureInfo.InvariantCulture);
                    var shiftStr = bf.BitOffset.ToString(CultureInfo.InvariantCulture);
                    sb.Append(indent).Append("    get => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].GetByteValue(").Append(widthStr).Append(", ").Append(shiftStr).Append(");\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].SetByteValue(value, ").Append(widthStr).Append(", ").Append(shiftStr).Append(");\n");
                }
                else
                {
                    sb.Append(indent).Append("    get => ").Append(spanAccess).Append('[').Append(offsetStr).Append("];\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("] = value;\n");
                }

                break;
            }

            case "enum":
            {
                if (field.Bitfield is { } bf)
                {
                    var widthStr = bf.BitWidth.ToString(CultureInfo.InvariantCulture);
                    var shiftStr = bf.BitOffset.ToString(CultureInfo.InvariantCulture);
                    sb.Append(indent).Append("    get => (").Append(propType).Append(')').Append(spanAccess).Append('[').Append(offsetStr).Append("..].GetByteValue(").Append(widthStr).Append(", ").Append(shiftStr).Append(");\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].SetByteValue((byte)value, ").Append(widthStr).Append(", ").Append(shiftStr).Append(");\n");
                }
                else
                {
                    sb.Append(indent).Append("    get => (").Append(propType).Append(')').Append(spanAccess).Append('[').Append(offsetStr).Append("];\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("] = (byte)value;\n");
                }

                break;
            }

            case "u16":
            {
                var suffix = field.Endian == "be" ? "BigEndian" : "LittleEndian";
                sb.Append(indent).Append("    get => BinaryPrimitives.ReadUInt16").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..]);\n");
                sb.Append(indent).Append("    set => BinaryPrimitives.WriteUInt16").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..], value);\n");
                break;
            }

            case "u32":
            {
                var suffix = field.Endian == "be" ? "BigEndian" : "LittleEndian";
                sb.Append(indent).Append("    get => BinaryPrimitives.ReadUInt32").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..]);\n");
                sb.Append(indent).Append("    set => BinaryPrimitives.WriteUInt32").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..], value);\n");
                break;
            }

            case "u64":
            {
                var suffix = field.Endian == "be" ? "BigEndian" : "LittleEndian";
                sb.Append(indent).Append("    get => BinaryPrimitives.ReadUInt64").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..]);\n");
                sb.Append(indent).Append("    set => BinaryPrimitives.WriteUInt64").Append(suffix).Append('(').Append(spanAccess).Append('[').Append(offsetStr).Append("..], value);\n");
                break;
            }

            case "f32":
            {
                sb.Append(indent).Append("    get => BinaryPrimitives.ReadSingleLittleEndian(").Append(spanAccess).Append('[').Append(offsetStr).Append("..]);\n");
                sb.Append(indent).Append("    set => BinaryPrimitives.WriteSingleLittleEndian(").Append(spanAccess).Append('[').Append(offsetStr).Append("..], value);\n");
                break;
            }

            case "f64":
            {
                sb.Append(indent).Append("    get => BinaryPrimitives.ReadDoubleLittleEndian(").Append(spanAccess).Append('[').Append(offsetStr).Append("..]);\n");
                sb.Append(indent).Append("    set => BinaryPrimitives.WriteDoubleLittleEndian(").Append(spanAccess).Append('[').Append(offsetStr).Append("..], value);\n");
                break;
            }

            case "string":
            {
                if (field.LengthBytes is int fixedLen)
                {
                    var lenStr = fixedLen.ToString(CultureInfo.InvariantCulture);
                    sb.Append(indent).Append("    get => ").Append(spanAccess).Append(".ExtractString(").Append(offsetStr).Append(", ").Append(lenStr).Append(", Encoding.UTF8);\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append(".Slice(").Append(offsetStr).Append(", ").Append(lenStr).Append(").WriteString(value, Encoding.UTF8);\n");
                }
                else
                {
                    sb.Append(indent).Append("    get => ").Append(spanAccess).Append(".ExtractString(").Append(offsetStr).Append(", this._buffer.Length - ").Append(offsetStr).Append(", Encoding.UTF8);\n");
                    sb.Append(indent).Append("    set => ").Append(spanAccess).Append('[').Append(offsetStr).Append("..].WriteString(value, Encoding.UTF8);\n");
                }

                break;
            }
        }

        sb.Append(indent).Append("}\n");
    }

    private static void AppendArrayAccessors(
        StringBuilder sb,
        IReadOnlyList<WireFieldSpec> fields,
        string indent,
        bool isRef,
        IReadOnlyDictionary<string, StructureBlueprint> localStructMap,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        var standardArrays = fields
            .Where(f => f.Type == "struct[]" && f.CustomIndexer != true && f.Array?.CustomIndexer != true)
            .ToList();

        if (standardArrays.Count == 0)
        {
            return;
        }

        if (standardArrays.Count == 1)
        {
            var arrField = standardArrays[0];
            var elemBaseName = arrField.Array!.ElementType;
            var elemStruct = ResolveStructure(elemBaseName, localStructMap, groupStructLookup);
            var elemType = isRef ? elemBaseName + "Ref" : elemBaseName;
            var offsetStr = arrField.Offset.ToString(CultureInfo.InvariantCulture);

            sb.Append('\n');
            if (elemStruct.FixedLength is not null)
            {
                sb.Append(indent).Append("/// <summary>Gets element <paramref name=\"index\"/> of <c>").Append(arrField.Name).Append("</c>.</summary>\n");
                sb.Append(indent).Append("public ").Append(elemType).Append(" this[int index] => new(this._buffer.Slice(").Append(offsetStr).Append(" + (index * ").Append(elemType).Append(".Length), ").Append(elemType).Append(".Length), false);\n");
            }
            else
            {
                sb.Append(indent).Append("/// <summary>Gets element <paramref name=\"index\"/> of <c>").Append(arrField.Name).Append("</c> given stride <paramref name=\"length\"/>.</summary>\n");
                sb.Append(indent).Append("public ").Append(elemType).Append(" this[int index, int length] => new(this._buffer.Slice(").Append(offsetStr).Append(" + (index * length), length), false);\n");
            }

            return;
        }

        foreach (var arrField in standardArrays)
        {
            var elemBaseName = arrField.Array!.ElementType;
            var elemType = isRef ? elemBaseName + "Ref" : elemBaseName;
            var offsetStr = arrField.Offset.ToString(CultureInfo.InvariantCulture);

            sb.Append('\n');
            sb.Append(indent).Append("/// <summary>Gets fixed-slot element <paramref name=\"index\"/> of <c>").Append(arrField.Name).Append("</c>.</summary>\n");
            sb.Append(indent).Append("public ").Append(elemType).Append(" Get").Append(elemBaseName).Append("(int index) => new(this._buffer.Slice(").Append(offsetStr).Append(" + (index * ").Append(elemType).Append(".Length), ").Append(elemType).Append(".Length), false);\n");
        }
    }

    private static void AppendRequiredSizeMethods(
        StringBuilder sb,
        IReadOnlyList<WireFieldSpec> fields,
        string indent,
        bool isRef,
        bool skipStructArray,
        IReadOnlyDictionary<string, StructureBlueprint> localStructMap,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        if (fields.Count == 0)
        {
            return;
        }

        var lastField = fields[^1];
        if (lastField.Variable == true && lastField.Type == "string")
        {
            var paramName = IdentifierFormatting.ToCSharpParamName(lastField.Name);
            var lenParamName = IdentifierFormatting.ToCamelCase(lastField.Name) + "Length";
            var offsetStr = lastField.Offset.ToString(CultureInfo.InvariantCulture);

            sb.Append('\n');
            sb.Append(indent).Append("/// <summary>Calculates the required wire byte count for the specified string value.</summary>\n");
            sb.Append(indent).Append("public static int GetRequiredSize(string? ").Append(paramName).Append(") => (string.IsNullOrEmpty(").Append(paramName).Append(") ? 0 : Encoding.UTF8.GetByteCount(").Append(paramName).Append(")) + 1 + ").Append(offsetStr).Append(";\n\n");
            sb.Append(indent).Append("/// <summary>Calculates the required wire byte count for the specified UTF-8 byte length.</summary>\n");
            sb.Append(indent).Append("public static int GetRequiredSize(int ").Append(lenParamName).Append(") => ").Append(lenParamName).Append(" + 1 + ").Append(offsetStr).Append(";\n");
            return;
        }

        if (lastField.Variable == true && lastField.Type == "bytes")
        {
            var lenParamName = IdentifierFormatting.ToCamelCase(lastField.Name) + "Length";
            var offsetStr = lastField.Offset.ToString(CultureInfo.InvariantCulture);

            sb.Append('\n');
            sb.Append(indent).Append("/// <summary>Calculates the required wire byte count for the specified payload length.</summary>\n");
            sb.Append(indent).Append("public static int GetRequiredSize(int ").Append(lenParamName).Append(") => ").Append(lenParamName).Append(" + ").Append(offsetStr).Append(";\n");
            return;
        }

        if (!skipStructArray)
        {
            var firstStructArray = fields.FirstOrDefault(f => f.Type == "struct[]");
            if (firstStructArray is not null)
            {
                var elemBaseName = firstStructArray.Array!.ElementType;
                var elemStruct = ResolveStructure(elemBaseName, localStructMap, groupStructLookup);
                var countParam = IdentifierFormatting.ToCamelCase(firstStructArray.Name) + "Count";
                var offsetStr = firstStructArray.Offset.ToString(CultureInfo.InvariantCulture);

                sb.Append('\n');
                if (elemStruct.FixedLength is not null)
                {
                    var elemType = isRef ? elemBaseName + "Ref" : elemBaseName;
                    sb.Append(indent).Append("/// <summary>Calculates the required wire byte count for <paramref name=\"").Append(countParam).Append("\"/> elements.</summary>\n");
                    sb.Append(indent).Append("public static int GetRequiredSize(int ").Append(countParam).Append(") => (").Append(countParam).Append(" * ").Append(elemType).Append(".Length) + ").Append(offsetStr).Append(";\n");
                }
                else
                {
                    sb.Append(indent).Append("/// <summary>Calculates the required wire byte count for <paramref name=\"").Append(countParam).Append("\"/> elements of <paramref name=\"structLength\"/> bytes each.</summary>\n");
                    sb.Append(indent).Append("public static int GetRequiredSize(int ").Append(countParam).Append(", int structLength) => (").Append(countParam).Append(" * structLength) + ").Append(offsetStr).Append(";\n");
                }
            }
        }
    }

    private static string RenderConnectionExtensionsFile(
        string fileName,
        string targetNamespace,
        IReadOnlyList<PacketShardDocument> shards)
    {
        var sb = CreateFileHeader(fileName, targetNamespace, includeBinaryPrimitives: false, includeText: false, includeConnection: true);

        sb.Append("/// <summary>Typed outbound packet sender extensions for <see cref=\"IConnection\"/>.</summary>\n");
        sb.Append("public static class ConnectionExtensions\n");
        sb.Append("{\n");

        bool firstMethod = true;
        foreach (var pkt in shards.SelectMany(s => s.Packets))
        {
            if (!IsConnectionSendEligible(pkt))
            {
                continue;
            }

            if (!firstMethod)
            {
                sb.Append('\n');
            }

            firstMethod = false;
            AppendSendAsyncMethod(sb, pkt);
        }

        sb.Append("}\n");
        return sb.ToString();
    }

    private static bool IsConnectionSendEligible(PacketBlueprint pkt)
    {
        if (pkt.Source != "catalog" || pkt.CodegenMode == "raw-only")
        {
            return false;
        }

        foreach (var field in pkt.Fields)
        {
            if (field.Type == "struct[]")
            {
                return false;
            }

            if (field.Type == "bytes" && field.LengthBytes is null)
            {
                return false;
            }
        }

        return true;
    }

    private static void AppendSendAsyncMethod(StringBuilder sb, PacketBlueprint pkt)
    {
        var localEnumNames = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var requiredFields = pkt.Fields.Where(f => f.DefaultValue is null).ToList();
        var defaultedFields = pkt.Fields.Where(f => f.DefaultValue is not null).ToList();
        var orderedParams = requiredFields.Concat(defaultedFields).ToList();

        sb.Append("    /// <summary>Serializes and flushes a <see cref=\"").Append(pkt.ContractName).Append("\"/> frame on <paramref name=\"connection\"/>.</summary>\n");
        sb.Append("    public static ValueTask Send").Append(pkt.ContractName).Append("Async(this IConnection? connection");

        foreach (var field in orderedParams)
        {
            var paramType = field.Type == "bytes"
                ? "ReadOnlyMemory<byte>"
                : ResolveCSharpPropertyType(field, isRef: true, pkt.ContractName, localEnumNames);
            var paramName = IdentifierFormatting.ToCSharpParamName(field.Name);
            sb.Append(", ").Append(paramType).Append(' ').Append(paramName);
            if (field.DefaultValue is not null)
            {
                var defExpr = IdentifierFormatting.FormatCSharpDefaultLiteral(field, paramType);
                sb.Append(" = ").Append(defExpr);
            }
        }

        sb.Append(")\n");
        sb.Append("    {\n");
        sb.Append("        if (connection is null)\n");
        sb.Append("        {\n");
        sb.Append("            return ValueTask.CompletedTask;\n");
        sb.Append("        }\n\n");
        sb.Append("        return connection.SendAsync(BuildFrame);\n\n");
        sb.Append("        int BuildFrame()\n");
        sb.Append("        {\n");

        var refStructName = pkt.ContractName + "Ref";
        if (pkt.FixedLength is not null)
        {
            sb.Append("            var frameSize = ").Append(refStructName).Append(".Length;\n");
        }
        else
        {
            var varStrField = pkt.Fields.Last(f => f.Variable == true && f.Type == "string");
            var varParamName = IdentifierFormatting.ToCSharpParamName(varStrField.Name);
            sb.Append("            var frameSize = ").Append(refStructName).Append(".GetRequiredSize(").Append(varParamName).Append(");\n");
        }

        sb.Append("            var packet = new ").Append(refStructName).Append("(connection.Output.GetSpan(frameSize)[..frameSize]);\n");

        foreach (var field in pkt.Fields)
        {
            var paramName = IdentifierFormatting.ToCSharpParamName(field.Name);
            if (field.Type == "bytes")
            {
                sb.Append("            if (!").Append(paramName).Append(".IsEmpty)\n");
                sb.Append("            {\n");
                sb.Append("                ").Append(paramName).Append(".Span[..Math.Min(").Append(paramName).Append(".Length, packet.").Append(field.Name).Append(".Length)].CopyTo(packet.").Append(field.Name).Append(");\n");
                sb.Append("            }\n");
            }
            else
            {
                sb.Append("            packet.").Append(field.Name).Append(" = ").Append(paramName).Append(";\n");
            }
        }

        sb.Append("            return frameSize;\n");
        sb.Append("        }\n");
        sb.Append("    }\n");
    }

    private static string ResolveCSharpPropertyType(
        WireFieldSpec field,
        bool isRef,
        string? owningPacketName,
        IReadOnlySet<string>? localEnumNames)
    {
        return field.Type switch
        {
            "bool" => "bool",
            "u8" => "byte",
            "u16" => "ushort",
            "u32" => "uint",
            "u64" => "ulong",
            "f32" => "float",
            "f64" => "double",
            "string" => "string",
            "bytes" => "Span<byte>",
            "enum" => isRef && owningPacketName is not null && localEnumNames is not null && localEnumNames.Contains(field.EnumRef!)
                ? $"{owningPacketName}.{field.EnumRef}"
                : field.EnumRef!,
            _ => throw new InvalidOperationException($"Unsupported C# property field type '{field.Type}'."),
        };
    }

    private static int GetScalarByteWidth(string fieldType)
    {
        return fieldType switch
        {
            "bool" or "u8" or "enum" => 1,
            "u16" => 2,
            "u32" or "f32" => 4,
            "u64" or "f64" => 8,
            _ => 1,
        };
    }

    private static StructureBlueprint ResolveStructure(
        string elementType,
        IReadOnlyDictionary<string, StructureBlueprint> localStructMap,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructLookup)
    {
        if (localStructMap.TryGetValue(elementType, out var local))
        {
            return local;
        }

        if (groupStructLookup.TryGetValue(elementType, out var shared))
        {
            return shared;
        }

        throw new InvalidOperationException($"Unable to resolve structure '{elementType}'.");
    }

    private static string ToPascalSegment(string dashed)
    {
        var parts = dashed.Split('-', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(dashed.Length);
        foreach (var part in parts)
        {
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
            {
                sb.Append(part.AsSpan(1));
            }
        }

        return sb.ToString();
    }

    private static StringBuilder CreateFileHeader(
        string fileName,
        string targetNamespace,
        bool includeBinaryPrimitives,
        bool includeText,
        bool includeConnection)
    {
        var sb = new StringBuilder(4096);
        sb.Append("// <copyright file=\"").Append(fileName).Append("\" company=\"HNMO\">\n");
        sb.Append("// Licensed under the MIT License. See LICENSE file in the project root for full license information.\n");
        sb.Append("// </copyright>\n");
        sb.Append("// <auto-generated />\n\n");
        sb.Append("#nullable enable\n\n");
        sb.Append("namespace ").Append(targetNamespace).Append(";\n\n");

        var usings = new List<string> { "using System;" };
        if (includeBinaryPrimitives)
        {
            usings.Add("using System.Buffers.Binary;");
        }

        if (includeText)
        {
            usings.Add("using System.Text;");
        }

        if (includeConnection)
        {
            usings.Add("using System.Threading.Tasks;");
            usings.Add("using HNMO.Network;");
        }

        if (targetNamespace != "HNMO.Network.Packets")
        {
            usings.Add("using HNMO.Network.Packets;");
        }

        foreach (var u in usings)
        {
            sb.Append(u).Append('\n');
        }

        sb.Append('\n');
        return sb;
    }
}
