// <copyright file="BaseDamage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// Calculates the range of the damage from the weapon, the character and the skill, before defense and buffs.
/// </summary>
public static class BaseDamage
{
    private static readonly Dictionary<CombatAttribute, CombatAttribute> BonusOfResistance = new()
    {
        [CombatAttribute.IceResistance] = CombatAttribute.IceDamageBonus,
        [CombatAttribute.PoisonResistance] = CombatAttribute.PoisonDamageBonus,
        [CombatAttribute.LightningResistance] = CombatAttribute.LightningDamageBonus,
        [CombatAttribute.FireResistance] = CombatAttribute.FireDamageBonus,
        [CombatAttribute.EarthResistance] = CombatAttribute.EarthDamageBonus,
        [CombatAttribute.WindResistance] = CombatAttribute.WindDamageBonus,
        [CombatAttribute.WaterResistance] = CombatAttribute.WaterDamageBonus,
    };

    /// <summary>Gets the range.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="skill">The skill, if one is used.</param>
    /// <param name="isPvp">Whether players fight against each other.</param>
    /// <returns>The range. The lower bound can be above the upper one.</returns>
    public static DamageRange Get(ICombatAttributes attacker, AttackSkill? skill, bool isPvp)
    {
        var skillDamage = skill is null ? default : GetSkillDamage(attacker, skill);
        var range = AddCharacterDamage(attacker, skill?.DamageType ?? DamageType.Physical, skillDamage);
        if (IsSummonerSkill(attacker, skill))
        {
            range = range.Add(attacker[CombatAttribute.SkillDamageBonus]);
        }

        if (isPvp)
        {
            return range;
        }

        var bonus = attacker[CombatAttribute.BaseDamageBonusPvm] + (skill is null ? 0 : attacker[CombatAttribute.SkillDamageBonusPvm]);
        return range.Add(bonus, bonus + attacker[CombatAttribute.BaseMaxDamageBonusPvm]);
    }

    /// <summary>Gets the part of the range which comes from the skill.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The range.</returns>
    public static DamageRange GetSkillDamage(ICombatAttributes attacker, AttackSkill skill)
    {
        var damage = skill.AttackDamage + skill.MasterValues.Sum(value => (int)value);
        var range = new DamageRange(damage, damage + (damage / 2));
        if (skill.ElementalModifier is { } modifier && BonusOfResistance.TryGetValue(modifier, out var elementalBonus))
        {
            range = range.Add(attacker[elementalBonus]);
        }

        var isSummonerSkill = IsSummonerSkill(attacker, skill);
        if (!isSummonerSkill && skill.DamageType != DamageType.Fenrir)
        {
            range = range.Add(attacker[CombatAttribute.SkillDamageBonus]);
        }

        if (skill.Attributes is { } skillAttributes)
        {
            range = range.Add(skillAttributes[CombatAttribute.SkillBaseDamageBonus]);
            var multiplier = skillAttributes[CombatAttribute.SkillBaseMultiplier];
            if (multiplier > 0)
            {
                range = new((int)(range.Min * multiplier), (int)(range.Max * multiplier));
            }
        }

        if (skill.DamageType == DamageType.Physical && attacker[CombatAttribute.HasDoubleWield] > 0)
        {
            range = new(range.Min / 2, range.Max / 2);
        }

        return isSummonerSkill ? AddSummonerBonus(attacker, skill.DamageType, range) : range;
    }

    private static bool IsSummonerSkill(ICombatAttributes attacker, AttackSkill? skill)
    {
        return skill is not null && skill.DamageType != DamageType.Fenrir && attacker[CombatAttribute.MinimumCurseBaseDmg] > 0;
    }

    private static DamageRange AddSummonerBonus(ICombatAttributes attacker, DamageType damageType, DamageRange range)
    {
        var bonus = attacker[CombatAttribute.WizardryAndCurseBaseDmgBonus];
        range = range.Add(
            bonus + attacker[CombatAttribute.MinWizardryAndCurseDmgBonus],
            bonus + attacker[CombatAttribute.MaxWizardryAndCurseDmgBonus]);
        return damageType switch
        {
            DamageType.Wizardry => range.Add(attacker[CombatAttribute.BerserkerMinWizDmgBonus], attacker[CombatAttribute.BerserkerMaxWizDmgBonus]),
            DamageType.Curse => range.Add(attacker[CombatAttribute.BerserkerMinCurseDmgBonus], attacker[CombatAttribute.BerserkerMaxCurseDmgBonus]),
            _ => range,
        };
    }

    // Unconfirmed: a skill whose damage type is None counts as a physical one here. The spec doesn't mention it.
    private static DamageRange AddCharacterDamage(ICombatAttributes attacker, DamageType damageType, DamageRange skillDamage)
    {
        return damageType switch
        {
            DamageType.Wizardry => Multiply(
                skillDamage,
                attacker[CombatAttribute.MinimumWizBaseDmg],
                attacker[CombatAttribute.MaximumWizBaseDmg],
                attacker[CombatAttribute.WizardryAttackDamageIncrease]),
            DamageType.Curse => Multiply(
                skillDamage,
                attacker[CombatAttribute.MinimumCurseBaseDmg],
                attacker[CombatAttribute.MaximumCurseBaseDmg],
                attacker[CombatAttribute.CurseAttackDamageIncrease]),
            DamageType.Fenrir => skillDamage.Add(attacker[CombatAttribute.FenrirBaseDmg]),
            _ => skillDamage.Add(attacker[CombatAttribute.MinimumPhysBaseDmg], attacker[CombatAttribute.MaximumPhysBaseDmg]),
        };
    }

    private static DamageRange Multiply(DamageRange skillDamage, float min, float max, float factor)
    {
        return new((int)((min + skillDamage.Min) * factor), (int)((max + skillDamage.Max) * factor));
    }
}
