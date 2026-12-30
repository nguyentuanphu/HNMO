// <copyright file="SimpleItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.Views.NPC;

/// <summary>Combines items by the settings of a recipe.</summary>
/// <param name="settings">The settings.</param>
public class SimpleItemCraftingHandler(SimpleCraftingSettings settings) : BaseItemCraftingHandler
{
    /// <summary>Gets the settings.</summary>
    protected SimpleCraftingSettings Settings { get; } = settings;

    /// <summary>Gets a value indicating whether stackable ingredients with open/optional bounds are always capped to the pieces needed for max success rate.</summary>
    protected virtual bool CapConsumedStacksToRateNeeded => false;

    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: kinds which the recipe names go first, then those which need most options, and an item counts for the first requirement which it fits and which isn't
    /// complete yet; pieces of a stack count one by one; a maximum of 0 means that there is none; and which result belongs to which reason.
    /// </remarks>
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
    {
        items = [];
        successRateByItems = 0;
        if (this.Settings.RequiredItems.Count == 0)
        {
            return CraftingResult.IncorrectMixItems;
        }

        var rest = player.TemporaryStorage?.Items.ToList() ?? [];
        var rawLinks = new List<(List<Item> Found, ItemCraftingRequiredItem Requirement, int Pieces)>();
        foreach (var requirement in this.Settings.RequiredItems.OrderBy(x => x.PossibleItems.Count == 0).ThenByDescending(x => x.RequiredItemOptions.Count))
        {
            var found = new List<Item>();
            var pieces = 0;
            foreach (var item in rest.Where(x => this.RequiredItemMatches(x, requirement)))
            {
                var itemPieces = GetPieces(item);
                var withinCap = this.Settings.MultipleAllowed
                    || requirement.MaximumAmount == 0
                    || pieces + itemPieces <= requirement.MaximumAmount;
                var allowsLargerStack = item.IsStackable()
                    && requirement.MaximumAmount > 0
                    && pieces < requirement.MinimumAmount
                    && itemPieces > requirement.MaximumAmount;
                if (withinCap || allowsLargerStack)
                {
                    found.Add(item);
                    pieces += itemPieces;
                }
            }

            if (pieces < requirement.MinimumAmount)
            {
                return rest.Exists(x => this.RequiredItemMatches(x, requirement)) && found.Count == 0 ? CraftingResult.TooManyItems : CraftingResult.LackingMixItems;
            }

            rest.RemoveAll(found.Contains);
            rawLinks.Add((found, requirement, pieces));
        }

        var talismans = rest.Where(IsTalismanOfLuck).ToList();
        rest.RemoveAll(IsTalismanOfLuck);
        if (rest.Count > 0)
        {
            return rest.Exists(x => this.Settings.RequiredItems.Any(requirement => this.RequiredItemMatches(x, requirement)))
                ? CraftingResult.TooManyItems
                : CraftingResult.IncorrectMixItems;
        }

        var batchCount = this.Settings.MultipleAllowed
            ? rawLinks
                .Where(x => x.Requirement.MinimumAmount > 0)
                .Select(x => x.Pieces / x.Requirement.MinimumAmount)
                .DefaultIfEmpty(1)
                .Min()
            : 1;
        if (batchCount < 1)
        {
            return CraftingResult.LackingMixItems;
        }

        var takeAmounts = batchCount == 1
            ? this.ComputeTakeAmounts(player, rawLinks)
            : null;
        for (var i = 0; i < rawLinks.Count; i++)
        {
            var (found, requirement, pieces) = rawLinks[i];
            items.Add(new(found, BuildEffectiveRequirement(requirement, pieces, batchCount, takeAmounts?[i])));
        }

        if (this.GetSuccessRate(player, items, CountPieces(talismans)) is not { } successRate)
        {
            items = [];
            return CraftingResult.IncorrectMixItems;
        }

        if (talismans.Count > 0)
        {
            var maxRate = this.Settings.MaximumSuccessPercent > 0 ? this.Settings.MaximumSuccessPercent : 100;
            var rateWithoutTalismans = this.GetSuccessRate(player, items, 0) ?? 0;
            var maxTalismansToConsume = Math.Clamp(maxRate - rateWithoutTalismans, 0, 10);
            items.Add(LinkTalismans(talismans, maxTalismansToConsume));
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
            && requirement.RequiredItemOptions.All(type => item.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == type.Id))
            && (!this.IsEquipmentUpgradeRequirement(requirement) || IsUpgradeableEquipment(item));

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
        var batches = GetBatchCount(requiredItems);
        var newItems = Enumerable.Repeat(results.Select(x => x.ItemDefinition).OfType<ItemDefinition>(), batches).SelectMany(x => x).ToList();
        var fits = this.Settings.ResultItemSelect == ResultItemSelection.All
            ? Fit(staying, newItems)
            : results.Select(x => x.ItemDefinition).OfType<ItemDefinition>().ToList().TrueForAll(x => Fit(staying, Enumerable.Repeat(x, batches)));
        return fits ? null : CraftingResult.TooManyItems;
    }

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var active = this.GetActiveResults();
        var batches = GetBatchCount(requiredItems);
        var created = new List<Item>();
        for (var b = 0; b < batches; b++)
        {
            var results = active;
            if (this.Settings.ResultItemSelect != ResultItemSelection.All && results.SelectRandom(player.Random) is { } selected)
            {
                results = [selected];
            }

            foreach (var result in results)
            {
                if (result.ItemDefinition is { } definition)
                {
                    created.Add(this.CreateResultItem(player, result, definition, successRate));
                }
                else if (b == 0)
                {
                    created.AddRange(ModifyItems(player, result, requiredItems));
                }
            }
        }

