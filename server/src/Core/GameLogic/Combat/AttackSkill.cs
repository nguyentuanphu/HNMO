// <copyright file="AttackSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// The data of a skill which attacks.
/// </summary>
/// <param name="DamageType">The type of its damage.</param>
/// <param name="AttackDamage">Its own damage.</param>
public sealed record AttackSkill(DamageType DamageType, int AttackDamage)
{
    /// <summary>Gets the values of learned master skills which strengthen this skill without having a target attribute.</summary>
    public IReadOnlyList<float> MasterValues { get; init; } = [];

    /// <summary>Gets the resistance which works against the skill, if there is one.</summary>
    public CombatAttribute? ElementalModifier { get; init; }

    /// <summary>Gets a value indicating whether the effects of the skill ignore the <see cref="ElementalModifier"/>.</summary>
    public bool SkipElementalModifier { get; init; }

    /// <summary>Gets the attributes of the skill itself; <c>null</c> if it has no such attributes.</summary>
    public ICombatAttributes? Attributes { get; init; }
}
