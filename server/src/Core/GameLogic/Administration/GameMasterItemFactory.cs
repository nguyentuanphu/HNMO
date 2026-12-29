// <copyright file="GameMasterItemFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Makes items by their description.</summary>
public static class GameMasterItemFactory
{
    /// <summary>Checks whether there can be such an item.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <param name="item">What it should be like.</param>
    /// <returns><c>false</c> if the level, the skill, the luck, the option or the ancient set isn't possible.</returns>
    /// <remarks>Excellent options which the item doesn't have are left out.</remarks>
    public static bool IsValid(ItemDefinition definition, ItemSpecification item)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(item);
        return item.Level <= definition.MaximumItemLevel && AddSpecials(CreatePlain(definition, item), item) is null;
    }

    /// <summary>Makes an item which isn't stored yet.</summary>
    /// <param name="itemDefinition">The kind of item.</param>
    /// <param name="arguments">What it should be like.</param>
    /// <returns>The item; of a stack it's one piece. The durability is the one of the plain item.</returns>
    public static TemporaryItem CreateItem(ItemDefinition itemDefinition, ItemSpecification arguments)
    {
        ArgumentNullException.ThrowIfNull(itemDefinition);
        ArgumentNullException.ThrowIfNull(arguments);
        var item = CreatePlain(itemDefinition, arguments);
        AddSpecials(item, arguments);
        item.Durability = item.IsStackable() ? 1 : itemDefinition.Durability;
        return item;
    }

    /// <summary>Makes an item which isn't stored yet, and which isn't worn at all.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="definition">The kind of item.</param>
    /// <param name="specification">What it should be like.</param>
    /// <returns>The item.</returns>
    internal static TemporaryItem CreateNewItem(IGameContext context, ItemDefinition definition, ItemSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(specification);
        var item = CreateItem(definition, specification);
        if (!item.IsStackable())
        {
            item.Durability = context.ItemPrices.GetMaximumDurability(item);
        }

        return item;
    }

    /// <summary>Finds a kind of item which is in the game.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="specification">The description.</param>
    /// <returns>The kind; <c>null</c> if there is none.</returns>
    internal static ItemDefinition? FindDefinition(IGameContext context, ItemSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(specification);
        return context.Configuration.Items.FirstOrDefault(x => x.Group == specification.Group && x.Number == specification.Number && x.IsActive);
    }

    /// <summary>Gets the first value which isn't possible, apart from the level.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <param name="specification">What it should be like.</param>
    /// <returns>The short name of the value; <c>null</c> if all are possible.</returns>
    internal static string? GetMistake(ItemDefinition definition, ItemSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(specification);
        return AddSpecials(CreatePlain(definition, specification), specification);
    }

    private static TemporaryItem CreatePlain(ItemDefinition definition, ItemSpecification specification)
        => new() { Definition = definition, Level = specification.Level, HasSkill = specification.Skill };

    /// <summary>Adds everything special.</summary>
    /// <returns>The name of the first value which isn't possible; <c>null</c> if all are.</returns>
    private static string? AddSpecials(TemporaryItem item, ItemSpecification wish)
    {
        var definition = item.Definition!;
        var options = definition.PossibleItemOptions.SelectMany(x => x.PossibleOptions).ToList();
        if (wish.Skill && !item.CanHaveSkill())
        {
            return "sk";
        }

        if (wish.Luck && !TryAdd(item, options.Find(x => x.OptionType == ItemOptionTypes.Luck), 0))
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
