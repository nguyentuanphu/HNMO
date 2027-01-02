// <copyright file="EventExtraPrizeService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventRewards;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Shared delivery service for per-event optional extra prizes (items and/or Zen),
/// backed by <see cref="EventRewardLedger"/> so every grant is pre-rolled once, queued
/// idempotently per player and run, deferred safely when bag or Zen cap prevents immediate
/// delivery, and rolled back atomically on failure.
/// </summary>
internal static class EventExtraPrizeService
{
    /// <summary>
    /// The <see cref="AssetOperation.Kind"/> used for extra event prizes in <see cref="EventRewardLedger"/>.
    /// </summary>
    internal const string WaitingRewardKind = "extra-event-prize";

    internal const int MaxZen = 2_000_000_000;
    internal const int MaxItemCount = 20;
    internal const byte MaxItemLevel = 15;

    // Fallback deduplication only for synthetic test doubles whose Account has no persistent Guid id.
    private static readonly ConditionalWeakTable<IGameContext, ConcurrentDictionary<Guid, byte>> UnpersistedMockDedupe = new();

    /// <summary>
    /// Pre-rolls, queues through <see cref="EventRewardLedger"/>, and immediately delivers (if space allows)
    /// the configured extra prize for the eligible recipients of an event run.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="prize">The event's extra prize configuration.</param>
    /// <param name="eventKey">Stable event key (e.g. <c>bloodcastle-l1</c>).</param>
    /// <param name="runId">Unique run identifier for once-per-run deduplication.</param>
    /// <param name="winners">Winning players.</param>
    /// <param name="allFinishers">All players who finished the event.</param>
    /// <param name="hasSeparateWinner">Whether the event distinguishes winners from other finishers.</param>
    /// <param name="reasonEn">English item-origin and delivery notification reason.</param>
    /// <param name="reasonVi">Vietnamese delivery notification reason.</param>
    /// <param name="randomizer">Optional randomizer for deterministic testing.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static ValueTask GrantForEventAsync(
        IGameContext gameContext,
        ExtraEventPrize? prize,
        string eventKey,
        string runId,
        ICollection<Player> winners,
        ICollection<Player> allFinishers,
        bool hasSeparateWinner,
        string reasonEn,
        string reasonVi,
        IRandomizer? randomizer = null)
        => GrantForRecipientsAsync(
            gameContext,
            prize,
            eventKey,
            runId,
            winners.Select(FromPlayer).ToList(),
            allFinishers.Select(FromPlayer).ToList(),
            hasSeparateWinner,
            reasonEn,
            reasonVi,
            randomizer);

    /// <summary>
    /// Pre-rolls, queues through <see cref="EventRewardLedger"/>, and delivers immediately when possible
    /// for eligible recipients, including participants who logged out or disconnected before payout.
    /// </summary>
    public static async ValueTask GrantForRecipientsAsync(
        IGameContext gameContext,
        ExtraEventPrize? prize,
        string eventKey,
        string runId,
        IReadOnlyList<ExtraPrizeRecipient> winners,
        IReadOnlyList<ExtraPrizeRecipient> allFinishers,
        bool hasSeparateWinner,
        string reasonEn,
        string reasonVi,
        IRandomizer? randomizer = null)
    {
        if (ArenaRules.Active || prize is not { Enabled: true })
        {
            return;
        }

        var configuredZen = Math.Clamp(prize.Zen, 0, MaxZen);
        var validCandidates = prize.Items
            .Where(item => item is { Group: >= 0, Number: >= 0, Count: > 0 }
                && double.IsFinite(item.ChancePercent)
                && item.ChancePercent > 0)
            .ToList();

        if (configuredZen <= 0 && validCandidates.Count == 0)
        {
            return;
        }

        var recipients = hasSeparateWinner && prize.Recipients == ExtraEventPrizeRecipients.Winners
            ? winners
            : allFinishers;

        var seenPlayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenReferences = new HashSet<Player>();
        var seenAccounts = new HashSet<Guid>();
        var reference = $"{eventKey}:{runId}";
        var logger = gameContext.LoggerFactory.CreateLogger(typeof(EventExtraPrizeService));
        var rng = randomizer ?? Rand.GetRandomizer();

        foreach (var recipient in recipients)
        {
            var player = recipient.Player;
            if (player is not null && (Bots.BotFairnessRules.IsBot(player) || player.SelectedCharacter is null || !seenReferences.Add(player)))
            {
                continue;
            }

            var loginName = player?.Account?.LoginName ?? recipient.LoginName;
            var characterName = player?.SelectedCharacter?.Name ?? recipient.CharacterName;
            if (string.IsNullOrWhiteSpace(characterName))
            {
                continue;
            }

            var dedupeKey = $"{loginName}|{characterName}";
            if (!seenPlayers.Add(dedupeKey))
            {
                continue;
            }

            var accountId = player?.Account is { } account ? account.GetId() : recipient.AccountId;
            if (accountId == Guid.Empty && !string.IsNullOrWhiteSpace(loginName))
            {
                accountId = await EventRewardLedger.AccountIdOfAsync(gameContext, loginName).ConfigureAwait(false);
            }

            if (accountId != Guid.Empty && string.IsNullOrWhiteSpace(loginName) && !seenAccounts.Add(accountId))
            {
                continue;
            }

            var rewardId = EventRewardLedger.RewardIdFor(WaitingRewardKind, reference, loginName, characterName);

            if (accountId != Guid.Empty)
            {
                var (readOk, existing) = await FindExistingOperationAsync(gameContext, rewardId).ConfigureAwait(false);
                if (!readOk)
                {
                    // State is unclear (database read failed): do not re-roll or queue a second grant.
                    continue;
                }

                if (existing is not null)
                {
                    // Never re-roll an already-queued grant for the same player and run.
                    if (existing.PendingCount > 0 && player?.Inventory is not null)
                    {
                        await DeliverWaitingAsync(player, announce: false).ConfigureAwait(false);
                    }

                    continue;
                }
            }
            else if (!UnpersistedMockDedupe.GetOrCreateValue(gameContext).TryAdd(rewardId, 0))
            {
                continue;
            }

            var grantedItems = RollItems(gameContext.Configuration, validCandidates, rng);
            if (configuredZen <= 0 && grantedItems.Count == 0)
            {
                continue;
            }

            var owed = new ExtraEventPrizeOwedReward
            {
                RewardId = rewardId.ToString("N"),
                LoginName = loginName,
                CharacterName = characterName,
                ReasonEn = reasonEn,
                ReasonVi = reasonVi,
                Zen = configuredZen,
                Items = grantedItems,
            };

            if (accountId == Guid.Empty)
            {
                if (player is not null && player.IsConnected && !player.SavesDisabled)
                {
                    await TryDeliverGoodsAsync(player, owed).ConfigureAwait(false);
                }

                continue;
            }

            var payloadJson = JsonSerializer.Serialize(owed);
            if (!await EventRewardLedger.QueueAsync(gameContext, accountId, WaitingRewardKind, rewardId, characterName, payloadJson, logger).ConfigureAwait(false))
            {
                continue;
            }

            if (player is null || !player.IsConnected || player.SavesDisabled)
            {
                continue;
            }

            var delivered = await DeliverWaitingAsync(player, announce: false).ConfigureAwait(false);
            if (!delivered.Contains(rewardId))
            {
                if (!player.IsEveryItemStored)
                {
                    await SendLocalizedBlueAsync(
                        player,
                        "Your extra event prize is waiting and will be delivered once you close the open window.",
                        "Quà tặng thêm sự kiện đang chờ và sẽ được phát khi bạn đóng cửa sổ đang mở.").ConfigureAwait(false);
                }
                else
                {
                    await SendLocalizedBlueAsync(
                        player,
                        "Bag full or Zen capped — your extra event prize has been saved and will deliver automatically once space is free.",
                        "Túi đầy hoặc kịch Zen — quà tặng thêm sự kiện đã được lưu chờ nhận và sẽ tự phát khi còn chỗ trống.").ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Pre-rolls an extra prize for a single online player without writing to the database, so the caller can commit
    /// it atomically alongside asset consumption (e.g. via <see cref="AssetOperationCommitter.CommitAsync"/>).
    /// </summary>
    internal static (Guid RewardId, ExtraEventPrizeOwedReward Owed, string PayloadJson)? PrepareOwedForPlayer(
        Player player,
        ExtraEventPrize? prize,
        string eventKey,
        string runId,
        string reasonEn,
        string reasonVi,
        IRandomizer? randomizer = null)
    {
        if (ArenaRules.Active || prize is not { Enabled: true })
        {
            return null;
        }

        var configuredZen = Math.Clamp(prize.Zen, 0, MaxZen);
        var validCandidates = prize.Items
            .Where(item => item is { Group: >= 0, Number: >= 0, Count: > 0 }
                && double.IsFinite(item.ChancePercent)
                && item.ChancePercent > 0)
            .ToList();
        if (configuredZen <= 0 && validCandidates.Count == 0)
        {
            return null;
        }

        var loginName = player.Account?.LoginName ?? string.Empty;
        var characterName = player.SelectedCharacter?.Name ?? string.Empty;
        if (string.IsNullOrWhiteSpace(characterName))
        {
            return null;
        }

        var grantedItems = RollItems(player.GameContext.Configuration, validCandidates, randomizer ?? Rand.GetRandomizer());
        if (configuredZen <= 0 && grantedItems.Count == 0)
        {
            return null;
        }

        var rewardId = EventRewardLedger.RewardIdFor(WaitingRewardKind, $"{eventKey}:{runId}", loginName, characterName);
        var owed = new ExtraEventPrizeOwedReward
        {
            RewardId = rewardId.ToString("N"),
            LoginName = loginName,
            CharacterName = characterName,
            ReasonEn = reasonEn,
            ReasonVi = reasonVi,
            Zen = configuredZen,
            Items = grantedItems,
        };
        return (rewardId, owed, JsonSerializer.Serialize(owed));
    }

    private static ExtraPrizeRecipient FromPlayer(Player player) => new(
        player,
        player.Account is { } account ? account.GetId() : Guid.Empty,
        player.Account?.LoginName ?? string.Empty,
        player.SelectedCharacter?.Name ?? string.Empty);

    /// <summary>
    /// Attempts to deliver every waiting extra event prize queued for <paramref name="player"/>'s current character.
    /// </summary>
    /// <param name="player">The online player.</param>
    /// <param name="announce">Whether to announce delivered rewards via blue chat message.</param>
    /// <returns>The set of delivered reward ids.</returns>
    public static async ValueTask<HashSet<Guid>> DeliverWaitingAsync(Player player, bool announce)
    {
        if (ArenaRules.Active
            || !player.IsConnected
            || player.SavesDisabled
            || player.Account is not { } account
            || account.GetId() == Guid.Empty
            || player.SelectedCharacter is null
            || player.Inventory is null)
        {
            return [];
        }

        var delivered = await EventRewardLedger.DeliverPendingAsync(
            player,
            WaitingRewardKind,
            async payload => JsonSerializer.Deserialize<ExtraEventPrizeOwedReward>(payload) is { } reward
                && await TryDeliverGoodsAsync(player, reward, notifyClient: false).ConfigureAwait(false)).ConfigureAwait(false);

        if (announce)
        {
            foreach (var (_, payload) in delivered)
            {
                if (JsonSerializer.Deserialize<ExtraEventPrizeOwedReward>(payload) is { } reward)
                {
                    await SendLocalizedBlueAsync(
                        player,
                        $"Delivered queued extra prize: {reward.ReasonEn}.",
                        $"Đã phát quà tặng thêm còn chờ: {reward.ReasonVi}.").ConfigureAwait(false);
                }
            }
        }

        return delivered.Select(entry => entry.Id).ToHashSet();
    }

    /// <summary>
    /// Attempts atomic delivery of <paramref name="reward"/> (items + Zen) into <paramref name="player"/>'s bag.
    /// </summary>
    /// <param name="player">The recipient player.</param>
    /// <param name="reward">The pre-rolled reward specification.</param>
    /// <param name="notifyClient">Whether to send item/money view updates immediately (false when caller notifies after DB commit).</param>
    /// <returns><c>true</c> if delivered cleanly; <c>false</c> if bag space, Zen cap, or backup inventory deferred it.</returns>
    public static async ValueTask<bool> TryDeliverGoodsAsync(Player player, ExtraEventPrizeOwedReward reward, bool notifyClient = true)
    {
        if (ArenaRules.Active
            || !player.IsConnected
            || player.SavesDisabled
            || player.Inventory is not { } inventory)
        {
            return false;
        }

        if (player.BackupInventory is not null)
        {
            // An open trade or crafting dialog restores its backup on cancel, which would wipe rewards given now.
            return false;
        }

        var zen = Math.Clamp(reward.Zen, 0, MaxZen);
        var maxInventoryMoney = player.GameContext?.Configuration?.MaximumInventoryMoney ?? int.MaxValue;
        if (zen > 0 && (long)player.Money + zen > maxInventoryMoney)
        {
            return false;
        }

        var added = new List<Item>();
        async ValueTask RollbackAddedAsync()
        {
            foreach (var back in added)
            {
                await inventory.RemoveItemAsync(back).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(back).ConfigureAwait(false);
            }
        }

        foreach (var entry in reward.Items)
        {
            if (entry.Group < 0 || entry.Number < 0 || entry.Count <= 0)
            {
                continue;
            }

            var definition = player.GameContext?.Configuration?.Items.FirstOrDefault(
                d => d.Group == entry.Group && d.Number == entry.Number);
            if (definition is not { IsActive: true })
            {
                continue;
            }

            var level = Math.Min(Math.Min(MaxItemLevel, entry.Level), definition.MaximumItemLevel);
            var count = Math.Clamp(entry.Count, 1, MaxItemCount);
            var specification = GameMasterItemFactory.KeepValidParts(
                definition,
                new ItemSpecification((byte)definition.Group, definition.Number, level));
            var stacks = GameMasterItemFactory.CreateItem(definition, specification).SplitIntoStacks(count, 0);

            foreach (var pieces in stacks)
            {
                var temporary = GameMasterItemFactory.CreateItem(definition, specification);
                if (temporary.IsStackable())
                {
                    temporary.Durability = pieces;
                }

                if (inventory.CheckInvSpace(temporary) is not { } slot)
                {
                    await RollbackAddedAsync().ConfigureAwait(false);
                    return false;
                }

                var persisted = temporary.MakePersistent(player.PersistenceContext);
                if (!await inventory.AddItemAsync(slot, persisted).ConfigureAwait(false))
                {
                    player.PersistenceContext.Detach(persisted);
                    await RollbackAddedAsync().ConfigureAwait(false);
                    return false;
                }

                added.Add(persisted);
            }
        }

        if (zen > 0)
        {
            if ((long)player.Money + zen > maxInventoryMoney || !player.TryAddMoney(zen))
            {
                await RollbackAddedAsync().ConfigureAwait(false);
                return false;
            }
        }

        foreach (var item in added)
        {
            ItemTraceHelper.RecordOrigin(item, ItemOriginKinds.Event, $"Extra prize: {reward.ReasonEn}", player);
            if (notifyClient)
            {
                await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
            }
        }

        if (zen > 0 && notifyClient)
        {
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        return true;
    }

    private static List<ExtraEventPrizeGrantedItem> RollItems(
        GameConfiguration configuration,
        IReadOnlyList<ExtraEventPrizeItem> candidates,
        IRandomizer randomizer)
    {
        var granted = new List<ExtraEventPrizeGrantedItem>();
        foreach (var entry in candidates)
        {
            if (!double.IsFinite(entry.ChancePercent) || entry.ChancePercent <= 0)
            {
                continue;
            }

            var definition = configuration.Items.FirstOrDefault(
                d => d.Group == entry.Group && d.Number == entry.Number);
            if (definition is not { IsActive: true })
            {
                continue;
            }

            var chance = Math.Clamp(entry.ChancePercent, 0d, 100d);
            if (chance < 100d && (randomizer.NextDouble() * 100d) >= chance)
            {
                continue;
            }

            var level = Math.Min(Math.Min(MaxItemLevel, entry.Level), definition.MaximumItemLevel);
            var count = Math.Clamp(entry.Count, 1, MaxItemCount);
            granted.Add(new ExtraEventPrizeGrantedItem
            {
                Group = entry.Group,
                Number = entry.Number,
                Count = count,
                Level = level,
            });
        }

        return granted;
    }

    private static async ValueTask<(bool ReadOk, AssetOperation? Operation)> FindExistingOperationAsync(IGameContext gameContext, Guid rewardId)
    {
        try
        {
            using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            return (true, await context.GetAssetOperationAsync(rewardId).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            gameContext.LoggerFactory.CreateLogger(typeof(EventExtraPrizeService)).LogWarning(ex, "Could not inspect existing event extra prize operation {RewardId}.", rewardId);
            return (false, null);
        }
    }

    private static ValueTask SendLocalizedBlueAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        return player.ShowBlueMessageAsync(isVi ? vi : en);
    }

    internal readonly record struct ExtraPrizeRecipient(Player? Player, Guid AccountId, string LoginName, string CharacterName);

    /// <summary>
    /// Persistent ledger payload for a pre-rolled extra event prize awaiting delivery.
    /// </summary>
    internal sealed class ExtraEventPrizeOwedReward
    {
        /// <summary>Gets or sets the deterministic ledger reward identifier.</summary>
        [JsonPropertyName("rewardId")]
        public string RewardId { get; set; } = string.Empty;

        /// <summary>Gets or sets the recipient login name.</summary>
        [JsonPropertyName("loginName")]
        public string LoginName { get; set; } = string.Empty;

        /// <summary>Gets or sets the recipient character name.</summary>
        [JsonPropertyName("characterName")]
        public string CharacterName { get; set; } = string.Empty;

        /// <summary>Gets or sets the English reason string.</summary>
        [JsonPropertyName("reasonEn")]
        public string ReasonEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese reason string.</summary>
        [JsonPropertyName("reasonVi")]
        public string ReasonVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the Zen amount.</summary>
        [JsonPropertyName("zen")]
        public int Zen { get; set; }

        /// <summary>Gets or sets the pre-rolled items.</summary>
        [JsonPropertyName("items")]
        public List<ExtraEventPrizeGrantedItem> Items { get; set; } = [];
    }

    /// <summary>
    /// One pre-rolled item stored inside <see cref="ExtraEventPrizeOwedReward"/>.
    /// </summary>
    internal sealed class ExtraEventPrizeGrantedItem
    {
        /// <summary>Gets or sets the item group.</summary>
        [JsonPropertyName("group")]
        public int Group { get; set; }

        /// <summary>Gets or sets the item number within <see cref="Group"/>.</summary>
        [JsonPropertyName("number")]
        public int Number { get; set; }

        /// <summary>Gets or sets how many pieces were rolled.</summary>
        [JsonPropertyName("count")]
        public int Count { get; set; }

        /// <summary>Gets or sets the clamped item upgrade level.</summary>
        [JsonPropertyName("level")]
        public byte Level { get; set; }
    }
}
