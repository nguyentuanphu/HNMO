// <copyright file="QuestMonsterKillRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

/// <summary>
/// A monster whose kills a quest requires.
/// </summary>
[Cloneable]
public partial class QuestMonsterKillRequirement
{
    /// <summary>Gets or sets the monster.</summary>
    [Required]
    public virtual MonsterDefinition? Monster { get; set; }

    /// <summary>Gets or sets the minimum number.</summary>
    public int MinimumNumber { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.MinimumNumber}x {this.Monster}";
}
