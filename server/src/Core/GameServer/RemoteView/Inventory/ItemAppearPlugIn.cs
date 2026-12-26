// <copyright file="ItemAppearPlugIn.cs" company="HNMO">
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

/// <summary>Shows a new item in the inventory.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemAppearPlugIn_Name), Description = nameof(PlugInResources.ItemAppearPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("525105EE-C1BF-4800-B80B-BDCD6C8CE704")]
public class ItemAppearPlugIn(RemotePlayer player) : IItemAppearPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemAppearAsync(Item newItem)
    {
        var data = player.ItemSerializer.GetData(newItem);
        return player.Connection.SendPacketAsync(ItemAddedToInventoryRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new ItemAddedToInventoryRef(packet) { InventorySlot = newItem.ItemSlot }.ItemData));
    }
}
