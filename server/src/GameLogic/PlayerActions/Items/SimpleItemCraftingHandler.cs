// <copyright file="SimpleItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// The simple item crafting handler which can be configured to handle the most crafting requirements.
/// </summary>
public class SimpleItemCraftingHandler : BaseItemCraftingHandler
{
    /// <summary>
    /// The group of the boots, the last one of the weapons and armors.
    /// </summary>
    private const byte LastArmorGroup = 11;

    /// <summary>
    /// The weights of the fruit levels 0 to 4 (the kinds of fruits) for a crafting without a level table.
    /// </summary>
    private static readonly int[] DefaultFruitLevelWeights = [30, 25, 20, 20, 5];

    private readonly ItemPriceCalculator _priceCalculator = new();

    private readonly SimpleCraftingSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="SimpleItemCraftingHandler"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public SimpleItemCraftingHandler(SimpleCraftingSettings settings)
    {
        this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        successRate = 0;
        items = new List<CraftingRequiredItemLink>(this._settings.RequiredItems.Count);
        var storage = player.TemporaryStorage?.Items.ToList() ?? new List<Item>();
        foreach (var requiredItem in this._settings.RequiredItems.OrderByDescending(i => i.MinimumAmount))
        {
            var foundItems = storage.Where(item => this.RequiredItemMatches(item, requiredItem)).ToList();
            var pieces = foundItems.Sum(ItemCosts.PiecesOf);
            if (pieces < requiredItem.MinimumAmount)
            {
                player.Logger.LogWarning("LackingMixItems: Suspicious action for player with name: {0}, could be hack attempt. Missing item(s): {1}", player.Name, requiredItem);
                return CraftingResult.LackingMixItems;
            }

            // More items than needed are refused. A stack with more pieces is fine, only the needed ones are taken from it.
            if (foundItems.Count > requiredItem.MaximumAmount && requiredItem.MaximumAmount > 0)
            {
                player.Logger.LogWarning("TooManyItems: Suspicious action for player with name: {0}, could be hack attempt. ItemCount: {1}, Required: {2}", player.Name, foundItems.Count, requiredItem);
                return CraftingResult.TooManyItems;
            }

            foundItems.ForEach(i => storage.Remove(i));
            var link = new CraftingRequiredItemLink(foundItems, requiredItem);
            link.Pieces = link.GetTakenPieces().Sum(taken => taken.Pieces);
            items.Add(link);
        }

        // The list of unprocessed items must be empty now; otherwise, something is wrong.
        if (storage.Any())
        {
            return CraftingResult.IncorrectMixItems;
        }

        // Further pieces of a stack are taken only when they raise the rate, and only until the highest rate is reached.
        var maximumRate = this._settings.MaximumSuccessPercent > 0 ? Math.Min((int)this._settings.MaximumSuccessPercent, 100) : 100;
        foreach (var link in items.Where(link => this.RaisesRatePerPiece(link.ItemRequirement)))
        {
            this.TakePiecesForRate(link, items, maximumRate);
        }

        // The additions of an excellent, ancient, guardian or socket item are negative: the rate was a byte, so a
        // low rate minus them wrapped around to more than 100 (a sure success) instead of 0.
        successRate = (byte)Math.Clamp(this.CalculateRate(items), 0, maximumRate);

        if (!this.HasActiveResultItems(player))
        {
            return CraftingResult.IncorrectMixItems;
        }

        return default;
    }

    /// <summary>
    /// Determines whether the level of an item can be raised. That's the case for weapons, armors and wings only: for other
    /// items the level tells which kind of item it is (e.g. boxes and rings), or it's gained by the item itself (pets).
    /// </summary>
    /// <param name="definition">The definition of the item.</param>
    /// <returns><c>true</c>, if the item is a weapon, shield, armor or wing.</returns>
    private static bool HasUpgradableLevel(ItemDefinition definition) => definition.Group <= LastArmorGroup || definition.IsWing();

