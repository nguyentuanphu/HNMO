// <copyright file="CashShopUseResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CashShop;

/// <summary>
/// The results of taking an item out of the storage of the cash shop.
/// </summary>
public enum CashShopUseResult
{
    /// <summary>The item was used.</summary>
    Success,

    /// <summary>There is no such item.</summary>
    ItemNotFound,

    /// <summary>The inventory is full.</summary>
    InventoryFull,

    /// <summary>The character can't use the item.</summary>
    CannotUse,

    /// <summary>It couldn't be saved.</summary>
    SaveFailed,
}