        return new(created);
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
        => this.AddExcellentOptionsWithChance(player, item, this.Settings.ResultItemExcellentOptionChance);

    private static bool IsUpgradeableEquipment(Item item)
        => !item.IsDarkRaven()
            && item.Definition is { ItemSlot.ItemSlots: { } slots }
            && slots.Any(slot => slot <= InventoryConstants.WingsSlot);

    private static int GetBatchCount(IList<CraftingRequiredItemLink> requiredItems)
        => requiredItems.Select(x => x.ItemRequirement).OfType<EffectiveCraftingRequiredItem>().Select(x => x.BatchCount).DefaultIfEmpty(1).Max();

    private static ItemCraftingRequiredItem BuildEffectiveRequirement(ItemCraftingRequiredItem original, int pieces, int batchCount, int? exactConsumeAmount)
    {
        if (batchCount > 1)
        {
            var scaledMin = original.MinimumAmount > 0 ? Math.Min(original.MinimumAmount * batchCount, byte.MaxValue) : 0;
            var scaledMax = original.MaximumAmount > 0 ? Math.Min(original.MaximumAmount * batchCount, byte.MaxValue) : 0;
            return new EffectiveCraftingRequiredItem(original, (byte)scaledMin, (byte)scaledMax, (byte)scaledMin, batchCount, exactConsumeAmount: original.MinimumAmount * batchCount);
        }

        if (exactConsumeAmount is { } exact)
        {
            var clampedExact = (byte)Math.Clamp(exact, 0, byte.MaxValue);
            return new EffectiveCraftingRequiredItem(original, clampedExact, original.MaximumAmount, original.MinimumAmount, 1, exactConsumeAmount: exact);
        }

        if (original.AddPercentage > 0 && pieces > original.MinimumAmount)
        {
            var countedPieces = original.MaximumAmount > 0 ? Math.Min(pieces, original.MaximumAmount) : pieces;
            var clampedPieces = Math.Min(countedPieces, byte.MaxValue);
            if (clampedPieces > original.MinimumAmount)
            {
                return new EffectiveCraftingRequiredItem(original, (byte)clampedPieces, original.MaximumAmount, original.MinimumAmount, 1, exactConsumeAmount: null);
            }
        }

        return original;
    }

