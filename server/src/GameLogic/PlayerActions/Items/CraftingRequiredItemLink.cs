// <copyright file="CraftingRequiredItemLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>
/// Defines which actual items of the <see cref="Player.TemporaryStorage"/> are fulfilling a specific item requirement.
/// </summary>
public class CraftingRequiredItemLink
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CraftingRequiredItemLink"/> class.
    /// </summary>
    /// <param name="items">The items which are linked to the <see cref="ItemCraftingRequiredItem"/>.</param>
    /// <param name="requiredItem">The required item.</param>
    public CraftingRequiredItemLink(IEnumerable<Item> items, ItemCraftingRequiredItem requiredItem)
    {
        this.Items = items;
        this.ItemRequirement = requiredItem;
    }

    /// <summary>
    /// Gets or sets the he items which are linked to the <see cref="ItemCraftingRequiredItem"/>.
    /// </summary>
    public IEnumerable<Item> Items { get; set; }

    /// <summary>
    /// Gets or sets the item requirement.
    /// </summary>
    public ItemCraftingRequiredItem ItemRequirement { get; set; }

    /// <summary>
    /// Gets or sets how many pieces the mix takes from the <see cref="Items"/>; <c>null</c>, if it takes as few as
    /// possible: one of each item, and at least the minimum amount of the requirement.
    /// </summary>
    public int? Pieces { get; set; }

    /// <summary>
    /// Gets the pieces which the mix takes from each of the <see cref="Items"/>. An item which doesn't stack is taken as
    /// a whole. Each item gives one piece first, then the first stacks are used up.
    /// </summary>
    /// <returns>The items with their taken pieces, which can be 0.</returns>
    public IReadOnlyList<ItemCostPieces> GetTakenPieces()
    {
        var items = this.Items.ToList();
        var taken = new int[items.Count];
        var rest = this.Pieces ?? Math.Max(items.Count, this.ItemRequirement.MinimumAmount);
        for (var i = 0; i < items.Count && rest > 0; i++, rest--)
        {
            taken[i] = 1;
        }

        for (var i = 0; i < items.Count && rest > 0; i++)
        {
            var more = Math.Min(rest, ItemCosts.PiecesOf(items[i]) - taken[i]);
            taken[i] += more;
            rest -= more;
        }

        return items.Select((item, i) => new ItemCostPieces(item, taken[i])).ToList();
    }
}