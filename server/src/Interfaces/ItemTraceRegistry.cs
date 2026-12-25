// <copyright file="ItemTraceRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

/// <summary>
/// Origin record written once when a tracked item is created (K4).
/// </summary>
/// <param name="Serial">The item's unique serial.</param>
/// <param name="SourceKind">Origin kind (see <see cref="ItemOriginKinds"/>).</param>
/// <param name="SourceDetail">Human-readable detail (e.g. recipe name, quest name, NPC name).</param>
/// <param name="MapName">Map name for monster drops.</param>
/// <param name="MonsterName">Monster name for monster drops.</param>
/// <param name="AdminUser">Admin login name when admin/gift-created.</param>
/// <param name="GiftId">Optional gift batch identifier.</param>
/// <param name="CreatedAtUtc">UTC creation instant.</param>
/// <param name="Group">Item group.</param>
/// <param name="Number">Item number.</param>
/// <param name="Level">Item level at creation.</param>
/// <param name="ItemName">Item display name.</param>
/// <param name="Reason">The reason the admin gave for an admin-made or gift item.</param>
/// <param name="OwnerAccount">The account that first received the item, if known.</param>
/// <param name="OwnerCharacter">The character that first received the item, if known.</param>
public sealed record ItemOriginRecord(
    Guid Serial,
    string SourceKind,
    string SourceDetail,
    string? MapName,
    string? MonsterName,
    string? AdminUser,
    Guid? GiftId,
    DateTimeOffset CreatedAtUtc,
    int Group,
    int Number,
    int Level,
    string ItemName,
    string? Reason = null,
    string? OwnerAccount = null,
    string? OwnerCharacter = null);

/// <summary>
/// Movement or lifecycle event for a valuable item (K4).
/// </summary>
/// <param name="Id">Unique event identifier.</param>
/// <param name="Serial">The item's serial.</param>
/// <param name="EventKind">Move kind (see <see cref="ItemMoveKinds"/>).</param>
/// <param name="ActorAccount">Acting account login.</param>
/// <param name="ActorCharacter">Acting character name.</param>
/// <param name="TargetAccount">Target/partner account login, if applicable.</param>
/// <param name="TargetCharacter">Target/partner character name, if applicable.</param>
/// <param name="Details">Additional details (e.g. price, map, slot).</param>
/// <param name="OccurredAtUtc">UTC event timestamp.</param>
public sealed record ItemTraceEvent(
    Guid Id,
    Guid Serial,
    string EventKind,
    string? ActorAccount,
    string? ActorCharacter,
    string? TargetAccount,
    string? TargetCharacter,
    string Details,
    DateTimeOffset OccurredAtUtc);

/// <summary>
/// Item detected without a matching <see cref="ItemOriginRecord"/> during the scan (K4).
/// </summary>
/// <param name="ItemId">Database item row ID.</param>
/// <param name="Serial">Item serial.</param>
/// <param name="OwnerAccount">Owning account login.</param>
/// <param name="OwnerCharacter">Owning character name (or "Vault").</param>
/// <param name="ItemName">Item name.</param>
/// <param name="Level">Item level.</param>
public sealed record MissingOriginItemReport(
    Guid ItemId,
    Guid? Serial,
    string OwnerAccount,
    string OwnerCharacter,
    string ItemName,
    int Level);

/// <summary>The origin kinds K4 writes.</summary>
public static class ItemOriginKinds
{
    /// <summary>Dropped by a monster.</summary>
    public const string MonsterDrop = "MonsterDrop";

    /// <summary>Quest reward.</summary>
    public const string Quest = "Quest";

    /// <summary>Mini game reward (Blood Castle, Devil Square, ...).</summary>
    public const string MiniGame = "MiniGame";

    /// <summary>Season 6 or Season 9 event reward.</summary>
    public const string Event = "Event";

    /// <summary>Chaos machine result.</summary>
    public const string ChaosMix = "ChaosMix";

    /// <summary>Bought from an NPC shop.</summary>
    public const string Shop = "Shop";

