// <copyright file="ShowShopItemListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the items of a shop.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: an item without a price is shown with 0. One which isn't sold for money is left out, because this client can't show its price.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopItemListPlugIn_Name), Description = nameof(PlugInResources.ShowShopItemListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("14220C30-8A5E-458B-8FB5-F4C6BBC2C4A9")]
public class ShowShopItemListPlugIn(RemotePlayer player) : IShowShopItemListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate)
    {
        if (requestedPlayer.ShopStorage is not { } shop)
        {
            return default;
        }

        var items = shop.Items.Select(x => (Item: x, Price: ShopPrice.Of(x) ?? default)).Where(x => x.Price.IsMoney).ToList();
        var serializer = player.ItemSerializer;
        return player.Connection.SendPacketAsync(PlayerShopItemListRef.GetRequiredSize(items.Count), bytes =>
        {
            var packet = new PlayerShopItemListRef(bytes)
            {
                Action = isUpdate ? PlayerShopItemList.ActionKind.UpdateAfterItemChange : PlayerShopItemList.ActionKind.ByRequest,
                Success = true,
                PlayerId = requestedPlayer.GetId(player),
                PlayerName = requestedPlayer.Name,
                ShopName = requestedPlayer.SelectedCharacter?.StoreName.Fit(36) ?? string.Empty,
                ItemCount = (byte)items.Count,
            };
            for (var i = 0; i < items.Count; i++)
            {
                var entry = packet[i];
                (entry.ItemSlot, entry.Price) = (items[i].Item.ItemSlot, (uint)items[i].Price.Amount);
                serializer.GetData(items[i].Item).Span.CopyTo(entry.ItemData);
            }
        });
    }
}
