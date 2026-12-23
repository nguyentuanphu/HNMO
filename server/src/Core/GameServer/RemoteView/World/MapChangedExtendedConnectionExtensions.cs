// <copyright file="MapChangedExtendedConnectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends the extended packet for a change of the map.</summary>
public static class MapChangedExtendedConnectionExtensions
{
    /// <summary>Sends the packet. Its reserved bytes are 0.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="positionX">The x coordinate.</param>
    /// <param name="positionY">The y coordinate.</param>
    /// <param name="rotation">The rotation.</param>
    /// <param name="mapDiscriminator">The number of the variant of the map.</param>
    /// <param name="isMapChange">Whether the client has to load a map.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendClearedMapChangedExtendedAsync(this IConnection? connection, ushort mapNumber, byte positionX, byte positionY, byte rotation, byte mapDiscriminator, bool isMapChange)
        => connection.SendPacketAsync(MapChangedExtendedRef.Length, data => _ = new MapChangedExtendedRef(data)
        {
            IsMapChange = isMapChange,
            MapNumber = mapNumber,
            PositionX = positionX,
            PositionY = positionY,
            Rotation = rotation,
            MapDiscriminator = mapDiscriminator,
        });
}
