// <copyright file="TargetSafety.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Resets;

/// <summary>Decides whether a character is strong enough for a kind of monster.</summary>
internal static class TargetSafety
{
    private const int LevelHeadroom = 5;
    private const double SafeHitHealthShare = 0.15;
    private const double LowestHitChance = 0.25;
    private const double HitChanceOfWeaker = 0.03;
    private const double MinimumAttackAdvantage = 1.2;
    private const int MaximumHitsToKill = 100;
    private const int MasterHitBudgetFactor = 3;

    /// <summary>Determines whether a character can hunt a kind of monster without a great risk, and in a reasonable time.</summary>
    /// <param name="player">The player.</param>
    /// <param name="monster">The kind of monster.</param>
    /// <returns><c>true</c>, if it can.</returns>
    public static bool IsSafe(Player player, MonsterDefinition monster)
    {
        if (player.Attributes is not { } attributes || !BotFairnessRules.IsTargetAllowedForBot(player, monster))
        {
            return false;
        }

        var level = Get(monster, Stats.Level);
        return level > 0
            && level <= GetEffectiveLevel(player) + LevelHeadroom
            && GetExpectedHit(attributes, monster) <= SafeHitHealthShare * Math.Max(1, attributes[Stats.MaximumHealth])
            && CanKill(player, attributes, monster, level);
    }

    /// <summary>Gets the level of a character with its master levels and with those of its resets.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The level; 0 outside of the world.</returns>
    public static double GetEffectiveLevel(Player player)
    {
        if (player.Attributes is not { } attributes)
        {
            return 0;
        }

        var level = Math.Truncate(attributes[Stats.Level]) + Math.Truncate(attributes[Stats.MasterLevel]);
        return ResetFeaturePlugIn.Find(player.GameContext)?.Configuration is { } resets
            ? (Math.Truncate(attributes[Stats.Resets]) * Math.Max(0, resets.RequiredLevel)) + level
            : level;
    }

    private static double GetExpectedHit(IAttributeSystem attributes, MonsterDefinition monster)
    {
        var attackRate = Get(monster, Stats.AttackRatePvm);
        var defenseRate = attributes[Stats.DefenseRatePvm];
        var chance = attackRate <= 0 ? 1 : Math.Clamp(defenseRate < attackRate ? 1 - (defenseRate / attackRate) : HitChanceOfWeaker, LowestHitChance, 1);
        var damage = (Get(monster, Stats.MinimumPhysBaseDmg) + Get(monster, Stats.MaximumPhysBaseDmg)) / 2;
        return Math.Max(0, damage - attributes[Stats.DefensePvm]) * chance;
    }

    private static bool CanKill(Player player, IAttributeSystem attributes, MonsterDefinition monster, double level)
    {
        var configuration = player.GameContext.Configuration;
        var weapon = new[]
        {
            (Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg), (Stats.MinimumWizBaseDmg, Stats.MaximumWizBaseDmg), (Stats.MinimumCurseBaseDmg, Stats.MaximumCurseBaseDmg),
        }.Max(x => ((double)attributes[x.Item1] + attributes[x.Item2]) / 2);
        var power = weapon + (player.SkillList?.Skills.Select(x => Math.Max(0, x.Skill!.AttackDamage)).DefaultIfEmpty().Max() ?? 0);
        var defense = Get(monster, Stats.DefenseBase);
        var isMastered = player.SelectedCharacter?.CharacterClass?.IsMasterClass is true && attributes[Stats.Level] >= configuration.MaximumLevel;
        var hits = isMastered && level >= configuration.MinimumMonsterLevelForMasterExperience ? MaximumHitsToKill * MasterHitBudgetFactor : MaximumHitsToKill;
        return power > defense * MinimumAttackAdvantage && (power - defense) * hits >= Get(monster, Stats.MaximumHealth);
    }

    private static double Get(MonsterDefinition monster, AttributeDefinition attribute) => monster.Attributes.FirstOrDefault(x => x.AttributeDefinition == attribute)?.Value ?? 0;
}
