// <copyright file="ShowShopItemListExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows an extended client the items of a shop, with all kinds of prices.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: an item without a price is shown with 0. One whose currency isn't allowed any more is left out.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopItemListExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowShopItemListExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D64E9027-4801-46EE-9FD0-2FC66C33FE32")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowShopItemListExtendedPlugIn(RemotePlayer player) : IShowShopItemListPlugIn
{
    /// <summary>The bytes of a price and a slot before the bytes of an item.</summary>
    private const int PriceLength = 9;

    /// <inheritdoc />
    public ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate)
    {
        if (requestedPlayer.ShopStorage is not { } shop)
        {
            return default;
        }

        var items = shop.Items.Where(x => ShopPrice.Of(x) is not { } price || ShopPrices.IsAllowed(player.GameContext, price)).ToList();

        var serializer = player.ItemSerializer;
        var data = new byte[items.Count * (PriceLength + serializer.NeededSpace)];
        var length = 0;
        foreach (var item in items)
        {
            var entry = new PlayerShopItemExtendedRef(data.AsSpan(length, PriceLength + serializer.NeededSpace), false) { ItemSlot = item.ItemSlot };
            (entry.MoneyPrice, entry.PriceItemType, entry.RequiredItemAmount) = PlayerShopPriceEncoding.Encode(ShopPrice.Of(item) ?? default);
            length += PriceLength + serializer.SerializeItem(entry.ItemData, item);
        }

        return player.Connection.SendPacketAsync(PlayerShopItemListExtendedRef.GetRequiredSize(1, length), packet =>
        {
            _ = new PlayerShopItemListExtendedRef(packet)
            {
                Action = isUpdate ? PlayerShopItemListExtended.ActionKind.UpdateAfterItemChange : PlayerShopItemListExtended.ActionKind.ByRequest,
                Success = true,
                PlayerId = requestedPlayer.GetId(player),
                PlayerName = requestedPlayer.Name,
                ShopName = requestedPlayer.SelectedCharacter?.StoreName.Fit(36) ?? string.Empty,
                ItemCount = (byte)items.Count,
            };
            data.AsSpan(0, length).CopyTo(packet[^length..]);
        });
    }
}
