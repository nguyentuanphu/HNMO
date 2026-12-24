// <copyright file="CashShopBalanceReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;

/// <summary>What is kept about a change of the coins of an account.</summary>
/// <param name="AccountLoginName">The login name of the account.</param>
/// <param name="Reason">The reason.</param>
/// <param name="CoinType">The type of the coins.</param>
/// <param name="Delta">The change.</param>
/// <param name="BalanceBefore">The number of coins before.</param>
/// <param name="BalanceAfter">The number of coins after it.</param>
/// <param name="Reference">The reference, if there is one.</param>
/// <param name="TimestampUtc">The time.</param>
public sealed record CashShopBalanceReceipt(
    string AccountLoginName,
    CashShopBalanceReason Reason,
    CashShopCoinType CoinType,
    int Delta,
    int BalanceBefore,
    int BalanceAfter,
    string? Reference,
    DateTime TimestampUtc);
