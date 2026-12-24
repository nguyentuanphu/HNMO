// <copyright file="PlayerViews.CashShop.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CashShop;

/// <content>What the client is told about the cash shop.</content>
internal sealed partial class PlayerViews : ICashShopViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowVersionsAsync(CashShopConfiguration configuration) => this.Write($"shop version {configuration.ScriptYear}/{configuration.BannerYear}");

    /// <inheritdoc />
    public ValueTask ShowOpenResultAsync(bool isAllowed) => this.Write($"shop open {isAllowed}");

    /// <inheritdoc />
    public ValueTask ShowPointsAsync(Account account) => this.Write($"coins {account.WCoinC} {account.WCoinP} {account.GoblinPoints}");

    /// <inheritdoc />
    public ValueTask ShowBuyResultAsync(CashShopBuyResult result) => this.Write($"buy {result}");

    /// <inheritdoc />
    public ValueTask ShowGiftResultAsync(CashShopGiftResult result) => this.Write($"gift {result}");

    /// <inheritdoc />
    public ValueTask ShowUseResultAsync(CashShopUseResult result) => this.Write($"use {result}");

    /// <inheritdoc />
    public ValueTask ShowStorageAsync(IReadOnlyList<CashShopStorageItem> items, int pageNumber, bool isGiftStorage)
        => this.Write($"storage {pageNumber} {isGiftStorage}: {string.Join(", ", items.Select(x => $"{x.ProductSequence}/{x.PriceSequence}{(x.IsGift ? $" from {x.GiftSenderName}: {x.GiftMessage}" : string.Empty)}"))}");
}
