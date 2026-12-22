// <copyright file="ItemPriceDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The definition of the price of items.
/// </summary>
[Cloneable]
public partial class ItemPriceDefinition
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the formula of the base price, if there is one.</summary>
    public string? BasePriceFormula { get; set; }

    /// <summary>Gets the prices by level.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemLevelPrice> PricePerLevel { get; protected set; } = null!;

    /// <summary>Gets or sets the scaling by quantity.</summary>
    public ItemPriceQuantityScaling QuantityScaling { get; set; }

    /// <summary>Gets or sets the parts of an item which modify the price.</summary>
    public ItemPriceModifiers Modifiers { get; set; }

    /// <summary>Gets or sets the rounding of the selling price.</summary>
    public ItemPriceRounding SellingPriceRounding { get; set; }

    /// <summary>Gets or sets the reference price for crafting, if there is one.</summary>
    public long? CraftingReferencePrice { get; set; }

    /// <summary>Gets the name as it is stored, with all its translations.</summary>
    /// <returns>The stored name.</returns>
    public override string ToString() => this.Name;
}
