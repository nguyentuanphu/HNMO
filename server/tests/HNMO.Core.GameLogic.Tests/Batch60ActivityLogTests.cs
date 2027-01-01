// <copyright file="Batch60ActivityLogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #60 Piece 2: Activity Log and optional Public Item Trail.</summary>
[TestFixture]
internal sealed class Batch60ActivityLogTests
{
    /// <summary>Default host settings match the specification and clamp upgrade level (1..15) and retention (1..3,650).</summary>
    [Test]
    public void SettingsDefaultsAndClampingWork()
    {
        var settings = new ActivityLogSettings();
        Assert.Multiple(() =>
        {
            Assert.That(settings.Enabled, Is.True);
            Assert.That(settings.OnlyValuableFloorDropsAndPickups, Is.True);
            Assert.That(settings.EffectiveMinValuableUpgradeLevel, Is.EqualTo(7));
            Assert.That(settings.EffectiveActiveRetentionDays, Is.EqualTo(30));
            Assert.That(settings.IsPublicItemTrailEnabled, Is.False);
            Assert.That(settings.PublicItemTrailMaskCharacters, Is.False);
        });

        settings.MinValuableUpgradeLevel = 0;
        settings.ActiveRetentionDays = 0;
        Assert.Multiple(() =>
        {
            Assert.That(settings.EffectiveMinValuableUpgradeLevel, Is.EqualTo(1));
            Assert.That(settings.EffectiveActiveRetentionDays, Is.EqualTo(1));
        });

        settings.MinValuableUpgradeLevel = 99;
        settings.ActiveRetentionDays = 99_999;
        Assert.Multiple(() =>
        {
            Assert.That(settings.EffectiveMinValuableUpgradeLevel, Is.EqualTo(15));
            Assert.That(settings.EffectiveActiveRetentionDays, Is.EqualTo(3_650));
        });
    }

