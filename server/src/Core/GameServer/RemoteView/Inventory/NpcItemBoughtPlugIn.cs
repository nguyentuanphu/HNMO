// <copyright file="NpcItemBoughtPlugIn.cs" company="HNMO">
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

/// <summary>Shows an item which a merchant has sold.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.NpcItemBoughtPlugIn_Name), Description = nameof(PlugInResources.NpcItemBoughtPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CF45B5E2-158A-4998-BC73-FED4D4D31C0C")]
public class NpcItemBoughtPlugIn(RemotePlayer player) : INpcItemBoughtPlugIn
{
    /// <inheritdoc />
    public ValueTask NpcItemBoughtAsync(Item newItem)
    {
        var data = player.ItemSerializer.GetData(newItem);
        return player.Connection.SendPacketAsync(ItemBoughtRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new ItemBoughtRef(packet) { InventorySlot = newItem.ItemSlot }.ItemData));
    }
}
