// <copyright file="SharedCoinGrantApplyResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>What waiting grants have changed.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="Balances">The new balances.</param>
/// <param name="AppliedDelta">The change.</param>
/// <param name="AppliedCount">The number of the grants.</param>
public readonly record struct SharedCoinGrantApplyResult(CoinBalances Balances, CoinBalances AppliedDelta, int AppliedCount);
