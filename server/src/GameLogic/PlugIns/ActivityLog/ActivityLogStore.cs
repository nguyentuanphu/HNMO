// <copyright file="ActivityLogStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ActivityLog;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.Persistence;

/// <summary>
/// Persists and queries <see cref="ActivityLogEntry"/> records per row in <c>hnmo.player_feature_state</c>
/// (<see cref="IHnmoPlayerStateRowBackend"/>) using <c>activityLog.entry</c> feature keys.
/// </summary>
public sealed class ActivityLogStore
{
    /// <summary>Feature key stored in <c>hnmo.player_feature_state</c>.</summary>
    public const string FeatureKey = "activityLog.entry";

    internal const int BatchSize = 256;
    internal const int QueueCapacity = 4096;
    internal const int MaxCachedEntries = 50_000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, Lazy<ActivityLogStore>> Stores = new(PathComparer);
    private static long _sequence;

    private readonly object _gate = new();
    private readonly string _resolvedStatePath;
    private readonly Dictionary<string, ActivityLogEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime?> _entryExpiries = new(StringComparer.Ordinal);
    private readonly SortedSet<(DateTime TimestampUtc, string Id)> _entryOrder = new(EntryOrderComparer.Instance);
    private readonly ConcurrentQueue<(ActivityLogEntry Entry, int RetentionDays)> _pending = new();
    private readonly List<(ActivityLogEntry Entry, int RetentionDays)> _retry = new(BatchSize);
    private IHnmoPlayerStateRowBackend? _loadedBackend;
    private int _pendingCount;
    private int _rejected;

    internal int CachedEntryCount
    {
        get
        {
            lock (this._gate)
            {
                return this._entries.Count;
            }
        }
    }

    internal IReadOnlyList<string> GetCachedEntryIds()
    {
        lock (this._gate)
        {
            return this._entries.Keys.ToList();
        }
    }

    internal ActivityLogStore(string resolvedStatePath)
    {
        this._resolvedStatePath = resolvedStatePath;
    }

    /// <summary>Gets the resolved store path used to bind the row backend.</summary>
    public string FilePath => this._resolvedStatePath;

    /// <summary>
    /// Opens or returns the shared <see cref="ActivityLogStore"/> bound to the same database/store path as <paramref name="fileName"/>.
    /// </summary>
    /// <param name="fileName">State file key or path (defaults to <see cref="HnmoStateStore.StateFileName"/>).</param>
    /// <returns>The store instance.</returns>
    public static ActivityLogStore Open(string? fileName = null)
    {
        var key = string.IsNullOrWhiteSpace(fileName) ? HnmoStateStore.StateFileName : fileName.Trim();
        var resolved = HnmoStateStore.ResolveStateFilePath(key) ?? Path.GetFullPath(HnmoStateStore.StateFileName);
        return Stores.GetOrAdd(resolved, p => new Lazy<ActivityLogStore>(() => new ActivityLogStore(p), true)).Value;
    }

    /// <summary>Clears cached store wrappers (tests only).</summary>
    public static void ResetForTests() => Stores.Clear();

    /// <summary>
    /// Appends an entry and persists it immediately as an individual row in <see cref="IHnmoPlayerStateRowBackend"/>.
    /// </summary>
    /// <param name="entry">The activity entry.</param>
    /// <param name="retentionDays">Active retention window in days before automated archival.</param>
    public void Append(ActivityLogEntry entry, int retentionDays = 30)
    {
        var pending = (Normalize(entry), retentionDays);
        lock (this._gate)
        {
            this.WriteBatchLocked([pending]);
        }
    }

    /// <summary>Queues a gameplay event without calling the persistence backend.</summary>
    /// <param name="entry">The activity snapshot.</param>
    /// <param name="retentionDays">Active retention in days at the time of the event.</param>
    /// <returns>Whether the bounded queue accepted the event.</returns>
    public bool Enqueue(ActivityLogEntry entry, int retentionDays)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (Interlocked.Increment(ref this._pendingCount) > QueueCapacity)
        {
            Interlocked.Decrement(ref this._pendingCount);
            Interlocked.Increment(ref this._rejected);
            return false;
        }

