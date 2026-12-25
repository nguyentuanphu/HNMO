// <copyright file="PacketDescription.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Buffers.Binary;
using System.Globalization;

/// <summary>Writes the values of a packet as text.</summary>
internal static class PacketDescription
{
    private const int SizeWithoutExtras = 5;

    /// <summary>Describes a packet.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="isExtended">Whether items are written as for extended clients.</param>
    /// <returns>The text.</returns>
    public static string Create(Packet packet, PacketDefinition definition, bool isExtended)
    {
        var text = new StringBuilder().Append(definition.Name);
        Append(text, packet.Bytes.Span, definition.Fields, 1, isExtended);
        return text.ToString();
    }

    /// <summary>Reads a number.</summary>
    /// <param name="data">The bytes of the packet, or of the part with the value.</param>
    /// <param name="field">The value.</param>
    /// <returns>The number; <c>null</c> if the bytes end before, or if it's no whole number.</returns>
    public static ulong? ReadNumber(ReadOnlySpan<byte> data, PacketField field)
    {
        var size = field.Type switch
        {
            "bool" or "u8" or "enum" => 1,
            "u16" => 2,
            "u32" => 4,
            "u64" => 8,
            _ => 0,
        };
        if (size == 0 || field.Offset + size > data.Length)
        {
            return null;
        }

        var bytes = data.Slice(field.Offset, size);
        ulong result = 0;
        for (var i = 0; i < size; i++)
        {
            result = (result << 8) | bytes[field.IsBigEndian ? i : size - 1 - i];
        }

        return field is { BitOffset: { } first, BitCount: { } count } ? (result >> first) & ((1UL << count) - 1) : result;
    }

    /// <summary>Gets the length of an item as extended clients get it.</summary>
    /// <param name="data">The item, and what follows.</param>
    /// <returns>The length in bytes, at most that of the data.</returns>
    public static int GetExtendedItemSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < SizeWithoutExtras)
        {
            return data.Length;
        }

        var extras = data[SizeWithoutExtras - 1];
        var size = SizeWithoutExtras;
        foreach (var flag in new[] { 0x01, 0x08, 0x10, 0x20 })
        {
            size += (extras & flag) != 0 ? 1 : 0;
        }

        if ((extras & 0x80) != 0 && size < data.Length)
        {
            size += 1 + (data[size] & 0xF);
        }

        return Math.Min(size, data.Length);
    }

    private static void Append(StringBuilder text, ReadOnlySpan<byte> data, IReadOnlyList<PacketField> fields, int depth, bool isExtended)
    {
        foreach (var field in fields)
        {
            text.AppendLine().Append(' ', 2 * depth).Append(field.Name).Append(": ");
            if (field.Elements is { } elements)
            {
                AppendList(text, data, field, elements, GetCount(data, fields, field), depth, isExtended);
            }
            else
            {
                text.Append(GetText(data, field));
            }
        }
    }

    private static ulong? GetCount(ReadOnlySpan<byte> data, IReadOnlyList<PacketField> fields, PacketField list)
        => list.FixedCount is { } count ? (ulong)count : fields.FirstOrDefault(x => x.Name == list.CountField) is { } counter ? ReadNumber(data, counter) : null;

    private static void AppendList(StringBuilder text, ReadOnlySpan<byte> data, PacketField list, PacketStructure elements, ulong? count, int depth, bool isExtended)
    {
        var rest = data[Math.Min(list.Offset, data.Length)..];
        for (ulong i = 0; !rest.IsEmpty && !(i >= count); i++)
        {
            var size = Math.Clamp(GetSize(rest, elements, count - i, isExtended), 1, rest.Length);
            text.AppendLine().Append(' ', 2 * (depth + 1)).Append(elements.Name).Append(CultureInfo.InvariantCulture, $" {i}:");
            Append(text, rest[..size], elements.Fields, depth + 2, isExtended);
            rest = rest[size..];
        }
    }

    private static int GetSize(ReadOnlySpan<byte> rest, PacketStructure element, ulong? elementsLeft, bool isExtended)
    {
        if (element.Length is { } length)
        {
            return length;
        }

        var last = element.Fields[^1];
        if (last.Elements is { Length: { } inner } && GetCount(rest, element.Fields, last) is { } count)
        {
            return last.Offset + (inner * (int)Math.Min(count, ushort.MaxValue));
        }

        return last.Type == "bytes" && isExtended && last.Offset <= rest.Length
            ? last.Offset + GetExtendedItemSize(rest[last.Offset..])
            : rest.Length / (int)Math.Clamp(elementsLeft ?? 1, 1, int.MaxValue);
    }

    private static string GetText(ReadOnlySpan<byte> data, PacketField field)
    {
        if (field.Offset >= data.Length)
        {
            return string.Empty;
        }

        var rest = data[field.Offset..];
        rest = rest[..Math.Min(field.Length ?? rest.Length, rest.Length)];
        switch (field.Type)
        {
            case "string" when !field.IsHidden:
                var end = rest.IndexOf((byte)0);
                return Encoding.UTF8.GetString(end < 0 ? rest : rest[..end]);
            case "f32" when rest.Length >= sizeof(float):
                return BinaryPrimitives.ReadSingleLittleEndian(rest).ToString(CultureInfo.InvariantCulture);
            case "f64" when rest.Length >= sizeof(double):
                return BinaryPrimitives.ReadDoubleLittleEndian(rest).ToString(CultureInfo.InvariantCulture);
        }

        return ReadNumber(data, field) is not { } number ? Packet.ToText(rest)
            : field.Type == "bool" ? (number != 0).ToString()
            : field.Names?.GetValueOrDefault(number) is { } name ? string.Create(CultureInfo.InvariantCulture, $"{number} ({name})")
            : number.ToString(CultureInfo.InvariantCulture);
    }
}
