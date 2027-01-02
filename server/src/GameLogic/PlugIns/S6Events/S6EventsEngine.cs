// <copyright file="S6EventsEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Pure helper logic for Season 6 scheduled LMS slots, stacked token consumption, weighted reward draws, and bag/owed-reward delivery.
/// </summary>
public static class S6EventsEngine
{
    /// <summary>Counts total stacked durability units matching <paramref name="group"/> and <paramref name="number"/> in <paramref name="inventory"/>.</summary>
    /// <param name="inventory">Inventory storage.</param>
    /// <param name="group">Target item group.</param>
    /// <param name="number">Target item number.</param>
    /// <returns>Total available units across all stacks.</returns>
    public static int CountStackedItems(IStorage? inventory, int group, short number)
    {
        if (inventory?.Items is null)
        {
            return 0;
        }

        return inventory.Items
            .Where(i => i.Definition is not null && i.Definition.Group == group && i.Definition.Number == number && i.Durability > 0)
            .Sum(i => Math.Max(0, (int)Math.Ceiling(i.Durability)));
    }

    /// <summary>Counts the units like <see cref="CountStackedItems"/>, but without time-limited items and items which are locked by the account safety or frozen.</summary>
    /// <param name="player">Player whose inventory is counted.</param>
    /// <param name="group">Target item group.</param>
    /// <param name="number">Target item number.</param>
    /// <returns>The units which can be used up.</returns>
    public static int CountUsableStackedItems(Player player, int group, short number) =>
        player.Inventory?.Items
            .Where(i => i.Definition is not null && i.Definition.Group == group && i.Definition.Number == number && i.Durability > 0 && !i.IsTimeLimited() && !ItemCosts.IsLocked(player, i))
            .Sum(i => (int)Math.Ceiling(i.Durability)) ?? 0;

    /// <summary>Resolves the best matching <see cref="S6ExchangeTier"/> (explicit required count if passed, else highest affordable tier).</summary>
    /// <param name="tiers">Configured exchange tiers.</param>
    /// <param name="availableCount">Available stacked tokens.</param>
    /// <param name="requestedCount">Optional explicit tier cost (&lt;= 0 means auto-select highest affordable).</param>
    /// <returns>Matching affordable tier, or <c>null</c>.</returns>
    public static S6ExchangeTier? SelectAffordableTier(
        IReadOnlyCollection<S6ExchangeTier>? tiers,
        int availableCount,
        int requestedCount = 0)
    {
        if (tiers is null || tiers.Count == 0 || availableCount <= 0)
        {
            return null;
        }

        if (requestedCount > 0)
        {
            return tiers.FirstOrDefault(t => t.RequiredCount == requestedCount && availableCount >= t.RequiredCount && t.Rewards.Count > 0);
        }

        return tiers
            .Where(t => t.RequiredCount > 0 && availableCount >= t.RequiredCount && t.Rewards.Count > 0)
            .OrderByDescending(t => t.RequiredCount)
            .FirstOrDefault();
    }

    /// <summary>Picks a reward from <paramref name="rewards"/> proportionally by positive <see cref="S6ExchangeRewardEntry.Weight"/>.</summary>
    /// <param name="rewards">Candidate reward entries.</param>
    /// <param name="randomFraction">Uniform random value in [0, 1).</param>
    /// <returns>Selected reward or <c>null</c> when empty.</returns>
    public static S6ExchangeRewardEntry? PickWeightedReward(
        IReadOnlyList<S6ExchangeRewardEntry>? rewards,
        double randomFraction)
    {
        if (rewards is null || rewards.Count == 0)
        {
            return null;
        }

        var totalWeight = rewards.Sum(r => Math.Max(1, r.Weight));
        var clamped = Math.Clamp(randomFraction, 0.0, 0.999999999);
        var roll = clamped * totalWeight;
        var acc = 0.0;
        foreach (var entry in rewards)
        {
            acc += Math.Max(1, entry.Weight);
            if (roll < acc)
            {
                return entry;
            }
        }

        return rewards[^1];
    }

    /// <summary>Atomically verifies and consumes <paramref name="requiredCount"/> stacked units from <paramref name="player"/> inventory.</summary>
    /// <param name="player">Player whose inventory is modified.</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="requiredCount">Units to consume.</param>
    /// <returns><see langword="true"/> if enough units were present and consumed.</returns>
    public static async ValueTask<bool> TryConsumeStackedItemsAsync(
        Player player,
        int group,
        short number,
        int requiredCount)
        => (await TryConsumeStackedItemsKeepingBoundAsync(player, group, number, requiredCount).ConfigureAwait(false)).Consumed;

