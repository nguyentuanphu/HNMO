// <copyright file="IntegerExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

/// <summary>
/// Byte packing and signed/unsigned conversion helpers for network payloads.
/// </summary>
public static class NumberConversionExtensions
{
    /// <summary>Combines low and high bytes into a little-endian 16-bit unsigned integer.</summary>
    /// <param name="low">Least-significant byte.</param>
    /// <param name="high">Most-significant byte.</param>
    /// <returns>The composed 16-bit value.</returns>
    public static ushort MakeWord(byte low, byte high) => (ushort)(low + ((high << 8) & 0xFF00));

    /// <summary>Combines four bytes into a little-endian 32-bit unsigned integer.</summary>
    /// <param name="byte0">Byte 0 (lowest).</param>
    /// <param name="byte1">Byte 1.</param>
    /// <param name="byte2">Byte 2.</param>
    /// <param name="byte3">Byte 3 (highest).</param>
    /// <returns>The composed 32-bit value.</returns>
    public static uint MakeDword(byte byte0, byte byte1, byte byte2, byte byte3)
        => (uint)(MakeWord(byte0, byte1) + (MakeWord(byte2, byte3) << 16));

    /// <summary>Returns the high byte of a 16-bit value.</summary>
    /// <param name="value">Input value.</param>
    /// <returns>Most-significant byte.</returns>
    public static byte GetHighByte(this ushort value) => (byte)(value >> 8);

    /// <summary>Returns the low byte of a 16-bit value.</summary>
    /// <param name="value">Input value.</param>
    /// <returns>Least-significant byte.</returns>
    public static byte GetLowByte(this ushort value) => (byte)(value & 0xFF);

    /// <summary>Reinterprets a signed 16-bit integer as unsigned.</summary>
    /// <param name="value">Signed value.</param>
    /// <returns>Unsigned value with identical bit pattern.</returns>
    public static ushort ToUnsigned(this short value) => unchecked((ushort)value);

    /// <summary>Reinterprets a signed 8-bit integer as unsigned.</summary>
    /// <param name="value">Signed value.</param>
    /// <returns>Unsigned value with identical bit pattern.</returns>
    public static byte ToUnsigned(this sbyte value) => unchecked((byte)value);

    /// <summary>Reinterprets a signed 32-bit integer as unsigned.</summary>
    /// <param name="value">Signed value.</param>
    /// <returns>Unsigned value with identical bit pattern.</returns>
    public static uint ToUnsigned(this int value) => unchecked((uint)value);

    /// <summary>Reinterprets an unsigned 16-bit integer as signed.</summary>
    /// <param name="value">Unsigned value.</param>
    /// <returns>Signed value with identical bit pattern.</returns>
    public static short ToSigned(this ushort value) => unchecked((short)value);

    /// <summary>Reinterprets an unsigned 8-bit integer as signed.</summary>
    /// <param name="value">Unsigned value.</param>
    /// <returns>Signed value with identical bit pattern.</returns>
    public static sbyte ToSigned(this byte value) => unchecked((sbyte)value);

    /// <summary>Reinterprets an unsigned 32-bit integer as signed.</summary>
    /// <param name="value">Unsigned value.</param>
    /// <returns>Signed value with identical bit pattern.</returns>
    public static int ToSigned(this uint value) => unchecked((int)value);

    /// <summary>Extracts byte <paramref name="index"/> (little-endian order) from a 32-bit unsigned integer.</summary>
    /// <param name="value">Input integer.</param>
    /// <param name="index">Zero-based byte position (0..3).</param>
    /// <returns>Extracted byte.</returns>
    public static byte GetByte(this uint value, int index)
    {
        if (index is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Byte index must be between 0 and 3.");
        }

        return (byte)((value >> (index * 8)) & 0xFF);
    }

    /// <summary>Extracts byte <paramref name="index"/> (little-endian order) from a 16-bit unsigned integer.</summary>
    /// <param name="value">Input integer.</param>
    /// <param name="index">Zero-based byte position (0..1).</param>
    /// <returns>Extracted byte.</returns>
    public static byte GetByte(this ushort value, int index)
    {
        if (index is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Byte index must be between 0 and 1.");
        }

        return (byte)((value >> (index * 8)) & 0xFF);
    }
}
