// <copyright file="ItemExpirySender.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Sends the end of time-limited items. The data of an item has no room for it, so the game client gets it in an own
/// packet after each packet which puts the item into the inventory.
/// </summary>
internal static class ItemExpirySender
{
    /// <summary>
    /// Sends the end of the item, if it's time-limited.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="item">The item.</param>
    /// <param name="slot">The slot in the inventory; <c>null</c> for the current slot of the item.</param>
    /// <returns>A task.</returns>
    public static ValueTask SendItemExpiryAsync(this IConnection connection, Item item, byte? slot = null)
    {
        if (item.GetExpiryUtc() is not { } end)
        {
            return ValueTask.CompletedTask;
        }

        // 32 bits of seconds, as the game client reads them (signed there, so until 2038).
        var seconds = Math.Clamp(new DateTimeOffset(end).ToUnixTimeSeconds(), 1, int.MaxValue);
        return connection.SendPeriodItemInfoAsync(slot ?? item.ItemSlot, (uint)seconds);
    }
}
