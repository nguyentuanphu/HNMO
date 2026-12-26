// <copyright file="ItemUpgradedPlugIn.cs" company="HNMO">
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

/// <summary>Shows how an item of the inventory looks after a change.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemUpgradedPlugIn_Name), Description = nameof(PlugInResources.ItemUpgradedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CE4ED0A2-EC4E-4CBE-AABE-5573DF86A659")]
public class ItemUpgradedPlugIn(RemotePlayer player) : IItemUpgradedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemUpgradedAsync(Item item)
    {
        var data = player.ItemSerializer.GetData(item);
        return player.Connection.SendPacketAsync(InventoryItemUpgradedRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new InventoryItemUpgradedRef(packet) { InventorySlot = item.ItemSlot }.ItemData));
    }
}
