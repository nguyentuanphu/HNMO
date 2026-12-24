// <copyright file="BotWingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;

/// <summary>Gives bots wings when they reach certain levels.</summary>
/// <remarks>
/// Unconfirmed: the wings have level 0 and no options. They replace wings of a lower tier, which are gone then. Classes without a second class
/// get the second tier with their first one. If a class can wear several wings of a tier, those who live by energy get the first ones, the
/// others the last ones.
/// </remarks>
public static class BotWingHandler
{
    private const byte WingGroup = 12;
    private const byte CapeGroup = 13;
    private const short CapeOfLord = 30;
    private const short CapeOfFighter = 49;
    private const byte SecondTierLevel = 9;
    private const byte ThirdTierLevel = 15;
    private const int FirstTierOptionLevel = 3;
    private const int OptionLevel = 4;

    private static readonly HashSet<short> FirstTier = [0, 1, 2, 41];
    private static readonly HashSet<short> SecondTier = [3, 4, 5, 6, 42];
    private static readonly HashSet<short> ThirdTier = [36, 37, 38, 39, 40, 43, 50];

    /// <summary>Gives a bot the wings for its level, if it doesn't wear such already. Nothing happens in events.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it has new wings.</returns>
    public static ValueTask<bool> TryAdvanceWingsAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(async () =>
    {
        if (!BotFairnessRules.ShouldAutoEquipMilestoneWings(bot)
            || bot is not { IsAlive: true, CurrentMiniGame: null, Inventory: { } inventory, Attributes: { } attributes, SelectedCharacter.CharacterClass: { } characterClass })
        {
            return false;
        }

        var worn = inventory.GetItem(EquipmentSlots.WingsSlot);
        var tier = GetTier(bot, characterClass, (int)attributes[Stats.Level]);
        for (; tier > 0 && tier > GetTier(worn); tier--)
        {
            if (Select(bot, characterClass, tier) is not { } wings)
            {
                continue;
            }

            if (worn is not null)
            {
                await inventory.RemoveItemAsync(worn).ConfigureAwait(false);
                await bot.PersistenceContext.DeleteAsync(worn).ConfigureAwait(false);
            }

            var item = bot.PersistenceContext.CreateNew<Item>();
            item.Definition = wings;
            item.Level = Math.Min(tier switch { 1 => (byte)0, 2 => SecondTierLevel, _ => ThirdTierLevel }, wings.MaximumItemLevel);
            AddOption(bot, item, ItemOptionTypes.Luck, 0);
            AddOption(bot, item, ItemOptionTypes.Option, tier == 1 ? FirstTierOptionLevel : OptionLevel);
            item.Durability = ItemDurability.GetMaximumOfOnePiece(new ItemFacts(item, bot.GameContext.ItemStatSettings));
            return await inventory.AddItemAsync(EquipmentSlots.WingsSlot, item).ConfigureAwait(false);
        }

        return false;
    });

    private static int GetTier(BotPlayer bot, CharacterClass characterClass, int level)
    {
        if (level >= 400 && characterClass.IsMasterClass && bot.GameContext.Leveling.Rules.MaximumMasterLevel > 0)
        {
            return 3;
        }

        return level >= 280 && characterClass.NextGenerationClass is not { IsMasterClass: false } ? 2
            : level >= 180 ? 1
            : 0;
    }

    /// <summary>Gets the tier of worn wings. A cape is for the first and for the second tier, so its level counts.</summary>
    private static int GetTier(Item? worn) => worn?.Definition is not { } definition ? 0
        : !IsCape(definition) ? GetTier(definition)
        : worn.Level >= SecondTierLevel ? 2 : 1;

    private static bool IsCape(ItemDefinition definition) => (definition.Group, definition.Number) is (CapeGroup, CapeOfLord) or (WingGroup, CapeOfFighter);

    private static void AddOption(BotPlayer bot, Item item, ItemOptionType type, int level)
    {
        if (item.Definition!.PossibleItemOptions.SelectMany(x => x.PossibleOptions).FirstOrDefault(x => x.OptionType?.Id == type.Id) is { } option)
        {
            var link = bot.PersistenceContext.CreateNew<ItemOptionLink>();
            (link.ItemOption, link.Level) = (option, level);
            item.ItemOptions.Add(link);
        }
    }

    private static int GetTier(ItemDefinition definition) => definition switch
    {
        { Group: WingGroup, Number: var number } => ThirdTier.Contains(number) ? 3 : SecondTier.Contains(number) ? 2 : FirstTier.Contains(number) ? 1 : 0,
        _ => 0,
    };

    private static ItemDefinition? Select(BotPlayer bot, CharacterClass characterClass, int tier)
    {
        var candidates = bot.GameContext.Configuration.Items
            .Where(x => x.IsActive && (GetTier(x) == tier || (tier < 3 && IsCape(x))) && bot.CanWear(new TemporaryItem { Definition = x }))
            .OrderBy(x => x.Number)
            .ToList();
        var livesByEnergy = BotBuild.Get(bot.Name, characterClass.Number).Weights.FirstOrDefault().Stat == Stats.BaseEnergy;
        return livesByEnergy ? candidates.FirstOrDefault() : candidates.LastOrDefault();
    }
}
