// <copyright file="SimpleItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.Views.NPC;

/// <summary>Combines items by the settings of a recipe.</summary>
/// <param name="settings">The settings.</param>
/// <remarks>Missing: <see cref="SimpleCraftingSettings.MultipleAllowed"/>, because the spec doesn't say what it changes.</remarks>
public class SimpleItemCraftingHandler(SimpleCraftingSettings settings) : BaseItemCraftingHandler
{
    /// <summary>Gets the settings.</summary>
    protected SimpleCraftingSettings Settings { get; } = settings;

    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: kinds which the recipe names go first, then those which need most options, and an item counts for the first requirement which it fits and which isn't
    /// complete yet; pieces of a stack count one by one; a maximum of 0 means that there is none; and which result belongs to which reason.
    /// </remarks>
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
    {
        items = [];
        successRateByItems = 0;
        var rest = player.TemporaryStorage?.Items.ToList() ?? [];
        foreach (var requirement in this.Settings.RequiredItems.OrderBy(x => x.PossibleItems.Count == 0).ThenByDescending(x => x.RequiredItemOptions.Count))
        {
            var found = new List<Item>();
            var pieces = 0;
            foreach (var item in rest.Where(x => this.RequiredItemMatches(x, requirement)))
            {
                if (requirement.MaximumAmount == 0 || pieces + GetPieces(item) <= requirement.MaximumAmount)
                {
                    found.Add(item);
                    pieces += GetPieces(item);
                }
            }

            if (pieces < requirement.MinimumAmount)
            {
                return rest.Exists(x => this.RequiredItemMatches(x, requirement)) && found.Count == 0 ? CraftingResult.TooManyItems : CraftingResult.LackingMixItems;
            }

            rest.RemoveAll(found.Contains);
            items.Add(new(found, requirement));
        }

        var talismans = rest.Where(IsTalismanOfLuck).ToList();
        rest.RemoveAll(IsTalismanOfLuck);
        if (rest.Count > 0)
        {
            return rest.Exists(x => this.Settings.RequiredItems.Any(requirement => this.RequiredItemMatches(x, requirement)))
                ? CraftingResult.TooManyItems
                : CraftingResult.IncorrectMixItems;
        }

        if (this.GetSuccessRate(player, items, CountPieces(talismans)) is not { } successRate)
        {
            return CraftingResult.IncorrectMixItems;
        }

        if (talismans.Count > 0)
        {
            items.Add(LinkTalismans(talismans));
        }

        successRateByItems = successRate;
        return null;
    }

