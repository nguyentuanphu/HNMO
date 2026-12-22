// <copyright file="ItemPriceRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The price settings of a kind of item.
/// </summary>
public sealed class ItemPriceRule
{
    /// <summary>Gets the settings of items without their own: an automatic price.</summary>
    public static ItemPriceRule Default { get; } = new();

    /// <summary>Gets the fixed prices by item level. They come before the formula.</summary>
    public IReadOnlyDictionary<int, long> PricePerLevel { get; init; } = new Dictionary<int, long>();

    /// <summary>Gets the formula of the base price, if there is one.</summary>
    public string? BasePriceFormula { get; init; }

    /// <summary>Gets how the durability changes the price.</summary>
    public ItemPriceQuantityScaling Quantity { get; init; }

    /// <summary>Gets what raises the price.</summary>
    public ItemPriceModifiers Modifiers { get; init; } = ItemPriceModifiers.All;

    /// <summary>Gets how the selling price is rounded.</summary>
    public ItemPriceRounding SellingPriceRounding { get; init; }
}
