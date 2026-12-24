// <copyright file="ShopPaymentResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

/// <summary>Whether a price can be paid with the items of a player.</summary>
public enum ShopPaymentResult
{
    /// <summary>It can be paid.</summary>
    Success,

    /// <summary>There are too few items.</summary>
    LackOfCurrency,

    /// <summary>There are enough items, but some would have to be taken apart before.</summary>
    ExactAmountNotPayable,
}