    /// <summary>Determines whether an item is one of those which the recipe requires.</summary>
    /// <param name="item">The item.</param>
    /// <param name="requirement">What the recipe requires.</param>
    /// <returns><c>true</c>, if it is.</returns>
    protected virtual bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => (requirement.PossibleItems.Count == 0 || requirement.PossibleItems.Contains(item.Definition!))
            && item.Level >= requirement.MinimumItemLevel
            && item.Level <= requirement.MaximumItemLevel
            && requirement.RequiredItemOptions.All(type => item.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == type.Id));

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the price follows the chance after its maximum was applied.</remarks>
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems)
        => (int)Math.Clamp(this.Settings.Money + ((long)this.Settings.MoneyPerFinalSuccessPercentage * successRate), 0, int.MaxValue);

    /// <summary>Checks that the result exists in the realm and that there will be a place for it.</summary>
    /// <param name="requiredItems">The items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The socket.</param>
    /// <returns>Why it isn't possible; <c>null</c> if it is.</returns>
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        var results = this.GetActiveResults();
        if (results.Count == 0)
        {
            return this.Settings.ResultItems.Count == 0 ? null : CraftingResult.IncorrectMixItems;
        }

        var staying = requiredItems.Where(x => x.ItemRequirement.SuccessResult is not (MixResult.Disappear or MixResult.DisappearAndProtectReferencedItems)).SelectMany(x => x.Items).ToList();
        var newItems = results.Select(x => x.ItemDefinition).OfType<ItemDefinition>().ToList();
        var fits = this.Settings.ResultItemSelect == ResultItemSelection.All ? Fit(staying, newItems) : newItems.TrueForAll(x => Fit(staying, [x]));
        return fits ? null : CraftingResult.TooManyItems;
    }

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var results = this.GetActiveResults();
        if (this.Settings.ResultItemSelect != ResultItemSelection.All && results.SelectRandom(player.Random) is { } selected)
        {
            results = [selected];
        }

        IReadOnlyList<Item> items = [.. results.SelectMany(x => x.ItemDefinition is { } definition
            ? [this.CreateResultItem(player, x, definition, successRate)]
            : ModifyItems(player, x, requiredItems))];
        return new(items);
    }

    /// <summary>Rolls the luck option of a new item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="successRate">The chance of the recipe in percent.</param>
    protected virtual void AddRandomLuckOption(Player player, Item item, byte successRate)
    {
        if (GetPossibleOptions(item, ItemOptionTypes.Luck).FirstOrDefault() is { } luck && player.Random.NextRandomBool((int)this.Settings.ResultItemLuckOptionChance))
        {
            AddOption(player, item, luck);
        }
    }

    /// <summary>Rolls the normal option of a new item. The settings know no chance for it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="successRate">The chance of the recipe in percent.</param>
    protected virtual void AddRandomItemOption(Player player, Item item, byte successRate)
    {
    }

    /// <summary>Rolls the skill of a new item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="successRate">The chance of the recipe in percent.</param>
    protected virtual void AddRandomSkill(Player player, Item item, byte successRate)
        => item.HasSkill = item.Definition?.Skill is not null && player.Random.NextRandomBool((int)this.Settings.ResultItemSkillChance);

    /// <summary>Rolls the excellent options of a new item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <remarks>Unconfirmed: every option has the same chance, and the first one which isn't drawn ends it; those of wings count too.</remarks>
    protected virtual void AddRandomExcellentOptions(Player player, Item item)
    {
        var options = GetPossibleOptions(item, ItemOptionTypes.Excellent, ItemOptionTypes.Wing);
        for (var i = 0; i < this.Settings.ResultItemMaxExcOptionCount && options.Count > 0; i++)
        {
            if (!player.Random.NextRandomBool((int)this.Settings.ResultItemExcellentOptionChance))
            {
                return;
            }

            var option = options.SelectRandom(player.Random)!;
            options.Remove(option);
            AddOption(player, item, option);
        }
    }

    private static bool Fit(IEnumerable<Item> staying, IEnumerable<ItemDefinition> newItems)
    {
        var content = new TemporaryItemStorage();
        foreach (var item in staying)
        {
            content.Items.Add(new TemporaryItem { Definition = item.Definition, ItemSlot = item.ItemSlot });
        }

        foreach (var item in newItems.Select(x => new TemporaryItem { Definition = x }))
        {
            if (new Storage(StorageLayout.Temporary, content).CheckInvSpace(item) is not { } slot)
            {
                return false;
            }

            item.ItemSlot = slot;
            content.Items.Add(item);
        }

        return true;
    }

    private static IEnumerable<Item> ModifyItems(Player player, ItemCraftingResultItem result, IList<CraftingRequiredItemLink> requiredItems)
    {
        foreach (var item in requiredItems.Where(x => x.ItemRequirement.Reference == result.Reference && x.ItemRequirement.SuccessResult == MixResult.StaysAsIs).SelectMany(x => x.Items))
        {
            if (result.AddLevel > 0)
            {
                // Unconfirmed: the item gets its whole durability with the new level.
                item.Level = (byte)Math.Min(item.Level + result.AddLevel, Math.Max(item.Level, item.Definition!.MaximumItemLevel));
                item.Durability = player.GameContext.ItemPrices.GetMaximumDurability(item);
            }

            yield return item;
        }
    }

    private Item CreateResultItem(Player player, ItemCraftingResultItem result, ItemDefinition definition, byte successRate)
    {
        var level = result.RandomMaximumLevel > result.RandomMinimumLevel
            ? (byte)player.Random.NextInt(result.RandomMinimumLevel, result.RandomMaximumLevel + 1)
            : result.RandomMinimumLevel;
        var item = CreateItem(player, definition, level, result.Durability);
        this.AddRandomLuckOption(player, item, successRate);
        this.AddRandomItemOption(player, item, successRate);
        this.AddRandomSkill(player, item, successRate);
        this.AddRandomExcellentOptions(player, item);

        // Excellent options raise it. Unconfirmed: that they already count here.
        item.Durability = result.Durability ?? player.GameContext.ItemPrices.GetMaximumDurability(item);
        return item;
    }

    private List<ItemCraftingResultItem> GetActiveResults() => [.. this.Settings.ResultItems.Where(x => x.ItemDefinition?.IsActive != false)];

    /// <summary>Gets the chance.</summary>
    /// <returns>The chance in percent; <c>null</c> if it depends on a price which can't be calculated.</returns>
    /// <remarks>
    /// Unconfirmed: pieces above the required minimum add the percentage of their requirement; one item is enough for each kind of
    /// bonus; the divisor of the recipe uses the reference prices of all items, and that of a requirement the buying prices.
    /// </remarks>
    private byte? GetSuccessRate(Player player, IList<CraftingRequiredItemLink> links, int talismans)
    {
        var prices = player.GameContext.ItemPrices;
        var rate = (long)this.Settings.SuccessPercent;
        foreach (var link in links)
        {
            rate += link.ItemRequirement.AddPercentage * (long)(CountPieces(link.Items) - link.ItemRequirement.MinimumAmount);
            if (!TryAddByPrice(link.Items, prices.GetBuyingPrice, link.ItemRequirement.NpcPriceDivisor))
            {
                return null;
            }
        }

        if (!TryAddByPrice(links.SelectMany(x => x.Items), prices.GetCraftingReferencePrice, this.Settings.NpcPriceDivisor))
        {
            return null;
        }

        var facts = links.SelectMany(x => x.Items).Select(x => new ItemFacts(x, player.GameContext.ItemStatSettings)).ToList();
        rate += facts.Exists(x => x.HasLuck) ? this.Settings.SuccessPercentageAdditionForLuck : 0;
        rate += facts.Exists(x => x.IsExcellent) ? this.Settings.SuccessPercentageAdditionForExcellentItem : 0;
        rate += facts.Exists(x => x.IsAncient) ? this.Settings.SuccessPercentageAdditionForAncientItem : 0;
        rate += facts.Exists(x => x.HasGuardianOption) ? this.Settings.SuccessPercentageAdditionForGuardianItem : 0;
        rate += facts.Exists(x => x.Item.SocketCount > 0) ? this.Settings.SuccessPercentageAdditionForSocketItem : 0;
        return (byte)Math.Clamp(MixRates.GetPercentage((int)Math.Clamp(rate, -1000, 1000), 0, talismans, this.Settings.MaximumSuccessPercent), 0, 100);

        bool TryAddByPrice(IEnumerable<Item> items, Func<Item, long?> getPrice, int divisor)
        {
            if (divisor <= 0)
            {
                return true;
            }

            var sum = 0L;
            foreach (var item in items)
            {
                if (getPrice(item) is not { } price)
                {
                    return false;
                }

                sum += price;
            }

            rate += sum / divisor;
            return true;
        }
    }
}
