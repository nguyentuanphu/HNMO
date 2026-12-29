// <copyright file="ByteSpanExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Packets;

using System;
using System.Text;

/// <summary>
/// Bitfield, UTF-8 string, and hex-formatting extension helpers over <see cref="Span{T}"/> and <see cref="ReadOnlySpan{T}"/>.
/// </summary>
public static class ByteSpanExtensions
{
    /// <summary>
    /// Reads a single boolean bit from <c>buffer[0]</c> at <paramref name="bitOffset"/> (<c>0..7</c>).
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="bitOffset">Zero-based bit position within <c>buffer[0]</c>.</param>
    /// <returns><see langword="true"/> when the bit is set; otherwise <see langword="false"/>.</returns>
    public static bool GetBoolean(this ReadOnlySpan<byte> buffer, int bitOffset = 0)
        => ((buffer[0] >> bitOffset) & 1) == 1;

    /// <summary>
    /// Reads a single boolean bit from <c>buffer[0]</c> at <paramref name="bitOffset"/> (<c>0..7</c>).
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="bitOffset">Zero-based bit position within <c>buffer[0]</c>.</param>
    /// <returns><see langword="true"/> when the bit is set; otherwise <see langword="false"/>.</returns>
    public static bool GetBoolean(this Span<byte> buffer, int bitOffset = 0)
        => ((ReadOnlySpan<byte>)buffer).GetBoolean(bitOffset);

    /// <summary>
    /// Writes a single boolean bit into <c>buffer[0]</c> at <paramref name="bitOffset"/> (<c>0..7</c>), preserving all other bits.
    /// </summary>
    /// <param name="buffer">Target byte span.</param>
    /// <param name="value">Boolean flag to store.</param>
    /// <param name="bitOffset">Zero-based bit position within <c>buffer[0]</c>.</param>
    public static void SetBoolean(this Span<byte> buffer, bool value, int bitOffset = 0)
    {
        byte bitMask = (byte)(1 << bitOffset);
        if (value)
        {
            buffer[0] |= bitMask;
        }
        else
        {
            buffer[0] = (byte)(buffer[0] & ~bitMask);
        }
    }

    /// <summary>
    /// Extracts a <paramref name="bitCount"/>-wide unsigned sub-byte value from <c>buffer[0]</c> shifted right by <paramref name="bitOffset"/>.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="bitCount">Width in bits (<c>1..8</c>).</param>
    /// <param name="bitOffset">LSB shift (<c>0..7</c>).</param>
    /// <returns>The extracted unsigned value.</returns>
    public static byte GetByteValue(this ReadOnlySpan<byte> buffer, int bitCount, int bitOffset = 0)
    {
        int rawMask = (1 << bitCount) - 1;
        return (byte)((buffer[0] >> bitOffset) & rawMask);
    }

    /// <summary>
    /// Extracts a <paramref name="bitCount"/>-wide unsigned sub-byte value from <c>buffer[0]</c> shifted right by <paramref name="bitOffset"/>.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="bitCount">Width in bits (<c>1..8</c>).</param>
    /// <param name="bitOffset">LSB shift (<c>0..7</c>).</param>
    /// <returns>The extracted unsigned value.</returns>
    public static byte GetByteValue(this Span<byte> buffer, int bitCount, int bitOffset = 0)
        => ((ReadOnlySpan<byte>)buffer).GetByteValue(bitCount, bitOffset);

    /// <summary>
    /// Writes a <paramref name="bitCount"/>-wide unsigned sub-byte value into <c>buffer[0]</c> at <paramref name="bitOffset"/>, preserving surrounding bits.
    /// </summary>
    /// <param name="buffer">Target byte span.</param>
    /// <param name="value">Sub-byte value to pack.</param>
    /// <param name="bitCount">Width in bits (<c>1..8</c>).</param>
    /// <param name="bitOffset">LSB shift (<c>0..7</c>).</param>
    public static void SetByteValue(this Span<byte> buffer, byte value, int bitCount, int bitOffset = 0)
    {
        byte shiftedMask = (byte)(((1 << bitCount) - 1) << bitOffset);
        buffer[0] = (byte)((buffer[0] & ~shiftedMask) | ((value << bitOffset) & shiftedMask));
    }

