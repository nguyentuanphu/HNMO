// <copyright file="MonsterAiConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;

/// <summary>
/// Configuration for <see cref="MonsterAiPlugIn"/> (monster chase, leash, and heal-on-leash rules).
/// </summary>
public sealed class MonsterAiConfiguration
{
    /// <summary>Gets or sets a value indicating whether monsters chase attackers from outside their view range.</summary>
    public bool ChaseAttacker { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether monsters leash back to their spawn area when pulled too far.</summary>
    public bool LeashToSpawnArea { get; set; } = true;

    /// <summary>Gets or sets extra tiles beyond <c>MoveRange</c> from the spawn area before a monster leashes home.</summary>
    [Range(0, 30)]
    public int LeashExtraRange { get; set; } = 2;

    /// <summary>Gets or sets a value indicating whether a monster heals to full health when leashing back to its spawn area.</summary>
    public bool HealToFullOnLeash { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether monster kill EXP is split by damage dealt instead of going 100% to the last hitter.</summary>
    public bool SplitExpByDamage { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the monster's drop belongs to the top damage dealer instead of the last hitter.</summary>
    public bool DropToTopDamageDealer { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether killing a boss distributes a coin pool proportionally by damage dealt (OFF by default).</summary>
    public bool BossDamageRewardEnabled { get; set; }

    /// <summary>Gets or sets the coin type for boss damage-share rewards.</summary>
    public CashShopCoinType BossDamageRewardCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the total coin pool split among damagers when a boss is killed.</summary>
    [Range(0, 1_000_000)]
    public int BossDamageRewardCoins { get; set; } = 100;
}
