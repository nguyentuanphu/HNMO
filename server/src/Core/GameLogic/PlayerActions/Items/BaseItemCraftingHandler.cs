// <copyright file="BaseItemCraftingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using Microsoft.Extensions.Logging;

/// <summary>The steps which are the same for all recipes.</summary>
public abstract class BaseItemCraftingHandler : IItemCraftingHandler
{
    private const byte TalismanGroup = 14;
    private const short TalismanOfLuckNumber = 53;
    private const int MaximumTalismanOfLuck = 10;

    /// <summary>Optional requirement contract carrying an exact piece count to consume.</summary>
    protected internal interface IExactConsumeRequirement
    {
        /// <summary>Gets the exact piece count to consume, or <c>null</c> to use default requirement rules.</summary>
        int? ExactConsumeAmount { get; }

        /// <summary>Gets a value indicating whether the original requirement is optional (<c>MinimumAmount == 0</c>).</summary>
        bool IsOptional => false;
    }

    /// <summary>Gets or sets the number of the recipe, by which the host changes its chance.</summary>
    internal byte CraftingNumber { get; set; }

    /// <summary>Applies only the single largest deduction magnitude to <paramref name="baseRate"/> instead of summing all deductions.</summary>
    /// <param name="baseRate">The base rate in percent.</param>
    /// <param name="deductions">Candidate deduction amounts (either positive magnitudes or negative values).</param>
    /// <returns>The adjusted rate clamped to <c>0..100</c>.</returns>
    public static int ApplyMaxDeduction(int baseRate, params IEnumerable<int> deductions)
    {
        var largest = 0;
        foreach (var deduction in deductions)
        {
            var magnitude = Math.Abs(deduction);
            if (magnitude > largest)
            {
                largest = magnitude;
            }
        }

        return Math.Clamp(baseRate - largest, 0, 100);
    }

    /// <summary>Applies all positive additions and only the single largest deduction magnitude to <paramref name="baseRate"/>.</summary>
    /// <param name="baseRate">The base rate in percent.</param>
    /// <param name="adjustments">Signed adjustments (positive values add; negative values compete for the single largest deduction).</param>
    /// <returns>The adjusted rate clamped to <c>0..100</c>.</returns>
    public static int ApplySignedAdjustments(int baseRate, params IEnumerable<int> adjustments)
    {
        var bonus = 0;
        var largestDeduction = 0;
        foreach (var value in adjustments)
        {
            if (value > 0)
            {
                bonus += value;
            }
            else if (value < 0 && -value > largestDeduction)
            {
                largestDeduction = -value;
            }
        }

        return Math.Clamp(baseRate + bonus - largestDeduction, 0, 100);
    }