    private static long? ScalePrice(Func<Item, long?> getPrice, Item item, int piecesUsed)
    {
        if (getPrice(item) is not { } total)
        {
            return null;
        }

        if (!item.IsStackable())
        {
            return total;
        }

        var totalPieces = GetPieces(item);
        return totalPieces <= 0 || piecesUsed >= totalPieces
            ? total
            : piecesUsed <= 0
                ? 0
                : total * piecesUsed / totalPieces;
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

    private bool IsEquipmentUpgradeRequirement(ItemCraftingRequiredItem requirement)
        => requirement.SuccessResult == MixResult.StaysAsIs
            && requirement.Reference != 0
            && this.Settings.ResultItems.Any(r =>
                r.ItemDefinition is null
                && r.Reference == requirement.Reference
                && r.AddLevel > 0);

    private int?[] ComputeTakeAmounts(Player player, List<(List<Item> Found, ItemCraftingRequiredItem Requirement, int Pieces)> rawLinks)
    {
        var result = new int?[rawLinks.Count];
        var anyCapped = false;
        for (var i = 0; i < rawLinks.Count; i++)
        {
            var (found, req, pieces) = rawLinks[i];
            if (!found.Any(x => x.IsStackable()))
            {
                continue;
            }

            var isProtector = req.FailResult == MixResult.DisappearAndProtectReferencedItems
                || req.SuccessResult == MixResult.DisappearAndProtectReferencedItems;
            var hasRateContribution = req.AddPercentage > 0
                || req.NpcPriceDivisor > 0
                || this.Settings.NpcPriceDivisor > 0;
            var shouldCap = this.CapConsumedStacksToRateNeeded
                || req.MinimumAmount == 0
                || (hasRateContribution && (req.MaximumAmount == 0 || pieces > req.MinimumAmount));
            if (!shouldCap)
            {
                continue;
            }

            var minTake = isProtector
                ? Math.Max(1, (int)req.MinimumAmount)
                : req.MinimumAmount == 0
                    ? found.Count
                    : (int)req.MinimumAmount;
            var maxTake = req.MaximumAmount > 0 ? Math.Min(pieces, (int)req.MaximumAmount) : pieces;
            result[i] = Math.Clamp(minTake, 0, maxTake);
            anyCapped = true;
        }

        if (!anyCapped)
        {
            return result;
        }

        var maxAllowed = this.Settings.MaximumSuccessPercent > 0 ? this.Settings.MaximumSuccessPercent : 100;
        var previewLinks = new List<CraftingRequiredItemLink>(rawLinks.Count);
        for (var i = 0; i < rawLinks.Count; i++)
        {
            var (found, req, pieces) = rawLinks[i];
            previewLinks.Add(new(found, BuildEffectiveRequirement(req, pieces, 1, result[i])));
        }

        // Advance capped stacks piece-by-piece only while additional pieces actually raise the rate below maxAllowed.
        for (var i = 0; i < rawLinks.Count; i++)
        {
            if (result[i] is not { } taken)
            {
                continue;
            }

            var (found, req, pieces) = rawLinks[i];
            if (req.AddPercentage <= 0 && req.NpcPriceDivisor <= 0 && this.Settings.NpcPriceDivisor <= 0)
            {
                continue;
            }

            var maxTake = req.MaximumAmount > 0 ? Math.Min(pieces, (int)req.MaximumAmount) : pieces;
            while (taken < maxTake)
            {
                if (this.GetSuccessRate(player, previewLinks, 0) is not { } currentRate || currentRate >= maxAllowed)
                {
                    break;
                }

                taken++;
                previewLinks[i] = new(found, BuildEffectiveRequirement(req, pieces, 1, taken));
                result[i] = taken;
            }
        }

        return result;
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
        if (result.ExcellentOptionChance is { } overrideChance)
        {
            this.AddExcellentOptionsWithChance(player, item, Math.Clamp((int)overrideChance, 0, 100));
        }
        else
        {
            this.AddRandomExcellentOptions(player, item);
        }

        if (!item.HasSkill && item.Definition?.Skill is not null && item.ItemOptions.Any(o => o.ItemOption?.OptionType?.Id == ItemOptionTypes.Excellent.Id))
        {
            item.HasSkill = true;
        }

        // Excellent options raise it. Unconfirmed: that they already count here.
        item.Durability = result.Durability ?? player.GameContext.ItemPrices.GetMaximumDurability(item);
        return item;
    }

    private void AddExcellentOptionsWithChance(Player player, Item item, int chance)
    {
        if (chance <= 0)
        {
            return;
        }

        var options = GetPossibleOptions(item, ItemOptionTypes.Excellent, ItemOptionTypes.Wing);
        var maxCount = this.Settings.ResultItemMaxExcOptionCount == 0 ? options.Count : this.Settings.ResultItemMaxExcOptionCount;
        for (var i = 0; i < maxCount && options.Count > 0; i++)
        {
            if (!player.Random.NextRandomBool(chance))
            {
                return;
            }

            var option = options.SelectRandom(player.Random)!;
            options.Remove(option);
            AddOption(player, item, option);
        }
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
            var rateMin = link.ItemRequirement is EffectiveCraftingRequiredItem eff ? eff.RateMinimumAmount : link.ItemRequirement.MinimumAmount;
            var exact = (link.ItemRequirement as IExactConsumeRequirement)?.ExactConsumeAmount;
            var pieces = exact ?? CountPieces(link.Items);
            var counted = link.ItemRequirement.MaximumAmount > 0 ? Math.Min(pieces, link.ItemRequirement.MaximumAmount) : pieces;
            rate += link.ItemRequirement.AddPercentage * (long)(counted - rateMin);
            if (!TryAddByPrice(link.Items, prices.GetBuyingPrice, link.ItemRequirement.NpcPriceDivisor, exact))
            {
                return null;
            }
        }

        if (this.Settings.NpcPriceDivisor > 0)
        {
            var sum = 0L;
            foreach (var link in links)
            {
                var exact = (link.ItemRequirement as IExactConsumeRequirement)?.ExactConsumeAmount;
                if (!TrySumItems(link.Items, prices.GetCraftingReferencePrice, exact, out var linkSum))
                {
                    return null;
                }

                sum += linkSum;
            }

            rate += sum / this.Settings.NpcPriceDivisor;
        }

        var facts = links.SelectMany(x => x.Items).Select(x => new ItemFacts(x, player.GameContext.ItemStatSettings)).ToList();
        int[] adjustments =
        [
            facts.Exists(x => x.HasLuck) ? this.Settings.SuccessPercentageAdditionForLuck : 0,
            facts.Exists(x => x.IsExcellent) ? this.Settings.SuccessPercentageAdditionForExcellentItem : 0,
            facts.Exists(x => x.IsAncient) ? this.Settings.SuccessPercentageAdditionForAncientItem : 0,
            facts.Exists(x => x.HasGuardianOption) ? this.Settings.SuccessPercentageAdditionForGuardianItem : 0,
            facts.Exists(x => x.Item.SocketCount > 0) ? this.Settings.SuccessPercentageAdditionForSocketItem : 0,
        ];
        rate += adjustments.Where(a => a > 0).Sum(a => (long)a);
        rate += adjustments.Where(a => a < 0).Select(a => (long)a).DefaultIfEmpty(0).Min();
        return (byte)Math.Clamp(MixRates.GetPercentage((int)Math.Clamp(rate, -1000, 1000), 0, talismans, this.Settings.MaximumSuccessPercent), 0, 100);

        bool TryAddByPrice(IEnumerable<Item> items, Func<Item, long?> getPrice, int divisor, int? exactPieces)
        {
            if (divisor <= 0)
            {
                return true;
            }

            if (!TrySumItems(items, getPrice, exactPieces, out var sum))
            {
                return false;
            }

            rate += sum / divisor;
            return true;
        }

        static bool TrySumItems(IEnumerable<Item> items, Func<Item, long?> getPrice, int? exactPieces, out long sum)
        {
            sum = 0L;
            var remaining = exactPieces ?? int.MaxValue;
            foreach (var item in items)
            {
                if (remaining <= 0)
                {
                    break;
                }

                var take = exactPieces.HasValue && item.IsStackable()
                    ? Math.Min(GetPieces(item), remaining)
                    : GetPieces(item);
                if (ScalePrice(getPrice, item, take) is not { } price)
                {
                    return false;
                }

                sum += price;
                if (exactPieces.HasValue)
                {
                    remaining -= take;
                }
            }

            return true;
        }
    }

