// <copyright file="HitSplit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Splits damage into the parts for health and shield.
/// </summary>
public static class HitSplit
{
    /// <summary>
    /// Splits the damage. The draws are the hit shock, the shield damage of a skill, and the bypass of the shield.
    /// The last one is also rolled for attackers which never hit a shield.
    /// </summary>
    /// <param name="damage">The damage.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The defender.</param>
    /// <param name="skill">The skill, if one is used.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The hit.</returns>
    public static HitResult Split(DamageOutcome damage, ICombatant attacker, ICombatant defender, AttackSkill? skill, IRandomizer random)
    {
        var amount = unchecked((uint)damage.Damage);
        var causesHitShock = CanGetHitShock(defender, amount) && random.NextRandomBool((double)defender.Attributes[CombatAttribute.HitShockChance]);
        var (health, shield) = SplitAmount(amount, attacker, defender.Attributes, skill, random);
        return new(new(health, shield, damage.Attributes, damage.ManaToll, damage.PetDamage), causesHitShock, damage.ElementalDamage);
    }

    private static bool CanGetHitShock(ICombatant defender, uint damage)
    {
        return defender.Kind == CombatantKind.Player
            && !(defender.Attributes[CombatAttribute.IsUniriaEquipped] > 0)
            && !(defender.Attributes[CombatAttribute.IsDinorantEquipped] > 0)
            && !(defender.Attributes[CombatAttribute.IsHorseEquipped] > 0)
            && damage >= defender.Attributes[CombatAttribute.HitShockDamageThreshold];
    }

    private static (uint Health, uint Shield) SplitAmount(uint damage, ICombatant attacker, ICombatAttributes defender, AttackSkill? skill, IRandomizer random)
    {
        var currentShield = defender[CombatAttribute.CurrentShield];
        if (skill?.Attributes is { } skillAttributes && random.NextRandomBool((double)skillAttributes[CombatAttribute.DragonSlasherShieldDamageChance]))
        {
            return (damage, (uint)(currentShield * skillAttributes[CombatAttribute.DragonSlasherShieldDamageRate]));
        }

        var isBypassed = random.NextRandomBool((double)attacker.Attributes[CombatAttribute.ShieldBypassChance]);
        if (isBypassed || currentShield < 1 || attacker.Kind is not (CombatantKind.Player or CombatantKind.Pet))
        {
            return (damage, 0);
        }

        var shieldShare = Math.Clamp(
            defender[CombatAttribute.ShieldRatio] + defender[CombatAttribute.ShieldRateIncrease] - attacker.Attributes[CombatAttribute.ShieldDecreaseRateIncrease],
            0f,
            1f);
        return ((uint)(damage * (1 - shieldShare)), (uint)(damage * shieldShare));
    }
}
