// <copyright file="SharedCoinLeftoverReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>What one pass of <see cref="SharedCoinLeftoverRecovery"/> did with the coin changes left open.</summary>
/// <param name="Committed">Coin changes completed, because the season holds the receipt.</param>
/// <param name="RolledBack">Coin changes taken back, because the season certainly holds no receipt.</param>
/// <param name="KeptPending">Coin changes left open, because the season's database gave no certain answer.</param>
/// <param name="Skipped">Coin changes left alone, because their season runs or somebody works on them.</param>
public sealed record SharedCoinLeftoverReport(
    IReadOnlyList<string> Committed,
    IReadOnlyList<string> RolledBack,
    IReadOnlyList<string> KeptPending,
    IReadOnlyList<string> Skipped);
