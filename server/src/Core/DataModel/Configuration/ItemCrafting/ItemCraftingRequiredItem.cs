// <copyright file="ItemCraftingRequiredItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Properties;

/// <summary>
/// An item which a crafting requires.
/// </summary>
[Cloneable]
public partial class ItemCraftingRequiredItem
{
    /// <summary>Gets the possible items.</summary>
    public virtual ICollection<ItemDefinition> PossibleItems { get; protected set; } = null!;

    /// <summary>Gets or sets the minimum level of the item.</summary>
    public byte MinimumItemLevel { get; set; }

    /// <summary>Gets or sets the maximum level of the item.</summary>
    public byte MaximumItemLevel { get; set; }

    /// <summary>Gets the types of the required options.</summary>
    public virtual ICollection<ItemOptionType> RequiredItemOptions { get; protected set; } = null!;

    /// <summary>Gets or sets the minimum amount.</summary>
    public byte MinimumAmount { get; set; }

    /// <summary>Gets or sets the maximum amount.</summary>
    public byte MaximumAmount { get; set; }

    /// <summary>Gets or sets the result for the item after a success.</summary>
    public MixResult SuccessResult { get; set; }

    /// <summary>Gets or sets the result for the item after a failure.</summary>
    public MixResult FailResult { get; set; }

    /// <summary>Gets or sets the item level after a failure when <see cref="FailResult"/> is <see cref="MixResult.LevelLowered"/>.</summary>
    public byte? LevelAfterFail { get; set; }

    /// <summary>Gets or sets the divisor of the NPC price.</summary>
    public int NpcPriceDivisor { get; set; }

    /// <summary>Gets or sets the percentage to add.</summary>
    public byte AddPercentage { get; set; }

    /// <summary>Gets or sets the reference.</summary>
    public byte Reference { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.DescribeAmount()} x {this.DescribeItem()}{this.DescribeLevel()}{this.DescribeOptions()}";

    private string DescribeAmount()
    {
        return this.MinimumAmount == this.MaximumAmount ? $"{this.MinimumAmount}" : $"{this.MinimumAmount}~{this.MaximumAmount}";
    }

    private string? DescribeItem()
    {
        return this.PossibleItems.FirstOrDefault() is { } item ? item.Name.ToString() : Resources.RandomItemSummary;
    }

    private string DescribeLevel() => (this.MinimumItemLevel, this.MaximumItemLevel) switch
    {
        (0, 0) => string.Empty,
        var (minimum, maximum) when minimum == maximum => $"+{minimum}",
        var (minimum, maximum) => $"+{minimum}~{maximum}",
    };

    private string DescribeOptions() => string.Concat(this.RequiredItemOptions.Select(x => $"+{x.Name}"));
}
