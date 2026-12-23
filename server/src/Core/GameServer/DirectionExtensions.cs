// <copyright file="DirectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Converts directions between the server and the client, which counts them from 0.</summary>
public static class DirectionExtensions
{
    /// <summary>Gets the direction which the client means.</summary>
    /// <param name="value">What the client sends.</param>
    /// <returns>The direction. A value above 7 isn't corrected.</returns>
    public static Direction ParseAsDirection(this byte value) => (Direction)(value + 1);

    /// <summary>Gets the number of a direction for the client.</summary>
    /// <param name="direction">The direction.</param>
    /// <returns>The number.</returns>
    public static byte ToPacketByte(this Direction direction) => direction == Direction.Undefined ? (byte)0 : (byte)(direction - 1);
}
