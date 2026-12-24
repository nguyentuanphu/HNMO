// <copyright file="BotChaosMachineHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets bots make tickets for events.</summary>
/// <remarks>Unconfirmed: a bot only collects pieces for the level of an event which it could enter, and has one ticket of a kind at most.</remarks>
public sealed class BotChaosMachineHandler : IBotErrand
{
    private static readonly (byte Group, short Number) JewelOfChaos = (12, 15);

    private static readonly Recipe[] Recipes =
    [
        new(MiniGameType.BloodCastle, EventTicket.BloodCastle, typeof(BloodCastleTicketCrafting).FullName!, (13, 16), (13, 17), (13, 18)),
        new(MiniGameType.DevilSquare, EventTicket.DevilSquare, typeof(DevilSquareTicketCrafting).FullName!, (14, 17), (14, 18), (14, 19)),
        new(MiniGameType.IllusionTemple, EventTicket.IllusionTemple, typeof(IllusionTempleTicketCrafting).FullName!, (13, 49), (13, 50), (13, 51)),
    ];

    private static readonly TalkNpcAction Talk = new();
    private static readonly CloseNpcDialogAction Close = new();
    private static readonly MoveItemAction Move = new();
    private static readonly ItemCraftAction Craft = new();

    /// <summary>Determines whether a bot needs a piece for a ticket.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The piece.</param>
    /// <returns><c>true</c>, if it does, and has no such piece yet.</returns>
    public static bool WantsPiece(BotPlayer bot, Item item)
        => bot.Inventory is { } inventory
            && Array.Exists(Recipes, x => (Is(item, x.First) || Is(item, x.Second)) && x.Event == GetEvent(bot, x, item.Level))
            && !inventory.Items.Any(x => x.Definition == item.Definition && x.Level == item.Level);

    /// <inheritdoc />
    public bool IsNeeded(BotPlayer bot) => FindMixes(bot).Any();

    /// <inheritdoc />
    public int GetUse(BotPlayer bot, MonsterDefinition npc)
        => NpcWindows.IsCrafting(npc.NpcWindow) ? FindMixes(bot).Count(x => FindCrafting(npc, x.Recipe) is not null) : 0;

    /// <inheritdoc />
    public async ValueTask PerformAsync(BotPlayer bot, NonPlayerCharacter npc)
    {
        await Talk.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        if (bot.OpenedNpc != npc)
        {
            return;
        }

        try
        {
            foreach (var (recipe, items) in FindMixes(bot).ToList())
            {
                // The Jewel of Chaos may be used up already.
                if (FindCrafting(npc.Definition, recipe) is { } crafting
                    && items.TrueForAll(x => bot.Inventory!.GetItem(x.ItemSlot) == x)
                    && await PutInAsync(bot, items).ConfigureAwait(false))
                {
                    await Craft.MixItemsAsync(bot, crafting.Number, 0).ConfigureAwait(false);
                }

                await TakeOutAsync(bot).ConfigureAwait(false);
            }
        }
        finally
        {
            await Close.CloseNpcDialogAsync(bot).ConfigureAwait(false);
        }
    }

    private static bool Is(Item item, (byte Group, short Number) kind) => item.Definition is { } definition && (definition.Group, definition.Number) == kind;

    private static MiniGameType? GetEvent(BotPlayer bot, Recipe recipe, int level)
    {
        var ownLevel = bot.Attributes?[Stats.Level] ?? 0;
        return level >= 1 && level <= recipe.Rules.MaximumLevel && bot.GameContext.Configuration.MiniGameDefinitions.Any(x => x.IsActive
            && x.Type == recipe.Event
            && x.GameLevel == level
            && ownLevel >= x.MinimumCharacterLevel
            && ownLevel <= x.MaximumCharacterLevel) ? recipe.Event : null;
    }

    private static ItemCrafting? FindCrafting(MonsterDefinition npc, Recipe recipe) => npc.ItemCraftings.FirstOrDefault(x => x.ItemCraftingHandlerClassName == recipe.Handler);

    private static IEnumerable<(Recipe Recipe, List<Item> Items)> FindMixes(BotPlayer bot)
    {
        var bag = bot.Inventory?.Items.Where(x => !BotEquipmentHandler.IsWorn(x)).ToList() ?? [];
        if (bag.Find(x => Is(x, JewelOfChaos) && x.Durability is >= 1 and < 2) is not { } jewel)
        {
            yield break;
        }

        foreach (var recipe in Recipes.Where(recipe => !bag.Exists(x => Is(x, recipe.Ticket))))
        {
            var first = bag.Find(x => Is(x, recipe.First)
                && GetEvent(bot, recipe, x.Level) is not null
                && recipe.Rules.GetPrice(x.Level) <= bot.Money
                && bag.Exists(other => Is(other, recipe.Second) && other.Level == x.Level));
            if (first is not null)
            {
                yield return (recipe, [first, bag.Find(x => Is(x, recipe.Second) && x.Level == first.Level)!, jewel]);
            }
        }
    }

    private static async ValueTask<bool> PutInAsync(BotPlayer bot, List<Item> items)
    {
        foreach (var item in items)
        {
            if (bot.GetStorage(Storages.ChaosMachine)?.CheckInvSpace(item) is not { } slot)
            {
                return false;
            }

            await Move.MoveItemAsync(bot, item.ItemSlot, Storages.Inventory, slot, Storages.ChaosMachine).ConfigureAwait(false);
        }

        return bot.GetStorage(Storages.ChaosMachine)?.Items.Count == items.Count;
    }

    private static async ValueTask TakeOutAsync(BotPlayer bot)
    {
        foreach (var item in bot.GetStorage(Storages.ChaosMachine)?.Items.ToList() ?? [])
        {
            if (bot.Inventory?.CheckInvSpace(item) is { } slot)
            {
                await Move.MoveItemAsync(bot, item.ItemSlot, Storages.ChaosMachine, slot, Storages.Inventory).ConfigureAwait(false);
            }
        }
    }

    private sealed record Recipe(MiniGameType Event, EventTicket Rules, string Handler, (byte Group, short Number) First, (byte Group, short Number) Second, (byte Group, short Number) Ticket);
}
