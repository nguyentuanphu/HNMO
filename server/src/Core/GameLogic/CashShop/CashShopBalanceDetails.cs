// <copyright file="CashShopBalanceDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;

/// <summary>A change of the coins of an account.</summary>
/// <param name="Reason">The reason.</param>
/// <param name="CoinType">The type of the coins.</param>
/// <param name="Amount">The amount. A negative one is taken away.</param>
/// <param name="Reference">The reference, if there is one.</param>
/// <remarks>Unconfirmed: the members. The specification only has those of the receipt.</remarks>
public sealed record CashShopBalanceDetails(CashShopBalanceReason Reason, CashShopCoinType CoinType, int Amount, string? Reference = null);
