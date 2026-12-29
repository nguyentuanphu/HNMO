// <copyright file="LuckyItemRefiningCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Refines a lucky equipment item into the configured refining stone or reward item.</summary>
/// <param name="settings">The settings.</param>
/// <remarks>
/// Conservative default: inherits <see cref="SimpleItemCraftingHandler"/> and rejects input items with non-positive durability.
/// Specific reward items and success rates are driven by the realm's <see cref="SimpleCraftingSettings"/>.
/// </remarks>
public class LuckyItemRefiningCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRate);
        if (error is not null)
        {
            return error;
        }

        if (items.SelectMany(x => x.Items).Any(x => x.Durability <= 0))
        {
            return CraftingResult.IncorrectMixItems;
        }

        return null;
    }

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        if (requiredItems.SelectMany(x => x.Items).Any(x => x.Durability <= 0))
        {
            return CraftingResult.IncorrectMixItems;
        }

        return base.ValidateMix(requiredItems, player, socketSlot);
    }
}
