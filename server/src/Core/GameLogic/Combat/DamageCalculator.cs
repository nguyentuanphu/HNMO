// <copyright file="DamageCalculator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates attacks from the chance to hit up to the split into health and shield damage.
/// </summary>
public static class DamageCalculator
{
    /// <summary>Rolls whether an attack hits, and calculates the hit. A miss costs no further draw.</summary>
    /// <param name="attack">The attack.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The hit; without damage and attributes if the attack misses.</returns>
    public static HitResult CalculateHit(Attack attack, IRandomizer random)
    {
        return random.NextRandomBool((double)HitChance.Get(attack.Attacker, attack.Defender))
            ? HitSplit.Split(CalculateDamage(attack, random), attack.Attacker, attack.Defender, attack.Skill, random)
            : default;
    }

    /// <summary>Calculates the damage of an attack which hits.</summary>
    /// <param name="attack">The attack.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The damage before the split.</returns>
    public static DamageOutcome CalculateDamage(Attack attack, IRandomizer random) => new DamagePipeline(attack, random).Run();
}
