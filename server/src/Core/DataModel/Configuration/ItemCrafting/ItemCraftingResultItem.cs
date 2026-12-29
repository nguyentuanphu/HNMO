// <copyright file="ItemCraftingResultItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// An item which results from a crafting.
/// </summary>
[Cloneable]
public partial class ItemCraftingResultItem
{
    /// <summary>Gets or sets the item, or <c>null</c> if the referenced item is modified.</summary>
    public virtual ItemDefinition? ItemDefinition { get; set; }

    /// <summary>Gets or sets the minimum of the random level.</summary>
    public byte RandomMinimumLevel { get; set; }

    /// <summary>Gets or sets the maximum of the random level.</summary>
    public byte RandomMaximumLevel { get; set; }

    /// <summary>Gets or sets the durability, if there is one.</summary>
    public byte? Durability { get; set; }

    /// <summary>Gets or sets the reference.</summary>
    public byte Reference { get; set; }

    /// <summary>Gets or sets the level to add.</summary>
    public byte AddLevel { get; set; }

    /// <summary>Gets or sets the chance of adding an excellent option to the result item.</summary>
    public short? ExcellentOptionChance { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.DescribeItem()}{this.DescribeLevel()}";

    private string? DescribeItem()
    {
        return this.ItemDefinition is { } item ? item.Name.ToString() : $"Referenced item {this.Reference} will be modified.";
    }

    private string DescribeLevel() => (this.RandomMinimumLevel, this.RandomMaximumLevel) switch
    {
        (0, 0) => string.Empty,
        var (minimum, maximum) when minimum == maximum => $"+{minimum}",
        var (minimum, maximum) => $"+{minimum}~{maximum}",
    };
}
