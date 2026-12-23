// <copyright file="HitInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The damage of a hit.
/// </summary>
/// <param name="HealthDamage">The part which the health takes.</param>
/// <param name="ShieldDamage">The part which the shield takes. What it can't absorb goes to the health.</param>
/// <param name="Attributes">Describes the hit.</param>
/// <param name="ManaToll">The mana which the soul barrier of the defender costs.</param>
/// <param name="PetDamage">The damage which wears off the weapon and the pet of the attacker.</param>
public readonly record struct HitInfo(uint HealthDamage, uint ShieldDamage, DamageAttributes Attributes, float ManaToll = 0, int PetDamage = 0)
{
    /// <summary>Gets the damage to health and shield together. A miss has none.</summary>
    public uint TotalDamage => this.HealthDamage + this.ShieldDamage;

    /// <summary>Gets a value indicating whether the target gets a hit shock. It's only set for the views.</summary>
    public bool CausesHitShock { get; init; }
}
