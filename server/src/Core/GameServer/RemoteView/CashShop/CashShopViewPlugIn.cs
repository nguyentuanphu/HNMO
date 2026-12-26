// <copyright file="CashShopViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using CashShopStorageItem = HNMO.Network.Packets.ServerToClient.CashShopStorageItem;
using StoredItem = HNMO.DataModel.Entities.CashShopStorageItem;

/// <summary>Shows the cash shop.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// The first page has the number 1, and a page which doesn't exist is replaced by the nearest one.
/// Unconfirmed: the sequence of an item is the one of its price, because the client sends it back when it uses the item. Its group and its
/// points, and what is left after buying, are 0.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopViewPlugIn_Name), Description = nameof(PlugInResources.CashShopViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("231D55B0-4861-4D22-AAB9-CDC80A106B85")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class CashShopViewPlugIn(RemotePlayer player) : ICashShopViewPlugIn
{
    private const int ItemsPerPage = 9;

    /// <inheritdoc />
    public async ValueTask ShowVersionsAsync(CashShopConfiguration configuration)
    {
        await player.Connection.SendCashShopScriptVersionAsync((ushort)configuration.ScriptSaleZone, (ushort)configuration.ScriptYear, (ushort)configuration.ScriptYearId).ConfigureAwait(false);
        await player.Connection.SendCashShopBannerVersionAsync((ushort)configuration.BannerSaleZone, (ushort)configuration.BannerYear, (ushort)configuration.BannerYearId).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask ShowOpenResultAsync(bool isAllowed) => player.Connection.SendCashShopOpenStateResponseAsync(isAllowed);

    /// <inheritdoc />
    public ValueTask ShowPointsAsync(Account account)
    {
        double coins = (double)account.WCoinC + account.WCoinP;
        return player.Connection.SendCashShopPointInfoAsync(0, coins, account.WCoinC, account.WCoinP, coins + account.GoblinPoints, account.GoblinPoints);
    }

    /// <inheritdoc />
    public ValueTask ShowBuyResultAsync(CashShopBuyResult result) => player.Connection.SendCashShopItemBuyResultAsync(
        result switch
        {
            CashShopBuyResult.NotForSale => CashShopItemBuyResult.CashShopBuyResult.NotAvailableCurrently,
            CashShopBuyResult.PackageNotFound => CashShopItemBuyResult.CashShopBuyResult.NoLongerAvailable,
            CashShopBuyResult.InvalidPriceOption or CashShopBuyResult.RefusedByPlugIn => CashShopItemBuyResult.CashShopBuyResult.CannotBeBought,
            _ => result.ToClient(CashShopItemBuyResult.CashShopBuyResult.DatabaseError),
        },
        0);

    /// <inheritdoc />
    public ValueTask ShowGiftResultAsync(CashShopGiftResult result) => player.Connection.SendCashShopItemGiftResultAsync(
        result switch
        {
            CashShopGiftResult.RecipientIsOwnAccount => CashShopItemGiftResult.CashShopGiftResult.RecipientNotFound,
            CashShopGiftResult.NotForSale or CashShopGiftResult.PackageNotFound => CashShopItemGiftResult.CashShopGiftResult.NoLongerAvailable,
            CashShopGiftResult.InvalidPriceOption => CashShopItemGiftResult.CashShopGiftResult.NoLongerAvailable2,
            CashShopGiftResult.NotGiftable or CashShopGiftResult.RefusedByPlugIn => CashShopItemGiftResult.CashShopGiftResult.CannotBeGifted,
            _ => result.ToClient(CashShopItemGiftResult.CashShopGiftResult.DatabaseError),
        },
        0,
        0);

    /// <inheritdoc />
    public ValueTask ShowUseResultAsync(CashShopUseResult result)
        => player.Connection.SendCashShopStorageItemConsumeResultAsync(result.ToClient(CashShopStorageItemConsumeResult.CashShopConsumeResult.Error));

    /// <inheritdoc />
    public async ValueTask ShowStorageAsync(IReadOnlyList<StoredItem> items, int pageNumber, bool isGiftStorage)
    {
        var all = items.Index().Where(x => x.Item.IsGift == isGiftStorage).ToList();
        var pages = Math.Max(1, (all.Count + ItemsPerPage - 1) / ItemsPerPage);
        var number = Math.Clamp(pageNumber, 1, pages);
        var page = all.Skip((number - 1) * ItemsPerPage).Take(ItemsPerPage).ToList();
        await player.Connection.SendCashShopStorageListResponseAsync((ushort)all.Count, (ushort)page.Count, (ushort)number, (ushort)pages).ConfigureAwait(false);
        foreach (var (index, item) in page)
        {
            await this.ShowItemAsync((uint)index, item).ConfigureAwait(false);
        }
    }

    private ValueTask ShowItemAsync(uint index, StoredItem item) => item.IsGift
        ? player.Connection.SendCashShopGiftStorageItemAsync(
            index,
            (uint)item.PriceSequence,
            0,
            (uint)item.ProductSequence,
            (uint)item.PriceSequence,
            0,
            CashShopGiftStorageItem.CashShopStorageItemType.Product,
            item.GiftSenderName.Fit(10),
            item.GiftMessage.Fit(199))
        : player.Connection.SendCashShopStorageItemAsync(
            index,
            (uint)item.PriceSequence,
            0,
            (uint)item.ProductSequence,
            (uint)item.PriceSequence,
            0,
            CashShopStorageItem.CashShopStorageItemType.Product);
}
