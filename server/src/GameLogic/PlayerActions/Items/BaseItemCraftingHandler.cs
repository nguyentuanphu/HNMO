// <copyright file="BaseItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// An abstract item crafting handler which can be overwritten to handle specific crafting requirements.
/// </summary>
public abstract class BaseItemCraftingHandler : IItemCraftingHandler
{
    /// <summary>
    /// The most stacks of which something may be left after a mix, so that the result always finds its place next to them.
    /// </summary>
    private const int MaximumRemainingStacks = 8;

    private readonly CastleSiegeTaxProvider _castleSiegeTaxProvider = new();

    /// <summary>Gets or sets a per-async-flow test override for Lucky Mix evaluation.</summary>
    internal static System.Threading.AsyncLocal<Func<(string SeasonKey, HNMO.Integrity.EffectiveFeaturePolicyState Policy, FunMode.FunLuckyModeConfig Config, FunMode.FunLuckyModeService Service, int Roll)>?> LuckyMixContextOverride { get; } = new();

    /// <summary>Gets the recipe number (<c>ItemCrafting.Number</c>) bound to this handler.</summary>
    public short? CraftingNumber { get; internal set; }

    /// <inheritdoc/>
    public async ValueTask<(CraftingResult Result, Item? Item)> DoMixAsync(Player player, byte socketSlot)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (player.TemporaryStorage is null)
        {
            return (CraftingResult.Failed, null);
        }

        if (await this.CheckPreconditionsAsync(player).ConfigureAwait(false) is { } preconditionError)
        {
            return (preconditionError, null);
        }

        var (error, items, successRate, price) = this.GetRequiredItemsAndPrice(player);
        if (error is not null)
        {
            return (error.Value, null);
        }

        if (this.ValidateMix(items, player, socketSlot) is { } validationError)
        {
            return (validationError, null);
        }

