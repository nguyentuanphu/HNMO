// <copyright file="LuckyItemRefiningCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Refines an unworn Lucky Armor piece into the configured refining jewel at an 80% success rate.</summary>
/// <param name="settings">The settings.</param>
public class LuckyItemRefiningCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>Default success rate percentage for Lucky Item Refining.</summary>
    public const byte LuckyRefiningSuccessRatePercent = 80;

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRate);
        if (error is not null)
        {
            return error;
        }

        var inputs = items.SelectMany(x => x.Items).ToList();
        if (inputs.Count == 0
            || inputs.Any(x => x.Durability <= 0 || !LuckyArmorRules.IsLuckyArmor(x) || (player.Inventory?.EquippedItems.Contains(x) ?? false)))
        {
            return CraftingResult.IncorrectMixItems;
        }

        successRate = LuckyRefiningSuccessRatePercent;
        return null;
    }

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        var inputs = requiredItems.SelectMany(x => x.Items).ToList();
        if (inputs.Count == 0
            || inputs.Any(x => x.Durability <= 0 || !LuckyArmorRules.IsLuckyArmor(x) || (player.Inventory?.EquippedItems.Contains(x) ?? false)))
        {
            return CraftingResult.IncorrectMixItems;
        }

        return base.ValidateMix(requiredItems, player, socketSlot);
    }
}