    /// <summary>Starter kit of a new character.</summary>
    public const string StarterKit = "StarterKit";

    /// <summary>Gift box letter.</summary>
    public const string GiftBox = "GiftBox";

    /// <summary>Gift code reward.</summary>
    public const string GiftCode = "GiftCode";

    /// <summary>GM chat command (<c>/item</c>) or GM give action.</summary>
    public const string GameMaster = "GameMaster";

    /// <summary>Admin panel: character write (add item).</summary>
    public const string AdminAddItem = "AdminAddItem";

    /// <summary>Admin panel: account editor (vault/inventory edit).</summary>
    public const string AccountEditor = "AccountEditor";

    /// <summary>Another feature's reward (Jewel Bank, guild/world boss missions, lucky number, milestones, ...).</summary>
    public const string Reward = "Reward";

    /// <summary>Bought in the cash shop (delivered to the inventory).</summary>
    public const string CashShop = "CashShop";

    /// <summary>A castle siege reward.</summary>
    public const string CastleSiege = "CastleSiege";

    /// <summary>Made by the Muun system (Muun, Muun exchange or evolution).</summary>
    public const string Muun = "Muun";

    /// <summary>Made by the pentagram system (an errtel taken out of a pentagram).</summary>
    public const string Pentagram = "Pentagram";

    /// <summary>Rolled by the Moss merchant's gamble.</summary>
    public const string MossGamble = "MossGamble";

    /// <summary>Bought in the Arena shop with arena points.</summary>
    public const string ArenaShop = "ArenaShop";

    /// <summary>Arena gear the arena gives a character from its template.</summary>
    public const string Arena = "Arena";

    /// <summary>A Gens reward.</summary>
    public const string Gens = "Gens";

    /// <summary>Made for a bot (starter gear, wings, arrows, potions).</summary>
    public const string Bot = "Bot";

    /// <summary>A mission reward.</summary>
    public const string Mission = "Mission";

    /// <summary>A quality-of-life feature item (for example mining).</summary>
    public const string Qol = "Qol";

    /// <summary>A stack split or a jewel stack/unstack; the detail names the parent serial(s).</summary>
    public const string Split = "Split";

    /// <summary>A starting item of a new character.</summary>
    public const string Starting = "Starting";

    /// <summary>An item brought in from another server's data (legacy server import, an older vault page snapshot).</summary>
    public const string Import = "Import";

    /// <summary>An item claimed from the Gremory Case (S9) that isn't a gift: a mini-game reward that didn't fit in the bag, and the like.</summary>
    public const string GremoryCase = "GremoryCase";

    /// <summary>A jewel bundle made from single jewels (the single jewels get a Delete move that names it).</summary>
    public const string Stack = "Stack";

    /// <summary>An item which existed before K4 tracking started (written once by the baseline step).</summary>
    public const string PreK4 = "PreK4";
}

/// <summary>The move kinds K4 writes for valuable items.</summary>
public static class ItemMoveKinds
{
    /// <summary>Player trade.</summary>
    public const string Trade = "Trade";

    /// <summary>Personal store sale.</summary>
    public const string PersonalStore = "PersonalStore";

    /// <summary>Item market (list, buy, cancel, expire, claim).</summary>
    public const string Market = "Market";

    /// <summary>Vault (warehouse) in or out.</summary>
    public const string Warehouse = "Warehouse";

    /// <summary>Dropped to the floor.</summary>
    public const string Drop = "Drop";

    /// <summary>Picked up from the floor.</summary>
    public const string Pickup = "Pickup";

    /// <summary>Gift box letter claimed into the inventory.</summary>
    public const string Mail = "Mail";

    /// <summary>The item left the game: sold to an NPC or used up in a chaos mix.</summary>
    public const string Delete = "Delete";

    /// <summary>An admin improved the item (account editor).</summary>
    public const string AdminEdit = "AdminEdit";

    /// <summary>The seller took the item back out of a market listing that couldn't be completed.</summary>
    public const string MarketWithdrawn = "MarketWithdrawn";

