// <copyright file="Bleeding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how strongly a target bleeds. A target bleeds only after a hit with damage.
/// </summary>
public static class Bleeding
{
    private const float ShareOfHit = 0.6f;

    /// <summary>Gets the damage of each tick for the effect of a skill.</summary>
    /// <param name="hit">The hit which causes the effect.</param>
    /// <param name="effectNumber">The number of the effect.</param>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <returns>The damage with decimals; 0 if the target doesn't bleed.</returns>
    public static float GetDamage(HitInfo hit, short effectNumber, ICombatAttributes attacker)
    {
        var share = effectNumber == EffectRules.StrongBleeding ? attacker[CombatAttribute.BleedingDamageMultiplier] : ShareOfHit;
        return hit.TotalDamage >= 1 ? hit.TotalDamage * share : 0;
    }

    /// <summary>Gets the damage of each tick for the effect of a master skill, which isn't applied twice.</summary>
    /// <param name="hit">The hit which causes the effect.</param>
    /// <param name="target">The target.</param>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="damagePerSecond">The fixed damage of the master skill.</param>
    /// <param name="strengthFactor">The damage of the master skill for each point of strength.</param>
    /// <returns>The damage with decimals; 0 if the target doesn't bleed.</returns>
    public static float GetMasterDamage(HitInfo hit, ICombatant target, ICombatAttributes attacker, float damagePerSecond, float strengthFactor)
    {
        return hit.TotalDamage >= 1 && !target.HasEffect(EffectRules.StrongBleeding)
            ? damagePerSecond + (strengthFactor * attacker[CombatAttribute.TotalStrength])
            : 0;
    }
}
