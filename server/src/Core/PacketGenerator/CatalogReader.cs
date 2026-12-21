// <copyright file="CatalogReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PacketGenerator;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// Loads and validates the HNMO unified JSON packet catalog (<c>urn:hnmo:packet-spec:v1.1</c>).
/// </summary>
public static partial class CatalogReader
{
    private const string ExpectedSchemaVersion = "hnmo-packet-spec-v1.1";
    private const string ExpectedSchemaId = "urn:hnmo:packet-spec:v1.1";

    private static readonly JsonSerializerOptions StrictJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly HashSet<string> AllowedFrames = new(StringComparer.Ordinal) { "C1", "C2", "C3", "C4" };
    private static readonly HashSet<string> AllowedDirections = new(StringComparer.Ordinal) { "c2s", "s2c", "bidi" };
    private static readonly HashSet<string> AllowedFieldTypes = new(StringComparer.Ordinal)
    {
        "bool", "u8", "u16", "u32", "u64", "f32", "f64", "enum", "string", "bytes", "struct[]",
    };

    /// <summary>
    /// Locates the bundled <c>Spec/definitions</c> directory relative to the current runtime base directory.
    /// </summary>
    /// <returns>The resolved definitions directory path.</returns>
    public static string LocateBundledDefinitionsDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var directCandidate = Path.Combine(baseDir, "Spec", "definitions");
        if (File.Exists(Path.Combine(directCandidate, "index.json")))
        {
            return directCandidate;
        }

        var cursor = new DirectoryInfo(baseDir);
        while (cursor is not null)
        {
            var probe = Path.Combine(cursor.FullName, "server", "src", "Core", "PacketGenerator", "Spec", "definitions");
            if (File.Exists(Path.Combine(probe, "index.json")))
            {
                return probe;
            }

            cursor = cursor.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate bundled Spec/definitions/index.json.");
    }

    /// <summary>
    /// Reads, deserializes, and validates the complete packet specification bundle from <paramref name="definitionsDirectory"/>.
    /// </summary>
    /// <param name="definitionsDirectory">Directory containing <c>index.json</c> and all group JSON files.</param>
    /// <returns>A validated <see cref="ProtocolBundle"/>.</returns>
    public static ProtocolBundle LoadAndValidate(string definitionsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definitionsDirectory);

        var indexPath = Path.Combine(definitionsDirectory, "index.json");
        if (!File.Exists(indexPath))
        {
            throw new CatalogValidationException($"Missing manifest file: {indexPath}");
        }

        var schemaCandidate = Path.GetFullPath(Path.Combine(definitionsDirectory, "..", "schema", "packet-spec.schema.json"));
        if (File.Exists(schemaCandidate))
        {
            ValidateSchemaHeader(schemaCandidate);
        }

        var manifest = ReadStrictJson<ManifestDocument>(indexPath);
        Ensure(manifest.SchemaVersion == ExpectedSchemaVersion, $"index.json schemaVersion '{manifest.SchemaVersion}' != '{ExpectedSchemaVersion}'.");
        Ensure(manifest.DocumentKind == "index", $"index.json documentKind '{manifest.DocumentKind}' != 'index'.");
        Ensure(manifest.SpecVersion == "v1.1", $"index.json specVersion '{manifest.SpecVersion}' != 'v1.1'.");

        var headersDoc = ReadStrictJson<PacketHeadersDocument>(Path.Combine(definitionsDirectory, manifest.HeadersFile));
        Ensure(headersDoc.SchemaVersion == ExpectedSchemaVersion, "packet-headers.json schemaVersion mismatch.");
        Ensure(headersDoc.DocumentKind == "headers", "packet-headers.json documentKind mismatch.");
        Ensure(headersDoc.Headers.Count == manifest.Totals.Headers, $"Expected {manifest.Totals.Headers} headers, found {headersDoc.Headers.Count}.");

        var commonEnumsDoc = ReadStrictJson<CommonEnumsDocument>(Path.Combine(definitionsDirectory, manifest.CommonEnumsFile));
        Ensure(commonEnumsDoc.SchemaVersion == ExpectedSchemaVersion, "common-enums.json schemaVersion mismatch.");
        Ensure(commonEnumsDoc.DocumentKind == "commonEnums", "common-enums.json documentKind mismatch.");
        Ensure(commonEnumsDoc.Enums.Count == manifest.Totals.CommonEnums, $"Expected {manifest.Totals.CommonEnums} common enums, found {commonEnumsDoc.Enums.Count}.");