    /// <summary>Escrow contract hold, delivery, return, or bound-item seizure.</summary>
    public const string Escrow = "Escrow";

    /// <summary>The time of a time-limited item (cash shop) was over, and it was removed.</summary>
    public const string Expired = "Expired";
}

/// <summary>
/// Persistence backend for <see cref="ItemTraceRegistry"/> (K4). The writes are called only by the background
/// writer of <see cref="ItemTraceRegistry"/>, never from a game thread.
/// </summary>
public interface IItemTraceStore
{
    /// <summary>Writes a batch of origins (the first one per serial wins) and movement events.</summary>
    /// <param name="origins">The origin records.</param>
    /// <param name="moves">The movement events.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken);

    /// <summary>Gets an origin record by serial, or <see langword="null"/>.</summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The origin record.</returns>
    Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken);

    /// <summary>Gets all movement events for <paramref name="serial"/> ordered chronologically.</summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The ordered events.</returns>
    Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken);

    /// <summary>Finds distinct item serials matching an account login, character name, admin or detail.</summary>
    /// <param name="query">Search text.</param>
    /// <param name="limit">Maximum serials to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Matching serials.</returns>
    Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken);

    /// <summary>Gets the serials of admin-made or gift items (for the in-memory "valuable" flag), newest first.</summary>
    /// <param name="limit">Maximum serials to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The serials.</returns>
    Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Process-wide item origin &amp; movement ledger (K4).
/// </summary>
/// <remarks>
/// Game code only enqueues: <see cref="RecordOrigin"/> and <see cref="RecordMove"/> never block, never touch the
/// database and never throw. A background writer drains the bounded queue in batches. A failed batch is retried
/// (<see cref="RetryDelays"/>), then dropped and counted in <see cref="DroppedCount"/>. A full queue drops the new
/// record and counts it too. A trace failure therefore never loses an item or stops a game action.
/// </remarks>
public static class ItemTraceRegistry
{
    /// <summary>The queue capacity; records beyond it are dropped and counted.</summary>
    public const int QueueCapacity = 20_000;

    /// <summary>The most records written in one batch.</summary>
    public const int MaxBatchSize = 500;

    /// <summary>How many origins <see cref="RecordOriginsAsync"/> queues at a time.</summary>
    public const int BulkChunkSize = 5_000;

    /// <summary>The most admin-made flags loaded from the store at start.</summary>
    private const int AdminMadeLoadLimit = 1_000_000;

    /// <summary>A warning is logged each time the flag set grows past another multiple of this; it is never cleared.</summary>
    private const int AdminMadeWarningStep = 200_000;

    /// <summary>The most single writes one failed batch may cost while it is split to find the records that fail.</summary>
    private const int MaxSplitAttempts = 64;


    private static readonly InMemoryItemTraceStore DefaultStore = new();
    private static readonly ConcurrentDictionary<Guid, byte> AdminMadeSerials = new();
    private static readonly object PipelineLock = new();

    private static IItemTraceStore _store = DefaultStore;
    private static Pipeline _pipeline = new();
    private static long _enqueued;
    private static long _written;
    private static long _dropped;
    private static long _failedAttempts;
    private static int _adminMadeCount;
    private static int _adminFlagsLoaded;
    private static long _adminFlagsLastAttemptTicks;

    /// <summary>Gets or sets the delays between the retries of a failed batch; the batch is dropped after the last.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; set; } = DefaultRetryDelays();

    /// <summary>Gets or sets how often the writer tries again to load the admin-made flags while they aren't loaded.</summary>
    internal static TimeSpan AdminFlagsRetryInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the callback for write failures and drops (set by the host to its logger).</summary>
    public static Action<string, Exception?>? OnWriteProblem { get; set; }

    /// <summary>Gets the number of records accepted into the queue.</summary>
    public static long EnqueuedCount => Interlocked.Read(ref _enqueued);

    /// <summary>Gets the number of records written to the store.</summary>
    public static long WrittenCount => Interlocked.Read(ref _written);

