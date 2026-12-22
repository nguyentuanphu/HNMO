// <copyright file="SkillComboDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The definition of a combo of skills.
/// </summary>
[Cloneable]
public partial class SkillComboDefinition
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the maximum time to complete the combo.</summary>
    public TimeSpan MaximumCompletionTime { get; set; }

    /// <summary>Gets the steps.</summary>
    [MemberOfAggregate]
    public virtual ICollection<SkillComboStep> Steps { get; protected set; } = null!;

    /// <inheritdoc />
    public override string? ToString() => this.Name.ToString();
}
