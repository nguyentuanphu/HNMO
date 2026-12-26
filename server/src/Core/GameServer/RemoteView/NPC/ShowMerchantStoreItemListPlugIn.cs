// <copyright file="ShowMerchantStoreItemListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the items in the window of an NPC.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMerchantStoreItemListPlugIn_Name), Description = nameof(PlugInResources.ShowMerchantStoreItemListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("53E00AE0-4D5B-4F63-88E0-7D526F8438AF")]
public class ShowMerchantStoreItemListPlugIn(RemotePlayer player) : IShowMerchantStoreItemListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMerchantStoreItemListAsync(ICollection<Item> storeItems, StoreKind storeKind)
    {
        List<Item> items = [.. storeItems];
        var data = player.ItemSerializer.GetListData(items);
        return player.Connection.SendPacketAsync(StoreItemListRef.GetRequiredSize(1, data.Length), packet =>
        {
            _ = new StoreItemListRef(packet) { Type = storeKind.ToClient(StoreItemList.ItemWindow.Normal), ItemCount = (byte)items.Count };
            data.Span.CopyTo(packet[^data.Length..]);
        });
    }
}