        if (GetRemainingStacks(items) is { Count: > 0 } remainingStacks && !this.HasPlaceForAll(player, items, remainingStacks.Count))
        {
            // The clients show nothing for this result, so the player gets the reason as a message.
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MixNeedsFreePlaces)).ConfigureAwait(false);
            return (CraftingResult.TooManyItems, null);
        }

        var (reservationError, release) = await this.ReserveAsync(player).ConfigureAwait(false);
        if (reservationError is not null)
        {
            return (reservationError.Value, null);
        }

        var isSuccess = false;
        try
        {
            var result = await this.PayAndMixAsync(player, items, socketSlot, successRate, price).ConfigureAwait(false);
            isSuccess = result.Result == CraftingResult.Success;
            return result;
        }
        finally
        {
            if (!isSuccess && release is not null)
            {
                await ReleaseAsync(player, release).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public abstract CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems);

    /// <summary>
    /// Gets the required items, the success rate including the <see cref="Stats.CraftingBonusPercentage"/>
    /// of the player, and the price of this crafting, without changing anything.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>
    /// The error, if the required items couldn't be get; Otherwise, <c>null</c> with the required items,
    /// the success rate including the crafting bonus of the player and the price without taxes.
    /// </returns>
    public (CraftingResult? Error, IList<CraftingRequiredItemLink> Items, byte SuccessRate, int Price) GetRequiredItemsAndPrice(Player player)
    {
        if (this.TryGetRequiredItems(player, out var items, out var successRate) is { } error)
        {
            return (error, items, successRate, 0);
        }

        // The price is based on the success rate of the items, so a bonus doesn't make the crafting more expensive.
        var price = this.GetPrice(successRate, items);
        var rate = ApplyCraftingBonus(successRate, player.Attributes?[Stats.CraftingBonusPercentage] ?? 0);

        // Before the rates of the host, so that a rate which the host has set for a recipe stays exactly that.
        rate = PlugIns.Difficulty.DifficultyPlugIn.GetUpgradeRate(player.GameContext, this.CraftingNumber, rate);
        return (null, items, PlugIns.GameplayRules.ChaosRatesPlugIn.AdjustSuccessRate(player, this.CraftingNumber, rate), price);
    }

    /// <inheritdoc/>
    public virtual (byte SuccessRate, int Price)? GetPreview(Player player)
    {
        return this.GetRequiredItemsAndPrice(player) is (null, var items, var successRate, var price) ? (this.GetShownSuccessRate(items, successRate), price) : null;
    }

    /// <summary>
    /// Gets the success rate which the clients show. It only differs from the rate of the crafting itself, when the
    /// crafting always happens and each item then has a chance of its own.
    /// </summary>
    /// <param name="items">The required items.</param>
    /// <param name="successRate">The success rate of the crafting.</param>
    /// <returns>The success rate to show.</returns>
    public virtual byte GetShownSuccessRate(IList<CraftingRequiredItemLink> items, byte successRate) => successRate;

    /// <summary>
    /// Applies the <see cref="Stats.CraftingBonusPercentage"/> of the player to the success rate of a crafting.
    /// </summary>
    /// <remarks>
    /// A success rate of 0 or 100 percent is kept, because such craftings either can't fail or
    /// can't succeed by design. Otherwise, the result stays between 1 and 100 percent.
    /// </remarks>
    /// <param name="successRate">The success rate, which is defined by the required items.</param>
    /// <param name="bonusPercentage">The bonus in percentage points.</param>
    /// <returns>The resulting success rate.</returns>
    internal static byte ApplyCraftingBonus(byte successRate, float bonusPercentage)
    {
        var bonus = (int)bonusPercentage;
        if (successRate is 0 or >= 100 || bonus == 0)
        {
            return successRate;
        }

        return (byte)Math.Clamp(successRate + bonus, 1, 100);
    }

    /// <summary>
    /// Takes as many of the items as it needs for the pieces.
    /// </summary>
    /// <param name="items">The items, which may be stacks.</param>
    /// <param name="pieces">The needed pieces.</param>
    /// <returns>The first items which have the pieces together; all, if there are too few.</returns>
    protected static List<Item> TakeItemsWithPieces(IEnumerable<Item> items, int pieces)
    {
        var result = new List<Item>();
        foreach (var item in items)
        {
            if (pieces <= 0)
            {
                break;
            }

            result.Add(item);
            pieces -= ItemCosts.PiecesOf(item);
        }

        return result;
    }

    /// <summary>
    /// Gets the definitions of the items which are in the machine after a successful mix, apart from the remaining stacks.
    /// </summary>
    /// <param name="requiredItems">The required items.</param>
    /// <returns>The definitions.</returns>
    protected virtual IEnumerable<ItemDefinition> GetResultDefinitions(IList<CraftingRequiredItemLink> requiredItems) =>
        requiredItems
            .Where(link => !IsUsedUp(link.ItemRequirement.SuccessResult))
            .SelectMany(link => link.Items)
            .Select(item => item.Definition)
            .OfType<ItemDefinition>();

    /// <summary>
    /// Checks the preconditions of the crafting which don't depend on the items, before the price is paid,
    /// e.g. whether the player is allowed to use it at all.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The error, if the player can't do the crafting; otherwise, <c>null</c>.</returns>
    protected virtual ValueTask<CraftingResult?> CheckPreconditionsAsync(Player player)
    {
        return ValueTask.FromResult<CraftingResult?>(null);
    }

    /// <summary>
    /// Reserves what the crafting needs besides its items and its price, e.g. one of a limited number of craftings. It's
    /// called after all checks, directly before the price is paid.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>
    /// The error, if the reservation isn't possible; otherwise, <c>null</c> and the function which takes the reservation
    /// back. It's called when the crafting doesn't succeed.
    /// </returns>
    protected virtual ValueTask<(CraftingResult? Error, Func<ValueTask>? Release)> ReserveAsync(Player player)
    {
        return ValueTask.FromResult<(CraftingResult? Error, Func<ValueTask>? Release)>((null, null));
    }

    /// <summary>
    /// Gets the price based on the success rate and the required items.
    /// </summary>
    /// <param name="successRate">The success rate.</param>
    /// <param name="requiredItems">The required items.</param>
    /// <returns>The calculated price of the crafting.</returns>
    protected abstract int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems);

    /// <summary>
    /// Validates mix parameters (such as <paramref name="socketSlot"/>) before Zen is charged or ingredients are consumed.
    /// </summary>
    /// <param name="requiredItems">The required items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The slot of the socket.</param>
    /// <returns>An error <see cref="CraftingResult"/> if invalid; otherwise <c>null</c>.</returns>
    protected virtual CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot) => null;

    /// <summary>
    /// Creates the result items or modifies referenced required items as a result.
    /// </summary>
    /// <param name="requiredItems">The required items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The slot of the socket.</param>
    /// <param name="successRate">The success rate of the combination.</param>
    /// <returns>The created or modified items.</returns>
    protected abstract ValueTask<List<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate);

    private static async ValueTask ReleaseAsync(Player player, Func<ValueTask> release)
    {
        try
        {
            await release().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Couldn't take back the reservation of a crafting which didn't succeed.");
        }
    }

    private async ValueTask<(CraftingResult Result, Item? Item)> PayAndMixAsync(Player player, IList<CraftingRequiredItemLink> items, byte socketSlot, byte successRate, int price)
    {
        player.Logger.LogInformation("Crafting success chance: {successRate} %", successRate);

        if (!await this._castleSiegeTaxProvider.TryPayChaosCostAsync(player, price).ConfigureAwait(false))
        {
            return (CraftingResult.NotEnoughMoney, null);
        }

        await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);

        // From here on, the items change. Reset the backup inventory, so that the old items aren't restored when the client
        // suddenly disconnects or something fails. The items which are in the temporary storage then, e.g. the created ones,
        // are returned by the restore mechanism for the temporary storage.
        player.BackupInventory = null;

        var success = Rand.NextRandomBool(successRate);
        if (success)
        {
            player.Logger.LogInformation("Crafting succeeded with success chance: {successRate} %", successRate);
            if (await this.DoTheMixAsync(items, player, socketSlot, successRate).ConfigureAwait(false) is { } item)
            {
                player.Logger.LogInformation("Crafted item: {item}", item);
                ItemTrail.PublicItemTrailWriter.RecordEvent(player, item, "craft", this.GetType().Name);

                var luckyOverride = LuckyMixContextOverride.Value?.Invoke();
                var seasonKey = luckyOverride?.SeasonKey ?? HNMO.Interfaces.HnmoSeasonInstance.Current;
                var funCfg = luckyOverride?.Config ?? LiveReload.QuirksAndFunSettingsStore.Load().FunLucky;
                var policy = luckyOverride?.Policy ?? DeveloperHub.EvaluateFeaturePolicy();
                var luckyService = luckyOverride?.Service ?? FunMode.FunLuckyModeService.Default;
                if (FunMode.FunLuckyModeService.IsEnabled(seasonKey, policy, funCfg))
                {
                    var luckyRoll = luckyOverride?.Roll ?? Rand.NextInt(0, 100);
                    var luckyResult = luckyService.TryRollLuckyDouble(
                        seasonKey,
                        policy,
                        funCfg,
                        FunMode.LuckyDoubleTrigger.ChaosMixSuccess,
                        item,
                        luckyRoll,
                        FunMode.FunLuckyModeService.ResolveAccountCapKey(player));
                    if (luckyResult.Triggered && luckyResult.ClonedItem is { } bonusItem)
                    {
                        player.PendingLuckyMixBonusItems.Enqueue(bonusItem);
                    }
                }

                return (CraftingResult.Success, item);
            }

            player.Logger.LogInformation("Crafting handler failed to mix the items.");
            return (CraftingResult.Failed, null);
        }

        player.Logger.LogInformation("Crafting failed with success chance: {successRate} %", successRate);
        var strictClassicChaos = PlugIns.ClassicRules.Active
            && Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicStrictChaosMachineRates);
        var referencedItemsProtected = !strictClassicChaos
            && items.Any(link => link.ItemRequirement.FailResult == MixResult.DisappearAndProtectReferencedItems && link.Items.Any());
        foreach (var i in items)
        {
            await this.RequiredItemChangeAsync(player, i, false, referencedItemsProtected).ConfigureAwait(false);
        }

        return (CraftingResult.Failed, null);
    }

    /// <summary>
    /// Performs the crafting with the specified items.
    /// </summary>
    /// <param name="requiredItems">The required items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The slot of the socket.</param>
    /// <param name="successRate">The success rate of the combination.</param>
    /// <returns>
    /// The created or modified item. If there are multiple, only the last one is returned.
    /// </returns>
    private async ValueTask<Item?> DoTheMixAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        // Read before the ingredients are destroyed: any bound ingredient makes every result bound.
        var boundSource = BoundItemInheritance.FindBound(requiredItems.SelectMany(link => link.GetTakenPieces()).Where(taken => taken.Pieces > 0).Select(taken => taken.Item));
        var remainingStacks = GetRemainingStacks(requiredItems);
        foreach (var requiredItemLink in requiredItems)
        {
            await this.RequiredItemChangeAsync(player, requiredItemLink, true, false).ConfigureAwait(false);
        }

        // What is left of the stacks makes room for the result first, which can be big.
        foreach (var stack in remainingStacks)
        {
            await player.TemporaryStorage!.RemoveItemAsync(stack).ConfigureAwait(false);
        }

        List<Item> resultItems;
        try
        {
            resultItems = await this.CreateOrModifyResultItemsAsync(requiredItems, player, socketSlot, successRate).ConfigureAwait(false);
        }
        finally
        {
            foreach (var stack in remainingStacks)
            {
                if (await player.TemporaryStorage!.AddItemAsync(stack.ItemSlot, stack).ConfigureAwait(false)
                    || await player.TemporaryStorage.AddItemAsync(stack).ConfigureAwait(false))
                {
                    continue;
                }

                if (player.Inventory is not null && await player.Inventory.AddItemAsync(stack).ConfigureAwait(false))
                {
                    await player.InvokeViewPlugInAsync<Views.Inventory.IItemAppearPlugIn>(p => p.ItemAppearAsync(stack)).ConfigureAwait(false);
                    continue;
                }

                player.Logger.LogError("No place for the rest of the stack {0} after the mix.", stack);
            }
        }

        BoundItemInheritance.BindResults(boundSource, resultItems, "ChaosMix");
        return resultItems.LastOrDefault();
    }

    /// <summary>
    /// Gets the stacks of which a successful mix takes only some pieces, or none.
    /// </summary>
    private static List<Item> GetRemainingStacks(IEnumerable<CraftingRequiredItemLink> requiredItems) =>
        requiredItems
            .Where(link => IsUsedUp(link.ItemRequirement.SuccessResult))
            .SelectMany(link => link.GetTakenPieces())
            .Where(taken => taken.Pieces < ItemCosts.PiecesOf(taken.Item))
            .Select(taken => taken.Item)
            .ToList();

    /// <summary>
    /// Determines whether the results and the remaining stacks have a place together, in the machine and in the inventory.
    /// Otherwise, the player couldn't take all of them back, and something would be lost when the player leaves.
    /// </summary>
    private bool HasPlaceForAll(Player player, IList<CraftingRequiredItemLink> requiredItems, int remainingStacks)
    {
        var results = this.GetResultDefinitions(requiredItems).ToList();
        var places = remainingStacks + Math.Max(1, results.Sum(definition => definition.Width * definition.Height));
        if (remainingStacks > MaximumRemainingStacks || places > InventoryConstants.TemporaryStorageSize)
        {
            return false;
        }

        if (player.Inventory is not { } inventory)
        {
            return true;
        }

        var biggest = results.MaxBy(definition => definition.Width * definition.Height);
        return inventory.FreeSlots.Take(places).Count() == places
               && (biggest is null || inventory.CheckInvSpace(new TemporaryItem { Definition = biggest }) is not null);
    }

    private static bool IsUsedUp(MixResult result) => result is MixResult.Disappear or MixResult.DisappearAndProtectReferencedItems;

    /// <summary>
    /// Changes the <see cref="CraftingRequiredItemLink.Items"/> depending on the success.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="itemLink">The item link.</param>
    /// <param name="success"><c>true</c>, if the crafting was successful; Otherwise, <c>false</c>.</param>
    /// <param name="referencedItemsProtected">
    /// <c>true</c>, if an item with <see cref="MixResult.DisappearAndProtectReferencedItems"/> protects the referenced items,
    /// so that they stay as is.
    /// </param>
    private async ValueTask RequiredItemChangeAsync(Player player, CraftingRequiredItemLink itemLink, bool success, bool referencedItemsProtected)
    {
        var mixResult = success ? itemLink.ItemRequirement.SuccessResult : itemLink.ItemRequirement.FailResult;
        if (referencedItemsProtected && itemLink.ItemRequirement.Reference > 0)
        {
            mixResult = MixResult.StaysAsIs;
        }

        switch (mixResult)
        {
            case MixResult.Disappear:
            case MixResult.DisappearAndProtectReferencedItems:
                var point = player.GameContext.PlugInManager.GetPlugInPoint<IItemDestroyedPlugIn>();
                foreach (var (item, pieces) in itemLink.GetTakenPieces())
                {
                    if (pieces < ItemCosts.PiecesOf(item))
                    {
                        player.Logger.LogDebug("{0} pieces are taken from item {1}.", pieces, item);
                        item.Durability -= pieces;
                        continue;
                    }

                    player.Logger.LogDebug("Item {0} is getting destroyed.", item);
                    await player.TemporaryStorage!.RemoveItemAsync(item).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                    point?.ItemDestroyed(item);
                }

                break;
            case MixResult.ChaosWeaponAndFirstWingsDowngradedRandom:
                foreach (var item in itemLink.Items)
                {
                    var previousLevel = item.Level;
                    var hadSkill = item.HasSkill;
                    var optionLowered = false;
                    var previousMaxDurability = item.GetMaximumDurabilityOfOnePiece();

                    item.Level = (byte)Rand.NextInt(0, previousLevel);
                    if (item.HasSkill && !item.IsExcellent() && Rand.NextRandomBool())
                    {
                        item.HasSkill = false;
                    }

                    if (item.ItemOptions.FirstOrDefault(o => o.ItemOption?.OptionType == ItemOptionTypes.Option) is { } optionLink && Rand.NextRandomBool())
                    {
                        optionLowered = true;
                        if (optionLink.Level > 1)
                        {
                            optionLink.Level--;
                        }
                        else
                        {
                            await RemoveOptionAsync(player, item, optionLink).ConfigureAwait(false);
                        }
                    }

                    item.Durability = item.GetMaximumDurabilityOfOnePiece() * item.Durability / previousMaxDurability;
                    player.Logger.LogDebug(
                        "Item {0} was downgraded from level {1} to {2}. Skill removed: {3}. Item option lowered by 1 level: {4}.",
                        item,
                        previousLevel,
                        item.Level,
                        hadSkill && !item.HasSkill,
                        optionLowered);
                }

                break;
            case MixResult.ThirdWingsDowngradedRandom:
                foreach (var item in itemLink.Items)
                {
                    var previousLevel = item.Level;
                    item.Level -= (byte)(Rand.NextRandomBool() ? 2 : 3);
                    if (item.ItemOptions.FirstOrDefault(o => o.ItemOption?.OptionType == ItemOptionTypes.Option) is { } optionLink)
                    {
                        await RemoveOptionAsync(player, item, optionLink).ConfigureAwait(false);
                    }

                    item.Durability = item.GetMaximumDurabilityOfOnePiece();
                    player.Logger.LogDebug("Item {0} was downgraded from level {1} to {2}. Item option was removed.", item, previousLevel, item.Level);
                }

                break;
            case MixResult.LevelLowered:
                foreach (var item in itemLink.Items.Where(i => i.Level > itemLink.ItemRequirement.LevelAfterFail))
                {
                    var previousLevel = item.Level;
                    var previousMaxDurability = item.GetMaximumDurabilityOfOnePiece();
                    item.Level = itemLink.ItemRequirement.LevelAfterFail;
                    item.Durability = item.GetMaximumDurabilityOfOnePiece() * item.Durability / previousMaxDurability;
                    player.Logger.LogDebug("Item {Item} was lowered from level {PreviousLevel} to {Level}.", item, previousLevel, item.Level);
                }

                break;
            default:
                if (player.Logger.IsEnabled(LogLevel.Debug))
                {
                    itemLink.Items.ForEach(item => player.Logger.LogDebug("Item {0} stays as-is.", item));
                }

                // The item stays as is.
                break;
        }
    }

    /// <summary>
    /// Removes an option from an item and deletes it: without its item, its row would stay in the database forever.
    /// </summary>
    private static async ValueTask RemoveOptionAsync(Player player, Item item, ItemOptionLink optionLink)
    {
        item.ItemOptions.Remove(optionLink);
        await player.PersistenceContext.DeleteAsync(optionLink).ConfigureAwait(false);
    }
}