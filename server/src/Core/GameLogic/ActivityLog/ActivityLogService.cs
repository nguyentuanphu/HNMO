// <copyright file="ActivityLogService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Non-blocking activity log queue with batch flushing, durable retry preserving row IDs,
/// fallback in-memory cache cap, 6-hour retention archival, corrupt-row skipping, and rich query filters.
/// </summary>
public sealed class ActivityLogService
{
    /// <summary>Maximum number of pending gameplay events held in the queue before excess events are discarded and counted.</summary>
    public const int QueueCapacity = 4_096;

    /// <summary>Maximum number of events written per background flush batch.</summary>
    public const int FlushBatchSize = 256;

    /// <summary>Maximum number of entries kept in the fallback in-memory cache.</summary>
    public const int MemoryCacheCap = 50_000;

    /// <summary>Default query result limit.</summary>
    public const int DefaultQueryLimit = 200;

    /// <summary>Maximum query result limit for non-internal callers.</summary>
    public const int MaxQueryLimit = 2_000;

    /// <summary>Maximum row count returned by fast paged lookups.</summary>
    public const int MaxFastPageRows = 101;

    /// <summary>Interval between automatic retention archival passes.</summary>
    public static readonly TimeSpan ArchiveInterval = TimeSpan.FromHours(6);

    private readonly Lock _gate = new();
    private readonly Queue<ActivityLogEntry> _queue = new();
    private readonly List<ActivityLogEntry> _retryBuffer = [];
    private readonly LinkedList<ActivityLogEntry> _cache = new();
    private readonly Dictionary<long, LinkedListNode<ActivityLogEntry>> _cacheById = [];
    private readonly IClock _clock;
    private readonly ILogger? _logger;
    private IActivityLogPersistence? _persistence;
    private PublicItemTrailStore? _publicItemTrailStore;
    private string _publicItemTrailRealm = PublicItemTrailService.DefaultRealm;
    private long _nextRowId;
    private long _droppedSinceLastFlush;
    private DateTime? _lastArchiveUtc;

    /// <summary>Initializes a new instance of the <see cref="ActivityLogService"/> class.</summary>
    /// <param name="settings">Optional host settings; defaults to <see cref="ActivityLogSettings"/> defaults.</param>
    /// <param name="persistence">Optional persistence backend; when <c>null</c>, operates against the bounded in-memory cache.</param>
    /// <param name="clock">Optional clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    /// <param name="logger">Optional logger for drop, write-failure, corrupt-row, and archival warnings.</param>
    public ActivityLogService(
        ActivityLogSettings? settings = null,
        IActivityLogPersistence? persistence = null,
        IClock? clock = null,
        ILogger? logger = null)
    {
        this.Settings = settings ?? new ActivityLogSettings();
        this._persistence = persistence;
        this._clock = clock ?? SystemClock.Instance;
        this._logger = logger;
    }

    /// <summary>Gets the active host settings.</summary>
    public ActivityLogSettings Settings { get; }

    /// <summary>Gets the optional bounded public item trail store attached to this service.</summary>
    public PublicItemTrailStore? PublicItemTrailStore
    {
        get
        {
            lock (this._gate)
            {
                return this._publicItemTrailStore;
            }
        }
    }

    /// <summary>Gets the number of events currently waiting in the gameplay queue.</summary>
    public int QueuedCount
    {
        get
        {
            lock (this._gate)
            {
                return this._queue.Count;
            }
        }
    }

    /// <summary>Gets the number of events currently held in the retry buffer awaiting re-write with their original row IDs.</summary>
    public int RetryBufferCount
    {
        get
        {
            lock (this._gate)
            {
                return this._retryBuffer.Count;
            }
        }
    }

    /// <summary>Gets the number of excess events discarded since the last flush warning.</summary>
    public long DroppedCount
    {
        get
        {
            lock (this._gate)
            {
                return this._droppedSinceLastFlush;
            }
        }
    }

    /// <summary>Gets the current count of entries held in the fallback in-memory cache.</summary>
    public int CachedCount
    {
        get
        {
            lock (this._gate)
            {
                return this._cache.Count;
            }
        }
    }

