// <copyright file="PacketValueExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

/// <summary>
/// Converts values of the game to the values of packets.
/// </summary>
internal static class PacketValueExtensions
{
    /// <summary>Gets the value of a packet which has the same name.</summary>
    /// <typeparam name="T">The type in the packet.</typeparam>
    /// <param name="value">The value of the game.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The packet doesn't know such a value.</exception>
    public static T ToPacketValue<T>(this Enum value)
        where T : struct, Enum => Enum.Parse<T>(value.ToString());
}
