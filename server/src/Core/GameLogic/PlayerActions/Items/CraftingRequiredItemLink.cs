// <copyright file="CraftingRequiredItemLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;

/// <summary>The items which a player has put into the window for something which a recipe requires.</summary>
/// <param name="items">The items.</param>
/// <param name="requiredItem">What the recipe requires.</param>
public class CraftingRequiredItemLink(IEnumerable<Item> items, ItemCraftingRequiredItem requiredItem)
{
    /// <summary>Gets the items.</summary>
    public IEnumerable<Item> Items { get; } = [.. items];

    /// <summary>Gets what the recipe requires.</summary>
    public ItemCraftingRequiredItem ItemRequirement { get; } = requiredItem;
}