    /// <summary>Valuable item filter matches excellent, ancient, socketed, level &gt;= threshold, wing/jewel categories, and named valuable items.</summary>
    [Test]
    public void ValuableItemFilterCoversAllRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 6, false, false, false, "Short Sword", 7), Is.False);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 7, false, false, false, "Short Sword", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, true, false, false, "Short Sword", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, true, false, "Short Sword", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, true, "Short Sword", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(12, 0, 0, false, false, false, "Fairy", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(14, 13, 0, false, false, false, "Orb", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, false, "Box of Kundun +5", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, false, "Loch's Feather", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, false, "Gemstone", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, false, "Talisman of Luck", 7), Is.True);
            Assert.That(ValuableItemFilter.IsValuable(0, 1, 0, false, false, false, "Ngọc Ước Nguyện", 7), Is.True);
        });

        var service = new ActivityLogService(new ActivityLogSettings { OnlyValuableFloorDropsAndPickups = true, MinValuableUpgradeLevel = 7 });
        var plainDrop = new ActivityLogEntry { Kind = ActivityEventKind.FloorDrop, Account = "a1", ItemSummary = "Apple" };
        var blessDrop = new ActivityLogEntry { Kind = ActivityEventKind.FloorDrop, Account = "a1", ItemSummary = "Jewel of Bless" };
        var plainTrade = new ActivityLogEntry { Kind = ActivityEventKind.Trade, Account = "a1", ItemSummary = "Apple" };
        Assert.Multiple(() =>
        {
            Assert.That(service.Enqueue(plainDrop), Is.False);
            Assert.That(service.Enqueue(blessDrop), Is.True);
            Assert.That(service.Enqueue(plainTrade), Is.True);
        });
    }

    /// <summary>Snapshot helper captures live item fields, sorts options deterministically, and caps each side at 64 items.</summary>
    [Test]
    public void ItemSnapshotSortsOptionsAndCapsAt64()
    {
        var serial = Guid.NewGuid();
        var item = new Model.Item
        {
            Definition = new Model.ItemDefinition { Group = 0, Number = 5, Name = "Blade" },
            Level = 9,
            Durability = 23,
            HasSkill = true,
            SocketCount = 2,
            Serial = serial,
        };
        var excType = ItemOptionTypes.Excellent;
        var luckType = ItemOptionTypes.Luck;
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = luckType }, Level = 1 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = excType }, Level = 2 });

        var snap = ActivityItemSnapshot.FromItem(item);
        Assert.Multiple(() =>
        {
            Assert.That(snap.Serial, Is.EqualTo(serial));
            Assert.That(snap.Group, Is.EqualTo(0));
            Assert.That(snap.Number, Is.EqualTo(5));
            Assert.That(snap.Level, Is.EqualTo(9));
            Assert.That(snap.HasSkill, Is.True);
            Assert.That(snap.IsExcellent, Is.True);
            Assert.That(snap.Sockets, Has.Count.EqualTo(2));
            Assert.That(snap.SortedOptions, Is.Ordered.Using<string>(StringComparer.OrdinalIgnoreCase));
            Assert.That(snap.Description, Is.EqualTo("Blade +9"));
        });

        var service = new ActivityLogService();
        var oversized = Enumerable.Range(0, 80).Select(i => new ActivityItemSnapshot { Serial = Guid.NewGuid(), Description = $"Item{i}", SortedOptions = ["Z", "A"] }).ToArray();
        Assert.That(service.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.Trade, Account = "acc", BeforeItems = oversized, AfterItems = oversized }), Is.True);
        var entry = service.Query(new ActivityLogQuery()).Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.BeforeItems, Has.Count.EqualTo(64));
            Assert.That(entry.AfterItems, Has.Count.EqualTo(64));
            Assert.That(entry.BeforeItems[0].SortedOptions, Is.EqualTo(new[] { "A", "Z" }));
        });
    }

    /// <summary>Queue enforces 4,096 capacity (discarding excess and warning on next flush) and flushes in batches of 256.</summary>
    [Test]
    public void QueueCapsAt4096WarnsOnDropsAndFlushesInBatchesOf256()
    {
        var logger = new RecordingLogger();
        var persistence = new FakePersistence();
        var service = new ActivityLogService(new ActivityLogSettings { OnlyValuableFloorDropsAndPickups = false }, persistence, logger: logger);

        for (var i = 0; i < ActivityLogService.QueueCapacity + 15; i++)
        {
            service.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.Loot, Account = "u1", ItemSummary = $"Drop{i}" });
        }

        Assert.Multiple(() =>
        {
            Assert.That(service.QueuedCount, Is.EqualTo(ActivityLogService.QueueCapacity));
            Assert.That(service.DroppedCount, Is.EqualTo(15));
        });

        var flushed = service.FlushBatch();
        Assert.Multiple(() =>
        {
            Assert.That(flushed, Is.EqualTo(ActivityLogService.FlushBatchSize));
            Assert.That(service.QueuedCount, Is.EqualTo(ActivityLogService.QueueCapacity - ActivityLogService.FlushBatchSize));
            Assert.That(service.DroppedCount, Is.Zero);
            Assert.That(logger.Warnings.Any(w => w.Contains("15", StringComparison.Ordinal)), Is.True);
        });
    }

    /// <summary>Failed batch writes retain the exact same row IDs in the retry buffer and never duplicate or silently lose rows.</summary>
    [Test]
    public void FailedWritesRetainSameRowIdsAndRetryWithoutDuplicates()
    {
        var logger = new RecordingLogger();
        var persistence = new FakePersistence { FailNextAppend = true };
        var service = new ActivityLogService(persistence: persistence, logger: logger);

        service.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.Trade, Account = "alice", PartnerAccount = "bob", ItemSummary = "Sword +9" });
        service.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.PersonalStoreSale, Account = "bob", ItemSummary = "Jewel of Soul" });

        var firstAttempt = service.FlushBatch();
        Assert.Multiple(() =>
        {
            Assert.That(firstAttempt, Is.Zero);
            Assert.That(service.RetryBufferCount, Is.EqualTo(2));
            Assert.That(logger.Warnings, Is.Not.Empty);
        });

        var queuedIds = service.Query(new ActivityLogQuery { Unlimited = true }).Select(e => e.RowId).OrderBy(x => x).ToArray();
        persistence.FailNextAppend = false;
        var retryAttempt = service.FlushBatch();
        var persistedIds = persistence.Rows.Select(e => e.RowId).OrderBy(x => x).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(retryAttempt, Is.EqualTo(2));
            Assert.That(service.RetryBufferCount, Is.Zero);
            Assert.That(persistedIds, Is.EqualTo(queuedIds));
        });

        // Immediate write failure also buffers with exact same row ID.
        persistence.FailNextAppend = true;
        service.WriteImmediate(new ActivityLogEntry { Kind = ActivityEventKind.AdminNotice, Account = "admin", Details = "Strike" });
        Assert.That(service.RetryBufferCount, Is.EqualTo(1));
        var immediateRowId = service.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Single().RowId;
        persistence.FailNextAppend = false;
        Assert.That(service.FlushBatch(), Is.EqualTo(1));
        Assert.That(persistence.Rows.Count(r => r.RowId == immediateRowId), Is.EqualTo(1));
    }

    /// <summary>Corrupt stored JSON rows are skipped individually so valid history remains readable.</summary>
    [Test]
    public void CorruptStoredRowIsSkippedIndividually()
    {
        var store = new InMemoryStateStore();
        var persistence = new HnmoStateStoreActivityLogPersistence(store, "act.json");
        var logger = new RecordingLogger();
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var valid = new ActivityLogEntry { RowId = 1, TimestampUtc = now, ExpiresAtUtc = now.AddDays(30), Kind = ActivityEventKind.Trade, Account = "alice", ItemSummary = "Valid Sword" };

        store.Update<RawStoredState>(
            "act.json",
            ActivityLogSettings.DefaultStorageKey,
            _ => new RawStoredState { Rows = ["{not-valid-json", JsonSerializer.Serialize(valid), string.Empty] });

        var service = new ActivityLogService(persistence: persistence, logger: logger);
        var rows = service.Query(new ActivityLogQuery());
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(rows[0].ItemSummary, Is.EqualTo("Valid Sword"));
            Assert.That(logger.Warnings.Any(w => w.Contains("2 corrupt", StringComparison.Ordinal)), Is.True);
        });
    }

    /// <summary>Bot events are skipped on append/immediate write and excluded before applying query limits.</summary>
    [Test]
    public void BotEventsAreSkippedAndExcludedBeforeQueryLimit()
    {
        var persistence = new FakePersistence();
        var service = new ActivityLogService(persistence: persistence);

        Assert.Multiple(() =>
        {
            Assert.That(service.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.Trade, Account = "bot1", IsBot = true }), Is.False);
            Assert.That(service.WriteImmediate(new ActivityLogEntry { Kind = ActivityEventKind.AdminNotice, Account = "bot2", IsBot = true }), Is.False);
        });

        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        persistence.AppendRows(ActivityLogSettings.DefaultStorageKey, [
            new ActivityLogEntry { RowId = 1, TimestampUtc = now.AddMinutes(-2), ExpiresAtUtc = now.AddDays(30), Kind = ActivityEventKind.Trade, Account = "real1", ItemSummary = "Real" },
            new ActivityLogEntry { RowId = 2, TimestampUtc = now.AddMinutes(-1), ExpiresAtUtc = now.AddDays(30), Kind = ActivityEventKind.Trade, Account = "bot_stored", IsBot = true, ItemSummary = "Bot" },
        ]);

        var realOnly = service.Query(new ActivityLogQuery { Limit = 1, ExcludeBots = true });
        var withBots = service.Query(new ActivityLogQuery { Limit = 1, ExcludeBots = false });
        Assert.Multiple(() =>
        {
            Assert.That(realOnly, Has.Count.EqualTo(1));
            Assert.That(realOnly[0].Account, Is.EqualTo("real1"));
            Assert.That(withBots[0].Account, Is.EqualTo("bot_stored"));
        });
    }

    /// <summary>6-hour archival moves expired rows to archive, retries after failure, and flushes old store on storage-key switch.</summary>
    [Test]
    public void ArchivalRunsEverySixHoursRetriesOnFailureAndStorageKeySwitchFlushes()
    {
        var logger = new RecordingLogger();
        var store = new InMemoryStateStore();
        var inner = new HnmoStateStoreActivityLogPersistence(store, "arch.json");
        var wrapper = new FaultingWrapperPersistence(inner);
        var clock = new ManualClock();
        var now = clock.UtcNow;
        var service = new ActivityLogService(new ActivityLogSettings { ActiveRetentionDays = 7 }, wrapper, clock, logger);

        service.Enqueue(new ActivityLogEntry { TimestampUtc = now.AddDays(-10), Kind = ActivityEventKind.Trade, Account = "old", ItemSummary = "Old" });
        service.Enqueue(new ActivityLogEntry { TimestampUtc = now, Kind = ActivityEventKind.Trade, Account = "new", ItemSummary = "New" });
        service.FlushBatch();

        // First archival failure logs warning and does NOT stamp _lastArchiveUtc.
        wrapper.FailNextArchive = true;
        Assert.That(service.TryArchive(now, force: false), Is.Zero);
        Assert.That(logger.Warnings.Any(w => w.Contains("archival failed", StringComparison.OrdinalIgnoreCase)), Is.True);

        // Next tick retries immediately and succeeds.
        wrapper.FailNextArchive = false;
        Assert.That(service.TryArchive(now.AddMinutes(1), force: false), Is.EqualTo(1));
        Assert.That(service.Query(new ActivityLogQuery()).Select(e => e.Account), Is.EqualTo(new[] { "new" }));
        Assert.That(inner.ReadRows(ActivityLogSettings.GetArchiveStorageKey(ActivityLogSettings.DefaultStorageKey), out _), Has.Count.EqualTo(1));

        // Second archival inside 6-hour interval is skipped.
        service.Enqueue(new ActivityLogEntry { TimestampUtc = now.AddDays(-10), Kind = ActivityEventKind.Trade, Account = "old2", ItemSummary = "Old2" });
        service.FlushBatch();
        Assert.That(service.TryArchive(now.AddHours(5), force: false), Is.Zero);
        Assert.That(service.TryArchive(now.AddHours(6).AddMinutes(1), force: false), Is.EqualTo(1));

        // Storage key switch flushes old store best-effort and warns on failure.
        service.Enqueue(new ActivityLogEntry { TimestampUtc = now, Kind = ActivityEventKind.Trade, Account = "switchOk", ItemSummary = "Gem" });
        Assert.That(service.SwitchStorageKey("activityLogV2"), Is.True);
        Assert.That(inner.ReadRows(ActivityLogSettings.DefaultStorageKey, out _).Any(r => r.Account == "switchOk"), Is.True);

        service.Enqueue(new ActivityLogEntry { TimestampUtc = now, Kind = ActivityEventKind.Trade, Account = "switchFail", ItemSummary = "Gem" });
        wrapper.FailNextAppend = true;
        Assert.That(service.SwitchStorageKey("activityLogV3"), Is.False);
        Assert.That(logger.Warnings.Any(w => w.Contains("Best-effort flush", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>Query filters combine queued + persisted deduplicated by row ID and support all filters and fast paged lookups (1..101).</summary>
    [Test]
    public void QueryFiltersDeduplicateAndOrderNewestFirst()
    {
        var persistence = new FakePersistence();
        var service = new ActivityLogService(persistence: persistence);
        var serial = Guid.NewGuid();
        var t0 = new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        var e1 = new ActivityLogEntry { RowId = 1, TimestampUtc = t0, ExpiresAtUtc = t0.AddDays(30), Kind = ActivityEventKind.Trade, Account = "alice", Character = "AliceC", PartnerAccount = "bob", PartnerCharacter = "BobC", ItemSummary = "Dragon Sword", OriginSerials = [serial] };
        var e2 = new ActivityLogEntry { RowId = 2, TimestampUtc = t0.AddMinutes(5), ExpiresAtUtc = t0.AddDays(30), Kind = ActivityEventKind.PlayerDefeat, Account = "bob", Character = "BobC", PartnerAccount = "alice", PartnerCharacter = "AliceC", CombatMode = "arena", ItemSummary = string.Empty };
        var e3 = new ActivityLogEntry { RowId = 3, TimestampUtc = t0.AddMinutes(10), ExpiresAtUtc = t0.AddDays(30), Kind = ActivityEventKind.VaultZenTransfer, Account = string.Empty, Character = "Ghost", ZenChange = 5000 };

        persistence.AppendRows(ActivityLogSettings.DefaultStorageKey, [e1, e2]);
        service.Enqueue(e1); // Duplicate row ID with persisted e1 -> must dedup!
        service.Enqueue(e3);

        Assert.Multiple(() =>
        {
            Assert.That(service.Query(new ActivityLogQuery()).Select(e => e.RowId), Is.EqualTo(new long[] { 3, 2, 1 }));
            Assert.That(service.Query(new ActivityLogQuery { AccountPair = ("bob", "alice") }).Select(e => e.RowId), Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(service.Query(new ActivityLogQuery { Character = "AliceC", AllowedKinds = new HashSet<ActivityEventKind> { ActivityEventKind.Trade } }).Select(e => e.RowId), Is.EqualTo(new long[] { 1 }));
            Assert.That(service.Query(new ActivityLogQuery { ItemText = "dragon" }).Select(e => e.RowId), Is.EqualTo(new long[] { 1 }));
            Assert.That(service.Query(new ActivityLogQuery { OriginSerial = serial }).Select(e => e.RowId), Is.EqualTo(new long[] { 1 }));
            Assert.That(service.Query(new ActivityLogQuery { CombatMode = "arena" }).Select(e => e.RowId), Is.EqualTo(new long[] { 2 }));
            Assert.That(service.Query(new ActivityLogQuery { FromUtc = t0.AddMinutes(1), ToUtc = t0.AddMinutes(9) }).Select(e => e.RowId), Is.EqualTo(new long[] { 2 }));
            Assert.That(service.Query(new ActivityLogQuery { ExcludedAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice" } }).Select(e => e.RowId), Is.EqualTo(new long[] { 3 }));
            Assert.That(service.Query(new ActivityLogQuery { ExcludedCharacters = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Ghost" } }).Select(e => e.RowId), Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(service.Query(new ActivityLogQuery { RequireNonBlankAccount = true }).Select(e => e.RowId), Is.EqualTo(new long[] { 2, 1 }));
            Assert.That(service.GetRecentPage(999).Count, Is.EqualTo(3));
            Assert.That(service.GetItemHistoryPage(serial).Select(e => e.RowId), Is.EqualTo(new long[] { 1 }));
            Assert.That(service.GetCombatModePage("arena").Select(e => e.RowId), Is.EqualTo(new long[] { 2 }));
        });
    }

    /// <summary>Public item trail requires both gates, masks names when enabled, caps item search at 60 chars, caches 15s (max 256), rejects bad requests uncached, and enforces 30/min per IP + 1 concurrent search.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PublicItemTrailEnforcesDoubleGateMaskingCacheValidationAndRateLimitAsync()
    {
        var clock = new ManualClock();
        var log = new ActivityLogService(new ActivityLogSettings { OnlyValuableFloorDropsAndPickups = false, IsPublicItemTrailEnabled = false, PublicItemTrailMaskCharacters = true }, clock: clock);
        var gate = new FakeGate(false);
        using var trail = new PublicItemTrailService(log, gate, clock);

        var t0 = clock.UtcNow;
        log.Enqueue(new ActivityLogEntry { TimestampUtc = t0, Kind = ActivityEventKind.FloorPickup, Account = "secret_acc", Character = "HeroAlpha", ItemSummary = "Sword of " + new string('X', 70) });

        // Both gates off -> Forbidden.
        Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s9", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.Forbidden));

        // Only policy on -> still Forbidden.
        gate.Allowed = true;
        Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s9", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.Forbidden));

        // Only host switch on -> still Forbidden.
        gate.Allowed = false;
        log.Settings.IsPublicItemTrailEnabled = true;
        Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s9", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.Forbidden));

        // Both on -> BadRequest checks (not cached).
        gate.Allowed = true;
        Assert.Multiple(async () =>
        {
            Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "invalid", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.BadRequest));
            Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s6", StartDate = "2027-01-05", EndDate = "2027-01-01", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.BadRequest));
            Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "arena", EventCategory = "NoSuchEvent", ClientAddress = "1.1.1.1" }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.BadRequest));
            Assert.That(trail.CacheCount, Is.Zero);
        });

        // Valid query with masking ON: ignores Character filter, masks names, caps item search at 60 chars, caches 15s.
        var validReq = new PublicItemTrailRequest { Realm = "classic", Character = "NoSuchChar", ItemSearch = "Sword of " + new string('X', 80), Limit = 500, ClientAddress = "2.2.2.2" };
        var r1 = await trail.SearchAsync(validReq).ConfigureAwait(false);
        var r2 = await trail.SearchAsync(validReq).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(r1.Status, Is.EqualTo(PublicItemTrailStatus.Ok));
            Assert.That(r1.SchemaVersion, Is.EqualTo(1));
            Assert.That(r1.NamesMasked, Is.True);
            Assert.That(r1.FromCache, Is.False);
            Assert.That(r1.Limit, Is.EqualTo(100));
            Assert.That(r1.Total, Is.EqualTo(1));
            Assert.That(r1.Entries, Has.Count.EqualTo(1));
            Assert.That(r1.Entries[0].Character, Is.EqualTo("H***"));
            Assert.That(r1.Entries[0].EventCategory, Is.EqualTo(PublicItemTrailCategories.Pickup));
            Assert.That(r2.FromCache, Is.True);
        });

        clock.Advance(16_000);
        var r3 = await trail.SearchAsync(validReq).ConfigureAwait(false);
        Assert.That(r3.FromCache, Is.False);

        // Cache cap of 256 entries.
        for (var i = 0; i < 270; i++)
        {
            await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s9", ItemSearch = $"k{i}", ClientAddress = $"10.0.{i / 250}.{i % 250}" }).ConfigureAwait(false);
        }

        Assert.That(trail.CacheCount, Is.LessThanOrEqualTo(PublicItemTrailService.MaxCacheEntries));

        // 30 req/min per client address.
        var rateClient = "9.9.9.9";
        for (var i = 0; i < PublicItemTrailService.MaxRequestsPerMinute; i++)
        {
            Assert.That((await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s6", ClientAddress = rateClient }).ConfigureAwait(false)).Status, Is.EqualTo(PublicItemTrailStatus.Ok));
        }

        var limited = await trail.SearchAsync(new PublicItemTrailRequest { Realm = "s6", ClientAddress = rateClient }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(limited.Status, Is.EqualTo(PublicItemTrailStatus.RateLimited));
            Assert.That(limited.RetryAfter, Is.GreaterThan(TimeSpan.Zero));
        });
    }

    /// <summary>GameContext exposes ActivityLog and cleanly starts/stops/disposes its PeriodicWork.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameContextLifecycleCleanlyStopsActivityLogPeriodicWorkAsync()
    {
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        context.ActivityLog.Enqueue(new ActivityLogEntry { Kind = ActivityEventKind.Grant, Account = "ctxUser", ItemSummary = "Reward Box" });
        context.ResumePeriodicTasks();
        context.StopPeriodicTasks();
        await context.DisposeAsync().ConfigureAwait(false);

        Assert.That(context.ActivityLog.Query(new ActivityLogQuery { Account = "ctxUser" }), Has.Count.EqualTo(1));
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class RawStoredState
    {
        public List<string> Rows { get; set; } = [];
    }

    private sealed class FakeGate(bool allowed) : IHubFeatureGate
    {
        public bool Allowed { get; set; } = allowed;

        public bool IsAllowed(string feature) => this.Allowed && feature == ActivityLogSettings.PublicItemTrailPolicyFeatureKey;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class FakePersistence : IActivityLogPersistence
    {
        public List<ActivityLogEntry> Rows { get; } = [];

        public bool FailNextAppend { get; set; }

        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
        {
            if (this.FailNextAppend)
            {
                throw new InvalidOperationException("Simulated write failure.");
            }

            this.Rows.AddRange(rows);
        }

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            return [.. this.Rows];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc)
        {
            var archived = this.Rows.RemoveAll(r => (r.ExpiresAtUtc != default && r.ExpiresAtUtc <= nowUtc) || r.TimestampUtc <= retentionCutoffUtc);
            return archived;
        }
    }

    private sealed class FaultingWrapperPersistence(IActivityLogPersistence inner) : IActivityLogPersistence
    {
        public bool FailNextAppend { get; set; }

        public bool FailNextArchive { get; set; }

        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
        {
            if (this.FailNextAppend)
            {
                throw new InvalidOperationException("Simulated append failure.");
            }

            inner.AppendRows(storageKey, rows);
        }

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
            => inner.ReadRows(storageKey, out corruptRowsSkipped);

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc)
        {
            if (this.FailNextArchive)
            {
                throw new InvalidOperationException("Simulated archive failure.");
            }

            return inner.ArchiveExpired(storageKey, archiveKey, nowUtc, retentionCutoffUtc);
        }
    }
}
