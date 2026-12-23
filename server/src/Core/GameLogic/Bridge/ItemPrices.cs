// <copyright file="ItemPrices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>Knows what stored items cost.</summary>
/// <param name="calculator">Calculates the prices.</param>
/// <param name="settings">The values of the kinds of items.</param>
/// <param name="logger">The logger.</param>
/// <remarks>Nothing evaluates price formulas yet. So whoever deals with an item which has one can't get a price.</remarks>
public sealed class ItemPrices(ItemPriceCalculator calculator, IItemStatSettings settings, ILogger logger)
{
    /// <summary>Gets the price to buy an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The price, never below 0; <c>null</c> if it can't be calculated.</returns>
    public long? GetBuyingPrice(Item item) => this.Get(item, calculator.CalculateFinalBuyingPrice);

    /// <summary>Gets what a merchant pays for an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The price, never below 0; <c>null</c> if it can't be calculated.</returns>
    public long? GetSellingPrice(Item item) => this.Get(item, calculator.CalculateSellingPrice);

    /// <summary>Gets the value of an item for the chance of a recipe. Some kinds have a fixed one, which counts for each piece.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The value; <c>null</c> if it can't be calculated.</returns>
    public long? GetCraftingReferencePrice(Item item)
        => item.Definition?.PriceDefinition?.CraftingReferencePrice is { } price ? price * (item.IsStackable() ? item.Durability() : 1) : this.GetBuyingPrice(item);

    /// <summary>Gets the price to repair an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="npcDiscount">Whether an NPC does it.</param>
    /// <returns>The price, never below 0; <c>null</c> if it can't be calculated.</returns>
    public long? GetRepairPrice(Item item, bool npcDiscount) => this.Get(item, x => calculator.CalculateRepairPrice(x, npcDiscount));

    /// <summary>Gets the durability of an item which isn't damaged.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The durability.</returns>
    public int GetMaximumDurability(Item item) => ItemDurability.GetMaximumOfOnePiece(new ItemFacts(item, settings));

    private long? Get(Item item, Func<IPricedItem, long> calculate)
    {
        try
        {
            return Math.Max(0, calculate(new ItemFacts(item, settings)));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "The item {Item} has no price.", item.Definition?.Number);
            return null;
        }
    }
}
