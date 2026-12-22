// <copyright file="CashShopGiftResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CashShop;

/// <summary>
/// The results of buying a gift in the cash shop.
/// </summary>
public enum CashShopGiftResult
{
    /// <summary>The gift was sent.</summary>
    Success,

    /// <summary>There are too few coins.</summary>
    NotEnoughCoins,

    /// <summary>There is no such recipient.</summary>
    RecipientNotFound,

    /// <summary>The package isn't for sale.</summary>
    NotForSale,

    /// <summary>The package can't be a gift.</summary>
    NotGiftable,

    /// <summary>There is no such package.</summary>
    PackageNotFound,

    /// <summary>There is no such price.</summary>
    InvalidPriceOption,

    /// <summary>The package can't be bought with these coins.</summary>
    WrongCoinType,

    /// <summary>The storage of the recipient is full.</summary>
    RecipientStorageFull,

    /// <summary>The recipient belongs to the own account.</summary>
    RecipientIsOwnAccount,

    /// <summary>A plug-in has refused it.</summary>
    RefusedByPlugIn,

    /// <summary>It couldn't be saved.</summary>
    SaveFailed,
}