    /// <summary>Gets the number of records dropped (queue full, or a batch failed every retry).</summary>
    public static long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>Gets the number of failed batch write attempts.</summary>
    public static long FailedAttemptCount => Interlocked.Read(ref _failedAttempts);

    /// <summary>Gets the number of queued records not yet written or dropped.</summary>
    public static long PendingCount => Interlocked.Read(ref _pipeline.Pending);

    /// <summary>Gets the current store.</summary>
    public static IItemTraceStore Store => _store;

    /// <summary>Configures the backing store (PostgreSQL in production) and optionally loads the admin-made serial flags in the background.</summary>
    /// <param name="store">The store implementation.</param>
    /// <param name="loadImmediately">When <see langword="false"/>, skips the background load so startup can invoke <see cref="LoadAdminMadeFlagsAsync"/> after creating tables.</param>
    public static void Configure(IItemTraceStore store, bool loadImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        Interlocked.Exchange(ref _adminFlagsLoaded, 0);
        Interlocked.Exchange(ref _adminFlagsLastAttemptTicks, 0);
        if (loadImmediately)
        {
            _ = Task.Run(() => LoadAdminMadeFlagsAsync(CancellationToken.None));
        }
    }

    /// <summary>Gets a value indicating whether the admin-made flags were loaded from the current store.</summary>
    public static bool AdminMadeFlagsLoaded => Volatile.Read(ref _adminFlagsLoaded) == 1;

    /// <summary>
    /// Loads the admin-made flags from the store. Called at <see cref="Configure"/>, by the host after the startup schema
    /// step, and by the writer (at most once a minute) until a load succeeds, so a first load that ran before the tables
    /// existed is repeated.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> if the flags are loaded.</returns>
    public static async Task<bool> LoadAdminMadeFlagsAsync(CancellationToken cancellationToken = default)
    {
        var store = _store;
        Interlocked.Exchange(ref _adminFlagsLastAttemptTicks, DateTime.UtcNow.Ticks);
        try
        {
            foreach (var serial in await store.GetAdminMadeSerialsAsync(AdminMadeLoadLimit, cancellationToken).ConfigureAwait(false))
            {
                AddAdminMade(serial);
            }

            if (ReferenceEquals(store, _store))
            {
                Interlocked.Exchange(ref _adminFlagsLoaded, 1);
            }

            return true;
        }
        catch (Exception ex)
        {
            if (IsMissingItemOriginRelation(ex))
            {
                Report("K4 item trace: hnmo.item_origin does not exist yet; the admin-made item flags will be loaded after the schema step or on the next writer retry.", null);
            }
            else
            {
                Report("K4 item trace: the admin-made item flags could not be loaded yet; the writer tries again. Until then, older gift items count as valuable only by their own options.", ex);
            }

            return false;
        }
    }