    private sealed class EffectiveCraftingRequiredItem : ItemCraftingRequiredItem, IExactConsumeRequirement
    {
        public EffectiveCraftingRequiredItem(ItemCraftingRequiredItem original, byte minimumAmount, byte maximumAmount, byte rateMinimumAmount, int batchCount, int? exactConsumeAmount)
        {
            this.BatchCount = batchCount;
            this.RateMinimumAmount = rateMinimumAmount;
            this.ExactConsumeAmount = exactConsumeAmount;
            this.MinimumAmount = minimumAmount;
            this.MaximumAmount = maximumAmount;
            this.MinimumItemLevel = original.MinimumItemLevel;
            this.MaximumItemLevel = original.MaximumItemLevel;
            this.AddPercentage = original.AddPercentage;
            this.NpcPriceDivisor = original.NpcPriceDivisor;
            this.Reference = original.Reference;
            this.SuccessResult = original.SuccessResult;
            this.FailResult = original.FailResult;
            this.LevelAfterFail = original.LevelAfterFail;
            this.PossibleItems = original.PossibleItems;
            this.RequiredItemOptions = original.RequiredItemOptions;
        }

        public byte RateMinimumAmount { get; }

        public int BatchCount { get; }

        public int? ExactConsumeAmount { get; }

        public bool IsOptional => this.RateMinimumAmount == 0;
    }
}
