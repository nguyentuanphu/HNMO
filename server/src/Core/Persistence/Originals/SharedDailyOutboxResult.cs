// <copyright file="SharedDailyOutboxResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>What became of coins which are given once a day.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="Balances">The new balances.</param>
/// <param name="AppliedCount">The number of the applied grants.</param>
/// <param name="WasInserted">Whether the grant is new.</param>
/// <param name="IsReferenceApplied">Whether this grant is applied.</param>
/// <param name="WasBalanceFull">Whether there was no room for it.</param>
public readonly record struct SharedDailyOutboxResult(CoinBalances Balances, int AppliedCount, bool WasInserted, bool IsReferenceApplied, bool WasBalanceFull);
