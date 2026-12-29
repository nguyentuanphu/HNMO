// <copyright file="LuckyItemTicketExchangeCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Exchanges exactly one Lucky Item Ticket for the matching class-qualified item linked by <see cref="ItemCraftingRequiredItem.Reference"/>.</summary>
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

        var tickets = items.SelectMany(x => x.Items).ToList();
        if (tickets.Count != 1 || CountPieces(tickets) != 1)
        {
            return CraftingResult.IncorrectMixItems;
        }

        if (this.FindResultDefinition(player, items) is null)
        {
            return CraftingResult.IncorrectMixItems;
        }

        return null;
    }

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        var tickets = requiredItems.SelectMany(x => x.Items).ToList();
        if (tickets.Count != 1 || CountPieces(tickets) != 1)
        {
            return CraftingResult.IncorrectMixItems;
        }

        if (this.FindResultDefinition(player, requiredItems) is not { } definition)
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
        var definition = this.FindResultDefinition(player, requiredItems)!;
        var item = CreateItem(player, definition);
        item.Durability = player.GameContext.ItemPrices.GetMaximumDurability(item);
        return new([item]);
    }

    private ItemDefinition? FindResultDefinition(Player player, IList<CraftingRequiredItemLink> requiredItems)
    {
        if (player.SelectedCharacter?.CharacterClass is not { } characterClass)
        {
            return null;
        }

        var ticketLink = requiredItems.FirstOrDefault(x => x.Items.Any());
        if (ticketLink is null)
        {
            return null;
        }

        var reference = ticketLink.ItemRequirement.Reference;
        var candidates = this.Settings.ResultItems.AsEnumerable();
        if (reference > 0)
        {
            candidates = candidates.Where(x => x.Reference == reference);
        }

        return candidates
            .Select(x => x.ItemDefinition)
            .OfType<ItemDefinition>()
            .Where(x => x.IsActive && x.QualifiedCharacters.Any(c => c.Number == characterClass.Number))
            .OrderBy(x => x.QualifiedCharacters.Count)
            .ThenBy(x => x.Number)
            .FirstOrDefault();
    }
}
