// <copyright file="AccountCoinDelta.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Represents relative coin-balance changes for a single account row.</summary>
/// <param name="AccountId">The account identifier.</param>
/// <param name="DeltaWCoinC">Relative change to <c>WCoinC</c>.</param>
/// <param name="DeltaWCoinP">Relative change to <c>WCoinP</c>.</param>
/// <param name="DeltaGoblinPoints">Relative change to <c>GoblinPoints</c>.</param>
public readonly record struct AccountCoinDelta(
    Guid AccountId,
    int DeltaWCoinC,
    int DeltaWCoinP,
    int DeltaGoblinPoints)
{
    /// <summary>Gets a value indicating whether all three coin deltas are zero.</summary>
    public bool IsZero => this.DeltaWCoinC == 0 && this.DeltaWCoinP == 0 && this.DeltaGoblinPoints == 0;
}
