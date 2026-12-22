// <copyright file="DamageOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The damage of an attack before it is split into health and shield damage.
/// </summary>
/// <param name="Damage">The damage.</param>
/// <param name="Attributes">Describes the hit.</param>
/// <param name="PetDamage">The damage before the multipliers, which wears off the weapon and the pet of the attacker.</param>
/// <param name="ManaToll">The mana which the soul barrier of the defender costs.</param>
/// <param name="ElementalDamage">The part of the damage which comes from pentagrams.</param>
public readonly record struct DamageOutcome(
    int Damage,
    DamageAttributes Attributes = DamageAttributes.Undefined,
    int PetDamage = 0,
    float ManaToll = 0,
    int ElementalDamage = 0);
