// <copyright file="BaseEventTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Makes the ticket for an event of two things of the same level and a Jewel of Chaos.</summary>
/// <remarks>
/// Only one of each is taken, and nothing else may lie in the window except Talismans of Luck. The old server didn't check that and
/// destroyed whole stacks (BUG-ACTIONS-09, to be fixed now).
/// </remarks>
public abstract class BaseEventTicketCrafting : BaseItemCraftingHandler
{
    private readonly EventTicket _rules;
    private readonly (byte Group, short Number)[] _ingredients;
    private readonly (byte Group, short Number) _ticket;

    /// <summary>Initializes a new instance of the <see cref="BaseEventTicketCrafting"/> class.</summary>
    /// <param name="rules">The chances and prices.</param>
    /// <param name="first">The first thing.</param>
    /// <param name="second">The second thing.</param>
    /// <param name="ticket">The ticket.</param>
    private protected BaseEventTicketCrafting(EventTicket rules, (byte Group, short Number) first, (byte Group, short Number) second, (byte Group, short Number) ticket)
        => (this._rules, this._ingredients, this._ticket) = (rules, [first, second], ticket);

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> itemLinks, out byte successRate)
    {
        itemLinks = [];
        successRate = 0;
        var rest = player.TemporaryStorage?.Items.ToList() ?? [];
        var talismans = rest.FindAll(IsTalismanOfLuck);
        rest.RemoveAll(IsTalismanOfLuck);
        (byte Group, short Number)[] kinds = [.. this._ingredients, CraftingKinds.JewelOfChaos];
        var found = kinds.Select(kind => rest.Find(x => x.IsOfKind(kind))).OfType<Item>().ToList();
        if (rest.Exists(x => !kinds.Any(x.IsOfKind)))
        {
            return CraftingResult.IncorrectMixItems;
        }

        if (found.Count < kinds.Length)
        {
            return CraftingResult.LackingMixItems;
        }

        if (rest.Count > found.Count)
        {
            return CraftingResult.TooManyItems;
        }

        var level = found[0].Level;
        if (found[1].Level != level || level < 1 || level > this._rules.MaximumLevel || this.GetTicket(player) is null)
        {
            return CraftingResult.IncorrectMixItems;
        }

        itemLinks = [.. found.Select(x => new CraftingRequiredItemLink([x], SinglePieceRequirement()))];
        if (talismans.Count > 0)
        {
            itemLinks.Add(LinkTalismans(talismans));
        }

        successRate = (byte)Math.Max(0, this._rules.GetPercentage(level, player.GameContext.RateTuning.GetEventTicketBonus(player), CountPieces(talismans)));
        return null;
    }

    /// <inheritdoc />
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => this._rules.GetPrice(requiredItems[0].Items.First().Level);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the ticket has its whole durability.</remarks>
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
        => new([CreateItem(player, this.GetTicket(player)!, requiredItems[0].Items.First().Level)]);

    private static ItemCraftingRequiredItem SinglePieceRequirement()
        => new() { MinimumAmount = 1, MaximumAmount = 1, SuccessResult = MixResult.Disappear, FailResult = MixResult.Disappear };

    private DataModel.Configuration.Items.ItemDefinition? GetTicket(Player player) => CraftingKinds.FindDefinition(player, this._ticket);
}