    /// <summary>
    /// Decodes a NUL-terminated string from <paramref name="buffer"/> starting at <paramref name="offset"/> and reading at most <paramref name="maximumBytes"/> bytes.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="offset">Starting byte index.</param>
    /// <param name="maximumBytes">Maximum number of bytes to inspect.</param>
    /// <param name="encoding">Character encoding.</param>
    /// <returns>The decoded managed string.</returns>
    public static string ExtractString(this ReadOnlySpan<byte> buffer, int offset, int maximumBytes, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        if (offset >= buffer.Length || maximumBytes <= 0)
        {
            return string.Empty;
        }

        int boundedBytes = Math.Min(maximumBytes, buffer.Length - offset);
        var window = buffer.Slice(offset, boundedBytes);
        int zeroPos = window.IndexOf((byte)0);
        if (zeroPos >= 0)
        {
            window = window[..zeroPos];
        }

        return window.IsEmpty ? string.Empty : encoding.GetString(window);
    }

    /// <summary>
    /// Decodes a NUL-terminated string from <paramref name="buffer"/> starting at <paramref name="offset"/> and reading at most <paramref name="maximumBytes"/> bytes.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="offset">Starting byte index.</param>
    /// <param name="maximumBytes">Maximum number of bytes to inspect.</param>
    /// <param name="encoding">Character encoding.</param>
    /// <returns>The decoded managed string.</returns>
    public static string ExtractString(this Span<byte> buffer, int offset, int maximumBytes, Encoding encoding)
        => ((ReadOnlySpan<byte>)buffer).ExtractString(offset, maximumBytes, encoding);

    /// <summary>
    /// Decodes a NUL-terminated string over the entire <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="encoding">Character encoding.</param>
    /// <returns>The decoded managed string.</returns>
    public static string ExtractString(this ReadOnlySpan<byte> buffer, Encoding encoding)
        => buffer.ExtractString(0, buffer.Length, encoding);

    /// <summary>
    /// Decodes a NUL-terminated string over the entire <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">Source byte span.</param>
    /// <param name="encoding">Character encoding.</param>
    /// <returns>The decoded managed string.</returns>
    public static string ExtractString(this Span<byte> buffer, Encoding encoding)
        => ((ReadOnlySpan<byte>)buffer).ExtractString(0, buffer.Length, encoding);

    /// <summary>
    /// Zero-fills <paramref name="buffer"/> and encodes <paramref name="value"/> into it using <paramref name="encoding"/>,
    /// truncating cleanly on whole Unicode codepoint boundaries when <paramref name="value"/> exceeds <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">Destination byte slice.</param>
    /// <param name="value">Text to write.</param>
    /// <param name="encoding">Character encoding.</param>
    public static void WriteString(this Span<byte> buffer, string? value, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        buffer.Clear();
        if (string.IsNullOrEmpty(value) || buffer.IsEmpty)
        {
            return;
        }

        if (encoding.GetByteCount(value) <= buffer.Length)
        {
            encoding.GetBytes(value.AsSpan(), buffer);
            return;
        }

        var charCount = 0;
        var byteCount = 0;
        while (charCount < value.Length)
        {
            var step = char.IsSurrogatePair(value, charCount) ? 2 : 1;
            var nextBytes = encoding.GetByteCount(value.AsSpan(charCount, step));
            if (byteCount + nextBytes > buffer.Length)
            {
                break;
            }

            byteCount += nextBytes;
            charCount += step;
        }

        if (charCount > 0)
        {
            encoding.GetBytes(value.AsSpan(0, charCount), buffer);
        }
    }

    /// <summary>
    /// Formats <paramref name="buffer"/> as space-delimited uppercase two-digit hexadecimal bytes.
    /// </summary>
    /// <param name="buffer">Bytes to format.</param>
    /// <returns>Hexadecimal string representation.</returns>
    public static string AsString(this ReadOnlySpan<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return string.Empty;
        }

        int charLength = (buffer.Length * 3) - 1;
        var chars = charLength <= 512 ? stackalloc char[charLength] : new char[charLength];
        const string hexAlphabet = "0123456789ABCDEF";
        int writePos = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (i > 0)
            {
                chars[writePos++] = ' ';
            }

            byte b = buffer[i];
            chars[writePos++] = hexAlphabet[b >> 4];
            chars[writePos++] = hexAlphabet[b & 0x0F];
        }

        return new string(chars);
    }

    /// <summary>
    /// Formats <paramref name="buffer"/> as space-delimited uppercase two-digit hexadecimal bytes.
    /// </summary>
    /// <param name="buffer">Bytes to format.</param>
    /// <returns>Hexadecimal string representation.</returns>
    public static string AsString(this Span<byte> buffer)
        => ((ReadOnlySpan<byte>)buffer).AsString();
}
