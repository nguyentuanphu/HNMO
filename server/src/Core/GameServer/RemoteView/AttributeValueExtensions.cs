// <copyright file="AttributeValueExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

/// <summary>Extensions for the values of attributes.</summary>
public static class AttributeValueExtensions
{
    /// <summary>Makes a value fit into two bytes.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value without its fraction, between 0 and 65535.</returns>
    public static ushort ToUInt16Clamped(this float value) => (ushort)Math.Clamp(value, ushort.MinValue, ushort.MaxValue);

    /// <summary>Converts a health value to two bytes, displaying fractional positive values (<c>0 &lt; value &lt; 1</c>) as <c>1</c>.</summary>
    /// <param name="value">The health value.</param>
    /// <returns>The display health between 0 and 65535; 0 for <c>NaN</c> or non-positive values.</returns>
    public static ushort ToDisplayHealthShort(this float value)
        => (ushort)Math.Clamp(value.ToDisplayHealthInteger(), ushort.MinValue, ushort.MaxValue);

    /// <summary>Converts a health value to four bytes, displaying fractional positive values (<c>0 &lt; value &lt; 1</c>) as <c>1</c>.</summary>
    /// <param name="value">The health value.</param>
    /// <returns>The display health between 0 and <see cref="uint.MaxValue"/>; 0 for <c>NaN</c> or non-positive values.</returns>
    public static uint ToDisplayHealthInteger(this float value)
    {
        if (float.IsNaN(value) || value <= 0f)
        {
            return 0u;
        }

        if (float.IsPositiveInfinity(value))
        {
            return uint.MaxValue;
        }

        return value < 1f ? 1u : (uint)Math.Clamp((double)value, uint.MinValue, uint.MaxValue);
    }
}
