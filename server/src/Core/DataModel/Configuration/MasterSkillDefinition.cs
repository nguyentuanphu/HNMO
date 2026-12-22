// <copyright file="MasterSkillDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;

/// <summary>
/// The definition of a master skill.
/// </summary>
[Cloneable]
public partial class MasterSkillDefinition
{
    /// <summary>Gets or sets the root.</summary>
    [Required]
    public virtual MasterSkillRoot? Root { get; set; }

    /// <summary>Gets the required master skills.</summary>
    public virtual ICollection<Skill> RequiredMasterSkills { get; protected set; } = null!;

    /// <summary>Gets or sets the rank.</summary>
    public byte Rank { get; set; }

    /// <summary>Gets or sets the maximum level.</summary>
    public byte MaximumLevel { get; set; }

    /// <summary>Gets or sets the minimum level.</summary>
    public byte MinimumLevel { get; set; }

    /// <summary>Gets or sets the formula of the value.</summary>
    public string ValueFormula { get; set; } = string.Empty;

    /// <summary>Gets or sets the formula of the displayed value.</summary>
    public string DisplayValueFormula { get; set; } = string.Empty;

    /// <summary>Gets or sets the target attribute.</summary>
    public virtual AttributeDefinition? TargetAttribute { get; set; }

    /// <summary>Gets or sets the type of the aggregation.</summary>
    public AggregateType Aggregation { get; set; }

    /// <summary>Gets the passive power-ups.</summary>
    [MemberOfAggregate]
    public virtual ICollection<PowerUpDefinition> PassivePowerUps { get; protected set; } = null!;

    /// <summary>Gets or sets the replaced skill.</summary>
    public virtual Skill? ReplacedSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the duration is extended.</summary>
    public bool ExtendsDuration { get; set; }

    /// <inheritdoc />
    public override string ToString() => typeof(MasterSkillDefinition).GetTypeCaption();
}
