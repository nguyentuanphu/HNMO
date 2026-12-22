// <copyright file="QuestItemRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// An item which a quest requires.
/// </summary>
[Cloneable]
public partial class QuestItemRequirement
{
    /// <summary>Gets or sets the item.</summary>
    [Required]
    public virtual ItemDefinition? Item { get; set; }

    /// <summary>Gets or sets the drop group.</summary>
    public virtual DropItemGroup? DropItemGroup { get; set; }

    /// <summary>Gets or sets the minimum number.</summary>
    public int MinimumNumber { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.MinimumNumber} x {this.Item?.Name}";
}
