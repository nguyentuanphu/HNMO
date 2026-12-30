// <copyright file="PvMRewardGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using HNMO.GameLogic.LiveReload;

/// <summary>
/// Combat or reward evaluation context used by <see cref="PvMRewardGuard"/>.
/// </summary>
public enum CombatRewardContext : byte
{
    /// <summary>Player versus Monster (PvM) combat or drop roll.</summary>
    PvM = 0,

    /// <summary>Player Killing (PK) combat.</summary>
    PvpPk = 1,

    /// <summary>1v1 Duel combat.</summary>
    PvpDuel = 2,

    /// <summary>Castle Siege combat.</summary>
    PvpCastleSiege = 3,

    /// <summary>Guild War combat.</summary>
    PvpGuildWar = 4,

    /// <summary>Cross-Host Arena passport export or combat.</summary>
    PvpCrossHostArena = 5,
}

/// <summary>
/// Effective PvM rank bonus percentages after enforcing PvP-zero and module-enablement rules.
/// </summary>
/// <param name="DamageBonusPercent">Effective damage bonus percentage (0 in all PvP contexts).</param>
/// <param name="DefenseBonusPercent">Effective defense bonus percentage (0 in all PvP contexts).</param>
/// <param name="ExpBonusPercent">Effective experience bonus percentage (0 in all PvP contexts).</param>
/// <param name="TransformRingActive">Whether fun transform ring visuals are allowed in this context.</param>
public readonly record struct EffectiveCustomCombatBonus(
    double DamageBonusPercent,
    double DefenseBonusPercent,
    double ExpBonusPercent,
    bool TransformRingActive);

/// <summary>
/// Server-authoritative guard preventing custom modules from granting unauthorized PvM/economy rewards or PvP advantages.
/// </summary>
public static class PvMRewardGuard
{
    /// <summary>Hard maximum PvM damage bonus percentage.</summary>
    public const double MaxPvmDamageBonusPercent = 10.0;

    /// <summary>Hard maximum PvM defense bonus percentage.</summary>
    public const double MaxPvmDefenseBonusPercent = 10.0;

    /// <summary>Hard maximum PvM experience bonus percentage.</summary>
    public const double MaxPvmExpBonusPercent = 15.0;

    /// <summary>Hard maximum drops per custom invasion kill.</summary>
    public const int MaxDropsPerKill = 10;

    /// <summary>Custom modules never mutate DB item serialization.</summary>
    public const bool MutatesItemSerialization = false;

    /// <summary>
    /// Evaluates effective custom rank bonuses and transform ring eligibility for the given combat context.
    /// Returns strictly <c>0%</c> for all bonuses and suppresses transform rings in every PvP context.
    /// </summary>
    /// <param name="moduleEnabled">Whether <c>custom:rank-badge-and-rings</c> is verified and enabled.</param>
    /// <param name="rank">The player's current rank tier, or <c>null</c>.</param>
    /// <param name="ring">The player's equipped transform ring, or <c>null</c>.</param>
    /// <param name="context">The combat or arena context.</param>
    /// <param name="inSafezone">Whether the player is currently in a safezone.</param>
    /// <returns>The clamped, PvP-safe <see cref="EffectiveCustomCombatBonus"/>.</returns>
    public static EffectiveCustomCombatBonus EvaluateCombatBonus(
        bool moduleEnabled,
        SignedPvmRankTier? rank,
        SignedTransformRingEntry? ring,
        CombatRewardContext context,
        bool inSafezone = false)
    {
        if (!moduleEnabled || context != CombatRewardContext.PvM)
        {
            return new EffectiveCustomCombatBonus(0.0, 0.0, 0.0, TransformRingActive: false);
        }

        var dmg = rank is { PvpBonusDisabled: true }
            ? Math.Clamp(rank.PvmDamageBonusPercent, 0.0, MaxPvmDamageBonusPercent)
            : 0.0;
        var def = rank is { PvpBonusDisabled: true }
            ? Math.Clamp(rank.PvmDefenseBonusPercent, 0.0, MaxPvmDefenseBonusPercent)
            : 0.0;
        var exp = rank is { PvpBonusDisabled: true }
            ? Math.Clamp(rank.PvmExpBonusPercent, 0.0, MaxPvmExpBonusPercent)
            : 0.0;

        var ringAllowed = ring is { ZeroPvpAdvantage: true } && (!ring.SafezoneOnly || inSafezone);
        return new EffectiveCustomCombatBonus(dmg, def, exp, ringAllowed);
    }

    /// <summary>
    /// Validates a custom invasion item drop against allowlist, level, quantity, and Classic 0.97d bounds,
    /// blocking unauthorized economy/currency grants.
    /// </summary>
    /// <param name="moduleEnabled">Whether <c>custom:monster-invasion-builder</c> is verified and enabled.</param>
    /// <param name="itemGroup">Target item group.</param>
    /// <param name="itemNumber">Target item number.</param>
    /// <param name="minLevel">Minimum item level (0..15).</param>
    /// <param name="maxLevel">Maximum item level (0..15).</param>
    /// <param name="chancePercent">Drop chance percentage (0..100).</param>
    /// <param name="dropsPerKill">Maximum drops per kill (1..10).</param>
    /// <param name="grantsCurrency">Whether the drop attempts to inject Zen/WCoin/GoblinPoints (forbidden).</param>
    /// <param name="seasonKey">Target season key.</param>
    /// <param name="allowedItems">Allowlisted <c>(ItemGroup, ItemNumber)</c> pairs.</param>
    /// <returns><c>true</c> if the drop is authorized; otherwise <c>false</c>.</returns>
    public static bool IsAuthorizedInvasionDrop(
        bool moduleEnabled,
        int itemGroup,
        int itemNumber,
        int minLevel,
        int maxLevel,
        double chancePercent,
        int dropsPerKill,
        bool grantsCurrency,
        string seasonKey,
        IReadOnlySet<(int Group, int Number)> allowedItems)
    {
        ArgumentNullException.ThrowIfNull(allowedItems);

        if (!moduleEnabled || grantsCurrency)
        {
            return false;
        }

        if (minLevel < 0 || maxLevel > 15 || minLevel > maxLevel)
        {
            return false;
        }

        if (double.IsNaN(chancePercent) || double.IsInfinity(chancePercent) || chancePercent < 0.0 || chancePercent > 100.0)
        {
            return false;
        }

        if (dropsPerKill < 1 || dropsPerKill > MaxDropsPerKill)
        {
            return false;
        }

        if (!allowedItems.Contains((itemGroup, itemNumber)))
        {
            return false;
        }

        // Classic 0.97d purity: block post-0.97d wings (group 12, number >= 36) and post-0.97d socket/seed items (group 12, number >= 60).
        if (LiveConfigReloadService.IsClassicTarget(seasonKey) && itemGroup == 12 && itemNumber >= 36)
        {
            return false;
        }

        return true;
    }
}
