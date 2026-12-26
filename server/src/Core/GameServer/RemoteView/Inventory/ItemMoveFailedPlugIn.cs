// <copyright file="ItemMoveFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that an item stays where it was.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the length is the one of the item, and without an item there are no bytes for it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemMoveFailedPlugIn_Name), Description = nameof(PlugInResources.ItemMoveFailedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7FC3B870-A6A2-4751-BFA7-156ED97A1C87")]
public class ItemMoveFailedPlugIn(RemotePlayer player) : IItemMoveFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemMoveFailedAsync(Item? item)
    {
        var data = item is null ? default : player.ItemSerializer.GetData(item);
        return player.Connection.SendPacketAsync(ItemMoveRequestFailedRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new ItemMoveRequestFailedRef(packet).ItemData));
    }
}
