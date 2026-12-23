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
}
