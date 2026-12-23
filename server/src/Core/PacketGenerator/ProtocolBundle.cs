// <copyright file="ProtocolBundle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402 // File may only contain a single type

namespace HNMO.Core.PacketGenerator;

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Represents a validated, in-memory HNMO unified packet specification bundle (<c>v1.1</c>).
/// </summary>
/// <param name="Manifest">The master index document.</param>
/// <param name="Headers">The 8 framing header specifications.</param>
/// <param name="CommonEnums">The shared enumerations in <c>HNMO.Network.Packets</c>.</param>
/// <param name="CrossGroupEnums">Cross-group enumeration reference descriptors.</param>
/// <param name="ServerToClientShared">Top-level shared structures and enumerations for <c>ServerToClient</c>.</param>
/// <param name="Groups">All protocol group shards keyed by group name (<c>ClientToServer</c>, <c>ServerToClient</c>, <c>ConnectServer</c>, <c>ChatServer</c>).</param>
public sealed record ProtocolBundle(
    ManifestDocument Manifest,
    IReadOnlyList<HeaderLayoutSpec> Headers,
    IReadOnlyList<EnumBlueprint> CommonEnums,
    IReadOnlyList<CrossGroupEnumSpec> CrossGroupEnums,
    SharedTypesDocument ServerToClientShared,
    IReadOnlyDictionary<string, IReadOnlyList<PacketShardDocument>> Groups);

/// <summary>
/// Represents <c>definitions/index.json</c>.
/// </summary>
public sealed record ManifestDocument
{
    /// <summary>Gets the JSON schema URI reference.</summary>
    [JsonPropertyName("$schema")]
    public string Schema { get; init; } = string.Empty;

    /// <summary>Gets the schema version discriminator.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Gets the document kind (<c>index</c>).</summary>
    [JsonPropertyName("documentKind")]
    public string DocumentKind { get; init; } = string.Empty;

    /// <summary>Gets the specification version (<c>v1.1</c>).</summary>
    [JsonPropertyName("specVersion")]
    public string SpecVersion { get; init; } = string.Empty;

    /// <summary>Gets the pinned commit identifier.</summary>
    [JsonPropertyName("pinnedCommit")]
    public string PinnedCommit { get; init; } = string.Empty;

    /// <summary>Gets the packet-fixes baseline commit identifier.</summary>
    [JsonPropertyName("fixesCommit")]
    public string FixesCommit { get; init; } = string.Empty;

    /// <summary>Gets the relative file name for framing headers.</summary>
    [JsonPropertyName("headersFile")]
    public string HeadersFile { get; init; } = string.Empty;

    /// <summary>Gets the relative file name for common enums.</summary>
    [JsonPropertyName("commonEnumsFile")]
    public string CommonEnumsFile { get; init; } = string.Empty;

    /// <summary>Gets the expected aggregate entity counts.</summary>
    [JsonPropertyName("totals")]
    public ManifestTotals Totals { get; init; } = new();

    /// <summary>Gets the group manifest map.</summary>
    [JsonPropertyName("groups")]
    public Dictionary<string, GroupManifestSpec> Groups { get; init; } = new();

    /// <summary>Gets opcode collision groups per protocol group.</summary>
    [JsonPropertyName("collisionGroups")]
    public Dictionary<string, Dictionary<string, List<string>>> CollisionGroups { get; init; } = new();

    /// <summary>Gets documented header byte aliases.</summary>
    [JsonPropertyName("headerByteAliases")]
    public List<string> HeaderByteAliases { get; init; } = new();

    /// <summary>Gets documented bit-aliased byte offsets.</summary>
    [JsonPropertyName("bitAliasedOffsets")]
    public List<string> BitAliasedOffsets { get; init; } = new();

    /// <summary>Gets applied FIX-NOW ledger entries.</summary>
    [JsonPropertyName("fixNowApplied")]
    public List<string> FixNowApplied { get; init; } = new();
}

/// <summary>
/// Aggregate counts declared in <c>index.json</c>.
/// </summary>
public sealed record ManifestTotals
{
    /// <summary>Gets the catalog packet count (705).</summary>
    [JsonPropertyName("catalogPackets")]
    public int CatalogPackets { get; init; }

    /// <summary>Gets the raw server extension packet count (1).</summary>
    [JsonPropertyName("rawExtensionPackets")]
    public int RawExtensionPackets { get; init; }

