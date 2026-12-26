// <copyright file="IShowCashShopPricesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CashShop;

using HNMO.GameLogic.CashShop;

/// <summary>
/// Interface of a view whose implementation sends the prices of the cash shop.
/// </summary>
/// <remarks>
/// Only clients which can show other prices than the ones of their script have an implementation of it.
/// </remarks>
public interface IShowCashShopPricesPlugIn : IViewPlugIn
{
    /// <summary>
    /// Shows the prices. The client confirms it with the number of the list, see
    /// <see cref="PlayerActions.CashShop.CashShopActions.ConfirmPrices"/>.
    /// </summary>
    /// <param name="listNumber">The number of the list.</param>
    /// <param name="prices">All prices.</param>
    ValueTask ShowPricesAsync(uint listNumber, IReadOnlyList<CashShopPrice> prices);
}
