// <copyright file="LuckyItemRefiningCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Refines an unworn Lucky Armor piece into the configured refining jewel using full- vs damaged-durability success rates.</summary>
/// <param name="settings">The settings.</param>
public class LuckyItemRefiningCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>Default success rate percentage for Lucky Item Refining at full durability.</summary>
    public const byte LuckyRefiningSuccessRatePercent = 80;

    /// <summary>Default success rate percentage for Lucky Item Refining below full durability.</summary>
    public const byte LuckyRefiningDamagedSuccessRatePercent = 30;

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

        var damagedRate = this.Settings.SuccessPercent > 0 ? this.Settings.SuccessPercent : LuckyRefiningDamagedSuccessRatePercent;
        var fullRate = this.Settings.MaximumSuccessPercent > 0 ? this.Settings.MaximumSuccessPercent : LuckyRefiningSuccessRatePercent;
        var isFullDurability = inputs.All(x =>
            x.Durability >= Math.Max(player.GameContext.ItemPrices.GetMaximumDurability(x), x.Definition?.Durability ?? 0));
        successRate = isFullDurability ? fullRate : damagedRate;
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
