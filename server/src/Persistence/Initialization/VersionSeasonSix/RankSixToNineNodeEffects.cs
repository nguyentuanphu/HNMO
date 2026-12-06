// <copyright file="RankSixToNineNodeEffects.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// The effects of the rank 6-9 class nodes of the master tree whose value changes the buff or debuff of their skill (Season 9
/// client's master tooltips, <c>docs/audit/data/client-s9/master_tooltips.csv</c>; values: the suite's SkillList.xml STID with
/// MasterSkillPoint.lua). It's used by the data initialization and by <c>RankSixToNineNodeEffectsUpdatePlugIn</c>, so new and
/// existing databases end up with the same data; repeating it changes nothing.
/// </summary>
/// <remarks>
/// <para>
/// A master skill whose <see cref="MasterSkillDefinition.TargetAttribute"/> and <see cref="MasterSkillDefinition.Aggregation"/>
/// match a power-up of the effect it casts adds its value to that power-up (<c>MagicEffectPowerUpExtensions</c>). So each
/// node gets the attribute of its tooltip as target, and the effect gets a neutral power-up (0 added or 1 multiplied) where it
/// has none for that attribute; casting the skill without the node is unchanged.
/// </para>
/// <list type="bullet">
/// <item>Swell Life Mastery (363): "Swell Life additionally increases max. AG by 1.81-13.52 %": max AG × (1 + value).</item>
/// <item>Soul Barrier Mastery (406): "Soul Barrier skill increases max. Mana by additional 1.81-13.52 %": max mana × (1 + value).</item>
/// <item>Berserker Mastery (472): "Berserker skill increases Curse, Wizardry and Attack power by 8.03-70.53": the value is added to the
/// minimum and maximum wizardry, curse and physical damage bonuses of Berserker (after their multipliers).</item>
/// <item>Critical Damage Increase Mastery (522): "increases Excellent damage rate by additional 1.2-9.02 %": excellent damage chance + value.</item>
/// <item>Fire Slash Mastery (493): "Fire Slash skill's defense reduction increases by 1.81-13.52 %": the target's defense multiplier
/// 0.9 (10 % less) goes down by the value (to 0.88-0.76).</item>
/// <item>Weakness Strengthener (459) and Innovation Strengthener (460): "defense reduction increases by 6.32-53.2" (the 459 tooltip
/// repeats the Innovation text): the reduction of Weakness (damage) or Innovation (defense) × (1 + value / 100), in PvM and PvP; their
/// duration grows by half a second per level (<c>MagicEffectPowerUpExtensions</c>).</item>
/// </list>
/// Drain Life Mastery (462) and Fire Scream Mastery (520) work in code (<c>MasterSkillProcs</c>, <c>FireScreamSkillPlugIn</c>).
/// </remarks>
internal static class RankSixToNineNodeEffects
{
    private static readonly string Formula181Fraction = $"({SkillsInitializer.Formula181}) / 100";

    private static readonly NodeEffect[] NodeEffects =
    [
        new(SkillNumber.SwellLifeMastery, Stats.MaximumAbility, AggregateType.Multiplicate, Formula181Fraction),
        new(SkillNumber.SoulBarrierMastery, Stats.MaximumMana, AggregateType.Multiplicate, Formula181Fraction),
        new(SkillNumber.BerserkerMastery, Stats.BerserkerMasteryDamageBonus, AggregateType.AddRaw, SkillsInitializer.Formula803),
        new(SkillNumber.CriticalDamageIncM, Stats.ExcellentDamageChance, AggregateType.AddRaw, SkillsInitializer.Formula120Value),
        new(SkillNumber.FireSlashMastery, Stats.DefenseDecrement, AggregateType.Multiplicate, $"0 - {Formula181Fraction}"),
        new(SkillNumber.WeaknessStrengthener, Stats.WeaknessPhysDmgDecrement, AggregateType.Multiplicate, $"({SkillsInitializer.Formula632}) / 100"),
        new(SkillNumber.InnovationStrengthener, Stats.InnovationDefDecrement, AggregateType.Multiplicate, $"({SkillsInitializer.Formula632}) / 100"),
    ];

    /// <summary>
    /// The Berserker damage bonuses which get <see cref="Stats.BerserkerMasteryDamageBonus"/>.
    /// </summary>
    private static readonly AttributeDefinition[] BerserkerDamageBonuses =
    [
        Stats.BerserkerMinWizDmgBonus,
        Stats.BerserkerMaxWizDmgBonus,
        Stats.BerserkerMinCurseDmgBonus,
        Stats.BerserkerMaxCurseDmgBonus,
        Stats.BerserkerMinPhysDmgBonus,
        Stats.BerserkerMaxPhysDmgBonus,
    ];

    /// <summary>
    /// Gets the numbers of the nodes whose value goes into their skill's effect.
    /// </summary>
    internal static IEnumerable<SkillNumber> SkillNumbers => NodeEffects.Select(e => e.Number);

