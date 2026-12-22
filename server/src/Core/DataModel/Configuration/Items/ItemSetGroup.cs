// <copyright file="ItemSetGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A set of items.
/// </summary>
[Cloneable]
public partial class ItemSetGroup
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the set always applies.</summary>
    public bool AlwaysApplies { get; set; }

    /// <summary>Gets or sets a value indicating whether the items are counted distinctly.</summary>
    public bool CountDistinct { get; set; }

    /// <summary>Gets or sets the minimum number of items.</summary>
    public int MinimumItemCount { get; set; }

    /// <summary>Gets or sets the level of the set.</summary>
    public int SetLevel { get; set; }

    /// <summary>Gets or sets the options of the set.</summary>
    public virtual ItemOptionDefinition? Options { get; set; }

    /// <summary>Gets the items of the set.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOfItemSet> Items { get; protected set; } = null!;
}
