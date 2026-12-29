// <copyright file="ChaosCardCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Exchanges a Chaos Card for a weighted random reward item (mix 40).</summary>
/// <param name="settings">The settings.</param>
/// <remarks>
/// Prefers active rewards configured in <see cref="SimpleCraftingSettings.ResultItems"/> (supporting optional
/// weighted tables from the realm configuration). When no configured result items are present, falls back to
/// <see cref="Sections"/>; per-card item rows are supplied by realm assets rather than embedded third-party tables.
/// </remarks>
public class ChaosCardCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>The mix type number.</summary>
    public const byte MixNumber = 40;

    /// <summary>The denominator used for weighted section rolls.</summary>
    public const int TotalSectionWeight = 1_000_000;

    /// <summary>Gets the 11 weighted reward sections for Chaos Card exchanges.</summary>
    public static readonly IReadOnlyList<ChaosCardSection> Sections = CreateSections();

    private static readonly int[] NormalOptionWeights = [500_000, 300_000, 150_000, 50_000];
    private static readonly int NormalOptionTotalWeight = 1_000_000;
    private static readonly int[] ExcellentOptionWeights = [250_000, 150_000, 150_000, 150_000, 150_000, 150_000];

    /// <summary>Selects a section by weighted draw out of <see cref="TotalSectionWeight"/>.</summary>
    /// <param name="sections">The candidate sections.</param>
    /// <param name="random">The randomizer.</param>
    /// <returns>The selected section, or <c>null</c> if none are available.</returns>
    public static ChaosCardSection? SelectSection(IReadOnlyList<ChaosCardSection> sections, IRandomizer random)
    {
        if (sections.Count == 0)
        {
            return null;
        }

        var weights = sections.Select(x => x.Weight).ToArray();
        var index = WeightedValueSelector.SelectIndex(weights, TotalSectionWeight, random);
        return index >= 0 ? sections[index] : sections[^1];
    }

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRate);
        if (error is not null)
        {
            return error;
        }

        successRate = 100;
        return null;
    }

    /// <summary>Creates and rolls an item from a chosen <see cref="ChaosCardSection"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The item definition.</param>
    /// <param name="section">The selected section.</param>
    /// <returns>The newly created item.</returns>
    internal static Item RollSectionItem(Player player, ItemDefinition definition, ChaosCardSection section)
    {
        var random = player.Random;
        var minLevel = Math.Clamp(section.MinLevel, 0, Math.Max((int)definition.MaximumItemLevel, 15));
        var maxLevel = Math.Clamp(Math.Max(section.MaxLevel, minLevel), minLevel, Math.Max((int)definition.MaximumItemLevel, 15));
        var level = maxLevel > minLevel ? (byte)random.NextInt(minLevel, maxLevel + 1) : (byte)minLevel;
        var item = CreateItem(player, definition, level);

        if (section.LuckRate > 0 && GetPossibleOptions(item, ItemOptionTypes.Luck).FirstOrDefault() is { } luck && random.NextRandomBool(section.LuckRate))
        {
            AddOption(player, item, luck);
        }

        if (section.OptionRate > 0 && GetPossibleOptions(item, ItemOptionTypes.Option).FirstOrDefault() is { } normalOption && random.NextRandomBool(section.OptionRate))
        {
            var optLevel = WeightedValueSelector.SelectIndex(NormalOptionWeights, NormalOptionTotalWeight, random);
            if (optLevel > 0)
            {
                AddOption(player, item, normalOption, optLevel);
            }
        }

        if (section.SkillRate > 0 && definition.Skill is not null && random.NextRandomBool(section.SkillRate))
        {
            item.HasSkill = true;
        }

        if (section.ExcellentRate > 0 && section.MaxExcellentOptions > 0 && random.NextRandomBool(section.ExcellentRate))
        {
            var added = AddWeightedExcellentOptions(player, item, section.MaxExcellentOptions);
            if (added > 0)
            {
                item.Level = 0;
                if (definition.Skill is not null)
                {
                    item.HasSkill = true;
                }
            }
        }

        item.Durability = player.GameContext.ItemPrices.GetMaximumDurability(item);
        return item;
    }

    /// <inheritdoc />
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => 0;

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        var activeResults = this.Settings.ResultItems.Where(x => x.ItemDefinition?.IsActive != false && x.ItemDefinition is not null).ToList();
        if (activeResults.Count > 0)
        {
            var staying = requiredItems
                .Where(x => x.ItemRequirement.SuccessResult is not (MixResult.Disappear or MixResult.DisappearAndProtectReferencedItems))
                .SelectMany(x => x.Items)
                .ToList();
            return activeResults.TrueForAll(x => CraftingKinds.CanFitInWindow(staying, [x.ItemDefinition!]))
                ? null
                : CraftingResult.TooManyItems;
        }

        var hasAnySectionEntry = Sections.Any(x => x.Entries.Any(e => CraftingKinds.FindDefinition(player, (e.Group, e.Number)) is not null));
        return hasAnySectionEntry ? null : CraftingResult.IncorrectMixItems;
    }

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var activeResults = this.Settings.ResultItems.Where(x => x.ItemDefinition?.IsActive == true).ToList();
        if (activeResults.Count > 0)
        {
            var chosen = activeResults[player.Random.NextInt(0, activeResults.Count)];
            var item = this.CreateConfiguredReward(player, chosen, successRate);
            return new([item]);
        }

        var populatedSections = Sections
            .Select(section => (Section: section, Definitions: section.Entries.Select(e => CraftingKinds.FindDefinition(player, (e.Group, e.Number))).OfType<ItemDefinition>().ToList()))
            .Where(x => x.Definitions.Count > 0)
            .ToList();

        if (populatedSections.Count == 0)
        {
            return new([]);
        }

        var selected = SelectSection([.. populatedSections.Select(x => x.Section)], player.Random)!;
        var defs = populatedSections.First(x => x.Section.Index == selected.Index).Definitions;
        var definition = defs[player.Random.NextInt(0, defs.Count)];
        return new([RollSectionItem(player, definition, selected)]);
    }

    private static IReadOnlyList<ChaosCardSection> CreateSections() =>
    [
        new(0, "Weapons", 160_000, 0, 7, 0.50, 0.25, 0.25, 0.05, 2, []),
        new(1, "HighWeapons", 100_000, 0, 7, 0.50, 0.25, 0.25, 0.05, 2, []),
        new(2, "RareWeapons", 30_000, 0, 7, 0.50, 0.25, 0.25, 0.10, 2, []),
        new(3, "Shields", 160_000, 0, 7, 0.50, 0.25, 0.25, 0.05, 2, []),
        new(4, "HighArmorSets", 100_000, 0, 7, 0.00, 0.25, 0.25, 0.05, 2, []),
        new(5, "MidArmorSets", 120_000, 0, 7, 0.00, 0.25, 0.25, 0.05, 2, []),
        new(6, "AccessoriesWingsPets", 100_000, 0, 7, 0.00, 0.25, 0.25, 0.05, 2, []),
        new(7, "JewelsCommon", 157_000, 0, 0, 0.00, 0.00, 0.00, 0.00, 0, []),
        new(8, "JewelsSpecial", 52_150, 0, 0, 0.00, 0.00, 0.00, 0.00, 0, []),
        new(9, "JewelBundles", 16_600, 0, 0, 0.00, 0.00, 0.00, 0.00, 0, []),
        new(10, "RarePets", 2_000, 0, 0, 0.00, 0.00, 0.00, 0.00, 0, []),
    ];

    private static int AddWeightedExcellentOptions(Player player, Item item, int maxCount)
    {
        var possible = GetPossibleOptions(item, ItemOptionTypes.Excellent, ItemOptionTypes.Wing);
        if (possible.Count == 0 || maxCount <= 0)
        {
            return 0;
        }

        var upper = Math.Min(maxCount, possible.Count);
        var desiredCount = player.Random.NextInt(1, upper + 1);
        var pool = new List<IncreasableItemOption>(possible);
        var added = 0;

        for (var i = 0; i < desiredCount && pool.Count > 0; i++)
        {
            var weights = pool.Select((_, idx) => idx < ExcellentOptionWeights.Length ? ExcellentOptionWeights[idx] : 150_000).ToArray();
            var total = weights.Sum();
            var pickedIndex = WeightedValueSelector.SelectIndex(weights, total, player.Random);
            if (pickedIndex < 0)
            {
                pickedIndex = pool.Count - 1;
            }

            var option = pool[pickedIndex];
            pool.RemoveAt(pickedIndex);
            AddOption(player, item, option);
            added++;
        }

        return added;
    }

    private Item CreateConfiguredReward(Player player, ItemCraftingResultItem result, byte successRate)
    {
        var definition = result.ItemDefinition!;
        var maxLevel = Math.Max((int)definition.MaximumItemLevel, 15);
        byte level;
        if (WeightedValueSelector.Select(this.Settings.ResultItemLevelTable, player.Random) is { } weightedLevel)
        {
            level = (byte)Math.Clamp(weightedLevel, 0, maxLevel);
        }
        else if (result.RandomMaximumLevel > result.RandomMinimumLevel)
        {
            level = (byte)player.Random.NextInt(result.RandomMinimumLevel, result.RandomMaximumLevel + 1);
        }
        else
        {
            level = result.RandomMinimumLevel;
        }

        var item = CreateItem(player, definition, level, result.Durability);
        this.AddRandomLuckOption(player, item, successRate);
        this.AddRandomSkill(player, item, successRate);

        var excChance = result.ExcellentOptionChance is { } overrideChance
            ? (int)overrideChance
            : this.Settings.ResultItemExcellentOptionChance;
        var excCount = WeightedValueSelector.Select(this.Settings.ResultItemExcellentOptionCountTable, player.Random);
        if (excCount is > 0)
        {
            var added = AddWeightedExcellentOptions(player, item, excCount.Value);
            if (added > 0)
            {
                item.Level = 0;
                if (definition.Skill is not null)
                {
                    item.HasSkill = true;
                }
            }
        }
        else if (excChance > 0 && this.Settings.ResultItemMaxExcOptionCount > 0 && player.Random.NextRandomBool(excChance))
        {
            var added = AddWeightedExcellentOptions(player, item, this.Settings.ResultItemMaxExcOptionCount);
            if (added > 0)
            {
                item.Level = 0;
                if (definition.Skill is not null)
                {
                    item.HasSkill = true;
                }
            }
        }

        if (WeightedValueSelector.Select(this.Settings.ResultItemSocketCountTable, player.Random) is { } sockets)
        {
            var maxSockets = Math.Max(0, definition.MaximumSockets > 0 ? definition.MaximumSockets : 5);
            item.SocketCount = Math.Clamp(sockets, 0, maxSockets);
        }

        item.Durability = result.Durability ?? player.GameContext.ItemPrices.GetMaximumDurability(item);
        return item;
    }
}
