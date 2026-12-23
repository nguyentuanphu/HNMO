// <copyright file="MapPlaceExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends to the client where its character is.</summary>
internal static class MapPlaceExtensions
{
    /// <summary>Gets the number of the map of the character.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The number, or 0 without a map.</returns>
    public static short GetMapNumber(this RemotePlayer player) => player.SelectedCharacter?.CurrentMap?.Number ?? 0;

    /// <summary>Sends the place to the oldest clients.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isMapChange">Whether the client has to load a map.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendPlace075Async(this RemotePlayer player, bool isMapChange)
        => player.Connection.SendMapChanged075Async((byte)player.GetMapNumber(), player.Position.X, player.Position.Y, player.Rotation.ToPacketByte(), isMapChange);

    /// <summary>Sends the place.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isMapChange">Whether the client has to load a map.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendPlaceAsync(this RemotePlayer player, bool isMapChange)
        => player.Connection.SendMapChangedAsync((ushort)player.GetMapNumber(), player.Position.X, player.Position.Y, player.Rotation.ToPacketByte(), isMapChange);

    /// <summary>Sends the place with the variant of the map: where a walk ends, if the player walks. Without a map nothing is sent.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isMapChange">Whether the client has to load a map.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendPlaceExtendedAsync(this RemotePlayer player, bool isMapChange)
    {
        if (player.SelectedCharacter?.CurrentMap is not { } map)
        {
            return default;
        }

        var place = player.GetTarget();
        var variant = map.Discriminator is >= 0 and <= byte.MaxValue ? (byte)map.Discriminator : (byte)0;
        return player.Connection.SendClearedMapChangedExtendedAsync((ushort)map.Number, place.X, place.Y, player.Rotation.ToPacketByte(), variant, isMapChange);
    }
}