        SharedTypesDocument? s2cShared = null;
        var groups = new Dictionary<string, IReadOnlyList<PacketShardDocument>>(StringComparer.Ordinal);

        foreach (var (groupName, groupSpec) in manifest.Groups)
        {
            if (!string.IsNullOrEmpty(groupSpec.SharedTypesFile))
            {
                var sharedDoc = ReadStrictJson<SharedTypesDocument>(Path.Combine(definitionsDirectory, groupSpec.SharedTypesFile));
                Ensure(sharedDoc.SchemaVersion == ExpectedSchemaVersion, $"{groupSpec.SharedTypesFile} schemaVersion mismatch.");
                Ensure(sharedDoc.DocumentKind == "sharedTypes", $"{groupSpec.SharedTypesFile} documentKind mismatch.");
                Ensure(sharedDoc.Group == groupName, $"{groupSpec.SharedTypesFile} group mismatch.");
                s2cShared = sharedDoc;
            }

            var shards = new List<PacketShardDocument>(groupSpec.Files.Count);
            foreach (var shardFile in groupSpec.Files)
            {
                var shardPath = Path.Combine(definitionsDirectory, shardFile);
                var shard = ReadStrictJson<PacketShardDocument>(shardPath) with { SourceFileName = shardFile };
                Ensure(shard.SchemaVersion == ExpectedSchemaVersion, $"{shardFile} schemaVersion mismatch.");
                Ensure(shard.DocumentKind == "packetGroup", $"{shardFile} documentKind mismatch.");
                Ensure(shard.Group == groupName, $"{shardFile} group '{shard.Group}' != '{groupName}'.");
                Ensure(shard.CSharpNamespace == groupSpec.CSharpNamespace, $"{shardFile} namespace mismatch.");
                ValidateShardCounts(shard);
                shards.Add(shard);
            }

            groups[groupName] = shards;
        }

        Ensure(s2cShared is not null, "ServerToClient sharedTypesFile was not loaded.");

        var bundle = new ProtocolBundle(
            manifest,
            headersDoc.Headers,
            commonEnumsDoc.Enums,
            commonEnumsDoc.CrossGroupEnumRefs,
            s2cShared!,
            groups);

