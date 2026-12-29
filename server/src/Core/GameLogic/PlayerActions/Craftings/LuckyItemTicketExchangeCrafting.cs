// <copyright file="LuckyItemTicketExchangeCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Exchanges a Lucky Item Ticket for the matching class-qualified item in <see cref="SimpleCraftingSettings.ResultItems"/>.</summary>
/// <param name="settings">The settings.</param>
public class LuckyItemTicketExchangeCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRate);
        if (error is not null)
        {
            return error;
        }

        if (this.FindResultDefinition(player) is null)
        {
            return CraftingResult.IncorrectMixItems;
        }

        return null;
    }

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        if (this.FindResultDefinition(player) is not { } definition)
        {
            return CraftingResult.IncorrectMixItems;
        }

        var staying = requiredItems
            .Where(x => x.ItemRequirement.SuccessResult is not (MixResult.Disappear or MixResult.DisappearAndProtectReferencedItems))
            .SelectMany(x => x.Items)
            .ToList();
        return CraftingKinds.CanFitInWindow(staying, [definition]) ? null : CraftingResult.TooManyItems;
    }

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var definition = this.FindResultDefinition(player)!;
        var item = CreateItem(player, definition);
        item.Durability = player.GameContext.ItemPrices.GetMaximumDurability(item);
        return new([item]);
    }

    private ItemDefinition? FindResultDefinition(Player player)
    {
        if (player.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return null;
        }

        return this.Settings.ResultItems
            .Select(x => x.ItemDefinition)
            .OfType<ItemDefinition>()
            .Where(x => x.IsActive && x.QualifiedCharacters.Any(c => c.Number == characterClass.Number))
            .OrderBy(x => x.QualifiedCharacters.Count)
            .ThenBy(x => x.Number)
            .FirstOrDefault();
    }
}
