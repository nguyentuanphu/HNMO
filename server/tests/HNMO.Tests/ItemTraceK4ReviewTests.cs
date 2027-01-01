// <copyright file="ItemTraceK4ReviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// K4 review of 12 Dec 2026: origins of the remaining sources (owner decision), flush at shutdown, a bad record doesn't
/// cost its batch, the admin-made flags (never cleared, loaded again), the market withdrawal move, the drop move only
/// after the drop, the scan service waiting for the scan, and gift code claims for the weekly summary.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4ReviewTests
{
    private const byte InventorySlot = 20;

    /// <summary>Starts every test with an empty registry and fast retries.</summary>
    [SetUp]
    public void SetUp()
    {
        ItemTraceRegistry.ResetForTests();
        ItemTraceRegistry.RetryDelays = [TimeSpan.FromMilliseconds(1)];
        GiftCodeClaimAudit.Sink = null;
    }

    /// <summary>Leaves an empty registry.</summary>
    [TearDown]
    public void TearDown()
    {
        ItemTraceRegistry.ResetForTests();
        ItemTraceScan.Configure(null);
        GiftCodeClaimAudit.Sink = null;
    }

    /// <summary>A cash shop product delivered to the bag gets a CashShop origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ACashShopProductGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var product = new HNMO.Persistence.BasicModel.CashShopProduct
        {
            ProductSequence = 77,
            Price = 300,
            ItemDefinition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 3, Name = "Wings of Spirits", Width = 2, Height = 2, Durability = 255 },
        };
        var delivery = new InventoryProductDelivery();

        Assert.That(await delivery.DeliverAsync(player, product).ConfigureAwait(false), Is.EqualTo(CashShopUseResult.Success));
        await delivery.DeliveredAsync(player, product).ConfigureAwait(false);

        var origin = await this.OriginOfAsync(player.Inventory!.Items.Single()).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.CashShop));
        Assert.That(origin!.SourceDetail, Does.Contain("77"));
    }

    /// <summary>A castle siege reward gets a CastleSiege origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ACastleSiegeRewardGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var reward = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 };

        Assert.That(await HNMO.GameLogic.CastleSiege.CastleSiegeRewardDelivery.TryAddToInventoryAsync(player, reward).ConfigureAwait(false), Is.True);

        Assert.That((await this.OriginOfAsync(player.Inventory!.Items.Single()).ConfigureAwait(false))?.SourceKind, Is.EqualTo(ItemOriginKinds.CastleSiege));
    }

    /// <summary>An item the Muun exchange makes gets a Muun origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AMuunExchangeItemGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 16, Number = 1, Name = "Muun", Width = 1, Height = 1, Durability = 1 };
        var addNew = typeof(MuunCompanion).GetMethod("AddNewAsync", BindingFlags.NonPublic | BindingFlags.Static)!;

        var item = await ((ValueTask<Item?>)addNew.Invoke(null, [player, definition, (byte)0, (byte)1])!).ConfigureAwait(false);

        Assert.That((await this.OriginOfAsync(item).ConfigureAwait(false))?.SourceKind, Is.EqualTo(ItemOriginKinds.Muun));
    }

    /// <summary>The Moss merchant's gamble (a purchase whose item a plug-in replaces) gets a MossGamble origin; a plain purchase (control) a Shop origin.</summary>
    /// <param name="gamble">Whether a plug-in replaces the bought item.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AMossGambleGetsItsOwnOriginAsync(bool gamble)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 1_000_000;
        var voucher = new Mock<Item>();
        voucher.SetupAllProperties();
        voucher.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        voucher.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        voucher.Object.Definition = new ItemDefinition { Group = 13, Number = 71, Name = "Moss voucher", Value = 500, PriceDefinition = new HNMO.Persistence.BasicModel.ItemPriceDefinition { BasePriceFormula = "value" }, Width = 1, Height = 1, Durability = 1 };
        voucher.Object.Durability = 1;
        voucher.Object.ItemSlot = 5;
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item> { voucher.Object });
        player.OpenedNpc = new NonPlayerCharacter(null!, new MonsterDefinition { Number = 492, Designation = "Moss", MerchantStore = store.Object }, null!);
        var rolled = new HNMO.Persistence.BasicModel.Item { Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 5, Name = "Blade", Width = 1, Height = 3, Durability = 30 }, Durability = 30 };
        var plugIn = new Mock<INpcItemPurchasePlugIn>();
        plugIn.Setup(p => p.BeforePurchaseAsync(It.IsAny<Player>(), It.IsAny<NonPlayerCharacter>(), It.IsAny<NpcItemPurchaseArgs>()))
            .Callback<Player, NonPlayerCharacter, NpcItemPurchaseArgs>((_, _, args) => args.ReplacementItem = gamble ? rolled : null)
            .Returns(ValueTask.CompletedTask);
        plugIn.Setup(p => p.AfterPurchaseAsync(It.IsAny<Player>(), It.IsAny<NonPlayerCharacter>(), It.IsAny<NpcItemPurchaseArgs>(), It.IsAny<Item>())).Returns(ValueTask.CompletedTask);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(plugIn.Object);

        await new BuyNpcItemAction().BuyItemAsync(player, 5).ConfigureAwait(false);

        var origin = await this.OriginOfAsync(player.Inventory!.Items.Single()).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(gamble ? ItemOriginKinds.MossGamble : ItemOriginKinds.Shop));
    }

    /// <summary>Bot starter gear gets a Bot origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotStarterPotionsGetAnOriginAsync()
    {
        var configuration = new HNMO.Persistence.BasicModel.GameConfiguration();
        configuration.RawItems.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Name = "Large Healing Potion", Width = 1, Height = 1, Durability = 255 });
        configuration.RawItems.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 6, Name = "Large Mana Potion", Width = 1, Height = 1, Durability = 255 });
        var character = new HNMO.Persistence.BasicModel.Character { Name = "BotOne", CharacterClass = new HNMO.Persistence.BasicModel.CharacterClass(), Inventory = new HNMO.Persistence.BasicModel.ItemStorage() };
        var context = new Mock<HNMO.Persistence.IPlayerContext>();
        context.Setup(c => c.CreateNew<Item>(It.IsAny<object?[]>())).Returns(() => new HNMO.Persistence.BasicModel.Item());

        new HNMO.GameLogic.Bots.BotStarterGearEquipper(context.Object, configuration, character, 0).AddPotions();

        Assert.That(character.Inventory!.Items, Has.Count.EqualTo(2));
        foreach (var item in character.Inventory.Items)
        {
            Assert.That((await this.OriginOfAsync(item).ConfigureAwait(false))?.SourceKind, Is.EqualTo(ItemOriginKinds.Bot));
        }
    }

    /// <summary>
    /// Shutdown: the flush service writes what is still queued before the host stops (the store is slow, so the record
    /// is still queued when the host stops).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheFlushServiceWritesTheQueueAtShutdownAsync()
    {
        var store = new SlowStore(TimeSpan.FromMilliseconds(300));
        ItemTraceRegistry.Configure(store);
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        Assert.That(ItemTraceRegistry.PendingCount, Is.EqualTo(1));

        await new ItemTraceFlushService { Timeout = TimeSpan.FromSeconds(5) }.StopAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(ItemTraceRegistry.PendingCount, Is.Zero);
        Assert.That(store.Written, Is.EqualTo(1));
    }

    /// <summary>The host registers the flush service before the game servers, so it stops after them.</summary>
    [Test]
    public void TheFlushServiceIsRegisteredFirst()
    {
        var source = File.ReadAllText(Path.Combine(FindServerFolder(), "src", "Startup", "Program.cs"));
        var flush = source.IndexOf(".AddHostedService<HNMO.Interfaces.ItemTraceFlushService>()", StringComparison.Ordinal);
        var firstOther = source.IndexOf(".AddHostedService<", StringComparison.Ordinal);
        Assert.That(flush, Is.GreaterThan(0));
        Assert.That(flush, Is.EqualTo(firstOther), "hosted services stop in reverse order");
    }

    /// <summary>
    /// One record the store refuses (here: a text with a NUL character) doesn't cost its batch: after the retries the
    /// batch is written in parts, the good record is stored and only the bad one is dropped.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneBadRecordDropsOnlyItselfAsync()
    {
        var store = new NulRefusingStore();
        ItemTraceRegistry.Configure(store);
        store.Hold.Reset();
        ItemTraceRegistry.RecordOrigin(Origin(Guid.NewGuid(), "first")); // the writer waits in this batch...
        await store.Entered.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var good = Guid.NewGuid();
        var bad = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(Origin(good, "good"));
        ItemTraceRegistry.RecordOrigin(Origin(bad, "bad\0name")); // ...so these two go into the next batch together
        store.Hold.Set();

        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
        Assert.That(store.Serials, Does.Contain(good));
        Assert.That(store.Serials, Does.Not.Contain(bad));
        Assert.That(store.LargestBatchSeen, Is.EqualTo(2), "the two were in one batch");
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1));
    }

    /// <summary>The admin-made flags are never cleared: past the old 200,000 cap the first flag is still there.</summary>
    [Test]
    public void TheAdminMadeFlagsAreNeverCleared()
    {
        var first = Guid.NewGuid();
        ItemTraceRegistry.MarkAdminMade(first);
        for (var i = 0; i < 200_005; i++)
        {
            ItemTraceRegistry.MarkAdminMade(Guid.NewGuid());
        }

        Assert.That(ItemTraceRegistry.IsAdminMade(first), Is.True);
        Assert.That(ItemTraceRegistry.AdminMadeFlagCount, Is.EqualTo(200_006));
    }

    /// <summary>
    /// The first load of the admin-made flags fails (the tables don't exist yet); the writer loads them again later, so a
    /// K3 gift from before is valuable again.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheWriterLoadsTheAdminMadeFlagsAgainAsync()
    {
        var gift = Guid.NewGuid();
        var store = new FlakyFlagStore(gift);
        ItemTraceRegistry.AdminFlagsRetryInterval = TimeSpan.Zero;
        ItemTraceRegistry.Configure(store);
        await store.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(ItemTraceRegistry.IsAdminMade(gift), Is.False, "the first load failed");

        ItemTraceRegistry.RecordOrigin(Origin(Guid.NewGuid(), "any write"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(ItemTraceRegistry.IsAdminMade(gift), Is.True);
        Assert.That(ItemTraceRegistry.AdminMadeFlagsLoaded, Is.True);
    }

    /// <summary>
    /// Deferring the initial flag load prevents querying <c>hnmo.item_origin</c> before schema creation, and a missing
    /// <c>hnmo.item_origin</c> relation (<c>42P01</c> or message) logs one plain line without an exception stack trace.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeferredConfigureSkipsImmediateLoadAndMissingRelationLogsPlainLineAsync()
    {
        var gift = Guid.NewGuid();
        var store = new FlakyFlagStore(gift);
        var reports = new List<(string Message, Exception? Exception)>();
        ItemTraceRegistry.OnWriteProblem = (msg, ex) =>
        {
            lock (reports)
            {
                reports.Add((msg, ex));
            }
        };

        ItemTraceRegistry.Configure(store, loadImmediately: false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(store.FirstLoad.Task.IsCompleted, Is.False, "loadImmediately: false must not query before schema exists");
        Assert.That(ItemTraceRegistry.AdminMadeFlagsLoaded, Is.False);

        // First explicit load fails with missing relation -> plain message, null exception.
        Assert.That(await ItemTraceRegistry.LoadAdminMadeFlagsAsync(CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(reports, Has.Count.EqualTo(1));
        Assert.That(reports[0].Message, Does.Contain("hnmo.item_origin"));
        Assert.That(reports[0].Exception, Is.Null);

        // Second explicit load succeeds.
        Assert.That(await ItemTraceRegistry.LoadAdminMadeFlagsAsync(CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That(ItemTraceRegistry.IsAdminMade(gift), Is.True);
        Assert.That(ItemTraceRegistry.AdminMadeFlagsLoaded, Is.True);
    }

    /// <summary>A wrapped or SQLSTATE <c>42P01</c> error logs one plain line without an exception stack trace.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SqlState42P01LogsPlainLineWithoutExceptionAsync()
    {
        var store = new SqlStateThrowingStore("42P01");
        Exception? captured = new InvalidOperationException("sentinel");
        string? message = null;
        ItemTraceRegistry.OnWriteProblem = (msg, ex) => (message, captured) = (msg, ex);

        ItemTraceRegistry.Configure(store, loadImmediately: false);
        Assert.That(await ItemTraceRegistry.LoadAdminMadeFlagsAsync(CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(message, Does.Contain("hnmo.item_origin"));
        Assert.That(captured, Is.Null);
    }

    /// <summary>
    /// A listing that is withdrawn because its fee or save failed gets a MarketWithdrawn move after its List move, so
    /// the trace doesn't show the item as listed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWithdrawnListingIsTracedAsync()
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-k4-withdraw-{Guid.NewGuid():N}.json");
        try
        {
            var market = new MarketPlugIn { Configuration = new MarketConfiguration { FileName = stateFile, AccessFee = 0, ListingZenFee = 0, SafeZoneOnly = false } };
            var engine = market.GetEngine();
            var serial = Guid.NewGuid();
            var snapshot = new MarketItemSnapshot { NameEn = "Jewel of Bless", Serial = serial, Valuable = true };
            Assert.That(engine.CreateListing("k4seller", "Seller", snapshot, MarketCurrency.Zen, 1_000, DateTime.UtcNow, out var listing), Is.EqualTo(MarketListResult.Success));

            Assert.That(engine.WithdrawListing(listing!.Id), Is.True);
            await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            var moves = await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(false);
            Assert.That(moves.Select(m => m.EventKind), Is.EqualTo(new[] { ItemMoveKinds.Market, ItemMoveKinds.MarketWithdrawn }));
        }
        finally
        {
            File.Delete(stateFile);
        }
    }

    /// <summary>
    /// A drop whose save is uncertain disconnects the player without a save and writes no Drop move; a drop that happens (control) writes one.
    /// </summary>
    /// <param name="saveFails">Whether the save before the drop fails.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheDropMoveIsWrittenOnlyForADropThatHappenedAsync(bool saveFails)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var jewel = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsDroppable = true },
            Durability = 1,
            Serial = Guid.NewGuid(),
        };
        await player.Inventory!.AddItemAsync(InventorySlot, jewel).ConfigureAwait(false);
        if (saveFails)
        {
            player.SuspectReconciler = () => throw new InvalidOperationException("database down");
        }

        await new DropItemAction().DropItemAsync(player, InventorySlot, player.Position).ConfigureAwait(false);
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        // An uncertain save: nothing lies on the ground, and the player loads the item from the database at the next login.
        Assert.That(player.DisconnectWithoutSaveTask is not null, Is.EqualTo(saveFails), "an uncertain save disconnects without a save");
        var moves = await ItemTraceRegistry.GetTimelineAsync(jewel.Serial!.Value).ConfigureAwait(false);
        Assert.That(moves.Select(m => m.EventKind), saveFails ? Is.Empty : Is.EqualTo(new[] { ItemMoveKinds.Drop }));
    }

    /// <summary>
    /// The scan service doesn't give up when the scan isn't configured yet at start: it checks again each cycle and runs
    /// once the database is configured.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheScanServiceWaitsForTheScanToBeConfiguredAsync()
    {
        ItemTraceScan.Configure(null);
        var service = new ItemTraceScanService(NullLogger<ItemTraceScanService>.Instance)
        {
            UnavailableWait = TimeSpan.FromMilliseconds(20),
            FirstScanWait = TimeSpan.Zero,
            ScanInterval = TimeSpan.FromHours(1),
        };
        await service.StartAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await Task.Delay(100).ConfigureAwait(false);
            var scanner = new CountingScanner();
            ItemTraceScan.Configure(scanner);

            await scanner.Scanned.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(scanner.Baselines, Is.GreaterThanOrEqualTo(1));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A gift code's goods, once in the bag, are handed to the claim audit with the admin who saved the code and the
    /// number of items given; goods that are not a gift code (control) are not.
    /// </summary>
    /// <param name="isGiftCode">Whether the goods are a gift code's.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AGiftCodeClaimIsHandedToTheAuditAsync(bool isGiftCode)
    {
        var claims = new List<GiftCodeClaim>();
        GiftCodeClaimAudit.Sink = (claim, _) =>
        {
            lock (claims)
            {
                claims.Add(claim);
            }

            return ValueTask.CompletedTask;
        };
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "k4claimer";
        player.GameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 });
        var reward = new GiftCodeOwedReward
        {
            Reference = "r1:goods",
            Code = "LAUNCH",
            IsGiftCode = isGiftCode,
            GrantedBy = "host-admin",
            Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 3 }],
        };

        Assert.That(await GiftCodeRewards.GiveGoodsAsync(player, reward).ConfigureAwait(false), Is.True);
        await GiftCodeClaimAudit.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        if (isGiftCode)
        {
            var claim = claims.Single();
            Assert.That(claim.GrantedBy, Is.EqualTo("host-admin"));
            Assert.That(claim.ItemCount, Is.EqualTo(3));
            Assert.That(claim.AccountLogin, Is.EqualTo("k4claimer"));
        }
        else
        {
            Assert.That(claims, Is.Empty);
        }
    }

    private static ItemOriginRecord Origin(Guid serial, string detail) => new(serial, ItemOriginKinds.Quest, detail, null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x");

    private static string FindServerFolder()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "HNMO.sln")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The server folder wasn't found.");
    }

    private async Task<ItemOriginRecord?> OriginOfAsync(Item? item)
    {
        Assert.That(item?.Serial, Is.Not.Null, "the item got a serial");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return await ItemTraceRegistry.GetOriginAsync(item!.Serial).ConfigureAwait(false);
    }

    /// <summary>A store that writes slowly.</summary>
    private sealed class SlowStore(TimeSpan delay) : IItemTraceStore
    {
        private int _written;

        public int Written => Volatile.Read(ref this._written);

        public async Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref this._written, origins.Count + moves.Count);
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    /// <summary>A store that refuses a whole batch when any text holds a NUL character, as PostgreSQL does.</summary>
    private sealed class NulRefusingStore : IItemTraceStore
    {
        private int _largest;

        public ManualResetEventSlim Hold { get; } = new(true);

        public SemaphoreSlim Entered { get; } = new(0);

        public List<Guid> Serials { get; } = [];

        public int LargestBatchSeen => Volatile.Read(ref this._largest);

        public async Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            if (!this.Hold.IsSet)
            {
                this.Entered.Release();
                await Task.Run(() => this.Hold.Wait(TimeSpan.FromSeconds(10)), CancellationToken.None).ConfigureAwait(false);
            }

            var size = origins.Count + moves.Count;
            int seen;
            do
            {
                seen = Volatile.Read(ref this._largest);
            }
            while (size > seen && Interlocked.CompareExchange(ref this._largest, size, seen) != seen);

            if (origins.Any(o => o.SourceDetail.Contains('\0', StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("invalid byte sequence for encoding \"UTF8\": 0x00");
            }

            lock (this.Serials)
            {
                this.Serials.AddRange(origins.Select(o => o.Serial));
            }
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    /// <summary>A store whose first admin-made flag load fails.</summary>
    private sealed class FlakyFlagStore(Guid gift) : IItemTraceStore
    {
        private int _loads;

        public TaskCompletionSource FirstLoad { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref this._loads) == 1)
            {
                this.FirstLoad.TrySetResult();
                return Task.FromException<IReadOnlyList<Guid>>(new InvalidOperationException("relation \"hnmo.item_origin\" does not exist"));
            }

            return Task.FromResult<IReadOnlyList<Guid>>([gift]);
        }
    }

    /// <summary>A store whose admin-made flag load fails with a specific <c>SqlState</c> property (without referencing Npgsql).</summary>
    private sealed class SqlStateThrowingStore(string sqlState) : IItemTraceStore
    {
        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
            => Task.FromException<IReadOnlyList<Guid>>(new FakeSqlStateException(sqlState));

        private sealed class FakeSqlStateException(string sqlState) : Exception("relation missing")
        {
            public string SqlState { get; } = sqlState;
        }
    }

    /// <summary>A scanner that counts its calls.</summary>
    private sealed class CountingScanner : IItemTraceScanner
    {
        private int _baselines;

        public int Baselines => Volatile.Read(ref this._baselines);

        public TaskCompletionSource Scanned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<DateTimeOffset> EnsureBaselineAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._baselines);
            return Task.FromResult(DateTimeOffset.UtcNow);
        }

        public Task<ItemTraceScanResult> ScanAsync(int pageSize, int maxReported, string trigger, CancellationToken cancellationToken)
        {
            this.Scanned.TrySetResult();
            var now = DateTimeOffset.UtcNow;
            return Task.FromResult(new ItemTraceScanResult(now, now, now, 0, [], 0, 1, trigger, null));
        }
    }
}
