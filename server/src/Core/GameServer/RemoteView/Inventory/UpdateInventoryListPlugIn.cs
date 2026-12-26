// <copyright file="UpdateInventoryListPlugIn.cs" company="HNMO">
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

/// <summary>Shows all items of the character.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the items are sorted by their slots, and the ones of the own shop belong to the list.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateInventoryListPlugIn_Name), Description = nameof(PlugInResources.UpdateInventoryListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BA8CA7C7-A497-497E-B2F7-9F9366FF6AC5")]
public class UpdateInventoryListPlugIn(RemotePlayer player) : IUpdateInventoryListPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateInventoryListAsync()
    {
        if (player.Inventory is not { ItemStorage: var storage })
        {
            return default;
        }

        List<Item> items;
        lock (storage)
        {
            items = [.. storage.Items.OrderBy(x => x.ItemSlot)];
        }

        var data = player.ItemSerializer.GetListData(items);
        return player.Connection.SendPacketAsync(CharacterInventoryRef.GetRequiredSize(1, data.Length), packet =>
        {
            _ = new CharacterInventoryRef(packet) { ItemCount = (byte)items.Count };
            data.Span.CopyTo(packet[^data.Length..]);
        });
    }
}