    /// <summary>
    /// Counts the units of matching stacks which are not bound (K3), e.g. to know whether an exchange that pays coins
    /// can be paid without bound tokens.
    /// </summary>
    /// <param name="inventory">Inventory storage.</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <returns>The unbound units.</returns>
    public static int CountUnboundStackedItems(IStorage? inventory, int group, short number)
        => inventory?.Items is null
            ? 0
            : inventory.Items
                .Where(i => i.Definition is not null && i.Definition.Group == group && i.Definition.Number == number && i.Durability > 0
                            && !i.IsBoundToOwner())
                .Sum(i => Math.Max(0, (int)Math.Ceiling(i.Durability)));

    /// <summary>Peeks the newest bound tag among the stacks that <see cref="TryConsumeStackedItemsKeepingBoundAsync"/> would take.</summary>
    internal static HNMO.Interfaces.GiftItemTag? PeekBoundTokensToConsume(Player player, int group, short number, int requiredCount)
    {
        if (player.Inventory is not { } inventory || requiredCount <= 0)
        {
            return null;
        }

        var matching = MatchingUsableStacks(inventory, player, group, number);
        var taken = new List<Item>();
        var remaining = requiredCount;
        foreach (var item in matching)
        {
            if (remaining <= 0)
            {
                break;
            }

            var stackUnits = Math.Max(0, (int)Math.Ceiling(item.Durability));
            if (stackUnits <= 0)
            {
                continue;
            }

            taken.Add(item);
            remaining -= Math.Min(stackUnits, remaining);
        }

        return remaining == 0 ? HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(taken) : null;
    }

    private static List<Item> MatchingUsableStacks(IStorage inventory, Player player, int group, short number) =>
        inventory.Items
            .Where(i => i.Definition is not null && i.Definition.Group == group && i.Definition.Number == number && i.Durability > 0 && !i.IsTimeLimited() && !ItemCosts.IsLocked(player, i))
            .OrderBy(i => HNMO.Interfaces.GiftItemRegistry.IsBound(i.Serial))
            .ThenBy(i => i.Durability)
            .ToList();

