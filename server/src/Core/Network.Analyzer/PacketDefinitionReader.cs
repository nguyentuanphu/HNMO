// <copyright file="PacketDefinitionReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Globalization;
using System.Text.Json;

/// <summary>Reads the definitions of packets, from which the classes of the packets are made, too.</summary>
internal static class PacketDefinitionReader
{
    private static readonly string[] SharedFiles = ["common-enums.json", "s2c-shared-types.json"];

    /// <summary>Reads the packets of a kind of server.</summary>
    /// <param name="set">The kind of server.</param>
    /// <returns>The packets.</returns>
    public static IEnumerable<PacketDefinition> Read(PacketDefinitionSet set)
    {
        using var index = Open("index.json");
        string[] groups = set switch
        {
            PacketDefinitionSet.ConnectServer => ["ConnectServer"],
            PacketDefinitionSet.ChatServer => ["ChatServer"],
            _ => ["ClientToServer", "ServerToClient"],
        };

        var shared = new Names();
        foreach (var name in SharedFiles)
        {
            using var file = Open(name);
            shared = shared.With(file.RootElement);
        }

        var result = new List<PacketDefinition>();
        foreach (var name in groups.SelectMany(x => index.RootElement.GetProperty("groups").GetProperty(x).GetProperty("files").EnumerateArray()))
        {
            using var file = Open(name.GetString()!);
            var names = shared.With(file.RootElement);
            result.AddRange(file.RootElement.GetProperty("packets").EnumerateArray().Select(x => ReadPacket(x, names.With(x))));
        }

        return result;
    }

    private static JsonDocument Open(string name)
    {
        using var stream = typeof(PacketDefinitionReader).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The definitions of packets in {name} are missing.");
        return JsonDocument.Parse(stream);
    }

    private static PacketDefinition ReadPacket(JsonElement packet, Names names)
    {
        var name = packet.GetProperty("contractName").GetString()!;
        return new(
            name,
            packet.GetProperty("direction").GetString() switch { "c2s" => true, "s2c" => false, _ => null },
            ReadByte(packet.GetProperty("frame").GetString()!),
            ReadByte(packet.GetProperty("opcode").GetString()!),
            GetText(packet, "subcode") is { } subCode ? ReadByte(subCode) : null,
            GetNumber(packet, "fixedLength"),
            PacketAnalyzer.GetVersionOfName(name),
            ReadFields(packet, names));
    }

    private static List<PacketField> ReadFields(JsonElement parent, Names names) => [.. parent.GetProperty("fields").EnumerateArray().Select(x => ReadField(x, names))];

    private static PacketField ReadField(JsonElement field, Names names)
    {
        var bits = GetObject(field, "bitfield");
        var list = GetObject(field, "array");
        var element = list is { } value && names.Structures.TryGetValue(value.GetProperty("elementType").GetString()!, out var structure) ? structure : (JsonElement?)null;
        return new(
            field.GetProperty("name").GetString()!,
            field.GetProperty("offset").GetInt32(),
            field.GetProperty("type").GetString()!,
            GetText(field, "endian") == "be",
            GetNumber(field, "lengthBytes"),
            bits?.GetProperty("bitOffset").GetInt32(),
            bits?.GetProperty("bitWidth").GetInt32(),
            GetText(field, "transform") is not null,
            GetDefault(field),
            GetText(field, "enumRef") is { } enumeration ? names.Enumerations.GetValueOrDefault(enumeration) : null,
            element is { } found ? new(found.GetProperty("name").GetString()!, GetNumber(found, "fixedLength"), ReadFields(found, names)) : null,
            list is { } counted ? GetText(counted, "countField") : null,
            list is { } repeated && GetNumber(repeated, "fixedElementCount") is > 0 and var count ? count : null);
    }

    private static ulong? GetDefault(JsonElement field) => !field.TryGetProperty("defaultValue", out var value) ? null : value.ValueKind switch
    {
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        JsonValueKind.Number => value.GetUInt64(),
        _ => null,
    };

    private static byte ReadByte(string text) => byte.Parse(text.StartsWith("0x", StringComparison.Ordinal) ? text.AsSpan(2) : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string? GetText(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static int? GetNumber(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static JsonElement? GetObject(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private sealed class Names
    {
        public Dictionary<string, JsonElement> Structures { get; private init; } = [];

        public Dictionary<string, IReadOnlyDictionary<ulong, string>> Enumerations { get; private init; } = [];

        /// <summary>Adds what is defined in a file or a packet. It goes before what has the same name outside.</summary>
        public Names With(JsonElement parent)
        {
            var result = new Names { Structures = new(this.Structures), Enumerations = new(this.Enumerations) };
            foreach (var item in GetItems(parent, "structures"))
            {
                result.Structures[item.GetProperty("name").GetString()!] = item.Clone();
            }

            foreach (var item in GetItems(parent, "enums").Concat(GetItems(parent, "crossGroupEnumRefs")))
            {
                var values = new Dictionary<ulong, string>();
                foreach (var value in GetItems(item, "values"))
                {
                    values.TryAdd(value.GetProperty("value").GetUInt64(), value.GetProperty("name").GetString()!);
                }

                result.Enumerations[item.GetProperty("name").GetString()!] = values;
            }

            return result;
        }

        private static IEnumerable<JsonElement> GetItems(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
    }
}