    /// <summary>Configures or replaces the persistence backend.</summary>
    /// <param name="persistence">The persistence backend, or <c>null</c> for memory-only mode.</param>
    public void ConfigurePersistence(IActivityLogPersistence? persistence)
    {
        lock (this._gate)
        {
            this._persistence = persistence;
            if (persistence is not null)
            {
                this.AdvanceRowIdSeedLocked();
            }
        }
    }

    /// <summary>Attaches or clears the bounded public item trail store fed asynchronously by this service (zero extra timers).</summary>
    /// <param name="store">The store instance, or <c>null</c> to detach.</param>
    /// <param name="realm">The realm key associated with this game context (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    public void ConfigurePublicItemTrailStore(PublicItemTrailStore? store, string? realm = null)
    {
        var normalized = PublicItemTrailService.TryNormalizeRealm(realm, out var key)
            ? key
            : PublicItemTrailService.DefaultRealm;
        lock (this._gate)
        {
            this._publicItemTrailStore = store;
            this._publicItemTrailRealm = normalized;
        }
    }

    /// <summary>
    /// Non-blocking gameplay enqueue. Returns immediately without performing storage I/O.
    /// Excess events when the queue is full (<see cref="QueueCapacity"/>) are discarded and counted.
    /// </summary>
    /// <param name="entry">The activity event to record.</param>
    /// <returns><c>true</c> if queued; <c>false</c> if disabled, bot, filtered out, or discarded because the queue is full.</returns>
    public bool Enqueue(ActivityLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!this.ShouldAccept(entry))
        {
            return false;
        }

        PublicItemTrailStore? trailStore;
        string trailRealm;
        ActivityLogEntry normalized;
        lock (this._gate)
        {
            if (this._queue.Count >= QueueCapacity)
            {
                this._droppedSinceLastFlush++;
                return false;
            }

            normalized = this.NormalizeLocked(entry);
            this._queue.Enqueue(normalized);
            trailStore = this._publicItemTrailStore;
            trailRealm = this._publicItemTrailRealm;
        }

        if (trailStore is not null && PublicItemTrailRecord.TryFromActivityEntry(normalized, trailRealm, out var trailRecord))
        {
            trailStore.TryEnqueue(trailRecord);
        }

        return true;
    }

    /// <summary>
    /// Immediately persists an external/admin event (bypassing the gameplay queue).
    /// On persistence failure, keeps the same row ID in the retry buffer and logs a warning.
    /// </summary>
    /// <param name="entry">The external or admin activity event.</param>
    /// <returns><c>true</c> if persisted or queued into retry buffer; <c>false</c> if skipped (disabled, bot, or filtered).</returns>
    public bool WriteImmediate(ActivityLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!this.ShouldAccept(entry))
        {
            return false;
        }

        ActivityLogEntry normalized;
        IActivityLogPersistence? persistence;
        string storageKey;
        lock (this._gate)
        {
            normalized = this.NormalizeLocked(entry);
            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
            this.AddToCacheLocked(normalized);
        }

        if (persistence is null)
        {
            return true;
        }

        try
        {
            persistence.AppendRows(storageKey, [normalized]);
            return true;
        }
