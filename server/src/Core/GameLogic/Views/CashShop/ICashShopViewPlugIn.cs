// <copyright file="ICashShopViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// Shows the cash shop.
/// </summary>
public interface ICashShopViewPlugIn : IViewPlugIn
{
    /// <summary>Shows which versions of the shop data are current.</summary>
    /// <param name="configuration">The settings of the shop.</param>
    /// <returns>The task.</returns>
    ValueTask ShowVersionsAsync(CashShopConfiguration configuration);

    /// <summary>Shows whether the shop opens.</summary>
    /// <param name="isAllowed">If set to <c>true</c>, the shop opens.</param>
    /// <returns>The task.</returns>
    ValueTask ShowOpenResultAsync(bool isAllowed);

    /// <summary>Shows the coins of the account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPointsAsync(Account account);

    /// <summary>Shows the result of buying.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBuyResultAsync(CashShopBuyResult result);

    /// <summary>Shows the result of buying a gift.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGiftResultAsync(CashShopGiftResult result);

    /// <summary>Shows the result of using an item.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowUseResultAsync(CashShopUseResult result);

    /// <summary>Shows a page of the storage.</summary>
    /// <param name="items">The items of the page.</param>
    /// <param name="pageNumber">The number of the page.</param>
    /// <param name="isGiftStorage">If set to <c>true</c>, the items are gifts.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStorageAsync(IReadOnlyList<CashShopStorageItem> items, int pageNumber, bool isGiftStorage);
}