    /// <summary>Gets the total packet count (706).</summary>
    [JsonPropertyName("totalPackets")]
    public int TotalPackets { get; init; }

    /// <summary>Gets the framing header count (8).</summary>
    [JsonPropertyName("headers")]
    public int Headers { get; init; }

    /// <summary>Gets the common enum count (7).</summary>
    [JsonPropertyName("commonEnums")]
    public int CommonEnums { get; init; }

    /// <summary>Gets the top-level structure count (8).</summary>
    [JsonPropertyName("topLevelStructures")]
    public int TopLevelStructures { get; init; }

    /// <summary>Gets the packet-local structure count (62).</summary>
    [JsonPropertyName("packetLocalStructures")]
    public int PacketLocalStructures { get; init; }

    /// <summary>Gets the total structure count including framing headers (78).</summary>
    [JsonPropertyName("totalStructuresIncludingHeaders")]
    public int TotalStructuresIncludingHeaders { get; init; }

    /// <summary>Gets the top-level group enum count (33).</summary>
    [JsonPropertyName("topLevelEnums")]
    public int TopLevelEnums { get; init; }

    /// <summary>Gets the packet-local enum count (95).</summary>
    [JsonPropertyName("packetLocalEnums")]
    public int PacketLocalEnums { get; init; }

    /// <summary>Gets the total enum count including common enums (135).</summary>
    [JsonPropertyName("totalEnumsIncludingCommon")]
    public int TotalEnumsIncludingCommon { get; init; }
}

/// <summary>
/// Per-group manifest entry in <c>index.json</c>.
/// </summary>
public sealed record GroupManifestSpec
{
    /// <summary>Gets the target C# namespace for the group.</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the optional shared types file name.</summary>
    [JsonPropertyName("sharedTypesFile")]
    public string? SharedTypesFile { get; init; }

    /// <summary>Gets the shard file names belonging to this group.</summary>
    [JsonPropertyName("files")]
    public List<string> Files { get; init; } = new();

    /// <summary>Gets the expected catalog packet count.</summary>
    [JsonPropertyName("catalogPackets")]
    public int CatalogPackets { get; init; }

    /// <summary>Gets the expected raw extension packet count.</summary>
    [JsonPropertyName("rawExtensionPackets")]
    public int RawExtensionPackets { get; init; }

    /// <summary>Gets the expected total packet count.</summary>
    [JsonPropertyName("totalPackets")]
    public int TotalPackets { get; init; }

    /// <summary>Gets the expected top-level structure count.</summary>
    [JsonPropertyName("topLevelStructures")]
    public int TopLevelStructures { get; init; }

    /// <summary>Gets the expected packet-local structure count.</summary>
    [JsonPropertyName("packetLocalStructures")]
    public int PacketLocalStructures { get; init; }

    /// <summary>Gets the expected top-level enum count.</summary>
    [JsonPropertyName("topLevelEnums")]
    public int TopLevelEnums { get; init; }

    /// <summary>Gets the expected packet-local enum count.</summary>
    [JsonPropertyName("packetLocalEnums")]
    public int PacketLocalEnums { get; init; }
}

/// <summary>
/// Header count block in <c>packet-headers.json</c>.
/// </summary>
public sealed record HeaderCountsSpec
{
    /// <summary>Gets the framing header count.</summary>
    [JsonPropertyName("headers")]
    public int Headers { get; init; }
}

/// <summary>
/// Represents <c>definitions/packet-headers.json</c>.
/// </summary>
public sealed record PacketHeadersDocument
{
    /// <summary>Gets the JSON schema reference.</summary>
    [JsonPropertyName("$schema")]
    public string Schema { get; init; } = string.Empty;

    /// <summary>Gets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Gets the document kind (<c>headers</c>).</summary>
    [JsonPropertyName("documentKind")]
    public string DocumentKind { get; init; } = string.Empty;

    /// <summary>Gets the group name (<c>PacketHeaders</c>).</summary>
    [JsonPropertyName("group")]
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets the C# namespace (<c>HNMO.Network.Packets</c>).</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the pinned commit identifier.</summary>
    [JsonPropertyName("pinnedCommit")]
    public string PinnedCommit { get; init; } = string.Empty;

    /// <summary>Gets the packet-fixes commit identifier.</summary>
    [JsonPropertyName("fixesCommit")]
    public string FixesCommit { get; init; } = string.Empty;