    /// <summary>
    /// Consumes <paramref name="requiredCount"/> units like <see cref="TryConsumeStackedItemsAsync"/>, unbound stacks
    /// first, and tells which bound tag (K3) went in, so the reward can be bound.
    /// </summary>
    /// <param name="player">Player whose inventory is modified.</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="requiredCount">Units to consume.</param>
    /// <returns>Whether the units were consumed, and the newest bound tag among the stacks taken from.</returns>
    public static async ValueTask<(bool Consumed, HNMO.Interfaces.GiftItemTag? Bound)> TryConsumeStackedItemsKeepingBoundAsync(
        Player player,
        int group,
        short number,
        int requiredCount)
    {
        if (player.Inventory is not { } inventory || requiredCount <= 0)
        {
            return (false, null);
        }

        var available = CountUsableStackedItems(player, group, number);
        if (available < requiredCount)
        {
            await ItemCosts.TellLockedAsync(player, i => i.Definition is { } definition && definition.Group == group && definition.Number == number).ConfigureAwait(false);
            return (false, null);
        }

        var matching = MatchingUsableStacks(inventory, player, group, number);
        var taken = new List<Item>();

        var remaining = requiredCount;
        foreach (var item in matching)
        {
            if (remaining <= 0)
            {
                break;
            }

            var stackUnits = Math.Max(0, (int)Math.Ceiling(item.Durability));
            if (stackUnits <= 0)
            {
                continue;
            }

            var take = Math.Min(stackUnits, remaining);
            taken.Add(item);
            item.Durability -= take;
            remaining -= take;
            if (item.Durability <= 0.0001)
            {
                var slot = item.ItemSlot;
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
            }
            else
            {
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, true)).ConfigureAwait(false);
            }
        }

        return (remaining == 0, HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(taken));
    }

    /// <summary>Attempts atomic delivery of non-coin <paramref name="reward"/> (items + Zen) into <paramref name="player"/>'s bag.</summary>
    /// <param name="player">Recipient player.</param>
    /// <param name="reward">Reward specification.</param>
    /// <returns><see langword="true"/> if delivered immediately; <see langword="false"/> if bag/Zen limit prevented delivery.</returns>
    public static async ValueTask<bool> TryDeliverGoodsAsync(Player player, S6EventsOwedReward reward)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        if (player.BackupInventory is not null)
        {
            // An open trade or crafting dialog brings the bag and the money back to its backup when it's cancelled,
            // and a reward given now would be gone: it waits.
            return false;
        }

        var added = new List<Item>();
        async ValueTask RollbackAsync()
        {
            foreach (var back in added)
            {
                await inventory.RemoveItemAsync(back).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(back).ConfigureAwait(false);
            }
        }

        if (reward.ItemGroup >= 0 && reward.ItemCount > 0)
        {
            var definition = player.GameContext.Configuration.Items.FirstOrDefault(
                d => d.Group == reward.ItemGroup && d.Number == reward.ItemNumber);
            if (definition is { IsActive: true })
            {
                var level = Math.Min(reward.ItemLevel, definition.MaximumItemLevel);
                var count = Math.Clamp(reward.ItemCount, 1, 20);
                for (var i = 0; i < count; i++)
                {
                    var persisted = player.PersistenceContext.CreateNew<Item>();
                    persisted.Definition = definition;
                    persisted.Level = level;
                    persisted.OpenAllSockets();
                    persisted.Durability = persisted.IsStackable() ? 1 : persisted.GetMaximumDurabilityOfOnePiece();
                    if (inventory.CheckInvSpace(persisted) is not { } slot
                        || !await inventory.AddItemAsync(slot, persisted).ConfigureAwait(false))
                    {
                        player.PersistenceContext.Detach(persisted);
                        await RollbackAsync().ConfigureAwait(false);
                        return false;
                    }

                    added.Add(persisted);
                }
            }
            else
            {
                player.Logger.LogWarning("S6 events: the reward item {Group} {Number} is unavailable in this realm; it's left out.", reward.ItemGroup, reward.ItemNumber);
            }
        }

        if (reward.Zen > 0 && !player.TryAddMoney((int)Math.Min(int.MaxValue, reward.Zen)))
        {
            await RollbackAsync().ConfigureAwait(false);
            return false;
        }

        // K3: items of a reward made from bound tokens are bound (the source serial travels with a waiting reward).
        HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.BindResults(
            HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.FindBound(reward.BoundSourceSerial), added, "EventReward");

        foreach (var item in added)
        {
            ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.Event, $"S6 event: {reward.ReasonEn}", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }

        if (reward.Zen > 0)
        {
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Tells whether the item of a reward can be given: it exists in this realm and isn't switched off.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <param name="group">Item group; negative, when the reward has no item.</param>
    /// <param name="number">Item number.</param>
    /// <param name="count">Item count; 0, when the reward has no item.</param>
    /// <returns><see langword="true"/> if the reward has no item or an available one.</returns>
    internal static bool IsItemAvailable(IGameContext gameContext, int group, short number, int count) =>
        group < 0 || count <= 0 || gameContext.Configuration.Items.Any(d => d.IsActive && d.Group == group && d.Number == number);

    /// <summary>Checks whether any configured <c>HH:mm</c> daily slot matches the current minute in <paramref name="timeZoneId"/>.</summary>
    /// <param name="dailyTimes">Configured <c>HH:mm</c> slots.</param>
    /// <param name="timeZoneId">IANA/Windows timezone id.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Canonical slot key (<c>yyyy-MM-dd HH:mm</c>) if due now; otherwise <c>null</c>.</returns>
    public static string? ResolveDueScheduleSlot(
        IEnumerable<string>? dailyTimes,
        string? timeZoneId,
        DateTime utcNow)
    {
        if (dailyTimes is null)
        {
            return null;
        }

        var tz = TimetableEngine.ResolveTimeZone(timeZoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), tz);
        var hm = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        foreach (var raw in dailyTimes)
        {
            if (TimeSpan.TryParseExact(raw?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var ts)
                && string.Equals($"{ts.Hours:D2}:{ts.Minutes:D2}", hm, StringComparison.Ordinal))
            {
                return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>
    /// Determines whether a day lies in a yearly period, which can go over the turn of the year.
    /// </summary>
    /// <param name="firstDay">The first day as "MM-dd".</param>
    /// <param name="lastDay">The last day as "MM-dd".</param>
    /// <param name="day">The day.</param>
    /// <returns><c>true</c>, if the day lies in the period, or if no (valid) period is set.</returns>
    public static bool IsInYearlyPeriod(string? firstDay, string? lastDay, DateTime day)
    {
        if (ParseDay(firstDay) is not { } first || ParseDay(lastDay) is not { } last)
        {
            return true;
        }

        var current = (day.Month * 100) + day.Day;
        return first <= last
            ? current >= first && current <= last
            : current >= first || current <= last;

        // 2024 is a leap year, so that the 29th of February is a day, too.
        static int? ParseDay(string? value) =>
            DateTime.TryParseExact("2024-" + value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? (date.Month * 100) + date.Day
                : null;
    }
}