#pragma warning disable CA1031 // Keep failed immediate write in retry buffer with identical row ID.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            lock (this._gate)
            {
                this._retryBuffer.Add(normalized);
            }

            this._logger?.LogWarning(ex, "Immediate activity log write failed for row {RowId}; buffered for retry.", normalized.RowId);
            return true;
        }
    }

    /// <summary>Flushes up to <see cref="FlushBatchSize"/> events (retry buffer first, then gameplay queue) and logs warnings for dropped events or write failures.</summary>
    /// <returns>The number of rows successfully persisted (or cached in memory-only mode).</returns>
    public int FlushBatch()
    {
        List<ActivityLogEntry> batch;
        long dropped;
        IActivityLogPersistence? persistence;
        string storageKey;

        lock (this._gate)
        {
            dropped = this._droppedSinceLastFlush;
            this._droppedSinceLastFlush = 0;

            batch = new List<ActivityLogEntry>(Math.Min(FlushBatchSize, this._retryBuffer.Count + this._queue.Count));
            if (this._retryBuffer.Count > 0)
            {
                var retryTake = Math.Min(FlushBatchSize, this._retryBuffer.Count);
                for (var i = 0; i < retryTake; i++)
                {
                    batch.Add(this._retryBuffer[i]);
                }

                this._retryBuffer.RemoveRange(0, retryTake);
            }

            while (batch.Count < FlushBatchSize && this._queue.Count > 0)
            {
                batch.Add(this._queue.Dequeue());
            }

            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
        }

        if (dropped > 0)
        {
            this._logger?.LogWarning(
                "Activity log queue reached capacity ({Capacity}); {DroppedCount} event(s) were discarded before flush.",
                QueueCapacity,
                dropped);
        }

        this.FlushPublicItemTrailBestEffort();

        if (batch.Count == 0)
        {
            return 0;
        }

        if (persistence is null)
        {
            lock (this._gate)
            {
                foreach (var row in batch)
                {
                    this.AddToCacheLocked(row);
                }
            }

            return batch.Count;
        }

        try
        {
            persistence.AppendRows(storageKey, batch);
            lock (this._gate)
            {
                foreach (var row in batch)
                {
                    this.AddToCacheLocked(row);
                }
            }

            return batch.Count;
        }
#pragma warning disable CA1031 // Preserve exact row IDs in retry buffer on transient write failure.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            lock (this._gate)
            {
                this._retryBuffer.InsertRange(0, batch);
            }

            this._logger?.LogWarning(
                ex,
                "Failed to flush {Count} activity log row(s) to '{StorageKey}'; retaining identical row IDs for retry on next tick.",
                batch.Count,
                storageKey);
            return 0;
        }
    }

    /// <summary>Runs a background maintenance tick: flushes pending rows and runs retention archival every 6 hours.</summary>
    /// <param name="nowUtc">Optional UTC timestamp; defaults to the configured clock.</param>
    public void Tick(DateTime? nowUtc = null)
    {
        var effectiveNow = ToUtc(nowUtc ?? this._clock.UtcNow);
        _ = this.FlushBatch();
        _ = this.TryArchive(effectiveNow, force: false);
    }

    /// <summary>Runs retention archival when due (every <see cref="ArchiveInterval"/>) or when forced, pruning expired entries from the in-memory cache.</summary>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="force">Whether to bypass the 6-hour interval check.</param>
    /// <returns>The number of rows archived (persisted + pruned).</returns>
    public int TryArchive(DateTime nowUtc, bool force = false)
    {
        var effectiveNow = ToUtc(nowUtc);
        IActivityLogPersistence? persistence;
        string storageKey;
        int retentionDays;

        lock (this._gate)
        {
            if (!force && this._lastArchiveUtc is { } last && effectiveNow - last < ArchiveInterval)
            {
                return 0;
            }

            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
            retentionDays = this.Settings.EffectiveActiveRetentionDays;
        }

        var cutoffUtc = effectiveNow.AddDays(-retentionDays);
        var archivedPersisted = 0;

        if (persistence is not null)
        {
            try
            {
                archivedPersisted = persistence.ArchiveExpired(storageKey, ActivityLogSettings.GetArchiveStorageKey(storageKey), effectiveNow, cutoffUtc);
            }
#pragma warning disable CA1031 // Log warning and leave _lastArchiveUtc unchanged so archival retries next tick.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                this._logger?.LogWarning(ex, "Activity log archival failed for '{StorageKey}'; will retry on the next tick.", storageKey);
                return 0;
            }
        }

        var prunedCache = 0;
        lock (this._gate)
        {
            this._lastArchiveUtc = effectiveNow;
            var node = this._cache.First;
            while (node is not null)
            {
                var next = node.Next;
                var entry = node.Value;
                if ((entry.ExpiresAtUtc != default && entry.ExpiresAtUtc <= effectiveNow)
                    || entry.TimestampUtc <= cutoffUtc)
                {
                    this._cache.Remove(node);
                    this._cacheById.Remove(entry.RowId);
                    prunedCache++;
                }

                node = next;
            }
        }

        this.PrunePublicItemTrailBestEffort(effectiveNow);
        return Math.Max(archivedPersisted, prunedCache);
    }

    /// <summary>Switches the active storage key after a best-effort flush of the old store, logging a warning if flushing fails.</summary>
    /// <param name="newStorageKey">The new shared storage key.</param>
    /// <returns><c>true</c> if the old store flushed cleanly (or had nothing pending); <c>false</c> if flushing the old store failed before switching.</returns>
    public bool SwitchStorageKey(string newStorageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newStorageKey);
        var cleanKey = newStorageKey.Trim();

        var oldFlushedCleanly = true;
        var hasPending = true;
        while (hasPending)
        {
            int beforeRetry;
            int beforeQueue;
            lock (this._gate)
            {
                beforeRetry = this._retryBuffer.Count;
                beforeQueue = this._queue.Count;
                if (beforeRetry == 0 && beforeQueue == 0)
                {
                    break;
                }
            }

            var flushed = this.FlushBatch();
            if (flushed == 0)
            {
                oldFlushedCleanly = false;
                this._logger?.LogWarning(
                    "Best-effort flush of old activity log store '{OldKey}' failed while switching to '{NewKey}'.",
                    this.GetEffectiveStorageKey(),
                    cleanKey);
                break;
            }

            lock (this._gate)
            {
                hasPending = this._retryBuffer.Count > 0 || this._queue.Count > 0;
            }
        }

        lock (this._gate)
        {
            this.Settings.StorageKey = cleanKey;
            this._cache.Clear();
            this._cacheById.Clear();
            this._lastArchiveUtc = null;
            this.AdvanceRowIdSeedLocked();
        }

        return oldFlushedCleanly;
    }

    /// <summary>
    /// Queries combined queued, retry-buffered, and persisted rows (deduplicated by <see cref="ActivityLogEntry.RowId"/>),
    /// ordered newest first (<see cref="ActivityLogEntry.TimestampUtc"/> desc, <see cref="ActivityLogEntry.RowId"/> desc).
    /// </summary>
    /// <param name="query">The query filters.</param>
    /// <returns>The matching activity log entries.</returns>
    public IReadOnlyList<ActivityLogEntry> Query(ActivityLogQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var byRowId = this.LoadCombinedDeduplicated(out var corruptSkipped);
        if (corruptSkipped > 0)
        {
            this._logger?.LogWarning("Skipped {Count} corrupt activity log row(s) while reading '{StorageKey}'.", corruptSkipped, this.GetEffectiveStorageKey());
        }

        var fromUtc = query.FromUtc.HasValue ? ToUtc(query.FromUtc.Value) : (DateTime?)null;
        var toUtc = query.ToUtc.HasValue ? ToUtc(query.ToUtc.Value) : (DateTime?)null;

        IEnumerable<ActivityLogEntry> filtered = byRowId.Values;
        if (query.ExcludeBots)
        {
            filtered = filtered.Where(static e => !e.IsBot);
        }

        if (query.RequireNonBlankAccount)
        {
            filtered = filtered.Where(static e => !string.IsNullOrWhiteSpace(e.Account));
        }

        if (query.Kind is { } kind)
        {
            filtered = filtered.Where(e => e.Kind == kind);
        }

        if (query.AllowedKinds is { Count: > 0 } allowedKinds)
        {
            filtered = filtered.Where(e => allowedKinds.Contains(e.Kind));
        }

        if (!string.IsNullOrWhiteSpace(query.CombatMode))
        {
            var mode = query.CombatMode.Trim();
            filtered = filtered.Where(e => string.Equals(e.CombatMode, mode, StringComparison.OrdinalIgnoreCase));
        }

        if (fromUtc.HasValue)
        {
            filtered = filtered.Where(e => e.TimestampUtc >= fromUtc.Value);
        }

        if (toUtc.HasValue)
        {
            filtered = filtered.Where(e => e.TimestampUtc <= toUtc.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Account))
        {
            var acct = query.Account.Trim();
            if (!string.IsNullOrWhiteSpace(query.PartnerAccount))
            {
                var partner = query.PartnerAccount.Trim();
                filtered = filtered.Where(e => MatchesUnorderedPairSubstring(e.Account, e.PartnerAccount, acct, partner));
            }
            else
            {
                filtered = filtered.Where(e =>
                    e.Account.Contains(acct, StringComparison.OrdinalIgnoreCase)
                    || (e.PartnerAccount is not null && e.PartnerAccount.Contains(acct, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (query.AccountPair is { } pair)
        {
            var a = pair.First.Trim();
            var b = pair.Second.Trim();
            filtered = filtered.Where(e => MatchesUnorderedPair(e.Account, e.PartnerAccount, a, b));
        }

        if (!string.IsNullOrWhiteSpace(query.Character))
        {
            var ch = query.Character.Trim();
            filtered = filtered.Where(e =>
                e.Character.Contains(ch, StringComparison.OrdinalIgnoreCase)
                || (e.PartnerCharacter is not null && e.PartnerCharacter.Contains(ch, StringComparison.OrdinalIgnoreCase)));
        }

        if (query.ExcludedAccounts is { Count: > 0 } excludedAccounts)
        {
            filtered = filtered.Where(e =>
                !excludedAccounts.Contains(e.Account)
                && (e.PartnerAccount is null || !excludedAccounts.Contains(e.PartnerAccount)));
        }

        if (query.ExcludedCharacters is { Count: > 0 } excludedCharacters)
        {
            filtered = filtered.Where(e =>
                !excludedCharacters.Contains(e.Character)
                && (e.PartnerCharacter is null || !excludedCharacters.Contains(e.PartnerCharacter)));
        }

        if (query.OriginSerial is { } serial)
        {
            filtered = filtered.Where(e => HasOriginSerial(e, serial));
        }

        if (!string.IsNullOrWhiteSpace(query.ItemText))
        {
            var text = query.ItemText.Trim();
            filtered = filtered.Where(e => MatchesItemText(e, text));
        }

        var ordered = filtered
            .OrderByDescending(static e => e.TimestampUtc)
            .ThenByDescending(static e => e.RowId);

        var offset = Math.Max(0, query.Offset);
        var paged = offset > 0 ? ordered.Skip(offset) : ordered;

        if (query.Unlimited)
        {
            return paged.ToArray();
        }

        var limit = Math.Clamp(query.Limit ?? DefaultQueryLimit, 1, MaxQueryLimit);
        return paged.Take(limit).ToArray();
    }

    /// <summary>Fast paged lookup for the most recent entries (<c>1..101</c> rows).</summary>
    /// <param name="pageSize">Requested page size (clamped to <c>1..101</c>).</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="excludeBots">Whether to exclude bot entries.</param>
    /// <returns>The newest-first page.</returns>
    public IReadOnlyList<ActivityLogEntry> GetRecentPage(int pageSize = 25, int offset = 0, bool excludeBots = true)
        => this.Query(new ActivityLogQuery
        {
            Limit = Math.Clamp(pageSize, 1, MaxFastPageRows),
            Offset = Math.Max(0, offset),
            ExcludeBots = excludeBots,
        });

    /// <summary>Fast paged lookup for a single item's history by origin serial (<c>1..101</c> rows).</summary>
    /// <param name="originSerial">The permanent item origin serial.</param>
    /// <param name="pageSize">Requested page size (clamped to <c>1..101</c>).</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="excludeBots">Whether to exclude bot entries.</param>
    /// <returns>The newest-first item history page.</returns>
    public IReadOnlyList<ActivityLogEntry> GetItemHistoryPage(Guid originSerial, int pageSize = 25, int offset = 0, bool excludeBots = true)
        => this.Query(new ActivityLogQuery
        {
            OriginSerial = originSerial,
            Limit = Math.Clamp(pageSize, 1, MaxFastPageRows),
            Offset = Math.Max(0, offset),
            ExcludeBots = excludeBots,
        });

    /// <summary>Fast paged lookup filtered by combat mode (<c>1..101</c> rows).</summary>
    /// <param name="combatMode">The combat mode (e.g., field, duel, arena, castle siege, mini-game, guild war).</param>
    /// <param name="pageSize">Requested page size (clamped to <c>1..101</c>).</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="excludeBots">Whether to exclude bot entries.</param>
    /// <returns>The newest-first combat mode page.</returns>
    public IReadOnlyList<ActivityLogEntry> GetCombatModePage(string combatMode, int pageSize = 25, int offset = 0, bool excludeBots = true)
        => this.Query(new ActivityLogQuery
        {
            CombatMode = combatMode,
            Limit = Math.Clamp(pageSize, 1, MaxFastPageRows),
            Offset = Math.Max(0, offset),
            ExcludeBots = excludeBots,
        });

    /// <summary>Counts archived rows strictly older than <paramref name="olderThanDays"/> days (clamped to <c>1..3,650</c>).</summary>
    /// <param name="olderThanDays">Retention threshold in days.</param>
    /// <param name="nowUtc">Reference UTC timestamp.</param>
    /// <returns>The preview count and computed UTC cutoff.</returns>
    public (int Count, DateTime CutoffUtc) PreviewArchivedCleanup(int olderThanDays, DateTime nowUtc)
    {
        var days = Math.Clamp(olderThanDays, ActivityLogSettings.MinAllowedRetentionDays, ActivityLogSettings.MaxAllowedRetentionDays);
        var cutoffUtc = ToUtc(nowUtc).AddDays(-days);
        IActivityLogPersistence? persistence;
        string storageKey;
        lock (this._gate)
        {
            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
        }

        if (persistence is null)
        {
            return (0, cutoffUtc);
        }

        var count = persistence.CountArchivedOlderThan(ActivityLogSettings.GetArchiveStorageKey(storageKey), cutoffUtc);
        return (count, cutoffUtc);
    }

    /// <summary>Deletes archived rows strictly older than <paramref name="olderThanDays"/> days (clamped to <c>1..3,650</c>).</summary>
    /// <param name="olderThanDays">Retention threshold in days.</param>
    /// <param name="nowUtc">Reference UTC timestamp.</param>
    /// <returns>The number of archived rows deleted.</returns>
    public int DeleteArchivedOlderThan(int olderThanDays, DateTime nowUtc)
    {
        var days = Math.Clamp(olderThanDays, ActivityLogSettings.MinAllowedRetentionDays, ActivityLogSettings.MaxAllowedRetentionDays);
        var cutoffUtc = ToUtc(nowUtc).AddDays(-days);
        IActivityLogPersistence? persistence;
        string storageKey;
        lock (this._gate)
        {
            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
        }

        if (persistence is null)
        {
            return 0;
        }

        return persistence.DeleteArchivedOlderThan(ActivityLogSettings.GetArchiveStorageKey(storageKey), cutoffUtc);
    }

    private static DateTime ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static bool MatchesUnorderedPair(string account, string? partnerAccount, string a, string b)
    {
        if (partnerAccount is null)
        {
            return false;
        }

        return (string.Equals(account, a, StringComparison.OrdinalIgnoreCase) && string.Equals(partnerAccount, b, StringComparison.OrdinalIgnoreCase))
            || (string.Equals(account, b, StringComparison.OrdinalIgnoreCase) && string.Equals(partnerAccount, a, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesUnorderedPairSubstring(string account, string? partnerAccount, string a, string b)
    {
        if (partnerAccount is null)
        {
            return false;
        }

        return (account.Contains(a, StringComparison.OrdinalIgnoreCase) && partnerAccount.Contains(b, StringComparison.OrdinalIgnoreCase))
            || (account.Contains(b, StringComparison.OrdinalIgnoreCase) && partnerAccount.Contains(a, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasOriginSerial(ActivityLogEntry entry, Guid serial)
    {
        if (entry.OriginSerials.Contains(serial))
        {
            return true;
        }

        return entry.BeforeItems.Any(s => s.Serial == serial)
            || entry.AfterItems.Any(s => s.Serial == serial);
    }

    private static bool MatchesItemText(ActivityLogEntry entry, string text)
    {
        if (entry.ItemSummary.Contains(text, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (entry.LegacyItemIds is not null && entry.LegacyItemIds.Contains(text, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (entry.OriginSerials.Any(s => s.ToString().Contains(text, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (entry.BeforeItems.Any(s => s.Description.Contains(text, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return entry.AfterItems.Any(s => s.Description.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private bool ShouldAccept(ActivityLogEntry entry)
    {
        if (!this.Settings.Enabled || entry.IsBot)
        {
            return false;
        }

        if (this.Settings.OnlyValuableFloorDropsAndPickups
            && entry.Kind is ActivityEventKind.FloorDrop or ActivityEventKind.FloorPickup or ActivityEventKind.Loot
            && !ValuableItemFilter.IsEntryValuable(entry, this.Settings.EffectiveMinValuableUpgradeLevel))
        {
            return false;
        }

        return true;
    }

    private string GetEffectiveStorageKey()
        => string.IsNullOrWhiteSpace(this.Settings.StorageKey)
            ? ActivityLogSettings.DefaultStorageKey
            : this.Settings.StorageKey.Trim();

    private ActivityLogEntry NormalizeLocked(ActivityLogEntry entry)
    {
        var rowId = entry.RowId > 0 ? entry.RowId : ++this._nextRowId;
        if (rowId > this._nextRowId)
        {
            this._nextRowId = rowId;
        }

        var timestampUtc = entry.TimestampUtc == default ? ToUtc(this._clock.UtcNow) : ToUtc(entry.TimestampUtc);
        var expiresAtUtc = entry.ExpiresAtUtc == default
            ? timestampUtc.AddDays(this.Settings.EffectiveActiveRetentionDays)
            : ToUtc(entry.ExpiresAtUtc);

        return entry with
        {
            RowId = rowId,
            TimestampUtc = timestampUtc,
            ExpiresAtUtc = expiresAtUtc,
            BeforeItems = ActivityItemSnapshot.Cap(entry.BeforeItems),
            AfterItems = ActivityItemSnapshot.Cap(entry.AfterItems),
            OriginSerials = entry.OriginSerials ?? [],
        };
    }

    private void AddToCacheLocked(ActivityLogEntry entry)
    {
        if (this._cacheById.TryGetValue(entry.RowId, out var existingNode))
        {
            existingNode.Value = entry;
            return;
        }

        var node = this._cache.AddLast(entry);
        this._cacheById[entry.RowId] = node;
        while (this._cache.Count > MemoryCacheCap && this._cache.First is { } oldest)
        {
            this._cache.RemoveFirst();
            this._cacheById.Remove(oldest.Value.RowId);
        }
    }

    private void AdvanceRowIdSeedLocked()
    {
        if (this._persistence is null)
        {
            return;
        }

        try
        {
            var rows = this._persistence.ReadRows(this.GetEffectiveStorageKey(), out _);
            foreach (var row in rows)
            {
                if (row.RowId > this._nextRowId)
                {
                    this._nextRowId = row.RowId;
                }
            }
        }
#pragma warning disable CA1031 // Best-effort seed scan must not break startup.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger?.LogWarning(ex, "Could not scan persisted activity log rows to seed row IDs.");
        }
    }

    private void FlushPublicItemTrailBestEffort()
    {
        PublicItemTrailStore? trailStore;
        lock (this._gate)
        {
            trailStore = this._publicItemTrailStore;
        }

        if (trailStore is null)
        {
            return;
        }

        try
        {
            trailStore.FlushQueue(FlushBatchSize);
        }
#pragma warning disable CA1031 // Public trail disk failure must never stall activity logging or gameplay.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger?.LogWarning(ex, "Public item trail flush failed; continuing gameplay.");
        }
    }

    private void PrunePublicItemTrailBestEffort(DateTime nowUtc)
    {
        PublicItemTrailStore? trailStore;
        lock (this._gate)
        {
            trailStore = this._publicItemTrailStore;
        }

        if (trailStore is null)
        {
            return;
        }

        try
        {
            trailStore.RetentionDays = this.Settings.EffectivePublicItemTrailRetentionDays;
            trailStore.PruneExpired(nowUtc);
        }
#pragma warning disable CA1031 // Public trail pruning failure must never stall maintenance ticks.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger?.LogWarning(ex, "Public item trail retention pruning failed.");
        }
    }

    private Dictionary<long, ActivityLogEntry> LoadCombinedDeduplicated(out int corruptSkipped)
    {
        corruptSkipped = 0;
        var combined = new Dictionary<long, ActivityLogEntry>();
        IActivityLogPersistence? persistence;
        string storageKey;

        lock (this._gate)
        {
            persistence = this._persistence;
            storageKey = this.GetEffectiveStorageKey();
            foreach (var cached in this._cache)
            {
                combined[cached.RowId] = cached;
            }
        }

        if (persistence is not null)
        {
            var persisted = persistence.ReadRows(storageKey, out corruptSkipped);
            foreach (var row in persisted)
            {
                combined[row.RowId] = row;
            }
        }

        lock (this._gate)
        {
            foreach (var retry in this._retryBuffer)
            {
                combined[retry.RowId] = retry;
            }

            foreach (var queued in this._queue)
            {
                combined[queued.RowId] = queued;
            }
        }

        return combined;
    }
}