    /// <summary>Gets the header count metadata.</summary>
    [JsonPropertyName("counts")]
    public HeaderCountsSpec Counts { get; init; } = new();

    /// <summary>Gets the 8 framing header specifications.</summary>
    [JsonPropertyName("headers")]
    public List<HeaderLayoutSpec> Headers { get; init; } = new();
}

/// <summary>
/// Represents one framing header (<c>C1Header</c> .. <c>C4HeaderWithSubCode</c>).
/// </summary>
public sealed record HeaderLayoutSpec
{
    /// <summary>Gets the header struct name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the scope (<c>PacketHeaders</c>).</summary>
    [JsonPropertyName("scope")]
    public string Scope { get; init; } = string.Empty;

    /// <summary>Gets the frame prefix (<c>C1</c>, <c>C2</c>, <c>C3</c>, <c>C4</c>).</summary>
    [JsonPropertyName("frame")]
    public string Frame { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the header includes a subcode byte.</summary>
    [JsonPropertyName("hasSubCode")]
    public bool HasSubCode { get; init; }

    /// <summary>Gets the fixed byte size of the header (3, 4, or 5).</summary>
    [JsonPropertyName("fixedLength")]
    public int FixedLength { get; init; }

    /// <summary>Gets the hex frame byte literal (<c>0xC1</c>..<c>0xC4</c>).</summary>
    [JsonPropertyName("frameByte")]
    public string FrameByte { get; init; } = string.Empty;

    /// <summary>Gets the default wire cipher kind.</summary>
    [JsonPropertyName("defaultWireEncryption")]
    public string DefaultWireEncryption { get; init; } = string.Empty;

    /// <summary>Gets the length field width in bytes (1 or 2).</summary>
    [JsonPropertyName("lengthFieldWidth")]
    public int LengthFieldWidth { get; init; }

    /// <summary>Gets the length field endianness (<c>be</c> or <see langword="null"/>).</summary>
    [JsonPropertyName("lengthFieldEndian")]
    public string? LengthFieldEndian { get; init; }

    /// <summary>Gets the byte offset of <c>Code</c>.</summary>
    [JsonPropertyName("codeOffset")]
    public int CodeOffset { get; init; }

    /// <summary>Gets the byte offset of <c>SubCode</c>, if present.</summary>
    [JsonPropertyName("subCodeOffset")]
    public int? SubCodeOffset { get; init; }

    /// <summary>Gets the header field definitions.</summary>
    [JsonPropertyName("fields")]
    public List<WireFieldSpec> Fields { get; init; } = new();
}

/// <summary>
/// Count metadata in <c>common-enums.json</c>.
/// </summary>
public sealed record CommonEnumCountsSpec
{
    /// <summary>Gets the common enum count.</summary>
    [JsonPropertyName("enums")]
    public int Enums { get; init; }

    /// <summary>Gets the cross-group enum reference count.</summary>
    [JsonPropertyName("crossGroupEnumRefs")]
    public int CrossGroupEnumRefs { get; init; }
}

/// <summary>
/// Represents <c>definitions/common-enums.json</c>.
/// </summary>
public sealed record CommonEnumsDocument
{
    /// <summary>Gets the JSON schema reference.</summary>
    [JsonPropertyName("$schema")]
    public string Schema { get; init; } = string.Empty;

    /// <summary>Gets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Gets the document kind (<c>commonEnums</c>).</summary>
    [JsonPropertyName("documentKind")]
    public string DocumentKind { get; init; } = string.Empty;

    /// <summary>Gets the group name (<c>CommonEnums</c>).</summary>
    [JsonPropertyName("group")]
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets the C# namespace (<c>HNMO.Network.Packets</c>).</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the pinned commit identifier.</summary>
    [JsonPropertyName("pinnedCommit")]
    public string PinnedCommit { get; init; } = string.Empty;

    /// <summary>Gets the packet-fixes commit identifier.</summary>
    [JsonPropertyName("fixesCommit")]
    public string FixesCommit { get; init; } = string.Empty;

    /// <summary>Gets the count metadata.</summary>
    [JsonPropertyName("counts")]
    public CommonEnumCountsSpec Counts { get; init; } = new();

    /// <summary>Gets the shared enum definitions.</summary>
    [JsonPropertyName("enums")]
    public List<EnumBlueprint> Enums { get; init; } = new();

