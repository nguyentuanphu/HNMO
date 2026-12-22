// <copyright file="Reflection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how much damage a player who was hit returns.
/// </summary>
public static class Reflection
{
    /// <summary>Determines whether a hit can be reflected. Poison and reflected damage never can.</summary>
    /// <param name="hit">The hit.</param>
    /// <returns><c>true</c> if it can.</returns>
    public static bool IsPossible(HitInfo hit) => (hit.Attributes & (DamageAttributes.Poison | DamageAttributes.Reflected)) == 0;

    /// <summary>Gets the damage which is always reflected.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="defender">The attributes of the player who was hit.</param>
    /// <returns>The damage; 0 if nothing is reflected.</returns>
    public static int GetStandard(HitInfo hit, ICombatAttributes defender)
    {
        var share = defender[CombatAttribute.DamageReflection];
        return share > 0 ? (int)(hit.TotalDamage * share) : 0;
    }

    /// <summary>Rolls for a full reflection. A hit of a pet never gets one and costs no draw.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The attributes of the player who was hit.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The damage; 0 if nothing is reflected.</returns>
    public static int RollFull(HitInfo hit, ICombatant attacker, ICombatAttributes defender, IRandomizer random)
    {
        var chance = defender[CombatAttribute.FullyReflectDamageAfterHitChance];
        if (attacker.Kind == CombatantKind.Pet || !(chance > 0) || !random.NextRandomBool((double)chance))
        {
            return 0;
        }

        return (int)(attacker.Kind == CombatantKind.Player ? hit.TotalDamage : attacker.Attributes[CombatAttribute.MaximumPhysBaseDmg]);
    }
}
