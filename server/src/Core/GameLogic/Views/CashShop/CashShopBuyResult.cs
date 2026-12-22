// <copyright file="CashShopBuyResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CashShop;

/// <summary>
/// The results of buying in the cash shop.
/// </summary>
public enum CashShopBuyResult
{
    /// <summary>The package was bought.</summary>
    Success,

    /// <summary>There are too few coins.</summary>
    NotEnoughCoins,

    /// <summary>The package isn't for sale.</summary>
    NotForSale,

    /// <summary>There is no such package.</summary>
    PackageNotFound,

    /// <summary>There is no such price.</summary>
    InvalidPriceOption,

    /// <summary>The package can't be bought with these coins.</summary>
    WrongCoinType,

    /// <summary>The storage of the cash shop is full.</summary>
    StorageFull,

    /// <summary>A plug-in has refused it.</summary>
    RefusedByPlugIn,

    /// <summary>It couldn't be saved.</summary>
    SaveFailed,
}
