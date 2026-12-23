// <copyright file="ByteExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.Buffers.Binary;

/// <summary>
/// Byte-slice, packet-header, and legacy integer conversion extension methods.
/// </summary>
public static class ArrayExtensions
{
    private const byte PrefixC1 = 0xC1;
    private const byte PrefixC2 = 0xC2;
    private const byte PrefixC3 = 0xC3;
    private const byte PrefixC4 = 0xC4;

    /// <summary>
    /// Decodes a NUL-terminated string starting at <paramref name="startIndex"/> up to <paramref name="maximumLength"/> bytes.
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Zero-based start offset.</param>
    /// <param name="maximumLength">Maximum number of bytes to inspect.</param>
    /// <param name="encoding">Text encoding used for decoding.</param>
    /// <returns>The decoded text without trailing NUL bytes.</returns>
    public static string ExtractString(this byte[] array, int startIndex, int maximumLength, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentNullException.ThrowIfNull(encoding);

        if (startIndex >= array.Length || maximumLength <= 0)
        {
            return string.Empty;
        }

        var available = Math.Min(maximumLength, array.Length - startIndex);
        return array.AsSpan(startIndex, available).ExtractString(encoding);
    }

    /// <summary>
    /// Decodes a NUL-terminated string from <paramref name="bytes"/>.
    /// </summary>
    /// <param name="bytes">The source span.</param>
    /// <param name="encoding">Text encoding used for decoding.</param>
    /// <returns>The decoded text stopping at the first <c>0x00</c> byte.</returns>
    public static string ExtractString(this ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        var nulIndex = bytes.IndexOf((byte)0);
        var slice = nulIndex >= 0 ? bytes[..nulIndex] : bytes;
        return encoding.GetString(slice);
    }

    /// <summary>
    /// Formats a byte array as uppercase space-separated hexadecimal pairs.
    /// </summary>
    /// <param name="array">The source bytes.</param>
    /// <returns>Hex string representation.</returns>
    public static string AsString(this byte[] array)
    {
        ArgumentNullException.ThrowIfNull(array);
        return array.AsSpan().AsString();
    }

    /// <summary>
    /// Formats a byte span as uppercase space-separated hexadecimal pairs.
    /// </summary>
    /// <param name="bytes">The source bytes.</param>
    /// <returns>Hex string representation.</returns>
    public static string AsString(this ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        var chars = new char[(bytes.Length * 3) - 1];
        const string HexDigits = "0123456789ABCDEF";
        for (var i = 0; i < bytes.Length; i++)
        {
            var value = bytes[i];
            var dest = i * 3;
            chars[dest] = HexDigits[value >> 4];
            chars[dest + 1] = HexDigits[value & 0x0F];
            if (i < bytes.Length - 1)
            {
                chars[dest + 2] = ' ';
            }
        }

        return new string(chars);
    }

    /// <summary>
    /// Reads a 32-bit unsigned integer at <paramref name="startIndex"/> in little-endian order.
    /// Legacy contract name retained for v1 parity (spec Q5).
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Start offset.</param>
    /// <returns>Decoded 32-bit unsigned value.</returns>
    public static uint MakeDwordBigEndian(this byte[] array, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        return BinaryPrimitives.ReadUInt32LittleEndian(array.AsSpan(startIndex, 4));
    }

    /// <summary>
    /// Reads a 32-bit unsigned integer at <paramref name="startIndex"/> in big-endian order.
    /// Legacy contract name retained for v1 parity (spec Q5).
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Start offset.</param>
    /// <returns>Decoded 32-bit unsigned value.</returns>
    public static uint MakeDwordSmallEndian(this byte[] array, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        return BinaryPrimitives.ReadUInt32BigEndian(array.AsSpan(startIndex, 4));
    }

    /// <summary>
    /// Reads a 16-bit unsigned integer at <paramref name="startIndex"/> in little-endian order.
    /// Legacy contract name retained for v1 parity (spec Q5).
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Start offset.</param>
    /// <returns>Decoded 16-bit unsigned value.</returns>
    public static ushort MakeWordBigEndian(this byte[] array, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        return BinaryPrimitives.ReadUInt16LittleEndian(array.AsSpan(startIndex, 2));
    }

    /// <summary>
    /// Reads a 16-bit unsigned integer at <paramref name="startIndex"/> in big-endian order.
    /// Legacy contract name retained for v1 parity (spec Q5).
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Start offset.</param>
    /// <returns>Decoded 16-bit unsigned value.</returns>
    public static ushort MakeWordSmallEndian(this byte[] array, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        return BinaryPrimitives.ReadUInt16BigEndian(array.AsSpan(startIndex, 2));
    }

