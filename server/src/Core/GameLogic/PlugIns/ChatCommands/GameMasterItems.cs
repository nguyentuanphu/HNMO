// <copyright file="GameMasterItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Makes items for a game master.</summary>
internal static class GameMasterItems
{
    /// <summary>Makes an item. If that isn't possible, the game master is told why.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="wish">What it should be like.</param>
    /// <returns>The item; <c>null</c> if there can't be such an item.</returns>
    public static TemporaryItem? Create(Player player, ItemChatCommandArgs wish)
    {
        var context = player.GameContext;
        if (context.Configuration.Items.FirstOrDefault(x => x.Group == wish.Group && x.Number == wish.Number && x.IsActive) is not { } definition)
        {
            Tell(player, () => PlayerMessage.ItemGroupNumberNotExists, wish.Group, wish.Number);
            return null;
        }

        if (wish.Level > definition.MaximumItemLevel)
        {
            Tell(player, () => PlayerMessage.ItemLevelExceeded, definition.MaximumItemLevel);
            return null;
        }

        var item = new TemporaryItem { Definition = definition, Level = wish.Level, HasSkill = wish.HasSkill };
        if (GetMistake(item, wish) is { } mistake)
        {
            Tell(player, () => player.GetText("This item can't have this value for {0}.", "Vật phẩm này không thể có giá trị này cho {0}."), mistake);
            return null;
        }

        item.Durability = item.IsStackable() ? 1 : context.ItemPrices.GetMaximumDurability(item);
        return item;
    }

    private static void Tell(Player player, Func<string> getFormat, params object?[] values)
        => player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, getFormat(), values));

    /// <summary>Adds everything special.</summary>
    /// <returns>The name of the first value which isn't possible; <c>null</c> if all are.</returns>
    private static string? GetMistake(TemporaryItem item, ItemChatCommandArgs wish)
    {
        var definition = item.Definition!;
        var options = definition.PossibleItemOptions.SelectMany(x => x.PossibleOptions).ToList();
        if (wish.HasSkill && !item.CanHaveSkill())
        {
            return "sk";
        }

        if (wish.HasLuck && !TryAdd(item, options.Find(x => x.OptionType == ItemOptionTypes.Luck), 0))
        {
            return "lu";
        }

        if (wish.OptionLevel > 0
            && (options.Find(x => x.OptionType == ItemOptionTypes.Option) is not { } option
                || (option.LevelDependentOptions.Count > 0 && option.LevelDependentOptions.All(x => x.Level != wish.OptionLevel))
                || !TryAdd(item, option, wish.OptionLevel)))
        {
            return "opt";
        }

        for (var number = 1; number <= 8; number++)
        {
            if ((wish.ExcellentOptions & (1 << (number - 1))) != 0
                && TryAdd(item, options.Find(x => x.Number == number && (x.OptionType == ItemOptionTypes.Excellent || x.OptionType == ItemOptionTypes.Wing)), 0))
            {
                item.HasSkill |= item.CanHaveSkill();
            }
        }

        if (wish.AncientSet == 0)
        {
            return null;
        }

        if (definition.PossibleItemSetGroups.SelectMany(x => x.Items).FirstOrDefault(x => x.ItemDefinition == definition && x.AncientSetDiscriminator == wish.AncientSet) is not { } set)
        {
            return "anc";
        }

        item.ItemSetGroups.Add(set);
        TryAdd(item, set.BonusOption, wish.AncientBonusLevel == 2 ? 2 : 1);
        return null;
    }

    private static bool TryAdd(TemporaryItem item, IncreasableItemOption? option, int level)
    {
        if (option is not null)
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = option, Level = level });
        }

        return option is not null;
    }
}
