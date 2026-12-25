// <copyright file="GameMasterItemFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;

/// <summary>Shared item construction for GM commands and live administration.</summary>
public static class GameMasterItemFactory
{
    /// <summary>Validates item options against their configured definitions.</summary>
    /// <param name="definition">The configured item definition.</param>
    /// <param name="item">The requested item.</param>
    /// <returns>Whether every requested option can be represented by the definition.</returns>
    public static bool IsValid(ItemDefinition definition, ItemSpecification item)
    {
        if (item.Level > definition.MaximumItemLevel || (item.Skill && definition.Skill is null))
        {
            return false;
        }

        var options = definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).ToArray();
        if (item.Luck && !options.Any(o => o.OptionType == ItemOptionTypes.Luck))
        {
            return false;
        }

        if (item.OptionLevel > 0 && !IsValidOption(options, item.OptionLevel))
        {
            return false;
        }

        if ((item.ExcellentOptions & ~GetExcellentMask(options)) != 0)
        {
            return false;
        }

        return item.AncientSet == 0 || IsValidAncient(definition, item);
    }

    /// <summary>
    /// Leaves out only the options which the definition doesn't allow, so that one wrong field doesn't take away
    /// the luck and the other options too. The result is always valid.
    /// </summary>
    /// <param name="definition">The configured item definition.</param>
    /// <param name="item">The requested item.</param>
    /// <returns>The specification with the valid parts of the requested item.</returns>
    public static ItemSpecification KeepValidParts(ItemDefinition definition, ItemSpecification item)
    {
        var options = definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).ToArray();
        return item with
        {
            Level = Math.Min(item.Level, definition.MaximumItemLevel),
            Skill = item.Skill && definition.Skill is not null,
            Luck = item.Luck && options.Any(o => o.OptionType == ItemOptionTypes.Luck),
            OptionLevel = item.OptionLevel > 0 && IsValidOption(options, item.OptionLevel) ? item.OptionLevel : (byte)0,
            ExcellentOptions = (byte)(item.ExcellentOptions & GetExcellentMask(options)),
            AncientSet = item.AncientSet != 0 && IsValidAncient(definition, item) ? item.AncientSet : (byte)0,
        };
    }

    /// <summary>Creates a detached item after the caller validates the specification.</summary>
    /// <param name="itemDefinition">The item definition.</param>
    /// <param name="arguments">The item specification.</param>
    /// <returns>The detached item, suitable for a drop or live inventory insertion.</returns>
    public static TemporaryItem CreateItem(ItemDefinition itemDefinition, ItemSpecification arguments)
    {
        var item = new TemporaryItem();
        item.Definition = itemDefinition;
        item.HasSkill = item.Definition.Skill != null && arguments.Skill;
        item.Level = arguments.Level;
        item.OpenAllSockets();

        AddOption(item, arguments);
        AddLuckOption(item, arguments);
        AddExcellentOptions(item, arguments);
        AddAncientBonusOption(item, arguments);

        AddElement(item);

        // The level and the options raise the maximum, so the durability comes last.
        item.Durability = GetFullDurability(item);

        return item;
    }

    /// <summary>
    /// Pentagrams and errtels work only with an element, and an errtel only with an option. They are random like
    /// the ones of a drop.
    /// </summary>
    private static void AddElement(TemporaryItem item)
    {
        if (!Pentagram.IsPentagram(item.Definition) && !Pentagram.IsErrtel(item.Definition))
        {
            return;
        }

        var element = (PentagramElement)(1 + PentagramActions.NextRandom(5));
        item.PentagramElement = (byte)element;
        if (Pentagram.IsErrtel(item.Definition))
        {
            var number = item.Definition!.Number;
            var firstRank = PentagramData.Options(null).Where(o => o.ErrtelNumber == number && o.Rank == 1).ToList();
            if (firstRank.Count > 0)
            {
                Pentagram.WriteErrtel(item, new ErrtelInfo(number, element, [(firstRank[PentagramActions.NextRandom(firstRank.Count)].Index, 0)]));
            }
        }
    }

    private static double GetFullDurability(TemporaryItem item)
    {
        if (item.IsStackable())
        {
            return 1;
        }

        return item.IsWearable() ? item.GetMaximumDurabilityOfOnePiece() : item.Definition!.Durability;
    }

    /// <summary>
    /// Gets the bits of the options which can be chosen like excellent options. Wings have their own kind of them.
    /// </summary>
    private static int GetExcellentMask(IEnumerable<IncreasableItemOption> options)
        => options.Where(o => IsExcellentOrWing(o) && o.Number is >= 1 and <= 8)
            .Aggregate(0, (mask, o) => mask | (1 << (o.Number - 1)));

    private static bool IsExcellentOrWing(IncreasableItemOption option)
        => option.OptionType == ItemOptionTypes.Excellent || option.OptionType == ItemOptionTypes.Wing;

    private static bool IsValidAncient(ItemDefinition definition, ItemSpecification item)
        => item.AncientBonusLevel is 1 or 2
           && definition.PossibleItemSetGroups.Any(g => g.Items.Any(i => i.ItemDefinition == definition && i.AncientSetDiscriminator == item.AncientSet));

    private static bool IsValidOption(IncreasableItemOption[] options, byte level)
    {
        var normal = options.Where(o => o.OptionType == ItemOptionTypes.Option).ToArray();
        var fixedOptions = normal.Where(o => o.IsFixedOption()).ToArray();
        if (fixedOptions.Length > 0)
        {
            var allowed = fixedOptions.Aggregate(0, (mask, o) => mask | o.Number);
            return (level & ~allowed) == 0;
        }

        return normal.Any(o => level == 1 || o.LevelDependentOptions.Any(l => l.Level == level));
    }

    private static void AddOption(TemporaryItem item, ItemSpecification arguments)
    {
        if (item.Definition != null && arguments.OptionLevel > 0)
        {
            var allOptions = item.Definition.PossibleItemOptions
                .SelectMany(o => o.PossibleOptions)
                .Where(o => o.OptionType == ItemOptionTypes.Option);

            // Fixed options (e.g. of the Dinorant) are selected by their bits, which are their numbers.
            var fixedOptions = allOptions.Where(o => o.IsFixedOption()).ToList();
            if (fixedOptions.Count > 0)
            {
                foreach (var fixedOption in fixedOptions.Where(o => (arguments.OptionLevel & o.Number) != 0))
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = fixedOption });
                }
            }
            else
            {
                var optionLink = new ItemOptionLink { ItemOption = allOptions.First(), Level = arguments.OptionLevel };
                item.ItemOptions.Add(optionLink);
            }
        }
    }

    private static void AddLuckOption(TemporaryItem item, ItemSpecification arguments)
    {
        if (item.Definition != null && arguments.Luck)
        {
            var optionLink = new ItemOptionLink
            {
                ItemOption = item.Definition.PossibleItemOptions
                    .SelectMany(o => o.PossibleOptions)
                    .First(o => o.OptionType == ItemOptionTypes.Luck),
            };

            item.ItemOptions.Add(optionLink);
        }
    }

    private static void AddExcellentOptions(TemporaryItem item, ItemSpecification arguments)
    {
        if (item.Definition != null && arguments.ExcellentOptions > 0)
        {
            var excellentOptions = item.Definition.PossibleItemOptions
                .SelectMany(o => o.PossibleOptions)
                .Where(IsExcellentOrWing)
                .Where(o => ((1 << (o.Number - 1)) & arguments.ExcellentOptions) > 0)
                .ToList();

            ushort appliedOptions = 0;
            foreach (var excellentOption in excellentOptions)
            {
                var optionLink = new ItemOptionLink { ItemOption = excellentOption };
                item.ItemOptions.Add(optionLink);
                appliedOptions++;
            }

            // Every excellent item has its skill, if the definition has one. A skill which was asked for stays,
            // also when the item has none of the asked excellent options.
            item.HasSkill |= appliedOptions > 0 && item.Definition.Skill != null;
        }
    }

    private static void AddAncientBonusOption(TemporaryItem item, ItemSpecification arguments)
    {
        if (item.Definition != null && arguments.AncientSet > 0
                                    && item.Definition.PossibleItemSetGroups.FirstOrDefault(g => g.Items.Any(i => i.ItemDefinition == item.Definition && i.AncientSetDiscriminator == arguments.AncientSet)) is { } ancientSet
                                    && ancientSet.Items.FirstOrDefault(i => i.ItemDefinition == item.Definition) is { } itemOfItemSet)
        {
            // Some items of a set, like the Pendant of Ability, have no bonus option. An empty link breaks the item.
            if (itemOfItemSet.BonusOption is { } bonusOption)
            {
                item.ItemOptions.Add(new ItemOptionLink { ItemOption = bonusOption, Level = arguments.AncientBonusLevel });
            }

            item.ItemSetGroups.Add(itemOfItemSet);
        }
    }
}