    /// <summary>
    /// Safely reads a 16-bit unsigned integer in little-endian order, returning <c>0</c> if insufficient bytes exist.
    /// Legacy contract name retained for v1 parity (spec Q5).
    /// </summary>
    /// <param name="array">The source buffer.</param>
    /// <param name="startIndex">Start offset.</param>
    /// <returns>Decoded value or <c>0</c>.</returns>
    public static ushort TryMakeWordBigEndian(this byte[] array, int startIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        return array.Length <= startIndex + 1 ? (ushort)0 : array.MakeWordBigEndian(startIndex);
    }

    /// <summary>Gets the header size in bytes for a framing prefix (<c>C1</c>-<c>C4</c>).</summary>
    /// <param name="prefix">The first byte of the frame.</param>
    /// <returns><c>2</c> for <c>C1</c>/<c>C3</c>, <c>3</c> for <c>C2</c>/<c>C4</c>, or <c>0</c> for unknown prefixes.</returns>
    public static int GetPacketHeaderSize(this byte prefix) => prefix switch
    {
        PrefixC1 or PrefixC3 => 2,
        PrefixC2 or PrefixC4 => 3,
        _ => 0,
    };

    /// <summary>Gets the header size of <paramref name="packet"/>.</summary>
    /// <param name="packet">The packet buffer.</param>
    /// <returns>Header size in bytes, or <c>0</c> if unknown/empty.</returns>
    public static int GetPacketHeaderSize(this byte[] packet)
        => packet is { Length: > 0 } ? packet[0].GetPacketHeaderSize() : 0;

    /// <summary>Gets the header size of <paramref name="packet"/>.</summary>
    /// <param name="packet">The packet span.</param>
    /// <returns>Header size in bytes, or <c>0</c> if unknown/empty.</returns>
    public static int GetPacketHeaderSize(this ReadOnlySpan<byte> packet)
        => packet.IsEmpty ? 0 : packet[0].GetPacketHeaderSize();

    /// <summary>Gets the header size of <paramref name="packet"/>.</summary>
    /// <param name="packet">The packet sequence.</param>
    /// <returns>Header size in bytes, or <c>0</c> if unknown/empty.</returns>
    public static int GetPacketHeaderSize(this in ReadOnlySequence<byte> packet)
        => packet.IsEmpty ? 0 : packet.FirstSpan[0].GetPacketHeaderSize();

    /// <summary>Gets the packet opcode byte located immediately after the frame header.</summary>
    /// <param name="packet">The packet span.</param>
    /// <returns>The opcode byte.</returns>
    public static byte GetPacketType(this ReadOnlySpan<byte> packet)
    {
        var headerSize = packet.GetPacketHeaderSize();
        return headerSize > 0 && packet.Length > headerSize ? packet[headerSize] : (byte)0;
    }

    /// <summary>Gets the packet opcode byte located immediately after the frame header.</summary>
    /// <param name="packet">The packet array.</param>
    /// <returns>The opcode byte.</returns>
    public static byte GetPacketType(this byte[] packet)
        => packet.AsSpan().GetPacketType();

    /// <summary>Gets the packet opcode byte located immediately after the frame header.</summary>
    /// <param name="packet">The packet sequence.</param>
    /// <returns>The opcode byte.</returns>
    public static byte GetPacketType(this in ReadOnlySequence<byte> packet)
    {
        var headerSize = packet.GetPacketHeaderSize();
        if (headerSize == 0 || packet.Length <= headerSize)
        {
            return 0;
        }

        Span<byte> headerAndCode = stackalloc byte[4];
        var copyLen = (int)Math.Min(4, packet.Length);
        packet.Slice(0, copyLen).CopyTo(headerAndCode);
        return headerAndCode[headerSize];
    }

    /// <summary>Gets the packet sub-opcode byte located one byte after the opcode, or <c>0</c> if absent.</summary>
    /// <param name="packet">The packet span.</param>
    /// <returns>The sub-opcode byte or <c>0</c>.</returns>
    public static byte GetPacketSubType(this ReadOnlySpan<byte> packet)
    {
        var headerSize = packet.GetPacketHeaderSize();
        var index = headerSize + 1;
        return headerSize > 0 && packet.Length > index ? packet[index] : (byte)0;
    }

