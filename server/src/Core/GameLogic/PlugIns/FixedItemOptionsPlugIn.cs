// <copyright file="FixedItemOptionsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>Pins Skill, Luck, minimum upgrade/option levels, or Excellent options on matching dropped items.</summary>
[Guid("7c2e9d14-5b8a-43f1-90e6-2a7d4f1b8c35")]
[PlugIn]
[Display(Name = nameof(PlugInResources.FixedItemOptionsPlugIn_Name), Description = nameof(PlugInResources.FixedItemOptionsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class FixedItemOptionsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<FixedItemOptionsConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public FixedItemOptionsConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new FixedItemOptionsConfiguration();

    /// <summary>Applies active rules to a newly generated dropped <paramref name="item"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="map">The map where the item drops.</param>
    /// <param name="isBoxOrEvent">Whether the drop comes from a box or event.</param>
    /// <param name="item">The dropped item.</param>
    /// <param name="random">Optional randomizer for filling <see cref="FixedItemOptionRule.MinExcellentCount"/>.</param>
    internal static void ApplyIfEnabled(IGameContext context, GameMap? map, bool isBoxOrEvent, Item item, IRandomizer? random = null)
    {
        if (item.Definition is null
            || new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<FixedItemOptionsPlugIn>()?.Configuration is not { Enabled: true } settings)
        {
            return;
        }

        foreach (var rule in settings.Rules)
        {
            if (Matches(rule, item.Definition, map, isBoxOrEvent))
            {
                ApplyRule(item, item.Definition, rule, random ?? Rand.GetRandomizer());
            }
        }
    }

    private static bool Matches(FixedItemOptionRule rule, ItemDefinition definition, GameMap? map, bool isBoxOrEvent)
        => rule.Enabled
            && (rule.ItemGroup < 0 || definition.Group == rule.ItemGroup)
            && (rule.ItemNumber < 0 || definition.Number == rule.ItemNumber)
            && (rule.MapNumber < 0 || map?.Definition.Number == rule.MapNumber)
            && MatchesSource(rule.SourceFilter, isBoxOrEvent);

    private static bool MatchesSource(string? filter, bool isBoxOrEvent)
    {
        if (string.IsNullOrWhiteSpace(filter) || string.Equals(filter, "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(filter, "box_event", StringComparison.OrdinalIgnoreCase)
            || string.Equals(filter, "box", StringComparison.OrdinalIgnoreCase)
            || string.Equals(filter, "event", StringComparison.OrdinalIgnoreCase))
        {
            return isBoxOrEvent;
        }

        return string.Equals(filter, "monster", StringComparison.OrdinalIgnoreCase) && !isBoxOrEvent;
    }

    private static void ApplyRule(Item item, ItemDefinition definition, FixedItemOptionRule rule, IRandomizer random)
    {
        if (rule.MinLevel > item.Level)
        {
            item.Level = (byte)Math.Clamp(rule.MinLevel, 0, definition.MaximumItemLevel);
        }

        if (rule.PinSkill && item.CanHaveSkill())
        {
            item.HasSkill = true;
        }

        if (rule.PinLuck && !HasOptionType(item, ItemOptionTypes.Luck))
        {
            if (FindPossibleOption(definition, ItemOptionTypes.Luck) is { } luckOption)
            {
                item.ItemOptions.Add(new ItemOptionLink { ItemOption = luckOption, Level = 0 });
            }
        }

        if (rule.MinOptionLevel > 0)
        {
            ApplyMinOptionLevel(item, definition, rule.MinOptionLevel);
        }

        ApplyExcellentOptions(item, definition, rule.ForcedExcellentBits, rule.MinExcellentCount, random);
    }

    private static void ApplyMinOptionLevel(Item item, ItemDefinition definition, int minLevel)
    {
        var existing = item.ItemOptions.FirstOrDefault(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Option.Id);
        var option = existing?.ItemOption ?? FindPossibleOption(definition, ItemOptionTypes.Option);
        if (option is null)
        {
            return;
        }

        var maxAvailable = option.LevelDependentOptions.Count > 0
            ? option.LevelDependentOptions.Max(x => x.Level)
            : minLevel;
        var targetLevel = Math.Clamp(minLevel, 1, Math.Max(1, maxAvailable));
        if (existing is not null)
        {
            if (existing.Level < targetLevel)
            {
                existing.Level = targetLevel;
            }
        }
        else
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = option, Level = targetLevel });
        }
    }

    private static void ApplyExcellentOptions(Item item, ItemDefinition definition, int forcedBits, int minCount, IRandomizer random)
    {
        var excellentPool = definition.PossibleItemOptions
            .SelectMany(x => x.PossibleOptions)
            .Where(x => x.OptionType?.Id == ItemOptionTypes.Excellent.Id)
            .ToList();
        if (excellentPool.Count == 0)
        {
            return;
        }

        if (forcedBits != 0)
        {
            for (var index = 0; index < excellentPool.Count; index++)
            {
                var opt = excellentPool[index];
                var bitMask = opt.Number is >= 0 and < 31 ? (1 << opt.Number) : (1 << index);
                if ((forcedBits & bitMask) != 0 && !item.ItemOptions.Any(x => x.ItemOption?.Equals(opt) is true))
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = opt, Level = 0 });
                }
            }
        }

        if (minCount <= 0)
        {
            return;
        }

        var currentCount = item.ItemOptions.Count(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Excellent.Id);
        var remaining = excellentPool.Where(opt => !item.ItemOptions.Any(x => x.ItemOption?.Equals(opt) is true)).ToList();
        while (currentCount < minCount && remaining.Count > 0)
        {
            var pickIndex = random.NextInt(0, remaining.Count);
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = remaining[pickIndex], Level = 0 });
            remaining.RemoveAt(pickIndex);
            currentCount++;
        }
    }

    private static bool HasOptionType(Item item, ItemOptionType type)
        => item.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == type.Id);

    private static IncreasableItemOption? FindPossibleOption(ItemDefinition definition, ItemOptionType type)
        => definition.PossibleItemOptions.SelectMany(x => x.PossibleOptions).FirstOrDefault(x => x.OptionType?.Id == type.Id);
}
