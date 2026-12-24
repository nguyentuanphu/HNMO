// <copyright file="CashShopPurchaseReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;

/// <summary>What is kept about a purchase.</summary>
/// <param name="AccountLoginName">The login name of the buyer.</param>
/// <param name="BuyerCharacterName">The character of the buyer.</param>
/// <param name="RecipientCharacterName">The character which gets the gift, if it is one.</param>
/// <param name="RecipientAccountLoginName">The login name of the one who gets the gift, if it is one.</param>
/// <param name="PackageId">The sequence of the package.</param>
/// <param name="OptionId">The sequence of the price.</param>
/// <param name="CoinType">The type of the coins.</param>
/// <param name="Price">The price.</param>
/// <param name="BalanceBefore">The number of coins before.</param>
/// <param name="BalanceAfter">The number of coins after it.</param>
/// <param name="CreatedItemSerials">What was put into the storage. Unconfirmed: these are the ids of the entries, because the items don't exist yet.</param>
/// <param name="TimestampUtc">The time.</param>
public sealed record CashShopPurchaseReceipt(
    string AccountLoginName,
    string? BuyerCharacterName,
    string? RecipientCharacterName,
    string? RecipientAccountLoginName,
    int PackageId,
    int OptionId,
    CashShopCoinType CoinType,
    int Price,
    int BalanceBefore,
    int BalanceAfter,
    IReadOnlyList<Guid> CreatedItemSerials,
    DateTime TimestampUtc);
