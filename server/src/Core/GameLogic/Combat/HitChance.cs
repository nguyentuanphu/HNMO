// <copyright file="HitChance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how likely an attack hits.
/// </summary>
public static class HitChance
{
    private const float ChanceAgainstBetterDefense = 0.03f;

    /// <summary>Gets the chance for any attack.</summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The defender.</param>
    /// <returns>The chance, usually from 0 to 1.</returns>
    /// <remarks>A pet hits a player with the chance against monsters, although the defense against players counts then.</remarks>
    public static float Get(ICombatant attacker, ICombatant defender)
    {
        return attacker.Kind == CombatantKind.Player && defender.Kind == CombatantKind.Player
            ? GetPvp(attacker.Attributes, defender.Attributes)
            : GetPvm(attacker.Attributes, defender.Attributes);
    }

    /// <summary>Gets the chance of a player against a player.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="defender">The attributes of the defender.</param>
    /// <returns>The chance from 0 to 1.</returns>
    public static float GetPvp(ICombatAttributes attacker, ICombatAttributes defender)
    {
        var attackerLevel = attacker[CombatAttribute.TotalLevel];
        var defenderLevel = defender[CombatAttribute.TotalLevel];
        var rateShare = GetShare(attacker[CombatAttribute.AttackRatePvp], defender[CombatAttribute.DefenseRatePvp]);
        var chance = rateShare * 2.0f * GetShare(attackerLevel, defenderLevel);
        var penalty = (defenderLevel - attackerLevel) switch
        {
            >= 300 => 0.15f,
            >= 200 => 0.10f,
            >= 100 => 0.05f,
            _ => 0.0f,
        };

        return Math.Clamp(chance - penalty, 0.0f, 1.0f);
    }

    /// <summary>Gets the chance of every attack in which not both sides are players.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="defender">The attributes of the defender.</param>
    /// <returns>The chance. It is 3 % if the defense rate reaches the attack rate, but can be lower just before that.</returns>
    public static float GetPvm(ICombatAttributes attacker, ICombatAttributes defender)
    {
        var attackRate = attacker[CombatAttribute.AttackRatePvm];
        var defenseRate = GetDefenseRatePvm(defender);
        return defenseRate < attackRate ? 1.0f - (defenseRate / attackRate) : ChanceAgainstBetterDefense;
    }

    /// <summary>Gets the defense rate which works against <see cref="CombatAttribute.AttackRatePvm"/>.</summary>
    /// <param name="defender">The attributes of the defender.</param>
    /// <returns>The rate.</returns>
    public static float GetDefenseRatePvm(ICombatAttributes defender)
    {
        return defender[CombatAttribute.DefenseRatePvm] + defender[CombatAttribute.IncreaseBlockBonus];
    }

    private static float GetShare(float own, float other) => own + other > 0 ? own / (own + other) : 0.5f;
}
