// <copyright file="CashShopSetBalanceOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>
/// The outcome of setting a coin balance, as it is written into the admin audit's result (K4): <paramref name="Amount"/>
/// is the change (negative for a lower balance), so the weekly gift summary counts only what an increase added.
/// </summary>
/// <param name="Status">The grant status, or <see langword="null"/> when the balance was already the target.</param>
/// <param name="Amount">The change of the balance.</param>
public sealed record CashShopSetBalanceOutcome(CashShopCoinGrantStatus? Status, int Amount);
