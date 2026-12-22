// <copyright file="ItemBuyResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// The results of buying from the shop of a player.
/// </summary>
public enum ItemBuyResult
{
    /// <summary>No result.</summary>
    Undefined = 0,

    /// <summary>The item was bought.</summary>
    Success = 1,

    /// <summary>The seller isn't available.</summary>
    NotAvailable = 2,

    /// <summary>The shop isn't open.</summary>
    ShopNotOpened = 3,

    /// <summary>Another purchase is still running.</summary>
    InTransaction = 4,

    /// <summary>There is no such slot in the shop.</summary>
    InvalidShopSlot = 5,

    /// <summary>The name of the seller is wrong, or the item has no price.</summary>
    NameMismatchOrPriceMissing = 6,

    /// <summary>The buyer has too little money.</summary>
    LackOfMoney = 7,

    /// <summary>The seller can't hold more money, or the buyer has no space.</summary>
    MoneyOverflowOrNotEnoughSpace = 8,

    /// <summary>The item is blocked.</summary>
    ItemBlock = 9,

    /// <summary>The buyer has too few of the items or coins which the seller wants.</summary>
    LackOfPriceCurrency = 10,
}
