// <copyright file="BotJewelHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>Lets bots use their jewels on what they wear.</summary>
/// <remarks>
/// Unconfirmed: a bot uses one jewel at a time, always on the weakest item for which it has one, and takes no more jewels of a kind from the
/// ground than its settings name as stock. As a jewel can't be used on worn items, it takes the item off for that moment.
/// </remarks>
public static class BotJewelHandler
{
    private const byte JewelGroup = 14;
    private const short Bless = 13;
    private const short Soul = 14;
    private const short Life = 16;
    private const int LevelsWithBless = 6;
    private const int LevelsWithSoul = 9;

    private static readonly ItemConsumeAction Action = new();

    /// <summary>Determines whether a bot needs a jewel for its equipment.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The jewel.</param>
    /// <returns><c>true</c>, if it does and hasn't enough of them.</returns>
    public static bool WantsJewel(BotPlayer bot, Item item)
        => item.Definition is { Group: JewelGroup, Number: Bless or Soul or Life } definition
            && bot.Inventory is { } inventory
            && BotFeaturePlugIn.GetConfiguration(bot.GameContext) is { } settings
            && inventory.Items.Where(x => x.Definition == definition).Sum(x => (int)x.Durability) < settings.GetEffectiveJewelStockPerKind();

    /// <summary>Lets a bot use a jewel. Nothing happens in events.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it has used one.</returns>
    public static ValueTask<bool> TryUpgradeGearAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(async () =>
    {
        if (bot is not { IsAlive: true, CurrentMiniGame: null, Inventory: { } inventory })
        {
            return false;
        }

        var worn = inventory.EquippedItems.Where(x => x.Definition is { IsAmmunition: false }).ToList();
        foreach (var item in worn.OrderBy(x => x.Level).ThenBy(x => x.ItemSlot))
        {
            var number = item.Level < LevelsWithBless ? Bless : Soul;
            if (item.Level < LevelsWithSoul
                && item.CanLevelBeUpgraded()
                && FindJewel(inventory, number) is { } jewel
                && CanWearLater(bot, item, x => x.Level++))
            {
                return await UseAsync(bot, inventory, jewel, item).ConfigureAwait(false);
            }
        }

        if (FindJewel(inventory, Life) is { } life)
        {
            foreach (var item in worn.OrderBy(x => GetOption(x)?.Level ?? 0).ThenBy(x => x.ItemSlot))
            {
                if (CanTakeOption(item) && CanWearLater(bot, item, RaiseOption))
                {
                    return await UseAsync(bot, inventory, life, item).ConfigureAwait(false);
                }
            }
        }

        return false;
    });

    private static Item? FindJewel(IInventoryStorage inventory, short number)
        => inventory.Items.FirstOrDefault(x => x is { Definition: { Group: JewelGroup } definition, Durability: >= 1 } && definition.Number == number && !BotEquipmentHandler.IsWorn(x));

    private static ItemOptionLink? GetOption(Item item) => item.ItemOptions.FirstOrDefault(x => x.ItemOption.GetKind() == ItemOptionKind.Option);

    private static IncreasableItemOption? GetPossibleOption(Item item)
        => item.Definition!.PossibleItemOptions.SelectMany(x => x.PossibleOptions).FirstOrDefault(x => x.GetKind() == ItemOptionKind.Option);

    private static bool CanTakeOption(Item item)
        => GetOption(item) is { } link
            ? link.ItemOption!.LevelDependentOptions.Any(x => x.Level > link.Level)
            : GetPossibleOption(item) is not null;

    private static void RaiseOption(Item item)
    {
        if (GetOption(item) is { } link)
        {
            link.Level++;
        }
        else
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = GetPossibleOption(item), Level = 1 });
        }
    }

    private static bool CanWearLater(BotPlayer bot, Item item, Action<Item> change)
    {
        var better = new TemporaryItem();
        better.AssignValues(item);
        change(better);
        return BotFairnessRules.IsGearAllowed(bot, better) && bot.CanWear(better);
    }

    private static async ValueTask<bool> UseAsync(BotPlayer bot, IInventoryStorage inventory, Item jewel, Item item)
    {
        var slot = item.ItemSlot;
        if (inventory.CheckInvSpace(item) is not { } place || !await BotEquipmentHandler.TryMoveAsync(bot, item, (byte)place).ConfigureAwait(false))
        {
            return false;
        }

        var before = jewel.Durability;
        await Action.HandleConsumeRequestAsync(bot, jewel.ItemSlot, item.ItemSlot, FruitUsage.Undefined).ConfigureAwait(false);
        await BotEquipmentHandler.TryMoveAsync(bot, item, slot).ConfigureAwait(false);
        return jewel.Durability < before;
    }
}
