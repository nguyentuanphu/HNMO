// <copyright file="FireScream.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>The rule of the skill Fire Scream, whose hits can explode.</summary>
public static class FireScream
{
    /// <summary>The radius of the explosion.</summary>
    public const int ExplosionRadius = 2;

    /// <summary>Rolls whether a hit explodes.</summary>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool RollExplosion(IRandomizer randomizer) => randomizer.NextRandomBool(0.3);

    /// <summary>Gets the damage of the explosion.</summary>
    /// <param name="hitDamage">The damage of the hit.</param>
    /// <param name="masteryDamage">What the mastery of the skill adds.</param>
    /// <returns>The damage.</returns>
    public static uint GetExplosionDamage(uint hitDamage, uint masteryDamage) => (hitDamage / 10) + masteryDamage;
}
