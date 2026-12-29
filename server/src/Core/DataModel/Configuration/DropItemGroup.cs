// <copyright file="DropItemGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// A group of items which can drop.
/// </summary>
[Cloneable]
public partial class DropItemGroup
{
    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the chance.</summary>
    public double Chance { get; set; }

    /// <summary>Gets or sets the minimum level of the monster, if there is one.</summary>
    public byte? MinimumMonsterLevel { get; set; }

    /// <summary>Gets or sets the maximum level of the monster, if there is one.</summary>
    public byte? MaximumMonsterLevel { get; set; }

    /// <summary>Gets or sets the monster.</summary>
    public virtual MonsterDefinition? Monster { get; set; }

    /// <summary>Gets or sets the level of the item, if there is one.</summary>
    public byte? ItemLevel { get; set; }

    /// <summary>Gets or sets the type of the item.</summary>
    public SpecialItemType ItemType { get; set; }

    /// <summary>Gets or sets the chance to add excellent options, if there is one.</summary>
    public float? ExcellentOptionsAddChance { get; set; }

    /// <summary>Gets or sets the maximum number of excellent options per item, if there is one.</summary>
    public int? ExcellentOptionsMaximumOptionsPerItem { get; set; }

    /// <summary>Gets or sets the weighted table for the socket count of dropped items.</summary>
    public virtual WeightedValueTable? SocketCountTable { get; set; }

    /// <summary>Gets the possible items.</summary>
    public virtual ICollection<ItemDefinition> PossibleItems { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Description.ToString() ?? string.Empty;
}