    private static long PriceOf(ItemCostPieces taken, Func<Item, long> calculate)
    {
        var (item, pieces) = taken;
        if (pieces == 0)
        {
            return 0;
        }

        return pieces == ItemCosts.PiecesOf(item)
            ? calculate(item)
            : calculate(new TemporaryItem { Definition = item.Definition, Level = item.Level, Durability = pieces });
    }

    /// <summary>
    /// Gets the value of the taken pieces for a rate which is made of the value of all items. The fixed reference price of
    /// a jewel is the price of one piece; the clients count it for each piece, too.
    /// </summary>
    private long ReferencePriceOf(ItemCostPieces taken) =>
        taken.Item.Definition?.PriceDefinition?.CraftingReferencePrice is null
            ? PriceOf(taken, this._priceCalculator.CalculateFinalOldBuyingPrice)
            : this._priceCalculator.CalculateFinalOldBuyingPrice(taken.Item) * taken.Pieces;

    private bool RaisesRatePerPiece(ItemCraftingRequiredItem requiredItem) =>
        requiredItem.AddPercentage > 0 || this._settings.NpcPriceDivisor > 0 || requiredItem.NpcPriceDivisor > 0;

    /// <summary>
    /// Determines whether the crafting raises the level of the required item.
    /// </summary>
    /// <param name="requiredItem">The required item.</param>
    /// <returns><c>true</c>, if a result refers to the item and adds levels to it.</returns>
    private bool RaisesLevelOf(ItemCraftingRequiredItem requiredItem) =>
        requiredItem.Reference > 0
        && this._settings.ResultItems.Any(result => result.AddLevel > 0 && result.Reference == requiredItem.Reference);

    /// <summary>
    /// Sets the fewest pieces with which the highest rate is reached; all possible ones, if it isn't reached.
    /// </summary>
    private void TakePiecesForRate(CraftingRequiredItemLink link, IList<CraftingRequiredItemLink> links, int maximumRate)
    {
        var requiredItem = link.ItemRequirement;
        var least = link.Pieces ?? 0;
        var most = link.Items.Sum(ItemCosts.PiecesOf);
        if (requiredItem.MaximumAmount > 0)
        {
            most = Math.Min(most, requiredItem.MaximumAmount);
        }

        // The rate never falls with more pieces, so the fewest are found by halving the range.
        while (least < most)
        {
            var middle = least + ((most - least) / 2);
            link.Pieces = middle;
            if (this.CalculateRate(links) >= maximumRate)
            {
                most = middle;
            }
            else
            {
                least = middle + 1;
            }
        }

        link.Pieces = most;
    }

    /// <summary>
    /// Calculates the success rate with the pieces which are taken, before it's limited.
    /// </summary>
    private int CalculateRate(IEnumerable<CraftingRequiredItemLink> links)
    {
        int rate = this._settings.SuccessPercent;
        int addedRateByFixedPercentage = 0;
        long totalCraftingPrice = 0;
        foreach (var link in links)
        {
            var requiredItem = link.ItemRequirement;
            var addedPercentage = requiredItem.AddPercentage * ((link.Pieces ?? 0) - requiredItem.MinimumAmount);
            if (this._settings.NpcPriceDivisor > 0)
            {
                // An item which adds a fixed percentage per piece, like the Talisman of Luck, adds it on top
                // of the rate which is based on the price of the other items.
                if (requiredItem.AddPercentage > 0)
                {
                    addedRateByFixedPercentage += addedPercentage;
                }
                else
                {
                    totalCraftingPrice += link.GetTakenPieces().Sum(this.ReferencePriceOf);
                }

                continue;
            }

            rate += addedPercentage;
            if (requiredItem.NpcPriceDivisor > 0)
            {
                rate += (int)Math.Min(byte.MaxValue, link.GetTakenPieces().Sum(taken => PriceOf(taken, this._priceCalculator.CalculateFinalBuyingPrice))
                    / requiredItem.NpcPriceDivisor);
            }

            foreach (var item in link.Items)
            {
                if (item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck))
                {
                    rate += this._settings.SuccessPercentageAdditionForLuck;
                }

                rate += this.GetItemKindAddition(item);

                if (item.SocketCount > 0)
                {
                    rate += this._settings.SuccessPercentageAdditionForSocketItem;
                }
            }
        }