    /// <summary>Finds the items which the recipe requires.</summary>
    /// <param name="player">The player.</param>
    /// <param name="items">The items.</param>
    /// <param name="successRateByItems">The chance in percent.</param>
    /// <returns>Why the items don't fit; <c>null</c> if they do.</returns>
    public abstract CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems);

    /// <summary>Finds the items which the recipe requires, and the price.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Why the items don't fit, or <c>null</c>, the items, the chance in percent and the price.</returns>
    public (CraftingResult? Error, IList<CraftingRequiredItemLink> Items, byte SuccessRate, int Price) GetRequiredItemsAndPrice(Player player)
        => this.TryGetRequiredItems(player, out var items, out var successRate) is { } error
            ? (error, items, 0, 0)
            : (null, items, successRate, this.GetPrice(successRate, items));

    /// <inheritdoc />
    public async ValueTask<(CraftingResult Result, Item? Item)> DoMixAsync(Player player, byte socketSlot)
    {
        if (player.TemporaryStorage is not { } window)
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        if (window.Items.Any(i => i.ExpiresAtUtc is not null))
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        var (error, items, successRate, price) = this.GetRequiredItemsAndPrice(player);
        if (items.SelectMany(x => x.Items).Any(i => i.ExpiresAtUtc is not null))
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        if ((error ?? this.ValidateMix(items, player, socketSlot)) is { } failure)
        {
            return (failure, null);
        }

        if (PlugIns.RateBalanceTuningPlugIn.IsRecipeStageLocked(player.GameContext, this.CraftingNumber))
        {
            player.ShowMessage(() => player.GetText(
                "This combination is locked in the current season stage.",
                "Công thức ép này đang tạm khóa ở giai đoạn mùa giải hiện tại."));
            return (CraftingResult.IncorrectMixItems, null);
        }

        // Unconfirmed: what the host changes doesn't change the price.
        var adjustedRate = PlugIns.GameplayRules.ChaosRatesPlugIn.AdjustSuccessRate(player, this.CraftingNumber, successRate);
        var effectiveRate = Math.Clamp(player.GameContext.RateTuning.GetEffectiveCraftingRate(player, this.CraftingNumber, adjustedRate), 0, 100);
        if (!await player.GameContext.CastleSiegeTaxes.TryPayChaosCostAsync(player, price).ConfigureAwait(false))
        {
            return (CraftingResult.NotEnoughMoney, null);
        }

        var isBound = items.SelectMany(x => x.Items).Any(player.GameContext.Restrictions.IsBound);
        var isSuccess = player.Random.NextRandomBool(effectiveRate);

        // The new item can depend on the used up ones, and these may lose their options when they are deleted.
        var usedUp = await ChangeItemsAsync(player, window, items, isSuccess).ConfigureAwait(false);
        var results = isSuccess ? await this.CreateOrModifyResultItemsAsync(items, player, socketSlot, successRate).ConfigureAwait(false) : [];
        foreach (var item in results.Except(window.Items).ToList())
        {
            if (await window.AddItemAsync(item).ConfigureAwait(false))
            {
                continue;
            }

            if (player.Inventory is { } inventory && await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                player.Logger.LogWarning("There was no place in the crafting window for the new item {Item}; placed it in the inventory.", item);
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
                player.ShowMessage(() => player.GetText(
                    "Your crafting window was full; the mixed item was placed in your inventory.",
                    "Cửa sổ ghép đồ đã đầy; vật phẩm ghép được chuyển vào túi đồ của bạn."));
                continue;
            }

            if (player.Inventory is Storage pendingBag)
            {
                lock (pendingBag.ItemStorage)
                {
                    item.ItemSlot = StorageLayout.NoSlot;
                    if (!pendingBag.ItemStorage.Items.Contains(item))
                    {
                        pendingBag.ItemStorage.Items.Add(item);
                    }
                }

                player.Logger.LogWarning("There was no place in the crafting window or inventory for the new item {Item}; queued it as pending.", item);
                player.ShowMessage(() => player.GetText(
                    "Your inventory is full; your mixed item is saved and will arrive next time you log in with free space.",
                    "Túi đồ đã đầy; vật phẩm ghép đã được lưu và sẽ về túi khi bạn đăng nhập lại có ô trống."));
                continue;
            }

            player.Logger.LogError("There is no place for the new item {Item}.", item);
        }

        foreach (var item in usedUp)
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }

        if (isBound)
        {
            items.SelectMany(x => x.Items).Except(usedUp).Union(results).ToList().ForEach(player.GameContext.Restrictions.Bind);
        }

        return isSuccess ? (CraftingResult.Success, results.Count > 0 ? results[0] : null) : (CraftingResult.Failed, null);
    }

    /// <summary>Counts pieces.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The pieces of all stacks, and one for each other item.</returns>
    protected internal static int CountPieces(IEnumerable<Item> items) => items.Sum(GetPieces);

    /// <summary>Gets the pieces of one stack.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The pieces; 1 for an item which can't be stacked.</returns>
    protected static int GetPieces(Item item) => item.IsStackable() ? item.Durability() : 1;

    /// <summary>Determines whether an item is a Talisman of Luck.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it is.</returns>
    protected static bool IsTalismanOfLuck(Item item) => item.Definition is { Group: TalismanGroup, Number: TalismanOfLuckNumber };

    /// <summary>Makes a link for talismans, which disappear (capped at 10 pieces).</summary>
    /// <param name="talismans">The talismans.</param>
    /// <returns>The link.</returns>
    protected static CraftingRequiredItemLink LinkTalismans(IEnumerable<Item> talismans)
        => LinkTalismans(talismans, MaximumTalismanOfLuck);

    /// <summary>Makes a link for talismans, consuming at most <paramref name="maxToConsume"/> pieces (capped at 10).</summary>
    /// <param name="talismans">The talismans.</param>
    /// <param name="maxToConsume">Maximum number of talisman pieces to consume.</param>
    /// <returns>The link.</returns>
    protected static CraftingRequiredItemLink LinkTalismans(IEnumerable<Item> talismans, int maxToConsume)
        => new(talismans, new TalismanOfLuckRequiredItem(Math.Clamp(maxToConsume, 0, MaximumTalismanOfLuck)));

    /// <summary>Gets the options of some types which an item can have.</summary>
    /// <param name="item">The item.</param>
    /// <param name="types">The types; without any, all count.</param>
    /// <returns>The options.</returns>
    protected static List<IncreasableItemOption> GetPossibleOptions(Item item, params ItemOptionType[] types)
        => [.. item.Definition!.PossibleItemOptions.SelectMany(x => x.PossibleOptions).Where(x => types.Length == 0 || types.Any(type => type.Id == x.OptionType?.Id))];

    /// <summary>Adds an option to an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="option">The option.</param>
    /// <param name="level">Its level; the lowest one which it has by default, or 0 if it has none.</param>
    /// <returns>The link between them.</returns>
    protected static ItemOptionLink AddOption(Player player, Item item, IncreasableItemOption option, int? level = null)
    {
        var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
        (link.ItemOption, link.Level) = (option, level ?? option.LevelDependentOptions.Select(x => x.Level).DefaultIfEmpty().Min());
        item.ItemOptions.Add(link);
        return link;
    }

    /// <summary>Takes all options of a type off an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="type">The type.</param>
    /// <returns>The task.</returns>
    protected static async ValueTask RemoveOptionsAsync(Player player, Item item, ItemOptionType type)
    {
        foreach (var link in item.ItemOptions.Where(x => x.ItemOption?.OptionType?.Id == type.Id).ToList())
        {
            await RemoveOptionAsync(player, item, link).ConfigureAwait(false);
        }
    }

    /// <summary>Takes an option off an item.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="link">The link between them.</param>
    /// <returns>The task.</returns>
    protected static async ValueTask RemoveOptionAsync(Player player, Item item, ItemOptionLink link)
    {
        item.ItemOptions.Remove(link);
        await player.PersistenceContext.DeleteAsync(link).ConfigureAwait(false);
    }

    /// <summary>Makes a new item, which isn't in the window yet.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of item.</param>
    /// <param name="level">The level.</param>
    /// <param name="durability">The durability; <c>null</c> for the whole one.</param>
    /// <returns>The item.</returns>
    protected static Item CreateItem(Player player, ItemDefinition definition, byte level = 0, byte? durability = null)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        (item.Definition, item.Level) = (definition, level);
        item.Durability = durability ?? player.GameContext.ItemPrices.GetMaximumDurability(item);
        item.EnsureSerial();
        return item;
    }

    /// <summary>Gets the price.</summary>
    /// <param name="successRate">The chance in percent.</param>
    /// <param name="requiredItems">The items.</param>
    /// <returns>The price.</returns>
    protected abstract int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems);

    /// <summary>Makes the results. The used up items aren't in the window any more, but they still have their values.</summary>
    /// <param name="requiredItems">The items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The socket.</param>
    /// <param name="successRate">The chance in percent.</param>
    /// <returns>The new and the changed items. The first one is shown.</returns>
    protected abstract ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate);

    /// <summary>Checks the rest before something is paid.</summary>
    /// <param name="requiredItems">The items.</param>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The socket.</param>
    /// <returns>Why it isn't possible; <c>null</c> if it is.</returns>
    protected virtual CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot) => null;

    /// <summary>Does to the items in the window what the recipe says.</summary>
    /// <returns>The items which are gone. They aren't deleted yet.</returns>
    private static async ValueTask<IReadOnlyList<Item>> ChangeItemsAsync(Player player, IStorage window, IList<CraftingRequiredItemLink> links, bool isSuccess)
    {
        var usedUp = new List<Item>();
        var protectAnyPositiveRef = !isSuccess && links.Any(x =>
            x.ItemRequirement.FailResult == MixResult.DisappearAndProtectReferencedItems
            && x.Items.Any()
            && x.ItemRequirement.Reference == 0);
        var protectedRefs = links
            .Where(x => !isSuccess
                && x.ItemRequirement.FailResult == MixResult.DisappearAndProtectReferencedItems
                && x.Items.Any()
                && x.ItemRequirement.Reference > 0)
            .Select(x => x.ItemRequirement.Reference)
            .ToHashSet();
        foreach (var link in links)
        {
            var result = isSuccess ? link.ItemRequirement.SuccessResult : link.ItemRequirement.FailResult;
            var isItemProtected = result != MixResult.DisappearAndProtectReferencedItems
                && link.ItemRequirement.Reference > 0
                && (protectAnyPositiveRef || protectedRefs.Contains(link.ItemRequirement.Reference));
            if (result == MixResult.StaysAsIs || isItemProtected)
            {
                continue;
            }

            var remainingToConsume = result == MixResult.DisappearAndProtectReferencedItems
                ? 1
                : link.ItemRequirement is IExactConsumeRequirement { ExactConsumeAmount: { } exact }
                    ? exact
                    : link.ItemRequirement is TransientItemCraftingRequiredItem
                        || link.ItemRequirement.MaximumAmount <= 0
                        || link.ItemRequirement.MinimumAmount <= 0
                        ? int.MaxValue
                        : link.ItemRequirement.MinimumAmount;
            var itemList = link.Items.ToList();
            var isOptional = link.ItemRequirement.MinimumAmount == 0
                || link.ItemRequirement is IExactConsumeRequirement { IsOptional: true };
            if (isOptional
                && itemList.Count > 1
                && result is not (MixResult.DisappearAndProtectReferencedItems or MixResult.LevelLowered or MixResult.ChaosWeaponAndFirstWingsDowngradedRandom or MixResult.ThirdWingsDowngradedRandom)
                && remainingToConsume >= itemList.Count)
            {
                var remainingItems = new List<Item>(itemList.Count);
                foreach (var item in itemList)
                {
                    if (item.IsStackable() && GetPieces(item) > 1)
                    {
                        item.Durability -= 1;
                        remainingToConsume -= 1;
                        remainingItems.Add(item);
                    }
                    else if (await window.RemoveItemAsync(item).ConfigureAwait(false))
                    {
                        usedUp.Add(item);
                        remainingToConsume -= GetPieces(item);
                    }
                }

                itemList = remainingItems;
            }

            foreach (var item in itemList)
            {
                if (result == MixResult.LevelLowered)
                {
                    var targetLevel = link.ItemRequirement.LevelAfterFail;
                    if (item.Level > targetLevel)
                    {
                        item.Level = targetLevel;
                        item.Durability = Math.Min(item.Durability, player.GameContext.ItemPrices.GetMaximumDurability(item));
                    }
                }
                else if (result == MixResult.ThirdWingsDowngradedRandom)
                {
                    await DowngradeThirdWingsAsync(player, item).ConfigureAwait(false);
                }
                else if (result == MixResult.ChaosWeaponAndFirstWingsDowngradedRandom)
                {
                    await DowngradeAsync(player, item).ConfigureAwait(false);
                }
                else if (remainingToConsume <= 0)
                {
                    continue;
                }
                else if (item.IsStackable() && GetPieces(item) is var pieces && pieces > remainingToConsume)
                {
                    // Consume only the required pieces from the stack; the leftover stack stays in the window
                    // and remains in items.Except(usedUp) so bound tracking applies to both leftover and output.
                    item.Durability -= remainingToConsume;
                    remainingToConsume = 0;
                }
                else if (await window.RemoveItemAsync(item).ConfigureAwait(false))
                {
                    usedUp.Add(item);
                    if (remainingToConsume != int.MaxValue)
                    {
                        remainingToConsume -= GetPieces(item);
                    }
                }
            }
        }

        return usedUp;
    }

    private static async ValueTask DowngradeThirdWingsAsync(Player player, Item item)
    {
        item.Level = (byte)ItemDowngrade.ApplyThirdWings(item.Level, player.Random);
        await RemoveOptionsAsync(player, item, ItemOptionTypes.Option).ConfigureAwait(false);
        item.Durability = Math.Min(item.Durability, player.GameContext.ItemPrices.GetMaximumDurability(item));
    }

    private static async ValueTask DowngradeAsync(Player player, Item item)
    {
        var hasLuck = item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Luck);
        var isExcellent = item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Excellent);
        var optionLink = item.ItemOptions.FirstOrDefault(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Option.Id);
        var optionLevel = optionLink?.Level ?? 0;
        var left = new ItemDowngrade(item.Level, item.HasSkill, hasLuck, isExcellent, optionLevel).Apply(player.Random);
        (item.Level, item.HasSkill) = ((byte)left.Level, left.HasSkill);
        if (!left.HasLuck)
        {
            await RemoveOptionsAsync(player, item, ItemOptionTypes.Luck).ConfigureAwait(false);
        }

        if (optionLink is not null && left.OptionLevel != optionLevel)
        {
            if (left.OptionLevel <= 0)
            {
                await RemoveOptionsAsync(player, item, ItemOptionTypes.Option).ConfigureAwait(false);
            }
            else
            {
                optionLink.Level = left.OptionLevel;
            }
        }

        // Unconfirmed: a lower level can't hold the old durability.
        item.Durability = Math.Min(item.Durability, player.GameContext.ItemPrices.GetMaximumDurability(item));
    }

    private sealed class TalismanOfLuckRequiredItem(int maxToConsume) : TransientItemCraftingRequiredItem, IExactConsumeRequirement
    {
        public int? ExactConsumeAmount { get; } = maxToConsume;
    }
}