    /// <summary>Gets cross-group enum reference metadata.</summary>
    [JsonPropertyName("crossGroupEnumRefs")]
    public List<CrossGroupEnumSpec> CrossGroupEnumRefs { get; init; } = new();
}

/// <summary>
/// Cross-group enumeration descriptor in <c>common-enums.json</c>.
/// </summary>
public sealed record CrossGroupEnumSpec
{
    /// <summary>Gets the enum type name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the protocol group that owns the enum definition.</summary>
    [JsonPropertyName("definedInGroup")]
    public string DefinedInGroup { get; init; } = string.Empty;

    /// <summary>Gets the C# namespace of the enum.</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the referencing packet fields.</summary>
    [JsonPropertyName("referencedBy")]
    public List<string> ReferencedBy { get; init; } = new();

    /// <summary>Gets the enum member values.</summary>
    [JsonPropertyName("values")]
    public List<EnumEntrySpec> Values { get; init; } = new();
}

/// <summary>
/// Count metadata in <c>s2c-shared-types.json</c>.
/// </summary>
public sealed record SharedTypesCountsSpec
{
    /// <summary>Gets the top-level structure count.</summary>
    [JsonPropertyName("topLevelStructures")]
    public int TopLevelStructures { get; init; }

    /// <summary>Gets the top-level enum count.</summary>
    [JsonPropertyName("topLevelEnums")]
    public int TopLevelEnums { get; init; }
}

/// <summary>
/// Represents <c>definitions/s2c-shared-types.json</c>.
/// </summary>
public sealed record SharedTypesDocument
{
    /// <summary>Gets the JSON schema reference.</summary>
    [JsonPropertyName("$schema")]
    public string Schema { get; init; } = string.Empty;

    /// <summary>Gets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Gets the document kind (<c>sharedTypes</c>).</summary>
    [JsonPropertyName("documentKind")]
    public string DocumentKind { get; init; } = string.Empty;

    /// <summary>Gets the owning protocol group.</summary>
    [JsonPropertyName("group")]
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets the C# namespace.</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the pinned commit identifier.</summary>
    [JsonPropertyName("pinnedCommit")]
    public string PinnedCommit { get; init; } = string.Empty;

    /// <summary>Gets the packet-fixes commit identifier.</summary>
    [JsonPropertyName("fixesCommit")]
    public string FixesCommit { get; init; } = string.Empty;

    /// <summary>Gets the count metadata.</summary>
    [JsonPropertyName("counts")]
    public SharedTypesCountsSpec Counts { get; init; } = new();

    /// <summary>Gets the shared structures.</summary>
    [JsonPropertyName("structures")]
    public List<StructureBlueprint> Structures { get; init; } = new();

    /// <summary>Gets the shared enumerations.</summary>
    [JsonPropertyName("enums")]
    public List<EnumBlueprint> Enums { get; init; } = new();
}

/// <summary>
/// Represents a packet group shard JSON file (<c>documentKind == "packetGroup"</c>).
/// </summary>
public sealed record PacketShardDocument
{
    /// <summary>Gets the source file name for deterministic output naming.</summary>
    [JsonIgnore]
    public string SourceFileName { get; init; } = string.Empty;

    /// <summary>Gets the JSON schema reference.</summary>
    [JsonPropertyName("$schema")]
    public string Schema { get; init; } = string.Empty;

    /// <summary>Gets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Gets the document kind (<c>packetGroup</c>).</summary>
    [JsonPropertyName("documentKind")]
    public string DocumentKind { get; init; } = string.Empty;

    /// <summary>Gets the protocol group name.</summary>
    [JsonPropertyName("group")]
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets the optional domain shard name.</summary>
    [JsonPropertyName("domain")]
    public string? Domain { get; init; }

    /// <summary>Gets the C# namespace.</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the pinned commit identifier.</summary>
    [JsonPropertyName("pinnedCommit")]
    public string PinnedCommit { get; init; } = string.Empty;

    /// <summary>Gets the packet-fixes commit identifier.</summary>
    [JsonPropertyName("fixesCommit")]
    public string FixesCommit { get; init; } = string.Empty;

    /// <summary>Gets shard-level counts.</summary>
    [JsonPropertyName("counts")]
    public ShardCountsSpec Counts { get; init; } = new();

    /// <summary>Gets top-level structures declared in this shard.</summary>
    [JsonPropertyName("structures")]
    public List<StructureBlueprint> Structures { get; init; } = new();