    /// <summary>
    /// Gives the nodes their target attributes, and the effects and summoner classes what they need. Safe to repeat.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static void Apply(IContext context, GameConfiguration gameConfiguration)
    {
        EnsureAttribute(context, gameConfiguration, Stats.BerserkerMasteryDamageBonus);
        foreach (var nodeEffect in NodeEffects)
        {
            if (gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)nodeEffect.Number) is not { MasterDefinition: { } masterDefinition } skill)
            {
                continue;
            }

            var target = nodeEffect.Target.GetPersistent(gameConfiguration);
            masterDefinition.TargetAttribute = target;
            masterDefinition.Aggregation = nodeEffect.Aggregation;
            masterDefinition.ValueFormula = nodeEffect.ValueFormula;
            skill.MagicEffectDef ??= masterDefinition.ReplacedSkill?.MagicEffectDef;
            if (skill.MagicEffectDef is not { } effect)
            {
                continue;
            }

            AddNeutralPowerUp(context, effect.PowerUpDefinitions, target, nodeEffect.Aggregation);
            if (effect.PowerUpDefinitionsPvp.Count > 0)
            {
                AddNeutralPowerUp(context, effect.PowerUpDefinitionsPvp, target, nodeEffect.Aggregation);
            }
        }

        AddBerserkerMasteryToSummoners(context, gameConfiguration);
        UseBaseEnergyForBless(gameConfiguration);
    }

    /// <summary>
    /// Bless adds the caster's energy / 100 to every stat, energy included. Taken from the total energy, the bonus of a Bless on
    /// the caster (or of two elves blessing each other) feeds itself without end and overflows the game server's stack; the
    /// base energy (the points spent) can't be raised by Bless.
    /// </summary>
    private static void UseBaseEnergyForBless(GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.MagicEffects.FirstOrDefault(e => e.Number == (short)MagicEffectNumber.Bless) is not { } bless)
        {
            return;
        }

        var baseEnergy = Stats.BaseEnergy.GetPersistent(gameConfiguration);
        foreach (var relation in bless.PowerUpDefinitions.Concat(bless.PowerUpDefinitionsPvp).SelectMany(p => p.Boost?.RelatedValues ?? []))
        {
            if (relation.InputAttribute?.Id == Stats.TotalEnergy.Id)
            {
                relation.InputAttribute = baseEnergy;
            }
        }
    }

    private static void AddNeutralPowerUp(IContext context, ICollection<PowerUpDefinition> powerUps, AttributeDefinition target, AggregateType aggregation)
    {
        if (powerUps.Any(p => p.TargetAttribute == target && p.Boost?.ConstantValue.AggregateType == aggregation))
        {
            return;
        }

        // Appended last: a monster creates the attribute of a debuff from its first element, which must be the reduction itself.
        var powerUp = context.CreateNew<PowerUpDefinition>();
        powerUp.TargetAttribute = target;
        powerUp.Boost = context.CreateNew<PowerUpDefinitionValue>();
        powerUp.Boost.ConstantValue.AggregateType = aggregation;
        powerUp.Boost.ConstantValue.Value = aggregation == AggregateType.Multiplicate ? 1 : 0;
        powerUps.Add(powerUp);
    }

    private static void AddBerserkerMasteryToSummoners(IContext context, GameConfiguration gameConfiguration)
    {
        var input = Stats.BerserkerMasteryDamageBonus.GetPersistent(gameConfiguration);
        foreach (var characterClass in gameConfiguration.CharacterClasses)
        {
            if (characterClass.AttributeCombinations.All(r => r.TargetAttribute?.Id != Stats.BerserkerMinWizDmgBonus.Id))
            {
                continue;
            }

            foreach (var bonus in BerserkerDamageBonuses)
            {
                if (characterClass.AttributeCombinations.Any(r => r.TargetAttribute?.Id == bonus.Id && r.InputAttribute?.Id == input.Id))
                {
                    continue;
                }

                // Added after the Berserker multipliers, so it's the flat value of the tooltip.
                characterClass.AttributeCombinations.Add(context.CreateNew<AttributeRelationship>(
                    bonus.GetPersistent(gameConfiguration),
                    1,
                    input,
                    InputOperator.Multiply,
                    default(AttributeDefinition?),
                    AggregateType.AddFinal));
            }
        }
    }

    private static void EnsureAttribute(IContext context, GameConfiguration gameConfiguration, AttributeDefinition attribute)
    {
        if (gameConfiguration.Attributes.All(a => a.Id != attribute.Id))
        {
            var persistent = context.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description);
            persistent.MaximumValue = attribute.MaximumValue;
            gameConfiguration.Attributes.Add(persistent);
        }
    }

    /// <summary>
    /// A node whose value goes into its skill's effect.
    /// </summary>
    /// <param name="Number">The skill number of the node.</param>
    /// <param name="Target">The attribute of the effect which gets the value.</param>
    /// <param name="Aggregation">How the value is combined with the effect's power-up.</param>
    /// <param name="ValueFormula">The value formula.</param>
    private sealed record NodeEffect(SkillNumber Number, AttributeDefinition Target, AggregateType Aggregation, string ValueFormula);
}
