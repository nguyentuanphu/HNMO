// <copyright file="Skill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// A skill.
/// </summary>
[Cloneable]
public partial class Skill
{
    /// <summary>Gets or sets the number.</summary>
    [Display(AutoGenerateField = true)]
    public short Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the attack damage.</summary>
    public int AttackDamage { get; set; }

    /// <summary>Gets the requirements.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRequirement> Requirements { get; protected set; } = null!;

    /// <summary>Gets the requirements which are consumed.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRequirement> ConsumeRequirements { get; protected set; } = null!;

    /// <summary>Gets the relationships of attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRelationship> AttributeRelationships { get; protected set; } = null!;

    /// <summary>Gets or sets the range.</summary>
    public short Range { get; set; }

    /// <summary>Gets or sets the damage type.</summary>
    public DamageType DamageType { get; set; }

    /// <summary>Gets or sets the type of the skill.</summary>
    public SkillType SkillType { get; set; }

    /// <summary>Gets or sets the target.</summary>
    public SkillTarget Target { get; set; }

    /// <summary>Gets or sets the range of implicit targets.</summary>
    public short ImplicitTargetRange { get; set; }

    /// <summary>Gets or sets the restriction of the targets.</summary>
    public SkillTargetRestriction TargetRestriction { get; set; }

    /// <summary>Gets or sets a value indicating whether the skill moves to the target.</summary>
    public bool MovesToTarget { get; set; }

    /// <summary>Gets or sets a value indicating whether the skill moves the target.</summary>
    public bool MovesTarget { get; set; }

    /// <summary>Gets or sets the target of the elemental modifier.</summary>
    public virtual AttributeDefinition? ElementalModifierTarget { get; set; }

    /// <summary>Gets or sets a value indicating whether the elemental modifier is skipped.</summary>
    public bool SkipElementalModifier { get; set; }

    /// <summary>Gets or sets the magic effect.</summary>
    public virtual MagicEffectDefinition? MagicEffectDef { get; set; }

    /// <summary>Gets the qualified classes.</summary>
    public virtual ICollection<CharacterClass> QualifiedCharacters { get; protected set; } = null!;

    /// <summary>Gets or sets the definition as a master skill.</summary>
    [MemberOfAggregate]
    public virtual MasterSkillDefinition? MasterDefinition { get; set; }

    /// <summary>Gets or sets the settings as an area skill.</summary>
    [MemberOfAggregate]
    public virtual AreaSkillSettings? AreaSkillSettings { get; set; }

    /// <summary>Gets or sets the number of hits of one attack.</summary>
    public short NumberOfHitsPerAttack { get; set; }

    /// <inheritdoc />
    public override string? ToString() => this.Name.ToString();
}
