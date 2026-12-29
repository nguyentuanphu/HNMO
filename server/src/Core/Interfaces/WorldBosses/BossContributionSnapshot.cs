// <copyright file="BossContributionSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Immutable point-in-time snapshot of a world boss contribution ledger.</summary>
/// <param name="BossInstanceId">The encounter instance identifier.</param>
/// <param name="BossMaxHealth">The boss maximum health used for share calculations.</param>
/// <param name="TotalTrackedDamage">Sum of damage across all currently retained entries.</param>
/// <param name="EvictedCount">Number of lower-contribution attackers dropped due to the entry cap.</param>
/// <param name="Entries">Retained attacker entries ordered by descending damage.</param>
/// <param name="PartyDamageTotals">Total damage aggregated by non-empty party identifier.</param>
public sealed record BossContributionSnapshot(
    Guid BossInstanceId,
    long BossMaxHealth,
    long TotalTrackedDamage,
    int EvictedCount,
    IReadOnlyList<BossContributionEntry> Entries,
    IReadOnlyDictionary<Guid, long> PartyDamageTotals);
