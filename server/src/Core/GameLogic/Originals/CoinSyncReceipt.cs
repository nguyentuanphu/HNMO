// <copyright file="CoinSyncReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using HNMO.Persistence;

/// <summary>What the simple way of sending coins to the shared store has done.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="LoginName">The login name.</param>
/// <param name="Delta">What the shared store has really applied.</param>
/// <param name="PreviousBaseline">The shared balances which were known before.</param>
/// <param name="Shift">What the account took over.</param>
public readonly record struct CoinSyncReceipt(string LoginName, CoinBalances Delta, CoinBalances PreviousBaseline, CoinBalances Shift);
