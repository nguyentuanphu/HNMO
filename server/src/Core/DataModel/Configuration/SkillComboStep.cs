// <copyright file="SkillComboStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A step of a combo of skills.
/// </summary>
[Cloneable]
public partial class SkillComboStep
{
    /// <summary>Gets or sets the order.</summary>
    public int Order { get; set; }

    /// <summary>Gets or sets a value indicating whether this is the final step.</summary>
    public bool IsFinalStep { get; set; }

    /// <summary>Gets or sets the skill.</summary>
    public virtual Skill? Skill { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Order} - {this.Skill}";
}
