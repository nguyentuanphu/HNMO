// <copyright file="CashShopPurchaseDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>What the receipt of a purchase tells, as JSON with exactly these names.</summary>
/// <param name="Kind">The kind of the details.</param>
/// <param name="NameEn">The English name of the package.</param>
/// <param name="NameVi">The Vietnamese name of the package; the English one if there is none.</param>
/// <param name="GiftRecipient">The character which got it, if it was a gift.</param>
public sealed record CashShopPurchaseDetails(string Kind, string NameEn, string NameVi, string? GiftRecipient)
{
    /// <summary>The kind of these details.</summary>
    public const string CurrentKind = "cash-shop-purchase-v1";
}
