// <copyright file="IShowShopCurrenciesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Shows with what players can pay in player shops.
/// </summary>
public interface IShowShopCurrenciesPlugIn : IViewPlugIn
{
    /// <summary>Shows the items and coins.</summary>
    /// <param name="priceItems">The items.</param>
    /// <param name="coinTypes">The coins.</param>
    /// <returns>The task.</returns>
    ValueTask ShowShopCurrenciesAsync(IReadOnlyCollection<ItemDefinition> priceItems, IReadOnlyCollection<CashShopCoinType> coinTypes);
}
