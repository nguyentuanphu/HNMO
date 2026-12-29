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
    /// <summary>Gets the type of its damage. Physical is also the type of every attack without a skill.</summary>
    /// <remarks>Unconfirmed: a skill whose type is None counts as a physical one. The spec doesn't mention it.</remarks>
    public DamageType DamageType { get; } = DamageType == DamageType.None ? DamageType.Physical : DamageType;

    /// <summary>Gets the skill number, or <c>0</c> if unspecified.</summary>
    public short SkillNumber { get; init; }

    /// <summary>Gets the values of learned master skills which strengthen this skill without having a target attribute.</summary>
    public IReadOnlyList<float> MasterValues { get; init; } = [];

    /// <summary>Gets the extra master skill effect value (<c>Stats.MasterSkillEffectValue</c>) carried by this skill.</summary>
    public float MasterEffectValue { get; init; }

    /// <summary>Gets the skill number chain starting from this skill and walking down <c>ReplacedSkill</c> links.</summary>
    public IReadOnlyList<short> ReplacedSkillChain { get; init; } = [];

    /// <summary>Gets the resistance which works against the skill, if there is one.</summary>
    public CombatAttribute? ElementalModifier { get; init; }

    /// <summary>Gets a value indicating whether the effects of the skill ignore the <see cref="ElementalModifier"/>.</summary>
    public bool SkipElementalModifier { get; init; }

    /// <summary>Gets the magic effect of the skill on its target, if there is one.</summary>
    public MagicEffectDefinition? Effect { get; init; }

    /// <summary>Gets what the skill adds to its effect.</summary>
    public IReadOnlyList<EffectPowerUp> AdditionalPowerUps { get; init; } = [];

    /// <summary>Gets the attributes of the skill itself; <c>null</c> if it has no such attributes.</summary>
    public ICombatAttributes? Attributes { get; init; }
}
