// <copyright file="CashShopPurchaseReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>The receipts of purchases in the cash shop.</summary>
public static class CashShopPurchaseReceipt
{
    /// <summary>Creates the receipt of a purchase, also if the package costs nothing. It isn't saved here.</summary>
    /// <param name="context">The context of the buyer.</param>
    /// <param name="account">The account which pays.</param>
    /// <param name="package">The package.</param>
    /// <param name="price">The price.</param>
    /// <param name="giftRecipient">The name of the character which gets it; <c>null</c> if it isn't a gift.</param>
    /// <returns>The receipt.</returns>
    public static CashShopCoinGrant Create(IPlayerContext context, Account account, CashShopPackage package, int price, string? giftRecipient)
        => Create(context, account, package, price, giftRecipient, DateTime.UtcNow);

    /// <summary>Reads the details of a purchase.</summary>
    /// <param name="reason">The reason of the receipt.</param>
    /// <returns>The details; <c>null</c> if the text is something else.</returns>
    public static CashShopPurchaseDetails? Read(string? reason)
        => CashShopReceipts.Read<CashShopPurchaseDetails>(reason) is { Kind: CashShopPurchaseDetails.CurrentKind } details ? details : null;

    /// <summary>Creates the receipt of a purchase.</summary>
    /// <param name="context">The context of the buyer.</param>
    /// <param name="account">The account which pays.</param>
    /// <param name="package">The package.</param>
    /// <param name="price">The price.</param>
    /// <param name="giftRecipient">The name of the character which gets it; <c>null</c> if it isn't a gift.</param>
    /// <param name="time">The time of the purchase.</param>
    /// <returns>The receipt.</returns>
    internal static CashShopCoinGrant Create(IPlayerContext context, Account account, CashShopPackage package, int price, string? giftRecipient, DateTime time)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        var name = package.Name.GetTranslation(CultureInfo.InvariantCulture) ?? string.Empty;
        var details = new CashShopPurchaseDetails(
            CashShopPurchaseDetails.CurrentKind,
            name,
            package.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? name,
            giftRecipient);
        return CashShopReceipts.Create(context, account, (package.CoinType, -price), "cashshop:", JsonSerializer.Serialize(details), time);
    }
}
