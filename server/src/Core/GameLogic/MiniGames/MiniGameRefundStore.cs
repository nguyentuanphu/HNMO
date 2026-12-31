// <copyright file="MiniGameRefundStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Tracks waiting-room entry fees and tickets and delivers refunds safely across full bags, money limits, reconnects, and server stops.</summary>
public sealed class MiniGameRefundStore
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "miniGameRefunds";

    private static readonly ConditionalWeakTable<IGameContext, MiniGameRefundStore> ContextStores = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<string, MiniGameRefundRecord> _records = new(StringComparer.Ordinal);
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly string _processToken;

    /// <summary>Initializes a new in-memory <see cref="MiniGameRefundStore"/> instance.</summary>
    public MiniGameRefundStore()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new <see cref="MiniGameRefundStore"/> instance optionally persisted via <paramref name="stateStore"/>.</summary>
    /// <param name="stateStore">Optional backing state store.</param>
    /// <param name="fileName">Optional state file name or path.</param>
    /// <param name="processToken">Optional process identifier; defaults to a fresh token so leftover entries from previous runs become ready for refund on reload.</param>
    public MiniGameRefundStore(IHnmoStateStore? stateStore, string? fileName, string? processToken = null)
    {
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this._processToken = string.IsNullOrWhiteSpace(processToken) ? Guid.NewGuid().ToString("N") : processToken;
        this.LoadFromStore();
    }

    private enum RefundAttemptResult
    {
        Delivered,
        RetryLater,
        Unconfirmed,
    }

    /// <summary>Gets or creates the <see cref="MiniGameRefundStore"/> associated with <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The refund store.</returns>
    public static MiniGameRefundStore ForContext(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ContextStores.GetValue(context, static _ => new MiniGameRefundStore());
    }

    /// <summary>Associates a specific <see cref="MiniGameRefundStore"/> with <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="store">The store instance.</param>
    public static void ConfigureForContext(IGameContext context, MiniGameRefundStore store)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(store);
        ContextStores.Remove(context);
        ContextStores.Add(context, store);
    }

    /// <summary>Delivers all ready pending mini-game refunds for an entering player inside their save turn.</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The number of refund components delivered.</returns>
    public static ValueTask<int> DeliverPendingOnLoginAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return ForContext(player.GameContext).DeliverForPlayerAsync(player);
    }

    /// <summary>Records an entry fee and/or ticket held for a waiting room.</summary>
    /// <param name="gameInstanceId">The mini-game instance identifier.</param>
    /// <param name="characterId">The character identifier.</param>
    /// <param name="accountLogin">The account login name.</param>
    /// <param name="gameType">The mini-game type.</param>
    /// <param name="gameLevel">The mini-game level.</param>
    /// <param name="fee">The Zen fee paid.</param>
    /// <param name="ticketCopy">A copy of the consumed ticket item, if any.</param>
    /// <param name="originalTicketItemId">The original ticket item identifier when a multi-use ticket was decremented.</param>
    /// <param name="ticketWasMultiUse"><c>true</c> if one use was decremented from an existing multi-use ticket.</param>
    /// <param name="ticketUses">The exact number of uses consumed.</param>
    /// <param name="ticketIsBound"><c>true</c> if the consumed ticket was bound.</param>
    /// <param name="createdAtUtc">The current UTC timestamp.</param>
    /// <param name="readyForRefund"><c>true</c> to mark immediately refundable (for example after a failed entry rollback).</param>
    /// <param name="isReward"><c>true</c> when recording a pending event reward item rather than an entry ticket.</param>
    /// <returns>The unique refund reference identifier.</returns>
    public string RecordEntry(
        Guid gameInstanceId,
        Guid characterId,
        string accountLogin,
        MiniGameType gameType,
        int gameLevel,
        int fee,
        Item? ticketCopy,
        Guid? originalTicketItemId,
        bool ticketWasMultiUse,
        int ticketUses,
        bool ticketIsBound,
        DateTime createdAtUtc,
        bool readyForRefund = false,
        bool isReward = false)
    {
        if (fee <= 0 && ticketCopy?.Definition is null)
        {
            return string.Empty;
        }

        var id = $"mg-refund:{GuidV7.NewGuid():N}";
        var record = new MiniGameRefundRecord
        {
            Id = id,
            GameInstanceId = gameInstanceId,
            ProcessToken = this._processToken,
            CharacterId = characterId,
            AccountLogin = accountLogin,
            GameType = gameType,
            GameLevel = gameLevel,
            Fee = Math.Max(0, fee),
            TicketItemId = ticketWasMultiUse ? originalTicketItemId : null,
            TicketWasMultiUse = ticketWasMultiUse,
            TicketGroup = ticketCopy?.Definition?.Group,
            TicketNumber = ticketCopy?.Definition?.Number,
            TicketLevel = ticketCopy?.Level ?? 0,
            TicketUses = ticketCopy?.Definition is not null ? Math.Max(1, ticketUses) : 0,
            TicketIsBound = ticketIsBound,
            TicketExpiresAtUtc = ticketCopy?.ExpiresAtUtc,
            IsReward = isReward,
            ReadyForRefund = readyForRefund,
            CreatedAtUtc = createdAtUtc.ToUniversalTime(),
        };

        lock (this._gate)
        {
            this._records[id] = record;
            this.PersistLocked();
        }

        return id;
    }

    /// <summary>Gets a value indicating whether an entry record already exists for the character in the given waiting room.</summary>
    /// <param name="gameInstanceId">The mini-game instance identifier.</param>
    /// <param name="characterId">The character identifier.</param>
    /// <returns><c>true</c> if recorded; otherwise <c>false</c>.</returns>
    public bool HasEntry(Guid gameInstanceId, Guid characterId)
    {
        lock (this._gate)
        {
            return this._records.Values.Any(r => r.GameInstanceId == gameInstanceId && r.CharacterId == characterId);
        }
    }

    /// <summary>Gets all pending (incomplete) refund records for a character.</summary>
    /// <param name="characterId">The character identifier.</param>
    /// <returns>A snapshot of pending records.</returns>
    public IReadOnlyList<MiniGameRefundRecord> GetPendingForCharacter(Guid characterId)
    {
        lock (this._gate)
        {
            return [.. this._records.Values.Where(r => r.CharacterId == characterId && !r.IsCompleted).Select(Clone)];
        }
    }

    /// <summary>Removes uncancelled waiting-room records once a game actually starts.</summary>
    /// <param name="gameInstanceId">The started mini-game instance identifier.</param>
    public void ClearGameEntries(Guid gameInstanceId)
    {
        lock (this._gate)
        {
            var removed = false;
            foreach (var key in this._records.Values.Where(r => r.GameInstanceId == gameInstanceId && !r.ReadyForRefund).Select(r => r.Id).ToList())
            {
                removed |= this._records.Remove(key);
            }

            if (removed)
            {
                this.PersistLocked();
            }
        }
    }

    /// <summary>Marks all waiting-room entries for a cancelled or stopped game as ready for refund and persists them.</summary>
    /// <param name="gameInstanceId">The cancelled mini-game instance identifier.</param>
    /// <returns>The number of records marked ready.</returns>
    public int MarkGameCancelled(Guid gameInstanceId)
    {
        lock (this._gate)
        {
            var marked = 0;
            foreach (var record in this._records.Values)
            {
                if (record.GameInstanceId == gameInstanceId && !record.ReadyForRefund && !record.IsCompleted)
                {
                    record.ReadyForRefund = true;
                    marked++;
                }
            }

            if (marked > 0)
            {
                this.PersistLocked();
            }

            return marked;
        }
    }

    /// <summary>Attempts to deliver all ready refund components for <paramref name="player"/> inside their persistence-exclusive save turn.</summary>
    /// <param name="player">The player receiving refunds.</param>
    /// <param name="onlyGameInstanceId">Optional game instance filter when refunding a single cancelled waiting room.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    /// <returns>The number of refund components (fee or ticket) delivered.</returns>
    public ValueTask<int> DeliverForPlayerAsync(Player player, Guid? onlyGameInstanceId = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character)
        {
            return new(0);
        }

        return player.RunPersistenceExclusiveAsync(async () =>
        {
            var log = logger ?? player.Logger;
            List<MiniGameRefundRecord> due;
            lock (this._gate)
            {
                due = [.. this._records.Values
                    .Where(r => r.CharacterId == character.Id
                        && r.ReadyForRefund
                        && !r.IsCompleted
                        && (onlyGameInstanceId is null || r.GameInstanceId == onlyGameInstanceId.Value))
                    .Select(Clone)];
            }

            var delivered = 0;
            foreach (var record in due)
            {
                if (record.Fee > 0 && !record.FeeRefunded && !record.FeeClaiming)
                {
                    if (this.TryClaimComponent(record.Id, isTicket: false, log))
                    {
                        var outcome = await TryRefundFeeAsync(player, record, log).ConfigureAwait(false);
                        if (this.FinalizeComponent(record.Id, isTicket: false, outcome, log))
                        {
                            delivered++;
                        }
                    }
                }

                if (record.HasTicket && !record.TicketRefunded && !record.TicketClaiming)
                {
                    if (this.TryClaimComponent(record.Id, isTicket: true, log))
                    {
                        var outcome = await TryRefundTicketAsync(player, record, log).ConfigureAwait(false);
                        if (this.FinalizeComponent(record.Id, isTicket: true, outcome, log))
                        {
                            delivered++;
                        }
                    }
                }
            }

            return delivered;
        });
    }

    /// <summary>Gets all pending records that have an in-flight or unconfirmed claim requiring reconciliation.</summary>
    /// <returns>A snapshot of unconfirmed records.</returns>
    public IReadOnlyList<MiniGameRefundRecord> GetUnconfirmedClaims()
    {
        lock (this._gate)
        {
            return [.. this._records.Values.Where(r => r.HasUnconfirmedClaim && !r.IsCompleted).Select(Clone)];
        }
    }

    private static async ValueTask<RefundAttemptResult> TryRefundFeeAsync(Player player, MiniGameRefundRecord record, ILogger logger)
    {
        if (!player.TryAddMoney(record.Fee))
        {
            logger.LogWarning("The player {Player} can't get the fee of the mini game back.", player);
            player.ShowMessage(() => player.GetText(
                $"Your event entry fee ({record.Fee:N0} Zen) is waiting because your Zen is at the limit.",
                $"Phí vào sự kiện ({record.Fee:N0} Zen) đang được giữ lại do đã đạt giới hạn Zen."));
            return RefundAttemptResult.RetryLater;
        }

        bool? saved;
        try
        {
            saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Unknown save state keeps the claim marked to avoid double refunds.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "The fee refund {RecordId} for player {Player} could not be confirmed; holding claim to prevent duplicate refund.", record.Id, player);
            player.ShowMessage(() => player.GetText(
                $"Your event entry fee refund ({record.Fee:N0} Zen) is pending confirmation.",
                $"Việc hoàn phí sự kiện ({record.Fee:N0} Zen) đang chờ xác nhận."));
            return RefundAttemptResult.Unconfirmed;
        }

        if (saved is null)
        {
            logger.LogError("The fee refund {RecordId} for player {Player} has an unknown save outcome; holding claim to prevent duplicate refund.", record.Id, player);
            player.ShowMessage(() => player.GetText(
                $"Your event entry fee refund ({record.Fee:N0} Zen) is pending confirmation.",
                $"Việc hoàn phí sự kiện ({record.Fee:N0} Zen) đang chờ xác nhận."));
            return RefundAttemptResult.Unconfirmed;
        }

        if (!saved.Value)
        {
            player.TryRemoveMoney(record.Fee);
            logger.LogWarning("The player {Player} can't get the fee of the mini game back (save failed).", player);
            return RefundAttemptResult.RetryLater;
        }

        player.ShowMessage(() => player.GetText(
            $"Your event entry fee ({record.Fee:N0} Zen) has been refunded.",
            $"Phí vào sự kiện ({record.Fee:N0} Zen) đã được hoàn lại."));
        return RefundAttemptResult.Delivered;
    }

    private static async ValueTask<RefundAttemptResult> TryRefundTicketAsync(Player player, MiniGameRefundRecord record, ILogger logger)
    {
        if (player.Inventory is not { } inventory)
        {
            return RefundAttemptResult.RetryLater;
        }

        if (record.TicketWasMultiUse
            && record.TicketItemId is { } originalId
            && inventory.Items.FirstOrDefault(x => x.GetId() == originalId) is { } existing)
        {
            var maxDurability = Math.Max(
                player.GameContext.ItemPrices.GetMaximumDurability(existing),
                existing.Definition?.Durability ?? 0);
            if (existing.Durability + record.TicketUses <= Math.Max(maxDurability, existing.Durability))
            {
                existing.Durability += record.TicketUses;
                bool? durabilitySaved;
                try
                {
                    durabilitySaved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Unknown save state keeps the claim marked to avoid double refunds.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    logger.LogError(ex, "The ticket refund {RecordId} for player {Player} could not be confirmed; holding claim to prevent duplicate refund.", record.Id, player);
                    player.ShowMessage(() => player.GetText(
                        "Your event ticket refund is pending confirmation.",
                        "Việc hoàn vé sự kiện đang chờ xác nhận."));
                    return RefundAttemptResult.Unconfirmed;
                }

                if (durabilitySaved is null)
                {
                    logger.LogError("The ticket refund {RecordId} for player {Player} has an unknown save outcome; holding claim to prevent duplicate refund.", record.Id, player);
                    player.ShowMessage(() => player.GetText(
                        "Your event ticket refund is pending confirmation.",
                        "Việc hoàn vé sự kiện đang chờ xác nhận."));
                    return RefundAttemptResult.Unconfirmed;
                }

                if (!durabilitySaved.Value)
                {
                    existing.Durability -= record.TicketUses;
                    logger.LogWarning("The player {Player} can't get the ticket of the mini game back (save failed).", player);
                    return RefundAttemptResult.RetryLater;
                }

                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(existing, false));
                player.ShowMessage(() => player.GetText(
                    "Your event ticket use has been refunded.",
                    "Lượt vé sự kiện của bạn đã được hoàn lại."));
                return RefundAttemptResult.Delivered;
            }
        }

        if (player.GameContext.Configuration.Items.FirstOrDefault(x => x.Group == record.TicketGroup && x.Number == record.TicketNumber) is not { } definition)
        {
            logger.LogWarning("The player {Player} can't get the ticket of the mini game back (definition missing).", player);
            return RefundAttemptResult.RetryLater;
        }

        var refunded = player.PersistenceContext.CreateNew<Item>();
        refunded.Definition = definition;
        refunded.Level = record.TicketLevel;
        refunded.Durability = record.TicketUses;
        refunded.ExpiresAtUtc = record.TicketExpiresAtUtc;
        if (record.TicketIsBound)
        {
            GiftItemRegistry.Instance.Bind(refunded);
        }

        if (!await inventory.AddItemAsync(refunded).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(refunded).ConfigureAwait(false);
            logger.LogWarning("The player {Player} can't get the {Kind} of the mini game back (inventory full).", player, record.IsReward ? "reward" : "ticket");
            player.ShowMessage(() => record.IsReward
                ? player.GetText(
                    "Your event reward is waiting because your inventory is full.",
                    "Phần thưởng sự kiện của bạn đang được giữ lại do túi đồ đầy.")
                : player.GetText(
                    "Your event ticket is waiting because your inventory is full.",
                    "Vé sự kiện của bạn đang được giữ lại do túi đồ đầy."));
            return RefundAttemptResult.RetryLater;
        }

        bool? itemSaved;
        try
        {
            itemSaved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Unknown save state keeps the claim marked to avoid double refunds.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "The ticket refund {RecordId} for player {Player} could not be confirmed; holding claim to prevent duplicate refund.", record.Id, player);
            player.ShowMessage(() => player.GetText(
                record.IsReward ? "Your event reward delivery is pending confirmation." : "Your event ticket refund is pending confirmation.",
                record.IsReward ? "Việc trao phần thưởng sự kiện đang chờ xác nhận." : "Việc hoàn vé sự kiện đang chờ xác nhận."));
            return RefundAttemptResult.Unconfirmed;
        }

        if (itemSaved is null)
        {
            logger.LogError("The ticket refund {RecordId} for player {Player} has an unknown save outcome; holding claim to prevent duplicate refund.", record.Id, player);
            player.ShowMessage(() => player.GetText(
                record.IsReward ? "Your event reward delivery is pending confirmation." : "Your event ticket refund is pending confirmation.",
                record.IsReward ? "Việc trao phần thưởng sự kiện đang chờ xác nhận." : "Việc hoàn vé sự kiện đang chờ xác nhận."));
            return RefundAttemptResult.Unconfirmed;
        }

        if (!itemSaved.Value)
        {
            await inventory.RemoveItemAsync(refunded).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(refunded).ConfigureAwait(false);
            logger.LogWarning("The player {Player} can't get the {Kind} of the mini game back (save failed).", player, record.IsReward ? "reward" : "ticket");
            return RefundAttemptResult.RetryLater;
        }

        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(refunded));
        ItemExpirySender.QueueItemExpiry(player, refunded);
        player.ShowMessage(() => record.IsReward
            ? player.GetText(
                "Your event reward has been delivered.",
                "Phần thưởng sự kiện của bạn đã được trao.")
            : player.GetText(
                "Your event ticket has been refunded.",
                "Vé sự kiện của bạn đã được hoàn lại."));
        return RefundAttemptResult.Delivered;
    }

    private static MiniGameRefundRecord Clone(MiniGameRefundRecord r) => new()
    {
        Id = r.Id,
        GameInstanceId = r.GameInstanceId,
        ProcessToken = r.ProcessToken,
        CharacterId = r.CharacterId,
        AccountLogin = r.AccountLogin,
        GameType = r.GameType,
        GameLevel = r.GameLevel,
        Fee = r.Fee,
        FeeRefunded = r.FeeRefunded,
        FeeClaiming = r.FeeClaiming,
        TicketItemId = r.TicketItemId,
        TicketWasMultiUse = r.TicketWasMultiUse,
        TicketGroup = r.TicketGroup,
        TicketNumber = r.TicketNumber,
        TicketLevel = r.TicketLevel,
        TicketUses = r.TicketUses,
        TicketIsBound = r.TicketIsBound,
        TicketExpiresAtUtc = r.TicketExpiresAtUtc,
        TicketRefunded = r.TicketRefunded,
        TicketClaiming = r.TicketClaiming,
        IsReward = r.IsReward,
        ReadyForRefund = r.ReadyForRefund,
        CreatedAtUtc = r.CreatedAtUtc,
    };

    private bool TryClaimComponent(string id, bool isTicket, ILogger logger)
    {
        lock (this._gate)
        {
            if (!this._records.TryGetValue(id, out var record) || !record.ReadyForRefund || record.IsCompleted)
            {
                return false;
            }

            if (isTicket)
            {
                if (!record.HasTicket || record.TicketRefunded || record.TicketClaiming)
                {
                    return false;
                }

                record.TicketClaiming = true;
            }
            else
            {
                if (record.Fee <= 0 || record.FeeRefunded || record.FeeClaiming)
                {
                    return false;
                }

                record.FeeClaiming = true;
            }

            try
            {
                this.PersistLocked();
                return true;
            }
#pragma warning disable CA1031 // Revert claim if it was never persisted so no player state is mutated.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (isTicket)
                {
                    record.TicketClaiming = false;
                }
                else
                {
                    record.FeeClaiming = false;
                }

                logger.LogError(ex, "Could not persist refund claim for {RecordId}; skipping refund attempt.", id);
                return false;
            }
        }
    }

    private bool FinalizeComponent(string id, bool isTicket, RefundAttemptResult outcome, ILogger logger)
    {
        if (outcome == RefundAttemptResult.Unconfirmed)
        {
            return false;
        }

        try
        {
            this.UpdateRecord(id, r =>
            {
                if (isTicket)
                {
                    r.TicketClaiming = false;
                    if (outcome == RefundAttemptResult.Delivered)
                    {
                        r.TicketRefunded = true;
                    }
                }
                else
                {
                    r.FeeClaiming = false;
                    if (outcome == RefundAttemptResult.Delivered)
                    {
                        r.FeeRefunded = true;
                    }
                }
            });
        }
#pragma warning disable CA1031 // Claim flag remains persisted so a failed commit never causes a duplicate refund.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (outcome == RefundAttemptResult.Delivered)
            {
                lock (this._gate)
                {
                    if (this._records.TryGetValue(id, out var record))
                    {
                        if (isTicket)
                        {
                            record.TicketClaiming = true;
                            record.TicketRefunded = false;
                        }
                        else
                        {
                            record.FeeClaiming = true;
                            record.FeeRefunded = false;
                        }
                    }
                }
            }

            logger.LogError(ex, "Could not persist refund completion for {RecordId} (outcome {Outcome}); keeping claim held.", id, outcome);
        }

        return outcome == RefundAttemptResult.Delivered;
    }

    private void UpdateRecord(string id, Action<MiniGameRefundRecord> update)
    {
        lock (this._gate)
        {
            if (!this._records.TryGetValue(id, out var record))
            {
                return;
            }

            var previous = Clone(record);
            update(record);
            if (record.IsCompleted)
            {
                this._records.Remove(id);
            }

            try
            {
                this.PersistLocked();
            }
            catch
            {
                this._records[id] = previous;
                throw;
            }
        }
    }

    private void LoadFromStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var snapshot = this._stateStore.Read<PersistedState>(this._fileName, SectionKey);
        if (snapshot is null)
        {
            return;
        }

        var changed = false;
        lock (this._gate)
        {
            foreach (var record in snapshot.Records)
            {
                if (string.IsNullOrWhiteSpace(record.Id) || record.IsCompleted)
                {
                    continue;
                }

                // Entries left waiting by a previous server process become refundable on restart.
                if (!string.Equals(record.ProcessToken, this._processToken, StringComparison.Ordinal) && !record.ReadyForRefund)
                {
                    record.ReadyForRefund = true;
                    changed = true;
                }

                this._records[record.Id] = record;
            }

            if (changed)
            {
                this.PersistLocked();
            }
        }
    }

    private void PersistLocked()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var snapshot = this._records.Values.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Id, StringComparer.Ordinal).Select(Clone).ToList();
        this._stateStore.Update<PersistedState>(
            this._fileName,
            SectionKey,
            _ => new PersistedState { Records = snapshot });
    }

    private sealed class PersistedState
    {
        public List<MiniGameRefundRecord> Records { get; set; } = [];
    }
}