    /// <summary>Gets the packet sub-opcode byte located one byte after the opcode, or <c>0</c> if absent.</summary>
    /// <param name="packet">The packet array.</param>
    /// <returns>The sub-opcode byte or <c>0</c>.</returns>
    public static byte GetPacketSubType(this byte[] packet)
        => packet.AsSpan().GetPacketSubType();

    /// <summary>Gets the packet sub-opcode byte located one byte after the opcode, or <c>0</c> if absent.</summary>
    /// <param name="packet">The packet sequence.</param>
    /// <returns>The sub-opcode byte or <c>0</c>.</returns>
    public static byte GetPacketSubType(this in ReadOnlySequence<byte> packet)
    {
        var headerSize = packet.GetPacketHeaderSize();
        var index = headerSize + 1;
        if (headerSize == 0 || packet.Length <= index)
        {
            return 0;
        }

        Span<byte> prefix = stackalloc byte[5];
        var copyLen = (int)Math.Min(5, packet.Length);
        packet.Slice(0, copyLen).CopyTo(prefix);
        return prefix[index];
    }

    /// <summary>Reads the declared frame size from a packet header span.</summary>
    /// <param name="packet">Buffer containing at least the header bytes.</param>
    /// <returns>Declared size, or <c>0</c> when the prefix is unknown or buffer is too short.</returns>
    public static int GetPacketSize(this ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 2)
        {
            return 0;
        }

        return packet[0] switch
        {
            PrefixC1 or PrefixC3 => packet[1],
            PrefixC2 or PrefixC4 when packet.Length >= 3 => (packet[1] << 8) | packet[2],
            _ => 0,
        };
    }

    /// <summary>Reads the declared frame size from a packet array.</summary>
    /// <param name="packet">The packet array.</param>
    /// <returns>Declared size, or <c>0</c> if invalid.</returns>
    public static int GetPacketSize(this byte[] packet)
        => packet is null ? 0 : packet.AsSpan().GetPacketSize();

    /// <summary>Reads the declared frame size from a packet sequence.</summary>
    /// <param name="packet">The packet sequence.</param>
    /// <returns>Declared size, or <c>0</c> if invalid.</returns>
    public static int GetPacketSize(this in ReadOnlySequence<byte> packet)
    {
        if (packet.Length < 2)
        {
            return 0;
        }

        Span<byte> header = stackalloc byte[3];
        var copyLen = (int)Math.Min(3, packet.Length);
        packet.Slice(0, copyLen).CopyTo(header);
        return ((ReadOnlySpan<byte>)header[..copyLen]).GetPacketSize();
    }

    /// <summary>
    /// Writes <paramref name="packet"/>'s own length into its header, throwing instead of truncating (spec Q2).
    /// </summary>
    /// <param name="packet">Packet buffer whose header is updated in place.</param>
    public static void SetPacketSize(this Span<byte> packet) => packet.SetPacketSize(packet.Length);

    /// <summary>
    /// Writes <paramref name="size"/> into <paramref name="packet"/>'s header, throwing on overflow (spec Q2).
    /// </summary>
    /// <param name="packet">Packet buffer whose header is updated in place.</param>
    /// <param name="size">Frame length in bytes.</param>
    public static void SetPacketSize(this Span<byte> packet, int size)
    {
        if (packet.Length < 2)
        {
            throw new ArgumentException("Packet buffer is too short for a header.", nameof(packet));
        }

        switch (packet[0])
        {
            case PrefixC1 or PrefixC3:
                if (size is < 0 or > byte.MaxValue)
                {
                    throw new InvalidOperationException($"Packet size {size} exceeds the 1-byte limit (255) for 0x{packet[0]:X2} frames.");
                }

                packet[1] = (byte)size;
                break;

            case PrefixC2 or PrefixC4:
                if (packet.Length < 3)
                {
                    throw new ArgumentException("Packet buffer is too short for a 3-byte header.", nameof(packet));
                }

                if (size is < 0 or > ushort.MaxValue)
                {
                    throw new InvalidOperationException($"Packet size {size} exceeds the 2-byte limit (65535) for 0x{packet[0]:X2} frames.");
                }

                BinaryPrimitives.WriteUInt16BigEndian(packet.Slice(1, 2), (ushort)size);
                break;

            default:
                throw new ArgumentException($"Unknown packet header prefix 0x{packet[0]:X2}.", nameof(packet));
        }
    }

    /// <summary>Writes <paramref name="packet"/>'s length into its header, throwing on overflow (spec Q2).</summary>
    /// <param name="packet">Packet array.</param>
    public static void SetPacketSize(this byte[] packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        packet.AsSpan().SetPacketSize(packet.Length);
    }
}