        this._pending.Enqueue((Normalize(entry), retentionDays));
        return true;
    }

    internal static void FlushAllPending(ILogger logger)
    {
        foreach (var instance in Stores.Values)
        {
            if (!instance.IsValueCreated)
            {
                continue;
            }

            try
            {
                instance.Value.FlushPending(logger);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Activity log batch could not be stored. Queued records will be retried.");
            }
        }
    }

    internal int FlushPending(ILogger logger)
    {
        var rejected = Interlocked.Exchange(ref this._rejected, 0);
        if (rejected > 0)
        {
            logger.LogWarning("Activity log queue was full and discarded {Count} gameplay events.", rejected);
        }

        return this.FlushPending();
    }

    internal int FlushPending()
    {
        if (Volatile.Read(ref this._pendingCount) == 0 || !Monitor.TryEnter(this._gate))
        {
            return 0;
        }

        try
        {
            var written = 0;
            while (written < QueueCapacity)
            {
                if (this._retry.Count == 0)
                {
                    while (this._retry.Count < BatchSize && this._pending.TryDequeue(out var pending))
                    {
                        this._retry.Add(pending);
                    }
                }

                if (this._retry.Count == 0)
                {
                    break;
                }

                // Keep the same row IDs if the database fails or acknowledgement is lost.
                this.WriteBatchLocked(this._retry);
                written += this._retry.Count;
                Interlocked.Add(ref this._pendingCount, -this._retry.Count);
                this._retry.Clear();
            }

            return written;
        }
        finally
        {
            Monitor.Exit(this._gate);
        }
    }

    /// <summary>
    /// Queries activity entries matching <paramref name="query"/>, ordered newest-first.
    /// </summary>
    /// <param name="query">Optional filter criteria.</param>
    /// <returns>Matching entries.</returns>
    public IReadOnlyList<ActivityLogEntry> Query(ActivityLogQuery? query = null)
    {
        query ??= new ActivityLogQuery();
        var max = query.Unlimited
            ? int.MaxValue
            : Math.Clamp(query.MaxResults <= 0 ? 200 : query.MaxResults, 1, 2000);

        lock (this._gate)
        {
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
            var pending = this._retry.Concat(this._pending).Select(entry => entry.Entry).ToList();
            IEnumerable<ActivityLogEntry> stored;
            if (backend is IHnmoPlayerStateRowQueryBackend queryBackend)
            {
                this.ClearCacheLocked();
                this._loadedBackend = null;
                backend.EnsureSchema();
                stored = LoadMatchingEntries(queryBackend, query, max, pending.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal))
                    ?? LoadEntriesFromBackend(backend);
            }
            else
            {
                this.EnsureLoadedLocked(refreshSharedBackend: true);
                stored = this._entries.Values;
            }

            return NewestFirst(ApplyFilters(pending.Concat(stored).DistinctBy(entry => entry.Id), query))
                .Take(max)
                .ToList();
        }
    }

    private static IEnumerable<ActivityLogEntry> NewestFirst(IEnumerable<ActivityLogEntry> entries)
        => entries
            .OrderByDescending(e => e.TimestampUtc)
            .ThenByDescending(e => e.Id, StringComparer.Ordinal);

    private static IEnumerable<ActivityLogEntry> ApplyFilters(IEnumerable<ActivityLogEntry> seq, ActivityLogQuery query)
    {
        var account = query.Account?.Trim();
        var pairAccount = query.PairAccount?.Trim();
        var character = query.Character?.Trim();
        var item = query.Item?.Trim();

        if (query.Kind is { } kind)
        {
            seq = seq.Where(e => e.Kind == kind);
        }

        if (query.AllowedKinds is { Count: > 0 } allowedKinds)
        {
            seq = seq.Where(e => allowedKinds.Contains(e.Kind));
        }

        if (query.RequireAccount)
        {
            seq = seq.Where(e => !string.IsNullOrWhiteSpace(e.Account));
        }

        if (query.ExcludeBots)
        {
            seq = seq.Where(e => !e.IsBot);
        }

        if (query.ExcludedAccounts is { Count: > 0 } excludedAccounts)
        {
            seq = seq.Where(e => !MatchesExcludedAccount(e, excludedAccounts));
        }

        if (query.PvpMode is { } mode)
        {
            seq = seq.Where(entry => entry.PvpMode == mode);
        }

        if (query.FromUtc is { } fromUtc)
        {
            var from = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
            seq = seq.Where(e => e.TimestampUtc >= from);
        }

        if (query.ToUtc is { } toUtc)
        {
            var to = DateTime.SpecifyKind(toUtc, DateTimeKind.Utc);
            seq = seq.Where(e => e.TimestampUtc <= to);
        }

        if (!string.IsNullOrEmpty(account) && !string.IsNullOrEmpty(pairAccount))
        {
            // Exactly these two accounts, in both directions (e.g. who traded or fought with whom).
            seq = seq.Where(e => IsPair(e, account, pairAccount) || IsPair(e, pairAccount, account));
        }
        else if (!string.IsNullOrEmpty(account))
        {
            seq = seq.Where(e =>
                e.Account.Contains(account, StringComparison.OrdinalIgnoreCase) ||
                e.PartnerAccount.Contains(account, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(character))
        {
            seq = seq.Where(e =>
                e.Character.Contains(character, StringComparison.OrdinalIgnoreCase) ||
                e.PartnerCharacter.Contains(character, StringComparison.OrdinalIgnoreCase));
        }

        if (query.ItemSerial is { } origin)
        {
            var serial = origin.ToString("N");
            seq = seq.Where(entry => HasSerial(entry, serial));
        }

        if (!string.IsNullOrEmpty(item))
        {
            seq = seq.Where(e =>
                e.ItemSummary.Contains(item, StringComparison.OrdinalIgnoreCase) ||
                e.ItemIds.Contains(item, StringComparison.OrdinalIgnoreCase) ||
                e.ItemSerials.Contains(item, StringComparison.OrdinalIgnoreCase) ||
                e.Details.Contains(item, StringComparison.OrdinalIgnoreCase));
        }

        return seq;
    }

    /// <summary>
    /// Reads the newest stored entries which match the query page by page, so that the database filters before anything is
    /// loaded, and reading ends as soon as no older row can belong to the result.
    /// </summary>
    /// <param name="backend">The backend.</param>
    /// <param name="query">The query.</param>
    /// <param name="max">The maximum number of results.</param>
    /// <param name="pendingIds">The ids of the entries which aren't written yet and replace a stored entry of the same id.</param>
    /// <returns>At least the newest <paramref name="max"/> matches, or null if the backend can't filter.</returns>
    private static List<ActivityLogEntry>? LoadMatchingEntries(IHnmoPlayerStateRowQueryBackend backend, ActivityLogQuery query, int max, IReadOnlySet<string> pendingIds)
    {
        var filter = new HnmoActivityRowFilter(
            (int?)query.Kind,
            (int?)query.PvpMode,
            query.FromUtc,
            query.ToUtc,
            query.Account?.Trim(),
            query.PairAccount?.Trim(),
            query.Character?.Trim(),
            query.Item?.Trim(),
            query.ItemSerial);

        // One more than needed, to see in the first page that the next row is older.
        var pageSize = Math.Clamp(max, 99, 2000) + 1;
        var matches = new List<ActivityLogEntry>();
        HnmoFeatureRow? last = null;
        while (true)
        {
            if (backend.LoadActivityFilteredPage(filter, last, pageSize) is not { } page)
            {
                return null;
            }

            matches.AddRange(ApplyFilters(ParseEntries(page).Where(entry => !pendingIds.Contains(entry.Id)), query));
            if (page.Count < pageSize)
            {
                return matches;
            }

            last = page[^1];
            if (matches.Count >= max)
            {
                // The database keeps microseconds, an entry has 10 times finer ticks: rows of the same microsecond can be in another order.
                matches = NewestFirst(matches).Take(max).ToList();
                if (last.UpdatedAtUtc.AddMicroseconds(1) < matches[^1].TimestampUtc)
                {
                    return matches;
                }
            }
        }
    }

    private static bool IsPair(ActivityLogEntry entry, string actor, string partner)
        => string.Equals(entry.Account, actor, StringComparison.OrdinalIgnoreCase)
           && string.Equals(entry.PartnerAccount, partner, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the newest active rows using a bounded feature page on the production backend.</summary>
    /// <param name="fromUtc">The beginning of the current retention window.</param>
    /// <param name="limit">The maximum number of rows, between 1 and 101.</param>
    /// <returns>The recent activity entries.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryRecent(DateTime fromUtc, int limit)
        => this.QueryRecent(fromUtc, limit, false, null, null, false);

    /// <summary>Reads the newest active rows with optional query-level bot, kind, and account filtering before limiting.</summary>
    /// <param name="fromUtc">The beginning of the current retention window.</param>
    /// <param name="limit">The maximum number of rows, between 1 and 101.</param>
    /// <param name="excludeBots">Whether bot rows are excluded in the query before applying <paramref name="limit"/>.</param>
    /// <param name="excludedAccounts">Optional case-insensitive bot login/character keys to exclude in the query.</param>
    /// <param name="allowedKinds">Optional allowed activity kinds to filter in the query.</param>
    /// <param name="requireAccount">Whether rows with blank accounts are excluded before limiting.</param>
    /// <returns>The recent activity entries.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryRecent(
        DateTime fromUtc,
        int limit,
        bool excludeBots,
        IReadOnlySet<string>? excludedAccounts = null,
        IReadOnlySet<ActivityKind>? allowedKinds = null,
        bool requireAccount = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        var hasFilters = excludeBots || excludedAccounts is { Count: > 0 } || allowedKinds is { Count: > 0 } || requireAccount;
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
        if (!hasFilters && backend is IHnmoPlayerStateRowQueryBackend plainIndexed)
        {
            var entries = new List<ActivityLogEntry>(limit);
            foreach (var row in plainIndexed.LoadScopePage(FeatureKey, string.Empty, 0, limit))
            {
                if (row.UpdatedAtUtc < fromUtc)
                {
                    break;
                }

                try
                {
                    if (JsonSerializer.Deserialize<ActivityLogEntry>(row.PayloadJson, JsonOptions) is { } entry)
                    {
                        entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // A corrupt row does not prevent the remaining results from being read.
                }
            }

            return entries;
        }

        if (backend is IHnmoPlayerStateRowQueryBackend indexed
            && indexed.LoadActivityRecentPage(fromUtc, limit, excludeBots, excludedAccounts, allowedKinds?.Select(k => (int)k).ToArray(), requireAccount) is { } rows)
        {
            return ParseRows(rows, fromUtc, entry => MatchesFilter(entry, excludeBots, excludedAccounts, allowedKinds, requireAccount));
        }

        return this.Query(new ActivityLogQuery
        {
            FromUtc = fromUtc,
            MaxResults = limit,
            ExcludeBots = excludeBots,
            ExcludedAccounts = excludedAccounts,
            AllowedKinds = allowedKinds,
            RequireAccount = requireAccount,
        });
    }

    /// <summary>Gets matching activity rows for one real serial within the current retention window.</summary>
    /// <param name="serial">The origin item serial.</param>
    /// <param name="fromUtc">The inclusive UTC retention cutoff.</param>
    /// <param name="limit">The maximum number of records, between 1 and 101.</param>
    /// <returns>The matching active rows, newest first.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryItemHistory(Guid serial, DateTime fromUtc, int limit)
        => this.QueryItemHistory(serial, fromUtc, limit, false, null, null, false);

    /// <summary>Gets matching activity rows for one real serial with optional query-level bot filtering before limiting.</summary>
    /// <param name="serial">The origin item serial.</param>
    /// <param name="fromUtc">The inclusive UTC retention cutoff.</param>
    /// <param name="limit">The maximum number of records, between 1 and 101.</param>
    /// <param name="excludeBots">Whether bot rows are excluded in the query before applying <paramref name="limit"/>.</param>
    /// <param name="excludedAccounts">Optional case-insensitive bot login/character keys to exclude in the query.</param>
    /// <param name="allowedKinds">Optional allowed activity kinds to filter in the query.</param>
    /// <param name="requireAccount">Whether rows with blank accounts are excluded before limiting.</param>
    /// <returns>The matching active rows, newest first.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryItemHistory(
        Guid serial,
        DateTime fromUtc,
        int limit,
        bool excludeBots,
        IReadOnlySet<string>? excludedAccounts = null,
        IReadOnlySet<ActivityKind>? allowedKinds = null,
        bool requireAccount = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        if (serial == Guid.Empty)
        {
            return [];
        }

        var token = serial.ToString("N");
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
        if (backend is IHnmoPlayerStateRowQueryBackend indexed
            && indexed.LoadActivityItemPage(serial, fromUtc, limit, excludeBots, excludedAccounts, allowedKinds?.Select(k => (int)k).ToArray(), requireAccount) is { } rows)
        {
            return ParseRows(rows, fromUtc, entry => HasSerial(entry, token) && MatchesFilter(entry, excludeBots, excludedAccounts, allowedKinds, requireAccount));
        }

        return this.Query(new ActivityLogQuery
        {
            FromUtc = fromUtc,
            ItemSerial = serial,
            MaxResults = limit,
            ExcludeBots = excludeBots,
            ExcludedAccounts = excludedAccounts,
            AllowedKinds = allowedKinds,
            RequireAccount = requireAccount,
        });
    }

    /// <summary>Reads recorded player defeats for one exact combat mode during retention.</summary>
    /// <param name="mode">The mode recorded by combat at the time of the defeat.</param>
    /// <param name="fromUtc">The inclusive UTC retention cutoff.</param>
    /// <param name="limit">The maximum number of records, between 1 and 101.</param>
    /// <returns>Matching defeats, newest first.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryPvpKills(ActivityPvpMode mode, DateTime fromUtc, int limit)
        => this.QueryPvpKills(mode, fromUtc, limit, false, null);

    /// <summary>Reads recorded player defeats for one exact combat mode with optional query-level bot exclusion before limiting.</summary>
    /// <param name="mode">The mode recorded by combat at the time of the defeat.</param>
    /// <param name="fromUtc">The inclusive UTC retention cutoff.</param>
    /// <param name="limit">The maximum number of records, between 1 and 101.</param>
    /// <param name="excludeBots">Whether bot rows are excluded in the query before applying <paramref name="limit"/>.</param>
    /// <param name="excludedAccounts">Optional case-insensitive bot login/character keys to exclude in the query.</param>
    /// <returns>Matching defeats, newest first.</returns>
    public IReadOnlyList<ActivityLogEntry> QueryPvpKills(
        ActivityPvpMode mode,
        DateTime fromUtc,
        int limit,
        bool excludeBots,
        IReadOnlySet<string>? excludedAccounts = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        const ActivityKind kind = ActivityKind.PvpKill;
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
        if (backend is IHnmoPlayerStateRowQueryBackend indexed
            && indexed.LoadActivityCombatPage((int)kind, (int)mode, fromUtc, limit, excludeBots, excludedAccounts) is { } rows)
        {
            return ParseRows(rows, fromUtc, entry => entry.Kind == kind && entry.PvpMode == mode && MatchesFilter(entry, excludeBots, excludedAccounts, null, requireAccount: false));
        }

        return this.Query(new ActivityLogQuery
        {
            FromUtc = fromUtc,
            Kind = kind,
            PvpMode = mode,
            MaxResults = limit,
            ExcludeBots = excludeBots,
            ExcludedAccounts = excludedAccounts,
        });
    }

    private static bool MatchesFilter(
        ActivityLogEntry entry,
        bool excludeBots,
        IReadOnlySet<string>? excludedAccounts,
        IReadOnlySet<ActivityKind>? allowedKinds,
        bool requireAccount)
        => (!requireAccount || !string.IsNullOrWhiteSpace(entry.Account))
           && (allowedKinds is not { Count: > 0 } || allowedKinds.Contains(entry.Kind))
           && (!excludeBots || !entry.IsBot)
           && (excludedAccounts is not { Count: > 0 } || !MatchesExcludedAccount(entry, excludedAccounts));

    private static bool MatchesExcludedAccount(ActivityLogEntry entry, IReadOnlySet<string> excluded)
        => (!string.IsNullOrWhiteSpace(entry.Account) && excluded.Contains(entry.Account))
           || (!string.IsNullOrWhiteSpace(entry.PartnerAccount) && excluded.Contains(entry.PartnerAccount))
           || (!string.IsNullOrWhiteSpace(entry.Character) && excluded.Contains(entry.Character))
           || (!string.IsNullOrWhiteSpace(entry.PartnerCharacter) && excluded.Contains(entry.PartnerCharacter));

    private static bool HasSerial(ActivityLogEntry entry, string serial)
        => entry.ItemSerials?.Split(',').Contains(serial, StringComparer.Ordinal) is true;

    private static IReadOnlyList<ActivityLogEntry> ParseRows(IEnumerable<HnmoFeatureRow> rows, DateTime fromUtc, Func<ActivityLogEntry, bool> include)
    {
        var result = new List<ActivityLogEntry>();
        foreach (var row in rows)
        {
            try
            {
                if (JsonSerializer.Deserialize<ActivityLogEntry>(row.PayloadJson, JsonOptions) is { } entry
                    && entry.TimestampUtc >= fromUtc && include(entry))
                {
                    result.Add(entry);
                }
            }
            catch (JsonException)
            {
                // A corrupt historical row does not prevent other exact matches.
            }
        }

        return result;
    }

    /// <summary>
    /// Archives expired activity rows older than <paramref name="cutoffUtc"/> and prunes cached entries.
    /// </summary>
    /// <param name="cutoffUtc">Archival cutoff timestamp (UTC).</param>
    /// <returns>Number of archived rows.</returns>
    public int ArchiveExpired(DateTime cutoffUtc)
    {
        lock (this._gate)
        {
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
            var archived = backend.ArchiveExpired(cutoffUtc, FeatureKey);
            if (backend is IHnmoPlayerStateRowQueryBackend)
            {
                this.ClearCacheLocked();
                this._loadedBackend = null;
                return archived;
            }

            if (!ReferenceEquals(this._loadedBackend, backend))
            {
                this.ClearCacheLocked();
                this._loadedBackend = null;
            }
            else if (archived > 0)
            {
                this.PruneExpiredLocked(cutoffUtc);
            }

            return archived;
        }
    }

    private static ActivityLogEntry Normalize(ActivityLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var utc = entry.TimestampUtc == default
            ? DateTime.UtcNow
            : DateTime.SpecifyKind(entry.TimestampUtc, DateTimeKind.Utc);
        var id = string.IsNullOrWhiteSpace(entry.Id)
            ? $"{utc:yyyyMMddHHmmssfff}_{Interlocked.Increment(ref _sequence):D8}_{Guid.NewGuid():N}"[..40]
            : entry.Id;

        return new ActivityLogEntry
        {
            Id = id,
            TimestampUtc = utc,
            Kind = entry.Kind,
            Account = entry.Account ?? string.Empty,
            Character = entry.Character ?? string.Empty,
            PartnerAccount = entry.PartnerAccount ?? string.Empty,
            PartnerCharacter = entry.PartnerCharacter ?? string.Empty,
            ItemSummary = entry.ItemSummary ?? string.Empty,
            ItemIds = entry.ItemIds ?? string.Empty,
            ItemSerials = entry.ItemSerials ?? string.Empty,
            BeforeItems = entry.BeforeItems,
            AfterItems = entry.AfterItems,
            ServerId = entry.ServerId,
            MapNumber = entry.MapNumber,
            PvpMode = entry.PvpMode,
            PickupQuantity = entry.PickupQuantity,
            ZenDelta = entry.ZenDelta,
            Details = entry.Details ?? string.Empty,
            IsBot = entry.IsBot,
        };
    }

    private static List<ActivityLogEntry> LoadEntriesFromBackend(IHnmoPlayerStateRowBackend backend)
        => ParseEntries(backend.LoadAll(FeatureKey));

    private static List<ActivityLogEntry> ParseEntries(IReadOnlyCollection<HnmoFeatureRow> rows)
    {
        var entries = new List<ActivityLogEntry>(rows.Count);
        foreach (var row in rows)
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ActivityLogEntry>(row.PayloadJson, JsonOptions);
                if (parsed is not null)
                {
                    entries.Add(parsed);
                }
            }
            catch (JsonException)
            {
                // Ignore corrupt rows gracefully.
            }
        }

        return entries;
    }

    private IHnmoPlayerStateRowBackend EnsureLoadedLocked(bool refreshSharedBackend = false)
    {
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
        if (backend is IHnmoPlayerStateRowQueryBackend)
        {
            this.ClearCacheLocked();
            this._loadedBackend = null;
            backend.EnsureSchema();
            return backend;
        }

        if (ReferenceEquals(this._loadedBackend, backend) && !refreshSharedBackend)
        {
            return backend;
        }

        this.ClearCacheLocked();
        backend.EnsureSchema();
        foreach (var row in backend.LoadAll(FeatureKey))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ActivityLogEntry>(row.PayloadJson, JsonOptions);
                if (parsed is not null)
                {
                    this.SetCachedEntryLocked(parsed, row.ExpiresAtUtc);
                    this.TrimCacheLocked();
                }
            }
            catch (JsonException)
            {
                // Ignore corrupt rows gracefully.
            }
        }

        this._loadedBackend = backend;
        return backend;
    }

    private void WriteBatchLocked(IReadOnlyCollection<(ActivityLogEntry Entry, int RetentionDays)> batch)
    {
        var entries = new (ActivityLogEntry Entry, DateTime ExpiresAtUtc)[batch.Count];
        var rows = new HnmoFeatureRow[batch.Count];
        var index = 0;
        foreach (var (entry, retentionDays) in batch)
        {
            var expires = entry.TimestampUtc.AddDays(Math.Clamp(retentionDays, 1, 3650));
            entries[index] = (entry, expires);
            rows[index] = new HnmoFeatureRow(FeatureKey, entry.Id, JsonSerializer.Serialize(entry, JsonOptions), entry.TimestampUtc, expires);
            index++;
        }

        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(this._resolvedStatePath);
        if (backend is IHnmoPlayerStateRowQueryBackend)
        {
            this.ClearCacheLocked();
            this._loadedBackend = null;
            backend.EnsureSchema();
            backend.UpsertBatch(rows, []);
            return;
        }

        this.EnsureLoadedLocked().UpsertBatch(rows, []);
        foreach (var (entry, expires) in entries)
        {
            this.SetCachedEntryLocked(entry, expires);
        }

        this.TrimCacheLocked();
    }

    private void ClearCacheLocked()
    {
        if (this._entries.Count == 0 && this._entryExpiries.Count == 0 && this._entryOrder.Count == 0)
        {
            return;
        }

        this._entries.Clear();
        this._entryExpiries.Clear();
        this._entryOrder.Clear();
    }

    private void SetCachedEntryLocked(ActivityLogEntry entry, DateTime? expiresAtUtc)
    {
        if (this._entries.TryGetValue(entry.Id, out var existing))
        {
            this._entryOrder.Remove((existing.TimestampUtc, existing.Id));
        }

        this._entries[entry.Id] = entry;
        this._entryExpiries[entry.Id] = expiresAtUtc;
        this._entryOrder.Add((entry.TimestampUtc, entry.Id));
    }

    private void TrimCacheLocked()
    {
        while (this._entries.Count > MaxCachedEntries)
        {
            var oldest = this._entryOrder.Min;
            this._entryOrder.Remove(oldest);
            this._entries.Remove(oldest.Id);
            this._entryExpiries.Remove(oldest.Id);
        }
    }

    private void PruneExpiredLocked(DateTime cutoffUtc)
    {
        if (this._entryExpiries.Count == 0)
        {
            return;
        }

        List<string>? expiredIds = null;
        foreach (var (id, expiresAtUtc) in this._entryExpiries)
        {
            if (expiresAtUtc is { } exp && exp <= cutoffUtc)
            {
                expiredIds ??= [];
                expiredIds.Add(id);
            }
        }

        if (expiredIds is null)
        {
            return;
        }

        foreach (var id in expiredIds)
        {
            if (this._entries.Remove(id, out var entry))
            {
                this._entryOrder.Remove((entry.TimestampUtc, entry.Id));
            }

            this._entryExpiries.Remove(id);
        }
    }

    private sealed class EntryOrderComparer : IComparer<(DateTime TimestampUtc, string Id)>
    {
        public static readonly EntryOrderComparer Instance = new();

        public int Compare((DateTime TimestampUtc, string Id) x, (DateTime TimestampUtc, string Id) y)
        {
            var timestampComparison = x.TimestampUtc.CompareTo(y.TimestampUtc);
            return timestampComparison != 0 ? timestampComparison : StringComparer.Ordinal.Compare(x.Id, y.Id);
        }
    }
}
