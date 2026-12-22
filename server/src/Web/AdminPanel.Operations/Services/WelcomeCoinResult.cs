// <copyright file="WelcomeCoinResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>What an account got as welcome coins.</summary>
/// <param name="Coins">The amount and coin type, e.g. <c>1000 WCoinC</c>; empty when the account got none.</param>
/// <param name="CoinsFailed">Whether the account should have got coins, but they couldn't be given.</param>
public sealed record WelcomeCoinResult(string Coins, bool CoinsFailed);