    /// <summary>Gets top-level enumerations declared in this shard.</summary>
    [JsonPropertyName("enums")]
    public List<EnumBlueprint> Enums { get; init; } = new();

    /// <summary>Gets packet blueprints declared in this shard.</summary>
    [JsonPropertyName("packets")]
    public List<PacketBlueprint> Packets { get; init; } = new();
}

/// <summary>
/// Shard-level count metadata.
/// </summary>
public sealed record ShardCountsSpec
{
    /// <summary>Gets catalog packet count in shard.</summary>
    [JsonPropertyName("catalogPackets")]
    public int CatalogPackets { get; init; }

    /// <summary>Gets raw extension packet count in shard.</summary>
    [JsonPropertyName("rawExtensionPackets")]
    public int RawExtensionPackets { get; init; }

    /// <summary>Gets total packet count in shard.</summary>
    [JsonPropertyName("totalPackets")]
    public int TotalPackets { get; init; }

    /// <summary>Gets top-level structure count in shard.</summary>
    [JsonPropertyName("topLevelStructures")]
    public int TopLevelStructures { get; init; }

    /// <summary>Gets packet-local structure count in shard.</summary>
    [JsonPropertyName("packetLocalStructures")]
    public int PacketLocalStructures { get; init; }

    /// <summary>Gets top-level enum count in shard.</summary>
    [JsonPropertyName("topLevelEnums")]
    public int TopLevelEnums { get; init; }

    /// <summary>Gets packet-local enum count in shard.</summary>
    [JsonPropertyName("packetLocalEnums")]
    public int PacketLocalEnums { get; init; }
}

/// <summary>
/// Represents an enumeration definition (<c>enumDef</c>).
/// </summary>
public sealed record EnumBlueprint
{
    /// <summary>Gets the enum identifier.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the placement scope (<c>CommonEnums</c>, <c>group</c>, or packet name).</summary>
    [JsonPropertyName("scope")]
    public string Scope { get; init; } = string.Empty;

    /// <summary>Gets the C# namespace.</summary>
    [JsonPropertyName("csharpNamespace")]
    public string CSharpNamespace { get; init; } = string.Empty;

    /// <summary>Gets the wire width (<c>u8</c>).</summary>
    [JsonPropertyName("wireType")]
    public string WireType { get; init; } = string.Empty;

    /// <summary>Gets the C# underlying integer type (<c>int</c>).</summary>
    [JsonPropertyName("csharpUnderlyingType")]
    public string CSharpUnderlyingType { get; init; } = string.Empty;

    /// <summary>Gets the ordered member entries.</summary>
    [JsonPropertyName("values")]
    public List<EnumEntrySpec> Values { get; init; } = new();
}

/// <summary>
/// Represents one named value of an <see cref="EnumBlueprint"/>.
/// </summary>
public sealed record EnumEntrySpec
{
    /// <summary>Gets the enum member name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the numeric enum value.</summary>
    [JsonPropertyName("value")]
    public int Value { get; init; }
}

/// <summary>
/// Represents a shared or packet-local structure definition (<c>structDef</c>).
/// </summary>
public sealed record StructureBlueprint
{
    /// <summary>Gets the structure name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the scope (<c>group</c> or owning packet name).</summary>
    [JsonPropertyName("scope")]
    public string Scope { get; init; } = string.Empty;

    /// <summary>Gets the length mode (<c>fixed</c> or <c>variable</c>).</summary>
    [JsonPropertyName("lengthMode")]
    public string LengthMode { get; init; } = string.Empty;

    /// <summary>Gets the fixed byte length, or <see langword="null"/> when variable.</summary>
    [JsonPropertyName("fixedLength")]
    public int? FixedLength { get; init; }

    /// <summary>Gets the structure fields.</summary>
    [JsonPropertyName("fields")]
    public List<WireFieldSpec> Fields { get; init; } = new();

    /// <summary>Gets optional reserved byte offsets.</summary>
    [JsonPropertyName("reservedBytes")]
    public List<int>? ReservedBytes { get; init; }
}

/// <summary>
/// Represents a packet definition (<c>packetDef</c>).
/// </summary>
public sealed record PacketBlueprint
{
    /// <summary>Gets the canonical packet ID.</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the public contract struct name.</summary>
    [JsonPropertyName("contractName")]
    public string ContractName { get; init; } = string.Empty;

