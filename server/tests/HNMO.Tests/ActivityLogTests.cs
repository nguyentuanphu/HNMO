// <copyright file="ActivityLogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Tests <see cref="ActivityLogPlugIn"/> and <see cref="ActivityLogStore"/> (ROADMAP 14.9).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ActivityLogTests
{
    private string _file = null!;

    /// <summary>Sets up an isolated row store path per test.</summary>
    [SetUp]
    public void SetUp()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        ActivityLogStore.ResetForTests();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-activity-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up temporary test state.</summary>
    [TearDown]
    public void TearDown()
    {
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>
    /// Verifies row-level persistence, reload across store reset, filtering (account/character/item/type/date range),
    /// Item Market external logging, and expired row archival.
    /// </summary>
    [Test]
    public void StorePersistsQueriesAndArchivesRows()
    {
        var store = ActivityLogStore.Open(this._file);
        var now = new DateTime(2026, 11, 16, 10, 0, 0, DateTimeKind.Utc);
        var targetGuid = Guid.NewGuid().ToString("N");

        store.Append(
            new ActivityLogEntry
            {
                TimestampUtc = now.AddDays(-10),
                Kind = ActivityKind.Drop,
                Account = "alice",
                Character = "AliceBM",
                ItemSummary = "Dragon Armor +9",
                ItemIds = Guid.NewGuid().ToString("N"),
                Details = "Map=Lorencia",
            },
            retentionDays: 5);

        store.Append(
            new ActivityLogEntry
            {
                TimestampUtc = now.AddHours(-2),
                Kind = ActivityKind.Trade,
                Account = "alice",
                Character = "AliceBM",
                PartnerAccount = "bob",
                PartnerCharacter = "BobSM",
                ItemSummary = "Excellent Kris +7",
                ItemIds = targetGuid,
                ZenDelta = 50000,
                Details = "ZenGave=0;ZenGot=50000",
            },
            retentionDays: 30);

        ActivityLogPlugIn.RecordExternal(
            new ActivityLogEntry
            {
                TimestampUtc = now,
                Kind = ActivityKind.ItemMarket,
                Account = "charlie",
                Character = "CharlieElf",
                PartnerAccount = "alice",
                PartnerCharacter = "AliceBM",
                ItemSummary = "Jewel of Bless x10",
                Details = "MarketId=M42",
            },
            this._file,
            retentionDays: 30);

        // Simulate process restart against the same persisted row backend.
        ActivityLogStore.ResetForTests();
        var reloaded = ActivityLogStore.Open(this._file);

        Assert.That(reloaded.Query().Count, Is.EqualTo(3));
        Assert.That(reloaded.Query(new ActivityLogQuery { Account = "bob" }).Single().Kind, Is.EqualTo(ActivityKind.Trade));
        Assert.That(reloaded.Query(new ActivityLogQuery { Character = "Charlie" }).Single().Kind, Is.EqualTo(ActivityKind.ItemMarket));
        Assert.That(reloaded.Query(new ActivityLogQuery { Item = targetGuid[..8] }).Single().Account, Is.EqualTo("alice"));
        Assert.That(reloaded.Query(new ActivityLogQuery { Kind = ActivityKind.ItemMarket }).Single().Details, Is.EqualTo("MarketId=M42"));
        Assert.That(reloaded.Query(new ActivityLogQuery { FromUtc = now.AddHours(-3), ToUtc = now }).Count, Is.EqualTo(2));

        var archived = reloaded.ArchiveExpired(now);
        Assert.That(archived, Is.EqualTo(1));
        Assert.That(reloaded.Query().Count, Is.EqualTo(2));
    }

    /// <summary>Only matching origin tokens within retention contribute to item history.</summary>
    [Test]
    public void ItemHistoryUsesExactOriginSerialWithinRetention()
    {
        var store = ActivityLogStore.Open(this._file);
        var today = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
        var serial = Guid.NewGuid();
        var serialText = serial.ToString("N");
        store.Append(new() { TimestampUtc = today, Kind = ActivityKind.Trade, ItemIds = serialText });
        store.Append(new() { TimestampUtc = today, Kind = ActivityKind.Grant, ItemSerials = serialText + "0" });
        store.Append(new() { TimestampUtc = today.AddMinutes(-1), Kind = ActivityKind.Pickup, ItemSerials = serialText });
        store.Append(new() { TimestampUtc = today.AddMinutes(-2), Kind = ActivityKind.ChaosMix, ItemSerials = $"{Guid.NewGuid():N},{serialText}" });
        store.Append(new() { TimestampUtc = today.AddDays(-11), Kind = ActivityKind.Loot, ItemSerials = serialText });

        var result = store.QueryItemHistory(serial, today.AddDays(-10), 2);
        Assert.That(result.Select(entry => entry.Kind), Is.EqualTo(new[] { ActivityKind.Pickup, ActivityKind.ChaosMix }));
        Assert.That(store.QueryItemHistory(serial, today.AddDays(-10), 1).Single().Kind, Is.EqualTo(ActivityKind.Pickup));
        Assert.That(store.QueryItemHistory(Guid.Empty, today.AddDays(-10), 2), Is.Empty);
    }

    /// <summary>Retained fights are selected by the mode recorded at defeat.</summary>
    [Test]
    public void PvpHistoryReadsOnlyTheExactCombatMode()
    {
        var store = ActivityLogStore.Open(this._file);
        var now = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
        store.Append(new() { TimestampUtc = now, Kind = ActivityKind.PvpKill, PvpMode = ActivityPvpMode.Field });
        store.Append(new() { TimestampUtc = now, Kind = ActivityKind.PvpKill, PvpMode = ActivityPvpMode.Arena });
        store.Append(new() { TimestampUtc = now.AddDays(-11), Kind = ActivityKind.PvpKill, PvpMode = ActivityPvpMode.Arena });
        store.Append(new() { TimestampUtc = now, Kind = ActivityKind.PvpKill });
        store.Append(new() { TimestampUtc = now, Kind = ActivityKind.Administration, PvpMode = ActivityPvpMode.Arena });

        Assert.That(store.QueryPvpKills(ActivityPvpMode.Arena, now.AddDays(-10), 4).Single().TimestampUtc, Is.EqualTo(now));
        Assert.That(store.QueryPvpKills(ActivityPvpMode.Siege, now.AddDays(-10), 4), Is.Empty);
    }

    /// <summary>
    /// Two accounts select exactly the entries between them, in both directions, and combine with the date, type and PvP
    /// mode filters; one account alone keeps the old partial match. REBUILD of 209b252d.
    /// </summary>
    [Test]
    public void TwoAccountFilterMatchesExactlyThePairBothWays()
    {
        var store = ActivityLogStore.Open(this._file);
        var now = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
        store.Append(new() { TimestampUtc = now, Kind = ActivityKind.Trade, Account = "ann", PartnerAccount = "ben" });
        store.Append(new() { TimestampUtc = now.AddMinutes(1), Kind = ActivityKind.Trade, Account = "BEN", PartnerAccount = "ann" });
        store.Append(new() { TimestampUtc = now.AddMinutes(2), Kind = ActivityKind.PvpKill, Account = "ann", PartnerAccount = "ben", PvpMode = ActivityPvpMode.Duel });
        store.Append(new() { TimestampUtc = now.AddMinutes(3), Kind = ActivityKind.Trade, Account = "ann", PartnerAccount = "benny" });
        store.Append(new() { TimestampUtc = now.AddMinutes(4), Kind = ActivityKind.Trade, Account = "carl", PartnerAccount = "ben" });
        store.Append(new() { TimestampUtc = now.AddDays(-2), Kind = ActivityKind.Trade, Account = "ann", PartnerAccount = "ben" });

        Assert.That(store.Query(new ActivityLogQuery { Account = "ann", PairAccount = "ben" }), Has.Count.EqualTo(4));
        Assert.That(store.Query(new ActivityLogQuery { Account = "ben", PairAccount = "ANN" }), Has.Count.EqualTo(4), "either order");
        Assert.That(store.Query(new ActivityLogQuery { Account = "ann", PairAccount = "ben", FromUtc = now.AddHours(-1) }), Has.Count.EqualTo(3));
        Assert.That(store.Query(new ActivityLogQuery { Account = "ann", PairAccount = "ben", Kind = ActivityKind.Trade, FromUtc = now.AddHours(-1) }), Has.Count.EqualTo(2));
        Assert.That(store.Query(new ActivityLogQuery { Account = "ann", PairAccount = "ben", PvpMode = ActivityPvpMode.Duel }).Single().Kind, Is.EqualTo(ActivityKind.PvpKill));
        Assert.That(store.Query(new ActivityLogQuery { Account = "ann" }), Has.Count.EqualTo(5), "one account: partial match as before");
        Assert.That(store.Query(new ActivityLogQuery { PairAccount = "ben" }), Has.Count.EqualTo(6), "the second account alone is ignored");
    }

    /// <summary>Verifies valuable-item classification for drop/pickup filtering.</summary>
    [Test]
    public void ValuableItemFilterMatchesExpectedTiers()
    {
        var common = CreateItem("Small Healing Potion", level: 0, isExcellent: false);
        var upgraded = CreateItem("Kris", level: 7, isExcellent: false);
        var jewel = CreateItem("Jewel of Soul", level: 0, isExcellent: false);

        Assert.That(ActivityLogPlugIn.IsValuableItem(common, minLevel: 7), Is.False);
        Assert.That(ActivityLogPlugIn.IsValuableItem(upgraded, minLevel: 7), Is.True);
        Assert.That(ActivityLogPlugIn.IsValuableItem(jewel, minLevel: 7), Is.True);
    }

    /// <summary>Gameplay can fill the bounded buffer while persistence is blocked, and the full burst uses batched writes.</summary>
    [Test]
    public void QueuedBurstUsesOneBackendCallPerBatchAndDoesNotBlockProducers()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var mock = new Mock<IHnmoPlayerStateRowBackend>();
        using var allowWrite = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = 0;
        mock.Setup(value => value.LoadAll(ActivityLogStore.FeatureKey)).Returns(() => backend.LoadAll(ActivityLogStore.FeatureKey));
        mock.Setup(value => value.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string, string)>>()))
            .Callback<IReadOnlyList<HnmoFeatureRow>, IReadOnlyList<(string, string)>>((rows, deletes) =>
            {
                Assert.That(rows, Has.Count.EqualTo(ActivityLogStore.BatchSize));
                if (Interlocked.Increment(ref batches) == 1)
                {
                    started.SetResult();
                    Assert.That(allowWrite.Wait(TimeSpan.FromSeconds(15)), Is.True);
                }

                backend.UpsertBatch(rows, deletes);
            });
        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(path, mock.Object);
        // Keep this isolated writer out of unrelated game contexts' periodic flushes.
        var store = new ActivityLogStore(path);
        var utc = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
        var entry = new ActivityLogEntry { TimestampUtc = utc, Kind = ActivityKind.Loot };
        for (var index = 0; index < ActivityLogStore.BatchSize; index++)
        {
            Assert.That(store.Enqueue(entry, retentionDays: 9), Is.True);
        }

        Assert.That(batches, Is.Zero);
        var writer = Task.Factory.StartNew(store.FlushPending, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.That(Task.WaitAny([started.Task, writer], TimeSpan.FromSeconds(10)), Is.EqualTo(0), "The writer must reach the blocked backend.");
            var producer = Task.Factory.StartNew(() =>
            {
                for (var index = ActivityLogStore.BatchSize; index < ActivityLogStore.QueueCapacity; index++)
                {
                    Assert.That(store.Enqueue(entry, retentionDays: 9), Is.True);
                }

                Assert.That(store.Enqueue(entry, retentionDays: 9), Is.False);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.That(producer.Wait(TimeSpan.FromSeconds(10)), Is.True, "The producer must finish while the backend is blocked.");
        }
        finally
        {
            allowWrite.Set();
        }

        Assert.That(writer.Wait(TimeSpan.FromSeconds(15)), Is.True);
        Assert.That(writer.Result, Is.EqualTo(ActivityLogStore.QueueCapacity));
        Assert.That(batches, Is.EqualTo(ActivityLogStore.QueueCapacity / ActivityLogStore.BatchSize));
        var saved = backend.LoadAll(ActivityLogStore.FeatureKey);
        Assert.That(saved, Has.Count.EqualTo(ActivityLogStore.QueueCapacity));
        Assert.That(saved.Select(row => row.ExpiresAtUtc).Distinct().Single(), Is.EqualTo(utc.AddDays(9)));
    }

    /// <summary>Retries after an uncertain upsert keep the same durable event identifiers.</summary>
    [Test]
    public void RetryingAnUnacknowledgedBatchDoesNotDuplicateRows()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var mock = new Mock<IHnmoPlayerStateRowBackend>();
        var attempts = 0;
        mock.Setup(value => value.LoadAll(ActivityLogStore.FeatureKey)).Returns(() => backend.LoadAll(ActivityLogStore.FeatureKey));
        mock.Setup(value => value.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string, string)>>()))
            .Callback<IReadOnlyList<HnmoFeatureRow>, IReadOnlyList<(string, string)>>((rows, deletes) =>
            {
                backend.UpsertBatch(rows, deletes);
                if (++attempts == 1)
                {
                    throw new IOException("Test acknowledgement failure.");
                }
            });
        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(path, mock.Object);
        var store = new ActivityLogStore(path);
        Assert.That(store.Enqueue(new() { Kind = ActivityKind.Grant }, retentionDays: 10), Is.True);
        Assert.That(() => store.FlushPending(), Throws.TypeOf<IOException>());
        var persisted = backend.LoadAll(ActivityLogStore.FeatureKey).Single().ScopeId;
        Assert.That(store.Query().Single().Id, Is.EqualTo(persisted));
        Assert.That(store.FlushPending(), Is.EqualTo(1));
        Assert.That(backend.LoadAll(ActivityLogStore.FeatureKey).Single().ScopeId, Is.EqualTo(persisted));
        Assert.That(store.Query(), Has.Count.EqualTo(1));
    }

    /// <summary>Verifies live trade, drop, pickup, and personal store actions record into the activity log.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask GameActionsRecordTradeDropPickupAndPersonalStoreAsync()
    {
        var pluginConfig = new PlugInConfiguration
        {
            TypeId = typeof(ActivityLogPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration
            {
                Enabled = true,
                OnlyValuableDropsAndPickups = true,
                MinValuableDropLevel = 7,
                FileName = this._file,
            }),
        };

        var context = GameContextTestHelper.CreateGameContext([pluginConfig]);
        ((GameContext)context).StopPeriodicTasks();
        var player1 = await CreatePlayerAsync(context, "acc1").ConfigureAwait(false);
        var player2 = await CreatePlayerAsync(context, "acc2").ConfigureAwait(false);
        player1.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = 10;
        player2.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = 10;
        player2.Position = new Point((byte)(player1.Position.X + 1), player1.Position.Y);

        // 1. Direct trade
        await new TradeRequestAction().RequestTradeAsync(player1, player2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(player2, true).ConfigureAwait(false);
        var tradedItem = CreateItem("Legendary Staff", level: 9, isExcellent: false);
        await player1.TemporaryStorage!.AddItemAsync(0, tradedItem).ConfigureAwait(false);
        player2.Money = 10000;
        player2.TradingMoney = 2500;
        var tradeButtons = new TradeButtonAction();
        await tradeButtons.TradeButtonChangedAsync(player1, TradeButtonState.Checked).ConfigureAwait(false);
        await tradeButtons.TradeButtonChangedAsync(player2, TradeButtonState.Checked).ConfigureAwait(false);

        // 2. Drop and pickup of valuable item
        var bless = CreateItem("Jewel of Bless", level: 0, isExcellent: false);
        await player2.Inventory!.AddItemAsync(20, bless).ConfigureAwait(false);
        await new DropItemAction().DropItemAsync(player2, 20, player2.Position).ConfigureAwait(false);
        var drop = player2.CurrentMap!.GetDropsInRange(player2.Position, 5).OfType<DroppedItem>().Single();
        await new PickupItemAction().PickupItemAsync(player2, drop.Id).ConfigureAwait(false);

        // 3. Personal store purchase
        var storeDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Name = "Dark Knight Blade",
            Width = 1,
            Height = 1,
            Durability = 10,
            MaximumItemLevel = 15,
            IsDroppable = true,
            IsSellableToNpc = true,
            IsTradable = true,
            IsPersonalStoreSellable = true,
            IsStorable = true,
        };
        var storeItem = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = storeDef, Level = 11, Durability = 1, StorePrice = 1500 };
        player2.Money = 50000;
        Assert.That(await player1.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, storeItem).ConfigureAwait(false), Is.True);
        player1.ShopStorage!.StoreOpen = true;
        await new BuyRequestAction().BuyItemAsync(player2, player1, InventoryConstants.FirstStoreItemSlotIndex).ConfigureAwait(false);

        var entries = ActivityLogStore.Open(this._file).Query();
        var diag = string.Join(" | ", entries.Select(e => $"{e.Kind}:{e.Account}:{e.ItemSummary}:{e.ZenDelta}"));
        Assert.That(player2.Inventory!.Items, Does.Contain(storeItem), $"StoreOpen={player1.ShopStorage!.StoreOpen}, Price={storeItem.StorePrice}, Entries={diag}");
        Assert.That(entries.Any(e => e.Kind == ActivityKind.Trade && e.ItemSummary.Contains("Legendary Staff", StringComparison.Ordinal)), Is.True, diag);
        Assert.That(entries.Any(e => e.Kind == ActivityKind.Drop && e.ItemSummary.Contains("Jewel of Bless", StringComparison.Ordinal)), Is.True, diag);
        Assert.That(entries.Any(e => e.Kind == ActivityKind.Pickup && e.ItemSummary.Contains("Jewel of Bless", StringComparison.Ordinal)), Is.True, diag);
        Assert.That(entries.Any(e => e.Kind == ActivityKind.PersonalStore && e.ZenDelta == 1500), Is.True, diag);
        Assert.That(bless.Serial, Is.Not.Null.And.Not.EqualTo(bless.Id));
        var serial = bless.Serial!.Value.ToString("N");
        Assert.That(entries.Single(e => e.Kind == ActivityKind.Drop).ItemSerials, Is.EqualTo(serial));
        var pickup = entries.Single(e => e.Kind == ActivityKind.Pickup);
        Assert.That(pickup.ItemSerials, Is.EqualTo(serial));
        Assert.That(pickup.PickupQuantity, Is.EqualTo(1));
        Assert.That(pickup.ItemIds, Is.Empty);
        await ((GameContext)context).DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Craft, grant, consume, PvP and upgrade events use stable serials and immutable before and after values.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask NewGameplayEventsPreserveSerialsAndUpgradeSnapshotsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        ((GameContext)context).StopPeriodicTasks();
        var player = await CreatePlayerAsync(context, "crafter").ConfigureAwait(false);
        var other = await CreatePlayerAsync(context, "opponent").ConfigureAwait(false);
        var activity = new ActivityLogPlugIn
        {
            Configuration = new() { FileName = this._file, OnlyValuableDropsAndPickups = false },
        };
        var material = CreateItem("Test material", 0, false);
        var equipment = CreateItem("Test equipment", 4, false);
        activity.RecordLoot(player, material, "Fixture monster");
        activity.RecordGrant(player, equipment, "Fixture reward");
        var target = ActivityItemState.Capture(equipment);
        var consumed = ActivityItemState.Capture(material)!;
        equipment.Level = 5;
        activity.RecordConsumption(player, consumed, null, target, equipment);
        var mixInput = ActivityLogPlugIn.CaptureItems([equipment]);
        equipment.Level = 6;
        activity.RecordCraft(player, CraftingResult.Success, "Fixture mix", mixInput, [equipment]);
        activity.RecordPvpKill(player, other);

        var store = ActivityLogStore.Open(this._file);
        Assert.That(store.FlushPending(), Is.EqualTo(7));
        ActivityLogStore.ResetForTests();
        var events = ActivityLogStore.Open(this._file).Query();
        Assert.That(events.Select(entry => entry.Kind), Is.EquivalentTo(new[]
        {
            ActivityKind.Loot, ActivityKind.Grant, ActivityKind.Consume, ActivityKind.Upgrade,
            ActivityKind.ChaosMix, ActivityKind.Upgrade, ActivityKind.PvpKill,
        }));
        Assert.That(events.Single(entry => entry.Kind == ActivityKind.Grant).AfterItems!.Single().Level, Is.EqualTo(4));
        Assert.That(events.Single(entry => entry.Kind == ActivityKind.Loot).AfterItems!.Single().Serial, Is.EqualTo(material.Serial));
        Assert.That(events.Single(entry => entry.Kind == ActivityKind.PvpKill).PvpMode, Is.EqualTo(ActivityPvpMode.Field));
        Assert.That(events.Single(entry => entry.Kind == ActivityKind.Consume).AfterItems, Is.Empty);
        var upgrades = events.Where(entry => entry.Kind == ActivityKind.Upgrade).OrderBy(entry => entry.BeforeItems![0].Level).ToArray();
        Assert.That(upgrades.Select(entry => entry.BeforeItems![0].Level), Is.EqualTo(new byte[] { 4, 5 }));
        Assert.That(upgrades.Select(entry => entry.AfterItems![0].Level), Is.EqualTo(new byte[] { 5, 6 }));
        Assert.That(upgrades.Select(entry => entry.ItemSerials).Distinct().Single(), Is.EqualTo(equipment.Serial!.Value.ToString("N")));
        Assert.That(equipment.Serial, Is.Not.EqualTo(equipment.Id));
        await ((GameContext)context).DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Per-binding periodic flush logs discarded events, and switching FileName at runtime flushes the previous file immediately.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask RuntimeFileNameSwitchFlushesPreviousStoreAndPerBindingFlushLogsRejectedWarningAsync()
    {
        var secondFile = Path.Combine(Path.GetTempPath(), $"hnmo-act-{Guid.NewGuid():N}.json");
        var loggerMock = new Mock<Microsoft.Extensions.Logging.ILogger>();
        var loggerFactoryMock = new Mock<Microsoft.Extensions.Logging.ILoggerFactory>();
        loggerFactoryMock.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(loggerMock.Object);

        var context = GameContextTestHelper.CreateGameContext([]);
        ((GameContext)context).StopPeriodicTasks();
        try
        {
            var player = await CreatePlayerAsync(context, "switcher").ConfigureAwait(false);
            var cfg = new ActivityLogConfiguration { FileName = this._file, OnlyValuableDropsAndPickups = false };
            var plugin = new ActivityLogPlugIn { Configuration = cfg };

            var firstStore = ActivityLogStore.Open(this._file);
            for (var i = 0; i < 4096; i++)
            {
                firstStore.Enqueue(new ActivityLogEntry { Kind = ActivityKind.Loot, Account = "switcher", Character = "hero", Details = $"fill-{i}" }, 30);
            }

            Assert.That(firstStore.Enqueue(new ActivityLogEntry { Kind = ActivityKind.Loot, Account = "switcher", Character = "hero", Details = "overflow" }, 30), Is.False);
            firstStore.FlushPending(loggerMock.Object);
            loggerMock.Verify(
                l => l.Log(
                    Microsoft.Extensions.Logging.LogLevel.Warning,
                    It.IsAny<Microsoft.Extensions.Logging.EventId>(),
                    It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("queue was full and discarded")),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);

            var item = CreateItem("SwitchBlade", 1, false);
            plugin.RecordLoot(player, item, "BossA");
            cfg.FileName = secondFile;
            plugin.RecordLoot(player, item, "BossB");

            ActivityLogStore.ResetForTests();
            Assert.That(ActivityLogStore.Open(this._file).Query().Any(e => e.Details == "BossA"), Is.True);
        }
        finally
        {
            await ((GameContext)context).DisposeAsync().ConfigureAwait(false);
            if (File.Exists(secondFile))
            {
                File.Delete(secondFile);
            }
        }
    }

    private static HNMO.Persistence.BasicModel.Item CreateItem(string name, byte level, bool isExcellent)
    {
        var definitionMock = new Mock<ItemDefinition>();
        definitionMock.SetupAllProperties();
        definitionMock.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
        definitionMock.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition>());
        definitionMock.Setup(d => d.DropItems).Returns(new List<ItemDropItemGroup>());
        var definition = definitionMock.Object;
        definition.Width = 1;
        definition.Height = 1;
        definition.Durability = 10;
        definition.Name = name;
        definition.IsDroppable = true;
        definition.IsSellableToNpc = true;
        definition.IsTradable = true;
        definition.IsPersonalStoreSellable = true;
        definition.IsStorable = true;
        definition.MaximumItemLevel = 15;
        return new HNMO.Persistence.BasicModel.Item
        {
            Id = Guid.NewGuid(),
            Definition = definition,
            Level = level,
            Durability = 1,
        };
    }

    /// <summary>Verifies Query reloads new rows persisted by another process into a shared queryable backend.</summary>
    [Test]
    public void QueryReloadsNewRowsFromSharedQueryBackend()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(path, backend);

        var readerStore = new ActivityLogStore(path);
        Assert.That(readerStore.Query(), Is.Empty);

        var writerEntry = new ActivityLogEntry
        {
            Id = "ext-proc-1",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = "shared_acc",
            ItemSummary = "Remote grant",
        };
        backend.UpsertBatch(
            [new HnmoFeatureRow(ActivityLogStore.FeatureKey, writerEntry.Id, JsonSerializer.Serialize(writerEntry, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), writerEntry.TimestampUtc, writerEntry.TimestampUtc.AddDays(30))],
            []);

        var reloaded = readerStore.Query(new ActivityLogQuery { Account = "shared_acc" });
        Assert.That(reloaded.Select(e => e.Id), Is.EqualTo(new[] { "ext-proc-1" }));
    }

    /// <summary>Zen moved to and from the vault, Mount Shards and a save which failed are in the log; a refused move isn't.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultZenShardsAndSaveFailuresAreLoggedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        ((GameContext)context).StopPeriodicTasks();
        context.Configuration.MaximumVaultMoney = 1_000_000;
        context.Configuration.MaximumInventoryMoney = 1_000_000;
        if (ActivityLogPlugIn.Get(context) is not { } plugIn)
        {
            plugIn = new ActivityLogPlugIn();
            context.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        }

        plugIn.Configuration = new ActivityLogConfiguration { Enabled = true, FileName = this._file };
        var player = await CreatePlayerAsync(context, "vault_acct").ConfigureAwait(false);
        var storage = new HNMO.Persistence.BasicModel.ItemStorage();
        player.Vault = new Storage(InventoryConstants.WarehouseSize, storage);
        player.Money = 500;

        Assert.That(player.TryDepositVaultMoney(300), Is.True);
        Assert.That(player.TryDepositVaultMoney(5_000), Is.False);
        Assert.That(player.TryTakeVaultMoney(100), Is.True);
        plugIn.RecordMountShards(player, -20, 5, "Craft");
        plugIn.RecordSaveFailure(player);

        var rows = ActivityLogStore.Open(this._file).Query();
        Assert.Multiple(() =>
        {
            Assert.That(rows.Where(r => r.Kind == ActivityKind.VaultZen).Select(r => r.ZenDelta), Is.EquivalentTo(new long[] { -300, 100 }));
            Assert.That(rows.Single(r => r.Kind == ActivityKind.MountShards).ItemSummary, Does.StartWith("-20"));
            Assert.That(rows.Count(r => r.Kind == ActivityKind.SaveFailure), Is.EqualTo(1));
            Assert.That(rows.Select(r => r.Account).Distinct(), Is.EqualTo(new[] { "vault_acct" }));
        });
    }

    /// <summary>Verifies bot players (Account.IsBot, BotPlayer, and template players) and IsBot external entries are skipped while human OfflinePlayers are logged.</summary>
    [Test]
    public async Task BotsAndTemplatesAreSkippedWhileHumanOfflinePlayerIsLoggedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var plugIn = new ActivityLogPlugIn
        {
            Configuration = new ActivityLogConfiguration { Enabled = true, FileName = this._file },
        };
        var item = CreateItem("Jewel of Bless", 0, false);

        var botAccount = await CreatePlayerAsync(context, "bot_acct").ConfigureAwait(false);
        botAccount.Account!.IsBot = true;
        var templatePlayer = await CreatePlayerAsync(context, "template_acct").ConfigureAwait(false);
        templatePlayer.Account!.IsTemplate = true;
        var humanOffline = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(context).ConfigureAwait(false);
        humanOffline.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "human_off", VaultPassword = string.Empty, IsBot = false };
        humanOffline.SelectedCharacter!.Name = "HumanOff";

        plugIn.RecordLoot(botAccount, item, "Lorencia");
        plugIn.RecordNpcBuy(botAccount, item, "Hanzo", 1000);
        plugIn.RecordNpcSell(botAccount, item, "Hanzo", 500);
        plugIn.RecordDrop(botAccount, item, "Lorencia");
        plugIn.RecordPickup(botAccount, item, "Lorencia");
        plugIn.RecordPvpKill(botAccount, humanOffline);
        plugIn.RecordAntiCheat(botAccount, "speed", "test");
        plugIn.RecordLoot(templatePlayer, item, "Lorencia");
        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = "ext_bot",
            IsBot = true,
        }, this._file);

        // Non-bot OfflinePlayer (human /offlevel or /offtrade) is still recorded.
        plugIn.RecordNpcBuy(humanOffline, item, "Hanzo", 1000);

        var rows = ActivityLogStore.Open(this._file).Query();
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(rows[0].Account, Is.EqualTo("human_off"));
            Assert.That(rows[0].Kind, Is.EqualTo(ActivityKind.NpcBuy));
        });
    }

    /// <summary>Verifies HnmoStateRetentionPlugIn archives expired activityLog.entry rows at utcNow (without waiting an extra grace window) while keeping non-expired rows.</summary>
    [Test]
    public void StateRetentionArchivesExpiredActivityLogAtUtcNowWithoutExtraGrace()
    {
        var now = new DateTime(2026, 12, 20, 5, 0, 0, DateTimeKind.Utc);
        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(path, backend);

        backend.UpsertBatch(
            [
                new HnmoFeatureRow(ActivityLogStore.FeatureKey, "expired-act", "{\"kind\":11}", now.AddDays(-31), now.AddMinutes(-1)),
                new HnmoFeatureRow(ActivityLogStore.FeatureKey, "fresh-act", "{\"kind\":11}", now.AddDays(-1), now.AddDays(29)),
                new HnmoFeatureRow("topRaces.run", "recent-race", "{}", now.AddDays(-5), now.AddDays(-1)),
            ],
            []);

        var retention = new HnmoStateRetentionPlugIn
        {
            Configuration = new HnmoStateRetentionConfiguration { FileName = this._file, ArchiveFinishedDataAfterDays = 30 },
        };
        var archived = retention.ArchiveNow(now);

        var remaining = backend.LoadAll(ActivityLogStore.FeatureKey).Select(r => r.ScopeId).ToArray();
        var races = backend.LoadAll("topRaces.run").Select(r => r.ScopeId).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(archived, Is.EqualTo(1));
            Assert.That(remaining, Is.EqualTo(new[] { "fresh-act" }));
            Assert.That(races, Is.EqualTo(new[] { "recent-race" }));
        });
    }

    /// <summary>Verifies queryable (PostgreSQL-mode) backends bypass the in-memory entry cache across writes, queries, and archival.</summary>
    [Test]
    public void QueryBackendDoesNotCacheEntriesAcrossWritesQueriesAndArchival()
    {
        const int totalEntries = 10_000;
        const int expiredCount = 5;
        const int serialCount = 10;
        const int pvpCount = 10;

        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        var stub = new StubQueryRowBackend();
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(path, stub);
        var store = ActivityLogStore.Open(this._file);

        var baseUtc = new DateTime(2026, 12, 20, 1, 0, 0, DateTimeKind.Utc);
        var trackedSerial = Guid.NewGuid();
        var serialToken = trackedSerial.ToString("N");
        var queued = 0;

        for (var i = 0; i < totalEntries - 1; i++)
        {
            var isExpired = i < expiredCount;
            var hasSerial = i >= expiredCount && i < expiredCount + serialCount;
            var isPvp = i >= expiredCount + serialCount && i < expiredCount + serialCount + pvpCount;
            var entry = new ActivityLogEntry
            {
                Id = $"pg-{i:D5}",
                TimestampUtc = isExpired ? baseUtc.AddDays(-10).AddSeconds(i) : baseUtc.AddSeconds(i),
                Kind = isPvp ? ActivityKind.PvpKill : ActivityKind.Loot,
                PvpMode = isPvp ? ActivityPvpMode.Arena : null,
                Account = hasSerial ? "pg_serial_acc" : $"acc_{i}",
                Character = $"Hero{i}",
                ItemSerials = hasSerial ? serialToken : string.Empty,
            };

            Assert.That(store.Enqueue(entry, retentionDays: isExpired ? 1 : 30), Is.True);
            if (++queued == ActivityLogStore.QueueCapacity)
            {
                Assert.That(store.FlushPending(), Is.EqualTo(queued));
                queued = 0;
            }
        }

        if (queued > 0)
        {
            Assert.That(store.FlushPending(), Is.EqualTo(queued));
        }

        store.Append(
            new ActivityLogEntry
            {
                Id = $"pg-{totalEntries - 1:D5}",
                TimestampUtc = baseUtc.AddSeconds(totalEntries - 1),
                Kind = ActivityKind.Loot,
                Account = "acc_last",
                Character = "HeroLast",
            },
            retentionDays: 30);

        Assert.Multiple(() =>
        {
            Assert.That(store.CachedEntryCount, Is.Zero);
            Assert.That(stub.LoadAllCalls, Is.Zero, "Writes on a query backend must not call LoadAll.");
            Assert.That(stub.CountRows(ActivityLogStore.FeatureKey), Is.EqualTo(totalEntries));
        });

        var fromUtc = baseUtc.AddHours(-1);
        var recent = store.QueryRecent(fromUtc, 5);
        var itemHistory = store.QueryItemHistory(trackedSerial, fromUtc, 10);
        var pvpKills = store.QueryPvpKills(ActivityPvpMode.Arena, fromUtc, 10);
        Assert.Multiple(() =>
        {
            Assert.That(recent.Select(e => e.Id).ToArray(), Is.EqualTo(new[] { "pg-09999", "pg-09998", "pg-09997", "pg-09996", "pg-09995" }));
            Assert.That(itemHistory, Has.Count.EqualTo(serialCount));
            Assert.That(pvpKills, Has.Count.EqualTo(pvpCount));
            Assert.That(store.CachedEntryCount, Is.Zero);
            Assert.That(stub.LoadAllCalls, Is.Zero);
        });

        var queried = store.Query(new ActivityLogQuery { Account = "pg_serial_acc", MaxResults = 50 });
        Assert.Multiple(() =>
        {
            Assert.That(queried, Has.Count.EqualTo(serialCount));
            Assert.That(store.CachedEntryCount, Is.Zero);
            Assert.That(stub.LoadAllCalls, Is.EqualTo(1));
        });

        stub.ReturnNullForIndexedPages = true;
        Assert.Multiple(() =>
        {
            Assert.That(store.QueryRecent(fromUtc, 3, excludeBots: true).Select(e => e.Id).ToArray(), Is.EqualTo(new[] { "pg-09999", "pg-09998", "pg-09997" }));
            Assert.That(store.QueryItemHistory(trackedSerial, fromUtc, 10), Has.Count.EqualTo(serialCount));
            Assert.That(store.QueryPvpKills(ActivityPvpMode.Arena, fromUtc, 10), Has.Count.EqualTo(pvpCount));
            Assert.That(store.CachedEntryCount, Is.Zero);
        });

        var loadAllBeforeArchive = stub.LoadAllCalls;
        var archived = store.ArchiveExpired(baseUtc);
        Assert.Multiple(() =>
        {
            Assert.That(archived, Is.EqualTo(expiredCount));
            Assert.That(store.CachedEntryCount, Is.Zero);
            Assert.That(stub.LoadAllCalls, Is.EqualTo(loadAllBeforeArchive));
        });
    }

    /// <summary>Verifies non-query backends prune expired entries from the in-memory cache during ArchiveExpired.</summary>
    [Test]
    public void InMemoryBackendArchiveExpiredPrunesCachedEntries()
    {
        var store = ActivityLogStore.Open(this._file);
        var now = new DateTime(2026, 12, 20, 6, 0, 0, DateTimeKind.Utc);
        var path = HnmoStateStore.ResolveStateFilePath(this._file)!;
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(path);

        store.Append(new ActivityLogEntry { Id = "expired-1", TimestampUtc = now.AddDays(-10), Kind = ActivityKind.Drop }, retentionDays: 2);
        store.Append(new ActivityLogEntry { Id = "expired-2", TimestampUtc = now.AddDays(-5), Kind = ActivityKind.Pickup }, retentionDays: 5);
        store.Append(new ActivityLogEntry { Id = "fresh-1", TimestampUtc = now.AddDays(-2), Kind = ActivityKind.Trade }, retentionDays: 30);
        store.Append(new ActivityLogEntry { Id = "fresh-2", TimestampUtc = now, Kind = ActivityKind.Loot }, retentionDays: 30);
        Assert.That(store.CachedEntryCount, Is.EqualTo(4));

        var archived = store.ArchiveExpired(now);
        Assert.Multiple(() =>
        {
            Assert.That(archived, Is.EqualTo(2));
            Assert.That(store.CachedEntryCount, Is.EqualTo(2));
            Assert.That(store.GetCachedEntryIds(), Is.EquivalentTo(new[] { "fresh-1", "fresh-2" }));
            Assert.That(store.Query().Select(e => e.Id).ToArray(), Is.EqualTo(new[] { "fresh-2", "fresh-1" }));
        });

        var seededExpired = new ActivityLogEntry { Id = "seeded-expired", TimestampUtc = now.AddDays(-15), Kind = ActivityKind.Grant };
        backend.UpsertBatch(
            [new HnmoFeatureRow(ActivityLogStore.FeatureKey, seededExpired.Id, JsonSerializer.Serialize(seededExpired, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), seededExpired.TimestampUtc, now.AddMinutes(-1))],
            []);
        Assert.That(store.Query().Select(e => e.Id), Does.Contain("seeded-expired"));
        Assert.That(store.CachedEntryCount, Is.EqualTo(3));

        var archivedSeeded = store.ArchiveExpired(now);
        Assert.Multiple(() =>
        {
            Assert.That(archivedSeeded, Is.EqualTo(1));
            Assert.That(store.CachedEntryCount, Is.EqualTo(2));
            Assert.That(store.GetCachedEntryIds(), Is.EquivalentTo(new[] { "fresh-1", "fresh-2" }));
        });
    }

    /// <summary>Verifies non-query backends cap the in-memory cache at the newest MaxCachedEntries rows.</summary>
    [Test]
    public void InMemoryBackendCapsCachedEntriesAtNewestFiftyThousand()
    {
        var store = ActivityLogStore.Open(this._file);
        var baseUtc = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        const int total = ActivityLogStore.MaxCachedEntries + 5;
        var queued = 0;

        for (var i = 0; i < total; i++)
        {
            var entry = new ActivityLogEntry
            {
                Id = $"cap-{i:D5}",
                TimestampUtc = baseUtc.AddSeconds(i),
                Kind = ActivityKind.Loot,
            };

            Assert.That(store.Enqueue(entry, retentionDays: 30), Is.True);
            if (++queued == ActivityLogStore.QueueCapacity)
            {
                Assert.That(store.FlushPending(), Is.EqualTo(queued));
                queued = 0;
            }
        }

        if (queued > 0)
        {
            Assert.That(store.FlushPending(), Is.EqualTo(queued));
        }

        store.Append(
            new ActivityLogEntry
            {
                Id = "cap-too-old",
                TimestampUtc = baseUtc.AddSeconds(-10),
                Kind = ActivityKind.Loot,
            },
            retentionDays: 30);

        var cachedIds = store.GetCachedEntryIds().ToHashSet(StringComparer.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(ActivityLogStore.MaxCachedEntries, Is.EqualTo(50_000));
            Assert.That(store.CachedEntryCount, Is.EqualTo(ActivityLogStore.MaxCachedEntries));
            Assert.That(cachedIds, Does.Not.Contain("cap-too-old"));
            for (var i = 0; i < 5; i++)
            {
                Assert.That(cachedIds, Does.Not.Contain($"cap-{i:D5}"));
            }

            Assert.That(cachedIds, Does.Contain("cap-00005"));
            Assert.That(cachedIds, Does.Contain($"cap-{total - 1:D5}"));
        });

        ActivityLogStore.ResetForTests();
        var reloaded = ActivityLogStore.Open(this._file);
        Assert.That(reloaded.Query(new ActivityLogQuery { MaxResults = 1 }).Single().Id, Is.EqualTo($"cap-{total - 1:D5}"));
        var reloadedIds = reloaded.GetCachedEntryIds().ToHashSet(StringComparer.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.CachedEntryCount, Is.EqualTo(ActivityLogStore.MaxCachedEntries));
            Assert.That(reloadedIds, Does.Not.Contain("cap-too-old"));
            Assert.That(reloadedIds, Does.Not.Contain("cap-00004"));
            Assert.That(reloadedIds, Does.Contain("cap-00005"));
            Assert.That(reloadedIds, Does.Contain($"cap-{total - 1:D5}"));
        });
    }

    private sealed class StubQueryRowBackend : IHnmoPlayerStateRowQueryBackend
    {
        private static readonly JsonSerializerOptions CamelCaseJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        private readonly InMemoryHnmoPlayerStateRowBackend _inner = new();

        public int LoadAllCalls { get; private set; }

        public bool ReturnNullForIndexedPages { get; set; }

        public void EnsureSchema() => this._inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            this.LoadAllCalls++;
            return this._inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => this._inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null)
            => this._inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => this._inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => this._inner.CountArchivedRows(feature);

        public HnmoFeatureRow? FindRow(string feature, string scopeId)
            => this._inner.LoadScopeRows(feature, scopeId).FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));

        public IReadOnlyList<HnmoFeatureRow> LoadScopePage(string feature, string scopePrefix, int offset, int limit)
            => this._inner.LoadScopeRows(feature, scopePrefix)
                .OrderByDescending(r => r.UpdatedAtUtc)
                .ThenByDescending(r => r.ScopeId, StringComparer.Ordinal)
                .Skip(offset)
                .Take(limit)
                .ToList();

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys = null,
            IReadOnlyCollection<int>? allowedKinds = null)
            => this.LoadActivityRecentPage(fromUtc, limit, excludeBots, excludedKeys, allowedKinds, requireAccount: false);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys,
            IReadOnlyCollection<int>? allowedKinds,
            bool requireAccount)
            => this.ReturnNullForIndexedPages
                ? null
                : this.FilterActivityRows(fromUtc, limit, entry => !excludeBots || !entry.IsBot);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit)
            => this.LoadActivityItemPage(serial, fromUtc, limit, false, null, null, false);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(
            Guid serial,
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys = null)
            => this.LoadActivityItemPage(serial, fromUtc, limit, excludeBots, excludedKeys, null, false);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(
            Guid serial,
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys,
            IReadOnlyCollection<int>? allowedKinds,
            bool requireAccount = false)
        {
            if (this.ReturnNullForIndexedPages)
            {
                return null;
            }

            var token = serial.ToString("N");
            return this.FilterActivityRows(
                fromUtc,
                limit,
                entry => entry.ItemSerials.Split(',').Contains(token, StringComparer.Ordinal));
        }

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityCombatPage(int kind, int mode, DateTime fromUtc, int limit)
            => this.LoadActivityCombatPage(kind, mode, fromUtc, limit, false, null);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityCombatPage(
            int kind,
            int mode,
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys = null)
            => this.ReturnNullForIndexedPages
                ? null
                : this.FilterActivityRows(fromUtc, limit, entry => (int)entry.Kind == kind && entry.PvpMode is { } entryMode && (int)entryMode == mode);

        private IReadOnlyList<HnmoFeatureRow> FilterActivityRows(DateTime fromUtc, int limit, Func<ActivityLogEntry, bool> predicate)
            => this._inner.LoadAll(ActivityLogStore.FeatureKey)
                .Where(row => row.UpdatedAtUtc >= fromUtc)
                .Select(row => (Row: row, Entry: JsonSerializer.Deserialize<ActivityLogEntry>(row.PayloadJson, CamelCaseJson)))
                .Where(x => x.Entry is not null && predicate(x.Entry))
                .OrderByDescending(x => x.Row.UpdatedAtUtc)
                .ThenByDescending(x => x.Row.ScopeId, StringComparer.Ordinal)
                .Take(limit)
                .Select(x => x.Row)
                .ToList();
    }

    private static async ValueTask<Player> CreatePlayerAsync(IGameContext context, string login)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = login, VaultPassword = string.Empty };
        player.SelectedCharacter!.Name = login + "Hero";
        return player;
    }
}