        if (totalCraftingPrice > 0)
        {
            // An expensive item (e.g. an excellent weapon with options) can be worth much more than the highest rate.
            rate = (int)Math.Min(byte.MaxValue, totalCraftingPrice / this._settings.NpcPriceDivisor);
        }

        return rate + addedRateByFixedPercentage;
    }

    /// <summary>
    /// Gets the addition to the success rate for an excellent, ancient or guardian (level 380) item.
    /// A deduction is taken once, the biggest one: the client shows the same rate for an item with one of these
    /// options and for an item with several.
    /// </summary>
    private int GetItemKindAddition(Item item)
    {
        ReadOnlySpan<int> additions =
        [
            item.IsExcellent() ? this._settings.SuccessPercentageAdditionForExcellentItem : 0,
            item.IsAncient() ? this._settings.SuccessPercentageAdditionForAncientItem : 0,
            item.IsGuardian() ? this._settings.SuccessPercentageAdditionForGuardianItem : 0,
        ];

        var bonus = 0;
        var deduction = 0;
        foreach (var addition in additions)
        {
            bonus += Math.Max(addition, 0);
            deduction = Math.Min(deduction, addition);
        }

        return bonus + deduction;
    }

    /// <inheritdoc />
    protected override IEnumerable<ItemDefinition> GetResultDefinitions(IList<CraftingRequiredItemLink> requiredItems)
    {
        var created = this._settings.ResultItems
            .Where(IsResultItemSelectable)
            .Select(result => result.ItemDefinition)
            .OfType<ItemDefinition>()
            .OrderByDescending(definition => definition.Width * definition.Height)
            .ToList();
        if (this._settings.ResultItemSelect != ResultItemSelection.All)
        {
            created = created.Take(1).ToList();
        }

        var count = this._settings.MultipleAllowed
            ? requiredItems.FirstOrDefault(link => link.ItemRequirement.Reference > 0)?.Items.Count() ?? 1
            : 1;
        return base.GetResultDefinitions(requiredItems).Concat(created.SelectMany(definition => Enumerable.Repeat(definition, count)));
    }

    /// <summary>
    /// Determines whether this crafting recipe can produce at least one active result item in the current realm.
    /// </summary>
    /// <param name="player">The player performing the crafting.</param>
    /// <returns><c>true</c> if active result items exist or no fixed result items are configured; otherwise, <c>false</c>.</returns>
    protected virtual bool HasActiveResultItems(Player player)
    {
        if (this._settings.ResultItems.Count == 0)
        {
            return true;
        }

        return this._settings.ResultItemSelect == ResultItemSelection.All
            ? this._settings.ResultItems.All(IsResultItemSelectable)
            : this._settings.ResultItems.Any(IsResultItemSelectable);
    }

    /// <inheritdoc />
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems)
    {
        return this._settings.Money + (this._settings.MoneyPerFinalSuccessPercentage * successRate);
    }

    /// <summary>
    /// Determines whether the actual item matches with the required item definition.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="requiredItem">The required item.</param>
    /// <returns><c>true</c>, if the actual item matches with the required item definition.</returns>
    protected virtual bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requiredItem)
    {
        item.ThrowNotInitializedProperty(item.Definition is null, nameof(item.Definition));

        return (!requiredItem.PossibleItems.Any() || requiredItem.PossibleItems.Contains(item.Definition))
               && item.Level >= requiredItem.MinimumItemLevel
               && item.Level <= requiredItem.MaximumItemLevel
               && requiredItem.RequiredItemOptions.All(r => item.ItemOptions.Any(o => o.ItemOption!.OptionType == r))
               && (!this.RaisesLevelOf(requiredItem) || HasUpgradableLevel(item.Definition));
    }

    protected override ValueTask<CraftingResult?> CheckPreconditionsAsync(Player player)
    {
        if (PlugIns.ClassicRules.Active
            && this.CraftingNumber is 22 or 23 or 49 or 50
            && !Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicAllowPlus15Items))
        {
            return ValueTask.FromResult<CraftingResult?>(CraftingResult.IncorrectMixItems);
        }

        return base.CheckPreconditionsAsync(player);
    }

    /// <inheritdoc />
    protected override async ValueTask<List<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var activeResults = this._settings.ResultItems.Where(IsResultItemSelectable).ToList();
        var resultItems = this._settings.ResultItemSelect == ResultItemSelection.All
            ? (IEnumerable<ItemCraftingResultItem>)activeResults
            : activeResults.SelectRandom().GetAsEnumerable();

        var resultList = new List<Item>();
        foreach (var craftingResultItem in resultItems)
        {
            if (craftingResultItem is null)
            {
                continue;
            }

            if (craftingResultItem.Reference > 0
                && requiredItems.FirstOrDefault(i => i.ItemRequirement.Reference == craftingResultItem.Reference) is { } referencedItem)
            {
                foreach (var item in referencedItem.Items)
                {
                    var previousMaxDurability = item.GetMaximumDurabilityOfOnePiece();
                    item.Level += craftingResultItem.AddLevel;
                    item.Durability = item.GetMaximumDurabilityOfOnePiece() * item.Durability / previousMaxDurability;
                    resultList.Add(item);
                }

                continue;
            }

            if (craftingResultItem.ItemDefinition is null || !craftingResultItem.ItemDefinition.IsActive)
            {
                // Should never happen
                player.Logger.LogWarning($"CraftingResultItem has no {nameof(ItemCraftingResultItem.Reference)} or an inactive {nameof(ItemCraftingResultItem.ItemDefinition)}. It's ignored.");
                continue;
            }

            resultList.AddRange(await this.CreateResultItemsAsync(player, requiredItems, craftingResultItem, successRate).ConfigureAwait(false));
        }

        return resultList;
    }

    private static bool IsResultItemSelectable(ItemCraftingResultItem result) =>
        result.Reference > 0 || result.ItemDefinition is { IsActive: true };

    /// <summary>
    /// Randomly adds an excellent option to the <paramref name="resultItem"/>, by the
    /// <see cref="SimpleCraftingSettings.ResultItemExcellentOptionChance"/> of the crafting.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    /// <param name="player">The player.</param>
    protected virtual void AddRandomExcellentOptions(Item resultItem, Player player)
    {
        this.AddRandomExcellentOptions(resultItem, player, this._settings.ResultItemExcellentOptionChance);
    }

    /// <summary>
    /// Randomly adds an excellent option to the <paramref name="resultItem"/>, by the <paramref name="excellentOptionChance"/>.
    /// When the crafting has a <see cref="SimpleCraftingSettings.ResultItemSocketCountTable"/>, its socket result items
    /// get sockets instead, and like dropped socket items they can't be excellent.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    /// <param name="player">The player.</param>
    /// <param name="excellentOptionChance">The chance of excellent options, in percent.</param>
    protected virtual void AddRandomExcellentOptions(Item resultItem, Player player, byte excellentOptionChance)
    {
        if (excellentOptionChance > 0
            && (!this.GetsSockets(resultItem) || SeasonRules.S6S9QuirksEvaluator.IsCurrentToggleActive(static c => c.AllowExcellentPlusSocket))
            && resultItem.Definition!.PossibleItemOptions.FirstOrDefault(o =>
                    o.PossibleOptions.Any(p => p.OptionType == ItemOptionTypes.Excellent || p.OptionType == ItemOptionTypes.Wing))
                is { } optionDefinition)
        {
            if (this._settings.ResultItemExcellentOptionCountTable is { } countTable)
            {
                this.AddExcellentOptionsByTable(resultItem, player, optionDefinition, countTable, excellentOptionChance);
                return;
            }

            // The crafting may allow fewer options than the option definition, e.g. one for the Golden Cherry
            // Blossom mix; 0 means no limit of its own.
            var maximumOptions = this._settings.ResultItemMaxExcOptionCount > 0
                ? Math.Min(optionDefinition.MaximumOptionsPerItem, this._settings.ResultItemMaxExcOptionCount)
                : optionDefinition.MaximumOptionsPerItem;
            for (int j = 0;
                j < maximumOptions && Rand.NextRandomBool(excellentOptionChance);
                j++)
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.ItemOption = optionDefinition.PossibleOptions
                    .Except(resultItem.ItemOptions.Select(io => io.ItemOption)).SelectRandom();
                resultItem.ItemOptions.Add(link);
                if (resultItem.Definition.Skill != null)
                {
                    // Excellent items always have skill.
                    resultItem.HasSkill = true;
                }
            }
        }
    }

    /// <summary>
    /// Selects the number of sockets of a socket <paramref name="resultItem"/> by the
    /// <see cref="SimpleCraftingSettings.ResultItemSocketCountTable"/>, or uniformly between 1 and its maximum sockets
    /// if the table has no selectable value. Without a table, result items get no sockets.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    protected virtual void AddRandomSockets(Item resultItem)
    {
        if (!this.GetsSockets(resultItem))
        {
            return;
        }

        var maximumSockets = resultItem.Definition!.MaximumSockets;
        resultItem.SocketCount = this._settings.ResultItemSocketCountTable!.SelectRandomValue(Rand.GetRandomizer(), 1, maximumSockets)
                                 ?? Rand.NextInt(1, maximumSockets + 1);
    }

    /// <summary>
    /// Randomly adds item option to the <paramref name="resultItem"/>.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    /// <param name="player">The player.</param>
    /// <param name="successRate">The crafting combination success rate.</param>
    protected virtual void AddRandomItemOption(Item resultItem, Player player, byte successRate)
    {
    }

    /// <summary>
    /// Randomly adds luck option to the <paramref name="resultItem"/>.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    /// <param name="player">The player.</param>
    /// <param name="successRate">The crafting combination success rate.</param>
    protected virtual void AddRandomLuckOption(Item resultItem, Player player, byte successRate)
    {
        if (this._settings.ResultItemLuckOptionChance > 0 && Rand.NextRandomBool(this._settings.ResultItemLuckOptionChance)
            && resultItem.Definition!.PossibleItemOptions.FirstOrDefault(o =>
                    o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Luck))
                is { } luck)
        {
            var luckOption = player.PersistenceContext.CreateNew<ItemOptionLink>();
            luckOption.ItemOption = luck.PossibleOptions.First();
            resultItem.ItemOptions.Add(luckOption);
        }
    }

    /// <summary>
    /// Randomly adds skill to the <paramref name="resultItem"/>.
    /// </summary>
    /// <param name="resultItem">The result item.</param>
    /// <param name="successRate">The crafting combination success rate.</param>
    protected virtual void AddRandomSkill(Item resultItem, byte successRate)
    {
        if (this._settings.ResultItemSkillChance > 0 && Rand.NextRandomBool(this._settings.ResultItemSkillChance)
            && !resultItem.HasSkill
            && resultItem.Definition!.Skill is { })
        {
            resultItem.HasSkill = true;
        }
    }

    private bool GetsSockets(Item resultItem)
    {
        return this._settings.ResultItemSocketCountTable is not null && resultItem.Definition is { MaximumSockets: > 0 };
    }

    /// <summary>
    /// Adds excellent options to the <paramref name="resultItem"/>, if it gets them by the <paramref name="excellentOptionChance"/>,
    /// as many as selected from the <paramref name="countTable"/>, up to the number of options of the definition.
    /// </summary>
    private void AddExcellentOptionsByTable(Item resultItem, Player player, ItemOptionDefinition optionDefinition, WeightedValueTable countTable, byte excellentOptionChance)
    {
        if (!Rand.NextRandomBool(excellentOptionChance))
        {
            return;
        }

        var optionCount = countTable.SelectRandomValue(Rand.GetRandomizer(), 1, optionDefinition.PossibleOptions.Count) ?? 1;
        for (int j = 0; j < optionCount; j++)
        {
            var remainingOptions = optionDefinition.PossibleOptions.Except(resultItem.ItemOptions.Select(io => io.ItemOption)).ToList();
            if (remainingOptions.Count == 0)
            {
                break;
            }

            var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = remainingOptions.SelectRandom();
            resultItem.ItemOptions.Add(link);
        }

        if (resultItem.Definition!.Skill != null)
        {
            // Excellent items always have skill.
            resultItem.HasSkill = true;
        }
    }

    /// <summary>
    /// Selects the level of a result item.
    /// </summary>
    private byte SelectResultLevel(ItemCraftingResultItem craftingResultItem)
    {
        if (this._settings.ResultItemLevelTable is null
            && craftingResultItem.ItemDefinition is { } definition
            && definition.Group == ItemConstants.Fruits.Group
            && definition.Number == ItemConstants.Fruits.Number)
        {
            // The level of a fruit is its kind. Own fruit craftings of hosts were made when the level range was ignored
            // for fruits, so without a table they keep giving every kind.
            return (byte)Enumerable.Range(0, DefaultFruitLevelWeights.Length).SelectWeightedRandom(DefaultFruitLevelWeights);
        }

        return (byte)(this._settings.ResultItemLevelTable?.SelectRandomValue(Rand.GetRandomizer(), craftingResultItem.RandomMinimumLevel, craftingResultItem.RandomMaximumLevel)
            ?? Rand.NextInt(craftingResultItem.RandomMinimumLevel, craftingResultItem.RandomMaximumLevel + 1));
    }

    private async ValueTask<List<Item>> CreateResultItemsAsync(Player player, IList<CraftingRequiredItemLink> referencedItems, ItemCraftingResultItem craftingResultItem, byte successRate)
    {
        int resultItemCount = this._settings.MultipleAllowed
            ? referencedItems.FirstOrDefault(r => r.ItemRequirement.Reference > 0)?.Items.Count() ?? 1
            : 1;

        var resultList = new List<Item>(resultItemCount);
        for (int i = 0; i < resultItemCount; i++)
        {
            // Create new Item
            var resultItem = player.PersistenceContext.CreateNew<Item>();
            resultItem.Definition = craftingResultItem.ItemDefinition ?? throw Error.NotInitializedProperty(craftingResultItem, nameof(craftingResultItem.ItemDefinition));
            resultItem.Level = this.SelectResultLevel(craftingResultItem);

            this.AddRandomLuckOption(resultItem, player, successRate);
            this.AddRandomItemOption(resultItem, player, successRate);
            this.AddRandomSkill(resultItem, successRate);
            if (craftingResultItem.ExcellentOptionChance is { } excellentOptionChance)
            {
                this.AddRandomExcellentOptions(resultItem, player, excellentOptionChance);
            }
            else
            {
                this.AddRandomExcellentOptions(resultItem, player);
            }

            this.AddRandomSockets(resultItem);

            resultItem.Durability = craftingResultItem.Durability ?? resultItem.GetMaximumDurabilityOfOnePiece();

            await player.TemporaryStorage!.AddItemAsync(resultItem).ConfigureAwait(false);
            resultList.Add(resultItem);
        }

        return resultList;
    }
}