    private static bool IsMissingItemOriginRelation(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var sqlState = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
            if (string.Equals(sqlState, "42P01", StringComparison.Ordinal))
            {
                return true;
            }

            if (current.Message.Contains("relation \"hnmo.item_origin\" does not exist", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Resets to a fresh in-memory store and an empty queue (used by unit tests).</summary>
    public static void ResetForTests()
    {
        Pipeline old;
        lock (PipelineLock)
        {
            old = _pipeline;
            _pipeline = new Pipeline();
        }

        old.Queue.Writer.TryComplete();
        try
        {
            old.Writer?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }

        DefaultStore.Clear();
        AdminMadeSerials.Clear();
        Interlocked.Exchange(ref _adminMadeCount, 0);
        Interlocked.Exchange(ref _adminFlagsLoaded, 0);
        Interlocked.Exchange(ref _adminFlagsLastAttemptTicks, 0);
        _store = DefaultStore;
        RetryDelays = DefaultRetryDelays();
        AdminFlagsRetryInterval = TimeSpan.FromMinutes(1);
        OnWriteProblem = null;
        Interlocked.Exchange(ref _enqueued, 0);
        Interlocked.Exchange(ref _written, 0);
        Interlocked.Exchange(ref _dropped, 0);
        Interlocked.Exchange(ref _failedAttempts, 0);
    }

    /// <summary>
    /// Determines whether an item qualifies as valuable for move tracking (K4):
    /// excellent, ancient, socket, +9+, jewels, wings, or any admin-made/gift item.
    /// </summary>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="level">Item level.</param>
    /// <param name="hasExcellent">True if excellent options are present.</param>
    /// <param name="isAncient">True if ancient set options are present.</param>
    /// <param name="socketCount">Number of sockets.</param>
    /// <param name="isGiftOrAdmin">True if created by an admin or gift channel.</param>
    /// <returns><see langword="true"/> if valuable.</returns>
    public static bool IsValuable(int group, int number, int level, bool hasExcellent, bool isAncient, int socketCount, bool isGiftOrAdmin)
    {
        if (isGiftOrAdmin || hasExcellent || isAncient || socketCount > 0 || level >= 9)
        {
            return true;
        }

        // Wings & capes (group 12: 0..6, 36..43, 49..50, 130..135, 262..267), bundled jewels (group 12: 30, 31, 136..143), Jewel of Chaos 12:15.
        if (group == 12 && (number is (<= 6) or (>= 30 and <= 43) or (>= 49 and <= 50) or (>= 130 and <= 143) or (>= 262 and <= 267) or 15))
        {
            return true;
        }

        // Individual jewels (Bless 14:13, Soul 14:14, Life 14:16, Creation 14:22, Guardian 14:31, Gemstone 14:41, Harmony 14:42, Lower/Higher Refining 14:43-44)
        if (group == 14 && number is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44)
        {
            return true;
        }

        return false;
    }

    /// <summary>Gets whether <paramref name="serial"/> is a known admin-made or gift item (in-memory flag, no database read).</summary>
    /// <param name="serial">The serial.</param>
    /// <returns><see langword="true"/> if it was recorded as admin-made or gift.</returns>
    public static bool IsAdminMade(Guid? serial) => serial is { } id && id != Guid.Empty && AdminMadeSerials.ContainsKey(id);

    /// <summary>Marks <paramref name="serial"/> as admin-made or gift (e.g. a result inheriting a bound gift tag).</summary>
    /// <param name="serial">The serial.</param>
    public static void MarkAdminMade(Guid serial)
    {
        if (serial == Guid.Empty)
        {
            return;
        }

        AddAdminMade(serial);
    }

    /// <summary>Gets the number of admin-made flags held in memory (the set is never cleared).</summary>
    public static int AdminMadeFlagCount => Volatile.Read(ref _adminMadeCount);

    /// <summary>Queues an item's origin (valuable items and potions/low items both get their origin). Never blocks or throws.</summary>
    /// <param name="origin">The origin metadata.</param>
    public static void RecordOrigin(ItemOriginRecord origin)
    {
        if (origin is null || origin.Serial == Guid.Empty)
        {
            return;
        }

        if (origin.AdminUser is not null)
        {
            MarkAdminMade(origin.Serial);
        }

        Enqueue(origin);
    }

    /// <summary>
    /// Queues many origins (a legacy server import) without dropping any: each chunk of <see cref="BulkChunkSize"/>
    /// waits until the queue has room for it, up to <paramref name="maxWait"/> (30s by default) or until
    /// <paramref name="cancellationToken"/> is cancelled. Call it only after the items were saved.
    /// </summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <param name="maxWait">Maximum total time to wait for queue room before queuing the rest without waiting.</param>
    /// <returns>The task.</returns>
    public static async Task RecordOriginsAsync(
        IReadOnlyList<ItemOriginRecord> origins,
        CancellationToken cancellationToken = default,
        TimeSpan? maxWait = null)
    {
        ArgumentNullException.ThrowIfNull(origins);
        cancellationToken.ThrowIfCancellationRequested();
        var deadline = maxWait ?? TimeSpan.FromSeconds(30);
        var startedAt = Stopwatch.GetTimestamp();
        for (var start = 0; start < origins.Count; start += BulkChunkSize)
        {
            while (Interlocked.Read(ref _pipeline.Pending) > QueueCapacity - BulkChunkSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Stopwatch.GetElapsedTime(startedAt) >= deadline)
                {
                    OnWriteProblem?.Invoke($"ItemTraceRegistry: bulk origin wait timed out after {deadline.TotalSeconds:F1}s; queuing remaining {origins.Count - start} origin(s) without waiting.", null);
                    for (var j = start; j < origins.Count; j++)
                    {
                        RecordOrigin(origins[j]);
                    }

                    return;
                }

                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }

            for (var i = start; i < Math.Min(start + BulkChunkSize, origins.Count); i++)
            {
                RecordOrigin(origins[i]);
            }
        }
    }

    /// <summary>
    /// Queues a movement event when <paramref name="isValuable"/> is <see langword="true"/>.
    /// Potions and low items get their origin only, not their moves (K4). Never blocks or throws.
    /// </summary>
    /// <param name="traceEvent">The movement event.</param>
    /// <param name="isValuable">Whether the item is valuable.</param>
    public static void RecordMove(ItemTraceEvent traceEvent, bool isValuable)
    {
        if (traceEvent is null || !isValuable || traceEvent.Serial == Guid.Empty)
        {
            return;
        }

        Enqueue(traceEvent);
    }

    /// <summary>Waits until every queued record is written or dropped, up to <paramref name="timeout"/>.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns><see langword="true"/> if nothing is pending.</returns>
    public static async Task<bool> FlushAsync(TimeSpan timeout)
    {
        var pipeline = _pipeline;
        var deadline = DateTime.UtcNow + timeout;
        while (Interlocked.Read(ref pipeline.Pending) > 0)
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Gets the origin record for <paramref name="serial"/> if known (admin page; reads the store).</summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The origin record, or <see langword="null"/>.</returns>
    public static async Task<ItemOriginRecord?> GetOriginAsync(Guid? serial, CancellationToken cancellationToken = default)
    {
        if (serial is not { } id || id == Guid.Empty)
        {
            return null;
        }

        return await _store.TryGetOriginAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the chronological movement timeline for <paramref name="serial"/> (admin page; reads the store).</summary>
    /// <param name="serial">The item serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The ordered events.</returns>
    public static async Task<IReadOnlyList<ItemTraceEvent>> GetTimelineAsync(Guid serial, CancellationToken cancellationToken = default)
        => serial == Guid.Empty ? [] : await _store.GetMovesAsync(serial, cancellationToken).ConfigureAwait(false);

    /// <summary>Searches tracked serials by account login, character name, admin or detail (admin page; reads the store).</summary>
    /// <param name="query">Search text.</param>
    /// <param name="limit">Maximum results.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Matching serials.</returns>
    public static async Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit = 50, CancellationToken cancellationToken = default)
        => string.IsNullOrWhiteSpace(query) ? [] : await _store.SearchSerialsAsync(query.Trim(), Math.Max(1, limit), cancellationToken).ConfigureAwait(false);

    private static IReadOnlyList<TimeSpan> DefaultRetryDelays() => [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    private static void Enqueue(object record)
    {
        if (TestWorldScope.Current is not null)
        {
            return;
        }

        try
        {
            var pipeline = _pipeline;
            pipeline.EnsureWriter();
            Interlocked.Increment(ref pipeline.Pending);
            if (pipeline.Queue.Writer.TryWrite(record))
            {
                Interlocked.Increment(ref _enqueued);
                return;
            }

            Interlocked.Decrement(ref pipeline.Pending);
            if (Interlocked.Increment(ref _dropped) % 1000 == 1)
            {
                Report($"K4 item trace: the write queue is full; {DroppedCount} trace records dropped so far.", null);
            }
        }
        catch (Exception ex)
        {
            // Never let tracing break a game action.
            Interlocked.Increment(ref _dropped);
            Report("K4 item trace: a trace record could not be queued.", ex);
        }
    }

    private static async Task WriteWithRetriesAsync(List<ItemOriginRecord> origins, List<ItemTraceEvent> moves)
    {
        var count = origins.Count + moves.Count;
        var delays = RetryDelays;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await _store.WriteBatchAsync(origins, moves, CancellationToken.None).ConfigureAwait(false);
                Interlocked.Add(ref _written, count);
                return;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedAttempts);
                if (attempt >= delays.Count)
                {
                    if (count == 1)
                    {
                        Interlocked.Add(ref _dropped, 1);
                        Report($"K4 item trace: a trace record was dropped after {attempt + 1} failed writes ({DroppedCount} dropped so far).", ex);
                        return;
                    }

                    // One bad record mustn't cost the whole batch: write it in halves, then single records, and drop
                    // only what still fails (bounded, so a database that is down doesn't cost thousands of tries).
                    Report($"K4 item trace: a batch of {count} trace records failed {attempt + 1} times; writing it in parts to keep the records that can be written.", ex);
                    var records = new List<object>(count);
                    records.AddRange(origins);
                    records.AddRange(moves);
                    var budget = MaxSplitAttempts;
                    var dropped = await WriteInPartsAsync(records, () => budget-- > 0).ConfigureAwait(false);
                    if (dropped > 0)
                    {
                        Report($"K4 item trace: {dropped} of {count} trace records were dropped ({DroppedCount} dropped so far).", null);
                    }

                    return;
                }

                Report($"K4 item trace: writing {count} trace records failed (attempt {attempt + 1}); retrying in {delays[attempt].TotalSeconds:0.##} s.", ex);
                await Task.Delay(delays[attempt]).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Writes the records in halves, down to single records; returns how many were dropped.</summary>
    private static async Task<int> WriteInPartsAsync(List<object> records, Func<bool> mayTry)
    {
        if (records.Count == 0)
        {
            return 0;
        }

        if (records.Count > 1)
        {
            var half = records.Count / 2;
            return await WritePartAsync(records.GetRange(0, half), mayTry).ConfigureAwait(false)
                + await WritePartAsync(records.GetRange(half, records.Count - half), mayTry).ConfigureAwait(false);
        }

        return await WritePartAsync(records, mayTry).ConfigureAwait(false);
    }

    private static async Task<int> WritePartAsync(List<object> part, Func<bool> mayTry)
    {
        if (!mayTry())
        {
            Interlocked.Add(ref _dropped, part.Count);
            return part.Count;
        }

        try
        {
            await _store.WriteBatchAsync(part.OfType<ItemOriginRecord>().ToList(), part.OfType<ItemTraceEvent>().ToList(), CancellationToken.None).ConfigureAwait(false);
            Interlocked.Add(ref _written, part.Count);
            return 0;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedAttempts);
            if (part.Count == 1)
            {
                Interlocked.Increment(ref _dropped);
                Report($"K4 item trace: dropped the trace record {Describe(part[0])}.", ex);
                return 1;
            }

            return await WriteInPartsAsync(part, mayTry).ConfigureAwait(false);
        }
    }

    private static string Describe(object record) => record switch
    {
        ItemOriginRecord origin => $"origin of {origin.Serial:N} ({origin.SourceKind})",
        ItemTraceEvent move => $"{move.EventKind} move of {move.Serial:N}",
        _ => "(unknown)",
    };

    private static void AddAdminMade(Guid serial)
    {
        if (serial == Guid.Empty || TestWorldScope.Current is not null || !AdminMadeSerials.TryAdd(serial, 0))
        {
            return;
        }

        if (Interlocked.Increment(ref _adminMadeCount) % AdminMadeWarningStep == 0)
        {
            Report($"K4 item trace: {AdminMadeFlagCount} admin-made item flags are held in memory (about {AdminMadeFlagCount * 64L / 1_048_576} MB). They are kept; this is only a notice.", null);
        }
    }

    private static async Task RetryAdminFlagsLoadIfDueAsync()
    {
        if (AdminMadeFlagsLoaded || ReferenceEquals(_store, DefaultStore))
        {
            return;
        }

        var last = Interlocked.Read(ref _adminFlagsLastAttemptTicks);
        if (DateTime.UtcNow.Ticks - last < AdminFlagsRetryInterval.Ticks)
        {
            return;
        }

        await LoadAdminMadeFlagsAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Reports a write problem to the host's logger (also used by <see cref="ItemTraceFlushService"/>).</summary>
    /// <param name="message">The message.</param>
    /// <param name="exception">The exception, if any.</param>
    internal static void Report(string message, Exception? exception)
    {
        try
        {
            OnWriteProblem?.Invoke(message, exception);
        }
        catch
        {
            // A broken logger must not stop the writer.
        }
    }

    private sealed class Pipeline
    {
        public readonly Channel<object> Queue = Channel.CreateBounded<object>(new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // TryWrite then returns false instead of waiting; the drop is counted.
            SingleReader = true,
            SingleWriter = false,
        });

        public long Pending;

        public Task? Writer;

        private readonly object _lock = new();

        public void EnsureWriter()
        {
            if (this.Writer is not null)
            {
                return;
            }

            lock (this._lock)
            {
                this.Writer ??= Task.Run(this.RunAsync);
            }
        }

        private async Task RunAsync()
        {
            var reader = this.Queue.Reader;
            var origins = new List<ItemOriginRecord>();
            var moves = new List<ItemTraceEvent>();
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                origins.Clear();
                moves.Clear();
                while (origins.Count + moves.Count < MaxBatchSize && reader.TryRead(out var record))
                {
                    switch (record)
                    {
                        case ItemOriginRecord origin:
                            origins.Add(origin);
                            break;
                        case ItemTraceEvent move:
                            moves.Add(move);
                            break;
                    }
                }

                var count = origins.Count + moves.Count;
                if (count == 0)
                {
                    continue;
                }

                try
                {
                    await RetryAdminFlagsLoadIfDueAsync().ConfigureAwait(false);
                    await WriteWithRetriesAsync(origins, moves).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Add(ref this.Pending, -count);
                }
            }
        }
    }

    private sealed class InMemoryItemTraceStore : IItemTraceStore
    {
        private readonly ConcurrentDictionary<Guid, ItemOriginRecord> _origins = new();
        private readonly ConcurrentDictionary<Guid, List<ItemTraceEvent>> _moves = new();

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            foreach (var origin in origins)
            {
                this._origins.TryAdd(origin.Serial, origin);
            }

            foreach (var traceEvent in moves)
            {
                var list = this._moves.GetOrAdd(traceEvent.Serial, _ => []);
                lock (list)
                {
                    list.Add(traceEvent);
                }
            }

            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken)
            => Task.FromResult(this._origins.TryGetValue(serial, out var origin) ? origin : null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken)
        {
            if (!this._moves.TryGetValue(serial, out var list))
            {
                return Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);
            }

            lock (list)
            {
                return Task.FromResult<IReadOnlyList<ItemTraceEvent>>(list.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id).ToList());
            }
        }

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken)
        {
            var matches = new HashSet<Guid>();
            foreach (var origin in this._origins.Values)
            {
                if (Contains(origin.AdminUser, query) || Contains(origin.SourceDetail, query)
                    || Contains(origin.OwnerAccount, query) || Contains(origin.OwnerCharacter, query))
                {
                    matches.Add(origin.Serial);
                }
            }

            foreach (var kv in this._moves)
            {
                lock (kv.Value)
                {
                    if (kv.Value.Any(m => Contains(m.ActorAccount, query) || Contains(m.ActorCharacter, query)
                        || Contains(m.TargetAccount, query) || Contains(m.TargetCharacter, query)))
                    {
                        matches.Add(kv.Key);
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<Guid>>(matches.Take(Math.Max(1, limit)).ToList());
        }

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>(this._origins.Values.Where(o => o.AdminUser is not null).OrderByDescending(o => o.CreatedAtUtc).Take(limit).Select(o => o.Serial).ToList());

        public void Clear()
        {
            this._origins.Clear();
            this._moves.Clear();
        }

        private static bool Contains(string? value, string query) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false;
    }
}