    /// <summary>Gets the wire direction (<c>c2s</c>, <c>s2c</c>, <c>bidi</c>).</summary>
    [JsonPropertyName("direction")]
    public string Direction { get; init; } = string.Empty;

    /// <summary>Gets the frame type (<c>C1</c>, <c>C2</c>, <c>C3</c>, <c>C4</c>).</summary>
    [JsonPropertyName("frame")]
    public string Frame { get; init; } = string.Empty;

    /// <summary>Gets the framing header struct name.</summary>
    [JsonPropertyName("headerType")]
    public string HeaderType { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the packet reserves a subcode slot.</summary>
    [JsonPropertyName("hasSubCode")]
    public bool HasSubCode { get; init; }

    /// <summary>Gets the header byte count (3, 4, or 5).</summary>
    [JsonPropertyName("headerBytes")]
    public int HeaderBytes { get; init; }

    /// <summary>Gets the hex opcode string (<c>0xNN</c>).</summary>
    [JsonPropertyName("opcode")]
    public string Opcode { get; init; } = string.Empty;

    /// <summary>Gets the hex subcode string (<c>0xNN</c>) or <see langword="null"/>.</summary>
    [JsonPropertyName("subcode")]
    public string? Subcode { get; init; }

    /// <summary>Gets an optional note when subcode is unspecified.</summary>
    [JsonPropertyName("subcodeNote")]
    public string? SubcodeNote { get; init; }

    /// <summary>Gets the wire key (<c>NN</c> or <c>NN:MM</c>).</summary>
    [JsonPropertyName("wireKey")]
    public string WireKey { get; init; } = string.Empty;

    /// <summary>Gets the length mode (<c>fixed</c> or <c>variable</c>).</summary>
    [JsonPropertyName("lengthMode")]
    public string LengthMode { get; init; } = string.Empty;

    /// <summary>Gets the fixed wire byte length, or <see langword="null"/> when variable.</summary>
    [JsonPropertyName("fixedLength")]
    public int? FixedLength { get; init; }

    /// <summary>Gets the minimum valid wire length.</summary>
    [JsonPropertyName("minLength")]
    public int MinLength { get; init; }

    /// <summary>Gets a value indicating whether C3/C4 block encryption is required.</summary>
    [JsonPropertyName("encrypted")]
    public bool Encrypted { get; init; }

    /// <summary>Gets the wire encryption mode.</summary>
    [JsonPropertyName("wireEncryption")]
    public string WireEncryption { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the inbound server handler requires encryption.</summary>
    [JsonPropertyName("handlerExpectsEncrypted")]
    public bool? HandlerExpectsEncrypted { get; init; }

    /// <summary>Gets the definition source (<c>catalog</c> or <c>raw-server-extension</c>).</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; } = string.Empty;

    /// <summary>Gets the C# generation mode (<c>standard</c>, <c>custom-partial</c>, <c>raw-only</c>).</summary>
    [JsonPropertyName("codegenMode")]
    public string CodegenMode { get; init; } = string.Empty;

    /// <summary>Gets the desktop interop binding mode (<c>generated</c>, <c>excluded-struct-array</c>, <c>not-applicable</c>).</summary>
    [JsonPropertyName("desktopBinding")]
    public string DesktopBinding { get; init; } = string.Empty;

    /// <summary>Gets the optional collision group key.</summary>
    [JsonPropertyName("collisionGroup")]
    public string? CollisionGroup { get; init; }

    /// <summary>Gets the optional JSON multiplex discriminator.</summary>
    [JsonPropertyName("multiplexDiscriminator")]
    public MultiplexRuleSpec? MultiplexDiscriminator { get; init; }

    /// <summary>Gets a value indicating whether the packet holds two fixed-slot structure arrays.</summary>
    [JsonPropertyName("dualFixedSlotArrays")]
    public bool? DualFixedSlotArrays { get; init; }

    /// <summary>Gets an optional custom layout explanation.</summary>
    [JsonPropertyName("customLayoutNote")]
    public string? CustomLayoutNote { get; init; }

    /// <summary>Gets realm and client version applicability metadata.</summary>
    [JsonPropertyName("versions")]
    public VersionRuleSpec Versions { get; init; } = new();

    /// <summary>Gets the packet fields.</summary>
    [JsonPropertyName("fields")]
    public List<WireFieldSpec> Fields { get; init; } = new();

    /// <summary>Gets optional reserved byte offsets.</summary>
    [JsonPropertyName("reservedBytes")]
    public List<int>? ReservedBytes { get; init; }

    /// <summary>Gets optional packet-local structures.</summary>
    [JsonPropertyName("structures")]
    public List<StructureBlueprint>? Structures { get; init; }

    /// <summary>Gets optional packet-local enumerations.</summary>
    [JsonPropertyName("enums")]
    public List<EnumBlueprint>? Enums { get; init; }
}

/// <summary>
/// Represents a packet or structure field (<c>fieldDef</c>).
/// </summary>
public sealed record WireFieldSpec
{
    /// <summary>Gets the field contract name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the zero-based byte offset from start of packet or structure.</summary>
    [JsonPropertyName("offset")]
    public int Offset { get; init; }

    /// <summary>Gets the normalized field type (<c>bool</c>, <c>u8</c>, <c>u16</c>, <c>u32</c>, <c>u64</c>, <c>f32</c>, <c>f64</c>, <c>enum</c>, <c>string</c>, <c>bytes</c>, <c>struct[]</c>).</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    /// <summary>Gets the web client wire type name.</summary>
    [JsonPropertyName("webWireType")]
    public string WebWireType { get; init; } = string.Empty;

    /// <summary>Gets the integer/float endianness (<c>le</c> or <c>be</c>).</summary>
    [JsonPropertyName("endian")]
    public string? Endian { get; init; }

    /// <summary>Gets the text encoding (<c>utf-8</c>).</summary>
    [JsonPropertyName("encoding")]
    public string? Encoding { get; init; }

    /// <summary>Gets a value indicating whether a string is NUL-terminated.</summary>
    [JsonPropertyName("nullTerminated")]
    public bool? NullTerminated { get; init; }

    /// <summary>Gets the fixed byte length of a <c>string</c> or <c>bytes</c> slice.</summary>
    [JsonPropertyName("lengthBytes")]
    public int? LengthBytes { get; init; }

    /// <summary>Gets the maximum allowed byte length of a bounded variable slice.</summary>
    [JsonPropertyName("maxLengthBytes")]
    public int? MaxLengthBytes { get; init; }

    /// <summary>Gets the sibling field holding the byte length.</summary>
    [JsonPropertyName("lengthField")]
    public string? LengthField { get; init; }

    /// <summary>Gets a value indicating whether the field has variable wire length.</summary>
    [JsonPropertyName("variable")]
    public bool? Variable { get; init; }

    /// <summary>Gets optional bit-slice packing metadata.</summary>
    [JsonPropertyName("bitfield")]
    public BitSliceSpec? Bitfield { get; init; }

    /// <summary>Gets a value indicating whether web metadata omits bit length on shifted byte fields.</summary>
    [JsonPropertyName("webLengthOmitted")]
    public bool? WebLengthOmitted { get; init; }

    /// <summary>Gets the referenced enumeration name for <c>enum</c> fields.</summary>
    [JsonPropertyName("enumRef")]
    public string? EnumRef { get; init; }

    /// <summary>Gets repeated structure metadata for <c>struct[]</c> fields.</summary>
    [JsonPropertyName("array")]
    public RepeatedSliceSpec? Array { get; init; }

    /// <summary>Gets a value indicating whether a partial class provides custom property logic.</summary>
    [JsonPropertyName("customIndexer")]
    public bool? CustomIndexer { get; init; }

    /// <summary>Gets optional payload obfuscation transform metadata (<c>xor3-utf8</c>, <c>xor3-ascii-digits</c>).</summary>
    [JsonPropertyName("transform")]
    public string? Transform { get; init; }

    /// <summary>Gets the normalized scalar default value, if declared.</summary>
    [JsonPropertyName("defaultValue")]
    public JsonElement? DefaultValue { get; init; }

    /// <summary>Gets the symbolic enum default expression, if declared.</summary>
    [JsonPropertyName("defaultSymbol")]
    public string? DefaultSymbol { get; init; }

    /// <summary>Gets raw formatting metadata for web descriptor default emission.</summary>
    [JsonPropertyName("defaultNote")]
    public string? DefaultNote { get; init; }

    /// <summary>Gets an optional field note.</summary>
    [JsonPropertyName("note")]
    public string? Note { get; init; }
}

/// <summary>
/// Bitfield packing specification (<c>bitfieldSpec</c>).
/// </summary>
public sealed record BitSliceSpec
{
    /// <summary>Gets the LSB bit shift (<c>0..7</c>).</summary>
    [JsonPropertyName("bitOffset")]
    public int BitOffset { get; init; }

    /// <summary>Gets the bit width (<c>1..8</c>).</summary>
    [JsonPropertyName("bitWidth")]
    public int BitWidth { get; init; }
}

/// <summary>
/// Repeated structure array specification (<c>arraySpec</c>).
/// </summary>
public sealed record RepeatedSliceSpec
{
    /// <summary>Gets the element structure (or packed enum) name.</summary>
    [JsonPropertyName("elementType")]
    public string ElementType { get; init; } = string.Empty;

    /// <summary>Gets the optional sibling field holding the element count.</summary>
    [JsonPropertyName("countField")]
    public string? CountField { get; init; }

    /// <summary>Gets the optional fixed element count.</summary>
    [JsonPropertyName("fixedElementCount")]
    public int? FixedElementCount { get; init; }

    /// <summary>Gets a value indicating whether indexing is implemented in a custom partial struct.</summary>
    [JsonPropertyName("customIndexer")]
    public bool? CustomIndexer { get; init; }
}

/// <summary>
/// Realm and client version support rule (<c>versionInfo</c>).
/// </summary>
public sealed record VersionRuleSpec
{
    /// <summary>Gets minimum client version string.</summary>
    [JsonPropertyName("minClient")]
    public string? MinClient { get; init; }

    /// <summary>Gets maximum client version string.</summary>
    [JsonPropertyName("maxClient")]
    public string? MaxClient { get; init; }

    /// <summary>Gets client language filter.</summary>
    [JsonPropertyName("language")]
    public string? Language { get; init; }

    /// <summary>Gets whether an inbound server handler is registered.</summary>
    [JsonPropertyName("handlerPresent")]
    public bool? HandlerPresent { get; init; }

    /// <summary>Gets the 4-realm support flags.</summary>
    [JsonPropertyName("realms")]
    public RealmMatrixSpec Realms { get; init; } = new();

    /// <summary>Gets whether the packet originates from 0.75/0.95 eras.</summary>
    [JsonPropertyName("legacy075_095")]
    public bool Legacy075Or095 { get; init; }

    /// <summary>Gets an optional Classic 0.97d note.</summary>
    [JsonPropertyName("classic097dClientNote")]
    public string? Classic097dClientNote { get; init; }

    /// <summary>Gets an optional version note.</summary>
    [JsonPropertyName("note")]
    public string? Note { get; init; }
}

/// <summary>
/// Four-realm applicability flags (<c>realmSupport</c>).
/// </summary>
public sealed record RealmMatrixSpec
{
    /// <summary>Gets whether Season 6.3 is supported.</summary>
    [JsonPropertyName("s63")]
    public bool Season63 { get; init; }

    /// <summary>Gets whether Season 9 is supported.</summary>
    [JsonPropertyName("s9")]
    public bool Season9 { get; init; }

    /// <summary>Gets whether Arena is supported.</summary>
    [JsonPropertyName("arena")]
    public bool Arena { get; init; }

    /// <summary>Gets whether Classic 0.97d is supported.</summary>
    [JsonPropertyName("classic097d")]
    public bool Classic097d { get; init; }
}

/// <summary>
/// JSON top-level key discriminator for multiplexed wire codes (<c>multiplexDiscriminator</c>).
/// </summary>
public sealed record MultiplexRuleSpec
{
    /// <summary>Gets the multiplexing strategy (<c>json-top-level-key</c>).</summary>
    [JsonPropertyName("strategy")]
    public string Strategy { get; init; } = string.Empty;

    /// <summary>Gets the JSON payload field name.</summary>
    [JsonPropertyName("jsonField")]
    public string JsonField { get; init; } = string.Empty;

    /// <summary>Gets required top-level JSON keys.</summary>
    [JsonPropertyName("requiredJsonKeys")]
    public List<string> RequiredJsonKeys { get; init; } = new();

    /// <summary>Gets forbidden top-level JSON keys.</summary>
    [JsonPropertyName("forbiddenJsonKeys")]
    public List<string>? ForbiddenJsonKeys { get; init; }

    /// <summary>Gets the documented JSON payload shape.</summary>
    [JsonPropertyName("payloadShape")]
    public string PayloadShape { get; init; } = string.Empty;
}
