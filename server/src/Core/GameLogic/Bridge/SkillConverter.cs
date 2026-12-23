// <copyright file="SkillConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.DataModel.Configuration;

/// <summary>Converts stored skills into what the formulas of a fight need.</summary>
public static class SkillConverter
{
    private static readonly Dictionary<Guid, CombatAttribute> Resistances = Enum.GetValues<CombatAttribute>()
        .Where(x => Attributes.Stats.ElementResistanceToDamageBonus.ContainsKey(CombatAttributes.GetDefinition(x)))
        .ToDictionary(x => CombatAttributes.GetDefinition(x).Id);

    /// <summary>Converts a skill.</summary>
    /// <param name="skill">The stored skill.</param>
    /// <returns>The skill for an attack.</returns>
    /// <remarks>What learned master skills and the attributes of the skill add comes from <see cref="ISkillList.GetAttackSkill"/>.</remarks>
    public static AttackSkill ToAttackSkill(this Skill skill) => new(skill.DamageType, skill.AttackDamage)
    {
        ElementalModifier = skill.ElementalModifierTarget is { } target && Resistances.TryGetValue(target.Id, out var resistance) ? resistance : null,
        SkipElementalModifier = skill.SkipElementalModifier,
        Effect = skill.MagicEffectDef,
    };
}
