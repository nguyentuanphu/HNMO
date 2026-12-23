// <copyright file="ConnectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.Network;

/// <summary>Sends packets whose length isn't always the same.</summary>
internal static class ConnectionExtensions
{
    /// <summary>Sends a packet.</summary>
    /// <param name="connection">The connection. Without one, nothing happens.</param>
    /// <param name="size">The length of the packet.</param>
    /// <param name="write">Writes it.</param>
    /// <returns>A task which ends when the packet is on its way.</returns>
    public static ValueTask SendPacketAsync(this IConnection? connection, int size, PacketWriter write)
    {
        return connection?.SendAsync(Build) ?? default;

        int Build()
        {
            var packet = connection.Output.GetSpan(size)[..size];
            packet.Clear();
            write(packet);
            return size;
        }
    }
}
