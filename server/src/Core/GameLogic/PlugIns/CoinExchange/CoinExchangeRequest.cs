// <copyright file="CoinExchangeRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CoinExchange;

/// <summary>Inputs evaluated before taking tokens in a coin-only or mixed token exchange.</summary>
/// <param name="Reference">Unique reference for the waiting coin entry.</param>
/// <param name="ShopEnabled">Whether the coin shop is currently switched on.</param>
/// <param name="TokensBoundToCharacter">Whether the submitted tokens are bound to the character (bring no coins).</param>
/// <param name="Coins">Configured coin payout.</param>
/// <param name="Zen">Configured Zen payout.</param>
/// <param name="ItemCount">Configured item payout count.</param>
public sealed record CoinExchangeRequest(
    string Reference,
    bool ShopEnabled,
    bool TokensBoundToCharacter,
    int Coins,
    int Zen,
    int ItemCount);
