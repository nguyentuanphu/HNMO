// <copyright file="PlayerVitals.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The values of a player which decide about a hit that arrives.
/// </summary>
/// <param name="MaximumHealth">The maximum health.</param>
/// <param name="Shield">The current shield.</param>
/// <param name="Mana">The current mana.</param>
/// <param name="BurstRatio">The part of the maximum health which must be exceeded to show a burst of the shield.</param>
public readonly record struct PlayerVitals(float MaximumHealth, float Shield, float Mana, float BurstRatio)
{
    /// <summary>Reads the values from attributes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>The values.</returns>
    public static PlayerVitals From(ICombatAttributes attributes) => new(
        attributes[CombatAttribute.MaximumHealth],
        attributes[CombatAttribute.CurrentShield],
        attributes[CombatAttribute.CurrentMana],
        attributes[CombatAttribute.OverShieldBurstDamageRatio]);
}
