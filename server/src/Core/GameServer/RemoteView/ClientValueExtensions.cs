// <copyright file="ClientValueExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.AttributeSystem;

/// <summary>Reads attributes in the size in which the client gets them.</summary>
internal static class ClientValueExtensions
{
    /// <summary>Gets an attribute in two bytes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="definition">The attribute.</param>
    /// <returns>The value; the greatest one if it's too big.</returns>
    public static ushort GetShort(this IAttributeSystem attributes, AttributeDefinition definition) => attributes[definition].ToUInt16Clamped();

    /// <summary>Gets an attribute in four bytes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="definition">The attribute.</param>
    /// <returns>The value; the greatest one if it's too big.</returns>
    public static uint GetInteger(this IAttributeSystem attributes, AttributeDefinition definition) => (uint)Math.Clamp((double)attributes[definition], uint.MinValue, uint.MaxValue);

    /// <summary>Gets a health attribute in two bytes, displaying fractional positive values (<c>0 &lt; hp &lt; 1</c>) as <c>1</c>.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="definition">The health attribute.</param>
    /// <returns>The display health between 0 and 65535; 0 for <c>NaN</c> or non-positive values.</returns>
    public static ushort GetDisplayHealthShort(this IAttributeSystem attributes, AttributeDefinition definition)
        => attributes[definition].ToDisplayHealthShort();

    /// <summary>Gets a health attribute in four bytes, displaying fractional positive values (<c>0 &lt; hp &lt; 1</c>) as <c>1</c>.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="definition">The health attribute.</param>
    /// <returns>The display health between 0 and <see cref="uint.MaxValue"/>; 0 for <c>NaN</c> or non-positive values.</returns>
    public static uint GetDisplayHealthInteger(this IAttributeSystem attributes, AttributeDefinition definition)
        => attributes[definition].ToDisplayHealthInteger();

    /// <summary>Makes a number fit into four bytes.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The whole number between 0 and the greatest one.</returns>
    public static uint ToInteger(this double value) => (uint)Math.Clamp(value, uint.MinValue, uint.MaxValue);

    /// <summary>Makes a number fit into four bytes without a sign.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The number; 0 if it's negative.</returns>
    public static uint ToInteger(this int value) => (uint)Math.Max(0, value);

    /// <summary>Makes a number fit into two bytes.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The number between 0 and 65535.</returns>
    public static ushort ToShort(this int value) => (ushort)Math.Clamp(value, ushort.MinValue, ushort.MaxValue);

    /// <summary>Makes a number fit into two bytes.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The whole number between 0 and 65535.</returns>
    public static ushort ToShort(this double value) => (ushort)Math.Clamp(value, ushort.MinValue, ushort.MaxValue);

    /// <summary>Makes a number fit into one byte.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The number between 0 and 255.</returns>
    public static byte ToByte(this int value) => (byte)Math.Clamp(value, byte.MinValue, byte.MaxValue);
}
