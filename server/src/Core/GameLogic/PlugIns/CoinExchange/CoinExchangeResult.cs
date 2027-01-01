// <copyright file="CoinExchangeResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CoinExchange;

/// <summary>Outcome of evaluating and executing a coin-only or mixed token exchange.</summary>
/// <param name="Proceed">True when the exchange completed (goods/Zen/coins handed out as allowed).</param>
/// <param name="GrantCoins">True when coins should be awarded.</param>
/// <param name="CoinsSuppressed">True on a mixed exchange when items/Zen were granted and only coins were left out.</param>
/// <param name="WaitingCoinStored">True when the waiting coin entry was durably stored before handing out goods.</param>
/// <param name="ErrorCode">Refusal code when <paramref name="Proceed"/> is false.</param>
/// <param name="MessageEn">English message for the player.</param>
/// <param name="MessageVi">Vietnamese message for the player.</param>
public sealed record CoinExchangeResult(
    bool Proceed,
    bool GrantCoins,
    bool CoinsSuppressed,
    bool WaitingCoinStored,
    string ErrorCode,
    string MessageEn,
    string MessageVi);