        ValidateSemantics(bundle);
        return bundle;
    }

    private static void ValidateSchemaHeader(string schemaPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(schemaPath));
        if (!doc.RootElement.TryGetProperty("$id", out var idElem) || idElem.GetString() != ExpectedSchemaId)
        {
            throw new CatalogValidationException($"Schema file '{Path.GetFileName(schemaPath)}' does not declare $id '{ExpectedSchemaId}'.");
        }
    }

    private static T ReadStrictJson<T>(string path)
    {
        if (!File.Exists(path))
        {
            throw new CatalogValidationException($"Referenced catalog file does not exist: {Path.GetFileName(path)}");
        }

        try
        {
            using var stream = File.OpenRead(path);
            var parsed = JsonSerializer.Deserialize<T>(stream, StrictJsonOptions);
            return parsed ?? throw new CatalogValidationException($"Deserialized null root from {Path.GetFileName(path)}.");
        }
        catch (JsonException ex)
        {
            throw new CatalogValidationException($"JSON schema violation in {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    private static void ValidateShardCounts(PacketShardDocument shard)
    {
        var catalogCount = shard.Packets.Count(p => p.Source == "catalog");
        var rawCount = shard.Packets.Count(p => p.Source == "raw-server-extension");
        var localStructs = shard.Packets.Sum(p => p.Structures?.Count ?? 0);
        var localEnums = shard.Packets.Sum(p => p.Enums?.Count ?? 0);

        Ensure(catalogCount == shard.Counts.CatalogPackets, $"{shard.SourceFileName}: catalogPackets {catalogCount} != {shard.Counts.CatalogPackets}.");
        Ensure(rawCount == shard.Counts.RawExtensionPackets, $"{shard.SourceFileName}: rawExtensionPackets {rawCount} != {shard.Counts.RawExtensionPackets}.");
        Ensure(shard.Packets.Count == shard.Counts.TotalPackets, $"{shard.SourceFileName}: totalPackets {shard.Packets.Count} != {shard.Counts.TotalPackets}.");
        Ensure(shard.Structures.Count == shard.Counts.TopLevelStructures, $"{shard.SourceFileName}: topLevelStructures mismatch.");
        Ensure(localStructs == shard.Counts.PacketLocalStructures, $"{shard.SourceFileName}: packetLocalStructures mismatch.");
        Ensure(shard.Enums.Count == shard.Counts.TopLevelEnums, $"{shard.SourceFileName}: topLevelEnums mismatch.");
        Ensure(localEnums == shard.Counts.PacketLocalEnums, $"{shard.SourceFileName}: packetLocalEnums mismatch.");
    }

    private static void ValidateSemantics(ProtocolBundle bundle)
    {
        var headerMap = bundle.Headers.ToDictionary(h => h.Name, StringComparer.Ordinal);
        var commonEnumNames = bundle.CommonEnums.Select(e => e.Name).ToHashSet(StringComparer.Ordinal);

        var groupEnumNames = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var groupStructNames = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var (groupName, shards) in bundle.Groups)
        {
            var eSet = shards.SelectMany(s => s.Enums).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            var sSet = shards.SelectMany(s => s.Structures).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
            if (groupName == "ServerToClient")
            {
                foreach (var sharedEnum in bundle.ServerToClientShared.Enums)
                {
                    eSet.Add(sharedEnum.Name);
                }

                foreach (var sharedStruct in bundle.ServerToClientShared.Structures)
                {
                    sSet.Add(sharedStruct.Name);
                }
            }

            groupEnumNames[groupName] = eSet;
            groupStructNames[groupName] = sSet;
        }

        int totalCatalog = 0;
        int totalRaw = 0;
        int totalTopStructs = bundle.ServerToClientShared.Structures.Count;
        int totalLocalStructs = 0;
        int totalTopEnums = bundle.ServerToClientShared.Enums.Count;
        int totalLocalEnums = 0;

        foreach (var sharedStruct in bundle.ServerToClientShared.Structures)
        {
            ValidateStructure(sharedStruct, "ServerToClient", null, commonEnumNames, groupEnumNames, groupStructNames);
        }

        foreach (var sharedEnum in bundle.ServerToClientShared.Enums.Concat(bundle.CommonEnums))
        {
            ValidateEnum(sharedEnum);
        }

        var packetIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (groupName, shards) in bundle.Groups)
        {
            var manifestSpec = bundle.Manifest.Groups[groupName];
            int grpCatalog = 0;
            int grpRaw = 0;
            int grpLocalStructs = 0;
            int grpLocalEnums = 0;
            int grpTopStructs = groupName == "ServerToClient" ? bundle.ServerToClientShared.Structures.Count : 0;
            int grpTopEnums = groupName == "ServerToClient" ? bundle.ServerToClientShared.Enums.Count : 0;

            foreach (var shard in shards)
            {
                grpTopStructs += shard.Structures.Count;
                grpTopEnums += shard.Enums.Count;
                totalTopStructs += shard.Structures.Count;
                totalTopEnums += shard.Enums.Count;

                foreach (var topEnum in shard.Enums)
                {
                    ValidateEnum(topEnum);
                }

                foreach (var topStruct in shard.Structures)
                {
                    ValidateStructure(topStruct, groupName, null, commonEnumNames, groupEnumNames, groupStructNames);
                }

                foreach (var pkt in shard.Packets)
                {
                    Ensure(packetIds.Add(pkt.Id), $"Duplicate packet id '{pkt.Id}'.");
                    ValidatePacket(pkt, groupName, headerMap, commonEnumNames, groupEnumNames, groupStructNames);

                    if (pkt.Source == "catalog")
                    {
                        grpCatalog++;
                        totalCatalog++;
                    }
                    else
                    {
                        grpRaw++;
                        totalRaw++;
                    }

                    var pStructs = pkt.Structures?.Count ?? 0;
                    var pEnums = pkt.Enums?.Count ?? 0;
                    grpLocalStructs += pStructs;
                    totalLocalStructs += pStructs;
                    grpLocalEnums += pEnums;
                    totalLocalEnums += pEnums;
                }
            }

            Ensure(grpCatalog == manifestSpec.CatalogPackets, $"{groupName}: catalogPackets {grpCatalog} != {manifestSpec.CatalogPackets}.");
            Ensure(grpRaw == manifestSpec.RawExtensionPackets, $"{groupName}: rawExtensionPackets {grpRaw} != {manifestSpec.RawExtensionPackets}.");
            Ensure(grpTopStructs == manifestSpec.TopLevelStructures, $"{groupName}: topLevelStructures mismatch.");
            Ensure(grpLocalStructs == manifestSpec.PacketLocalStructures, $"{groupName}: packetLocalStructures mismatch.");
            Ensure(grpTopEnums == manifestSpec.TopLevelEnums, $"{groupName}: topLevelEnums mismatch.");
            Ensure(grpLocalEnums == manifestSpec.PacketLocalEnums, $"{groupName}: packetLocalEnums mismatch.");
        }

        var totals = bundle.Manifest.Totals;
        Ensure(totalCatalog == totals.CatalogPackets, $"Total catalogPackets {totalCatalog} != {totals.CatalogPackets}.");
        Ensure(totalRaw == totals.RawExtensionPackets, $"Total rawExtensionPackets {totalRaw} != {totals.RawExtensionPackets}.");
        Ensure(totalCatalog + totalRaw == totals.TotalPackets, $"Total packets {totalCatalog + totalRaw} != {totals.TotalPackets}.");
        Ensure(totalTopStructs == totals.TopLevelStructures, $"Total topLevelStructures {totalTopStructs} != {totals.TopLevelStructures}.");
        Ensure(totalLocalStructs == totals.PacketLocalStructures, $"Total packetLocalStructures {totalLocalStructs} != {totals.PacketLocalStructures}.");
        Ensure(totalTopStructs + totalLocalStructs + bundle.Headers.Count == totals.TotalStructuresIncludingHeaders, "Total structures mismatch.");
        Ensure(totalTopEnums == totals.TopLevelEnums, $"Total topLevelEnums {totalTopEnums} != {totals.TopLevelEnums}.");
        Ensure(totalLocalEnums == totals.PacketLocalEnums, $"Total packetLocalEnums {totalLocalEnums} != {totals.PacketLocalEnums}.");
        Ensure(totalTopEnums + totalLocalEnums + bundle.CommonEnums.Count == totals.TotalEnumsIncludingCommon, "Total enums mismatch.");
    }

    private static void ValidateEnum(EnumBlueprint enumSpec)
    {
        Ensure(!string.IsNullOrWhiteSpace(enumSpec.Name), "Enum name cannot be empty.");
        Ensure(enumSpec.CSharpUnderlyingType == "int", $"Enum {enumSpec.Name} must declare csharpUnderlyingType == 'int'.");
        Ensure(enumSpec.WireType == "u8", $"Enum {enumSpec.Name} must declare wireType == 'u8'.");
        Ensure(enumSpec.Values.Count > 0, $"Enum {enumSpec.Name} must declare at least one value.");
    }

    private static void ValidatePacket(
        PacketBlueprint pkt,
        string groupName,
        IReadOnlyDictionary<string, HeaderLayoutSpec> headerMap,
        IReadOnlySet<string> commonEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupStructs)
    {
        Ensure(AllowedFrames.Contains(pkt.Frame), $"Packet {pkt.Id}: invalid frame '{pkt.Frame}'.");
        Ensure(AllowedDirections.Contains(pkt.Direction), $"Packet {pkt.Id}: invalid direction '{pkt.Direction}'.");
        Ensure(headerMap.TryGetValue(pkt.HeaderType, out var hdr), $"Packet {pkt.Id}: unknown headerType '{pkt.HeaderType}'.");
        Ensure(hdr!.Frame == pkt.Frame && hdr.FixedLength == pkt.HeaderBytes && hdr.HasSubCode == pkt.HasSubCode, $"Packet {pkt.Id}: header metadata inconsistent with {pkt.HeaderType}.");
        Ensure(HexByteRegex().IsMatch(pkt.Opcode), $"Packet {pkt.Id}: invalid opcode '{pkt.Opcode}'.");
        if (pkt.Subcode is not null)
        {
            Ensure(HexByteRegex().IsMatch(pkt.Subcode), $"Packet {pkt.Id}: invalid subcode '{pkt.Subcode}'.");
        }

        if (pkt.LengthMode == "fixed")
        {
            Ensure(pkt.FixedLength is not null && pkt.FixedLength >= pkt.HeaderBytes, $"Packet {pkt.Id}: fixed packet missing valid fixedLength.");
        }
        else
        {
            Ensure(pkt.LengthMode == "variable" && pkt.FixedLength is null, $"Packet {pkt.Id}: variable packet must have null fixedLength.");
        }

        var localEnums = (pkt.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var localStructs = (pkt.Structures ?? Enumerable.Empty<StructureBlueprint>()).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);

        if (pkt.Enums is not null)
        {
            foreach (var le in pkt.Enums)
            {
                ValidateEnum(le);
            }
        }

        if (pkt.Structures is not null)
        {
            foreach (var ls in pkt.Structures)
            {
                ValidateStructure(ls, groupName, pkt, commonEnums, groupEnums, groupStructs);
            }
        }

        foreach (var field in pkt.Fields)
        {
            ValidateField(field, pkt.Id, pkt.FixedLength, groupName, localEnums, localStructs, commonEnums, groupEnums, groupStructs);
        }
    }

    private static void ValidateStructure(
        StructureBlueprint structure,
        string groupName,
        PacketBlueprint? owningPacket,
        IReadOnlySet<string> commonEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupStructs)
    {
        if (structure.LengthMode == "fixed")
        {
            Ensure(structure.FixedLength is > 0, $"Struct {structure.Name}: fixed struct must have positive fixedLength.");
        }

        var localEnums = (owningPacket?.Enums ?? Enumerable.Empty<EnumBlueprint>()).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var localStructs = (owningPacket?.Structures ?? Enumerable.Empty<StructureBlueprint>()).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var field in structure.Fields)
        {
            ValidateField(field, $"{structure.Scope}.{structure.Name}", structure.FixedLength, groupName, localEnums, localStructs, commonEnums, groupEnums, groupStructs);
        }
    }

    private static void ValidateField(
        WireFieldSpec field,
        string ownerLabel,
        int? ownerFixedLength,
        string groupName,
        IReadOnlySet<string> localEnums,
        IReadOnlySet<string> localStructs,
        IReadOnlySet<string> commonEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupEnums,
        IReadOnlyDictionary<string, HashSet<string>> groupStructs)
    {
        Ensure(AllowedFieldTypes.Contains(field.Type), $"{ownerLabel}.{field.Name}: unsupported field type '{field.Type}'.");
        Ensure(field.Offset >= 0, $"{ownerLabel}.{field.Name}: negative offset {field.Offset}.");

        if (ownerFixedLength is int fixedLen && field.Type != "struct[]")
        {
            Ensure(field.Offset < fixedLen, $"{ownerLabel}.{field.Name}: offset {field.Offset} >= fixedLength {fixedLen}.");
        }

        if (field.Bitfield is { } bf)
        {
            Ensure(bf.BitOffset is >= 0 and <= 7, $"{ownerLabel}.{field.Name}: bitOffset {bf.BitOffset} out of range.");
            Ensure(bf.BitWidth is >= 1 and <= 8, $"{ownerLabel}.{field.Name}: bitWidth {bf.BitWidth} out of range.");
        }

        if (field.Type == "enum")
        {
            Ensure(!string.IsNullOrWhiteSpace(field.EnumRef), $"{ownerLabel}.{field.Name}: enum field missing enumRef.");
            var enumRef = field.EnumRef!;
            if (enumRef.Contains('.', StringComparison.Ordinal))
            {
                var parts = enumRef.Split('.', 2);
                Ensure(groupEnums.TryGetValue(parts[0], out var targetSet) && targetSet.Contains(parts[1]), $"{ownerLabel}.{field.Name}: unresolved cross-group enumRef '{enumRef}'.");
            }
            else
            {
                var resolved = localEnums.Contains(enumRef)
                    || commonEnums.Contains(enumRef)
                    || (groupEnums.TryGetValue(groupName, out var gSet) && gSet.Contains(enumRef));
                Ensure(resolved, $"{ownerLabel}.{field.Name}: unresolved enumRef '{enumRef}'.");
            }
        }

        if (field.Type == "struct[]")
        {
            Ensure(field.Array is not null && !string.IsNullOrWhiteSpace(field.Array.ElementType), $"{ownerLabel}.{field.Name}: struct[] missing elementType.");
            var elem = field.Array!.ElementType;
            var isCustomEnumPacked = field.Array.CustomIndexer == true && commonEnums.Contains(elem);
            var resolved = isCustomEnumPacked
                || localStructs.Contains(elem)
                || (groupStructs.TryGetValue(groupName, out var gs) && gs.Contains(elem));
            Ensure(resolved, $"{ownerLabel}.{field.Name}: unresolved struct[] elementType '{elem}'.");
        }
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new CatalogValidationException(message);
        }
    }

    [GeneratedRegex("^0x[0-9A-F]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexByteRegex();
}
