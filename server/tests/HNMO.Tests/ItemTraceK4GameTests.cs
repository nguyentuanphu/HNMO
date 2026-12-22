// <copyright file="ItemTraceK4GameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// K4 item trace in the game: a trace store that is down never loses an item or stops a game action; "valuable" is
/// decided without a database read; admin-made items carry the admin, gift id and reason; shop, chaos mix and market
/// steps are traced whether or not the activity log is on.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4GameTests
{
    private const byte InventorySlot = 20;
    private const byte GoblinBoxMixId = 47;

    private GameConfiguration? _seasonSix;
    private IGameContext? _seasonSixContext;

    /// <summary>Starts every test with empty registries and fast retries.</summary>
    [SetUp]
    public void SetUp()
    {
        ItemTraceRegistry.ResetForTests();
        GiftItemRegistry.ResetForTests();
        ItemTraceRegistry.RetryDelays = [TimeSpan.FromMilliseconds(1)];
    }

    /// <summary>Leaves empty registries for the next fixture.</summary>
    [TearDown]
    public void TearDown()
    {
        ItemTraceRegistry.ResetForTests();
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>
    /// Fault injection: the trace database is down while a monster drops three items (two valuable, one potion). All three
    /// land on the map; the trace records are retried, then dropped and counted.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AllMonsterDropsArriveWhileTheTraceDatabaseIsDownAsync()
    {
        var store = new FailingStore();
        ItemTraceRegistry.Configure(store);
        var context = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        context.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.PlugIns.GameplayRules.MonsterAiPlugIn>();
        var map = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var monsterDef = new MonsterDefinition { Number = 1, Designation = "Hound", ViewRange = 5, AttackRange = 1, MoveRange = 3, AttackDelay = TimeSpan.FromMilliseconds(1500), MoveDelay = TimeSpan.FromMilliseconds(400) };
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = 50 });
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.DefensePvm, Value = 0 });
        var drops = new[]
        {
            new Item { Definition = new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 }, Durability = 1 },
            new Item { Definition = new ItemDefinition { Group = 14, Number = 1, Name = "Small Healing Potion", Width = 1, Height = 1, Durability = 1 }, Durability = 1 },
            new Item { Definition = new ItemDefinition { Group = 0, Number = 0, Name = "Kris", Width = 1, Height = 2, Durability = 20 }, Durability = 20, Level = 11 },
        };
        var dropGenerator = new Mock<IDropGenerator>();
        dropGenerator.Setup(g => g.GenerateItemDropsAsync(It.IsAny<MonsterDefinition>(), It.IsAny<int>(), It.IsAny<Player>()))
            .ReturnsAsync((drops, (uint?)null));
        var spawnArea = new MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = map.Definition, X1 = 180, Y1 = 130, X2 = 180, Y2 = 130, Quantity = 1, MaximumHealthOverride = 100 };
        var monster = new Monster(spawnArea, monsterDef, map, dropGenerator.Object, new NullMonsterIntelligence(), context.PlugInManager, context.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();
        await map.AddAsync(monster).ConfigureAwait(false);
        var dropped = new List<DroppedItem>();
        var allDropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        map.ObjectAdded += args =>
        {
            if (args.Object is DroppedItem item)
            {
                lock (dropped)
                {
                    dropped.Add(item);
                    if (dropped.Count == drops.Length)
                    {
                        allDropped.TrySetResult();
                    }
                }
            }

            return ValueTask.CompletedTask;
        };
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Position = new Point(181, 130);
        player.Attributes![Stats.Level] = 10;
        await map.AddAsync(player).ConfigureAwait(false);

        var method = typeof(AttackableNpcBase).GetMethod("HitAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await ((ValueTask)method.Invoke(monster, [new HitInfo(1000, 0, DamageAttributes.Undefined), player, null, null])!).ConfigureAwait(false);
        await allDropped.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(dropped.Select(d => d.Item), Is.EquivalentTo(drops), "every drop is on the map");
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
        Assert.That(store.WriteAttempts, Is.GreaterThan(0), "the writer tried the database");
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(2), "the two valuable origins were dropped and counted; the potion waits for its pickup");
        Assert.That(ItemTraceRegistry.FailedAttemptCount, Is.GreaterThanOrEqualTo(2), "a failed batch is retried before it is dropped");
    }

    /// <summary>Fault injection: a trade of a valuable item completes while the trace database is down.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ATradeCompletesWhileTheTraceDatabaseIsDownAsync()
    {
        var store = new FailingStore();
        ItemTraceRegistry.Configure(store);
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);
        var jewel = CreateJewel();
        await trader1.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false);

        var buttons = new TradeButtonAction();
        await buttons.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await buttons.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(trader2.Inventory!.Items, Does.Contain(jewel), "the partner has the item");
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
        Assert.That(store.WriteAttempts, Is.GreaterThan(0));
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1), "the trade move was dropped and counted");
    }

    /// <summary>Fault injection: a player drops a valuable item while the trace database is down; the drop happens.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task APlayerDropHappensWhileTheTraceDatabaseIsDownAsync()
    {
        ItemTraceRegistry.Configure(new FailingStore());
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var jewel = CreateJewel();
        jewel.Definition!.IsDroppable = true;
        await player.Inventory!.AddItemAsync(InventorySlot, jewel).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, InventorySlot, new Point(10, 10)).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(InventorySlot), Is.Null);
    }

    /// <summary>
    /// A game action never waits for the trace database: with a store that hangs, recording returns at once and the
    /// queue drops (and counts) what doesn't fit.
    /// </summary>
    [Test]
    public void RecordingNeverWaitsForTheDatabase()
    {
        var store = new HangingStore();
        ItemTraceRegistry.Configure(store);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < ItemTraceRegistry.QueueCapacity + ItemTraceRegistry.MaxBatchSize + 10; i++)
        {
            ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), Guid.NewGuid(), ItemMoveKinds.Trade, "a", "b", null, null, string.Empty, DateTimeOffset.UtcNow), isValuable: true);
        }

        stopwatch.Stop();
        store.Release.Set();
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        Assert.That(ItemTraceRegistry.DroppedCount, Is.GreaterThan(0), "a full queue drops and counts");
    }

    /// <summary>
    /// "Valuable" is decided from the item itself: recording moves of a potion and of a jewel reads nothing from the
    /// store; only the jewel's move is written.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ValuableIsDecidedWithoutADatabaseReadAsync()
    {
        var store = new RecordingStore();
        ItemTraceRegistry.Configure(store);
        await Task.Delay(50).ConfigureAwait(false); // the admin-made flags load once at Configure
        store.Reads = 0;
        var potion = new HNMO.Persistence.BasicModel.Item { Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 1, Name = "Potion", Width = 1, Height = 1 }, Serial = Guid.NewGuid() };
        var jewel = CreateJewel();

        for (var i = 0; i < 10; i++)
        {
            ItemTraceHelper.RecordMove(potion, ItemMoveKinds.Warehouse, null);
            ItemTraceHelper.RecordMove(jewel, ItemMoveKinds.Warehouse, null);
        }

        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(store.Reads, Is.Zero, "no read per move");
        Assert.That(store.Moves.Select(m => m.Serial).Distinct(), Is.EqualTo(new[] { jewel.Serial!.Value }));
    }

    /// <summary>
    /// GM give (admin panel to a live character): the origin names the admin, the gift id and the reason, and the
    /// plain +0 item counts as valuable from then on (its moves are traced). A control item made the same way but not
    /// given by an admin has no moves.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AGmGiftHasTheAdminOriginAndIsTracedAsync()
    {
        var context = await this.GetSeasonSixContextAsync().ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account!.LoginName = "k4receiver";
        var specification = new ItemSpecification(0, 0) { GrantedBy = "host-admin", GrantReason = "Tournament winner prize", Bound = false };

        var result = await HNMO.GameLogic.Administration.GameMasterActions.GiveItemAsync(player, specification).ConfigureAwait(false);
        Assert.That(result.Succeeded, Is.True, result.Error);
        var given = player.Inventory!.Items.Single(i => i.Definition!.Group == 0 && i.Definition.Number == 0);
        ItemTraceHelper.RecordMove(given, ItemMoveKinds.Warehouse, player);
        var plain = new HNMO.Persistence.BasicModel.Item { Definition = given.Definition, Serial = Guid.NewGuid() };
        ItemTraceHelper.RecordMove(plain, ItemMoveKinds.Warehouse, player);
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var origin = await ItemTraceRegistry.GetOriginAsync(given.Serial).ConfigureAwait(false);
        Assert.That(origin, Is.Not.Null);
        Assert.That(origin!.SourceKind, Is.EqualTo(ItemOriginKinds.AdminAddItem));
        Assert.That(origin.AdminUser, Is.EqualTo("host-admin"));
        Assert.That(origin.Reason, Is.EqualTo("Tournament winner prize"));
        Assert.That(origin.GiftId, Is.EqualTo(GiftItemRegistry.GetTag(given.Serial)!.GiftId));
        Assert.That(origin.OwnerAccount, Is.EqualTo("k4receiver"));
        Assert.That(await ItemTraceRegistry.GetTimelineAsync(given.Serial!.Value).ConfigureAwait(false), Has.Count.EqualTo(1), "the admin-made item is valuable");
        Assert.That(await ItemTraceRegistry.GetTimelineAsync(plain.Serial!.Value).ConfigureAwait(false), Is.Empty, "control: the same plain item, not admin-made, has no moves");
    }

    /// <summary>A purchase from an NPC shop gets a Shop origin (no activity log plug-in active).</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AnNpcShopPurchaseGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 1_000_000;
        var definition = new ItemDefinition { Group = 15, Number = 3, Name = "Scroll", Value = 500, PriceDefinition = new HNMO.Persistence.BasicModel.ItemPriceDefinition { BasePriceFormula = "value" }, Width = 1, Height = 1, Durability = 10 };
        var storeItem = new Mock<Item>();
        storeItem.SetupAllProperties();
        storeItem.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        storeItem.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        storeItem.Object.Definition = definition;
        storeItem.Object.Durability = 3;
        storeItem.Object.ItemSlot = 5;
        storeItem.Object.Serial = Guid.NewGuid(); // a template serial must not be shared by every purchase
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item> { storeItem.Object });
        player.OpenedNpc = new NonPlayerCharacter(null!, new MonsterDefinition { Designation = "Potion Girl", MerchantStore = store.Object }, null!);

        await new BuyNpcItemAction().BuyItemAsync(player, 5).ConfigureAwait(false);
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var bought = player.Inventory!.Items.Single();
        Assert.That(bought.Serial, Is.Not.Null.And.Not.EqualTo(storeItem.Object.Serial));
        var origin = await ItemTraceRegistry.GetOriginAsync(bought.Serial).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Shop));
        Assert.That(origin!.SourceDetail, Does.Contain("Potion Girl"));
    }

    /// <summary>
    /// A chaos mix is traced with the activity log off: the result gets a ChaosMix origin naming the valuable input,
    /// and the used-up valuable input gets a Delete move. A plain input (control) gets no move.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AChaosMixIsTracedWithoutTheActivityLogAsync()
    {
        var context = await this.GetSeasonSixContextAsync().ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.OpenedNpc = new NonPlayerCharacter(null!, this._seasonSix!.Monsters.First(m => m.NpcWindow == NpcWindow.ChaosMachine), null!);
        var key = await this.AddToChaosMachineAsync(player, 113).ConfigureAwait(false); // Golden Key
        var box = await this.AddToChaosMachineAsync(player, 121).ConfigureAwait(false); // Sealed Golden Box
        var keyTag = new GiftItemTag(key.EnsureSerial(), IsGift: true, IsBound: false, Guid.NewGuid(), "GiftBox", "host", "Event key for the winner", DateTimeOffset.UtcNow);
        GiftItemRegistry.Register(keyTag);
        ItemTraceHelper.RecordGiftOrigin(key, keyTag, "acc", "char");
        box.EnsureSerial();
        Assert.That(HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.Get(context), Is.Null, "the activity log is off");

        await new ItemCraftAction().MixItemsAsync(player, GoblinBoxMixId, 0).ConfigureAwait(false);
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var result = player.TemporaryStorage!.Items.Single();
        Assert.That(result.Definition!.Number, Is.EqualTo(123));
        var origin = await ItemTraceRegistry.GetOriginAsync(result.Serial).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.ChaosMix));
        Assert.That(origin!.SourceDetail, Does.Contain(key.Serial!.Value.ToString("N")));
        var keyMoves = await ItemTraceRegistry.GetTimelineAsync(key.Serial!.Value).ConfigureAwait(false);
        Assert.That(keyMoves.Select(m => m.EventKind), Is.EqualTo(new[] { ItemMoveKinds.Delete }));
        Assert.That(await ItemTraceRegistry.GetTimelineAsync(box.Serial!.Value).ConfigureAwait(false), Is.Empty, "control: the plain box is not valuable");
    }

    /// <summary>Listing and cancelling a valuable item on the market is traced with the real item's serial; a plain item (control) is not.</summary>
    /// <param name="valuable">Whether the listed item is valuable.</param>
    /// <returns>The test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task MarketStepsOfAValuableItemAreTracedAsync(bool valuable)
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-k4-market-{Guid.NewGuid():N}.json");
        try
        {
            var market = new MarketPlugIn { Configuration = new MarketConfiguration { FileName = stateFile, AccessFee = 0, ListingZenFee = 0, SafeZoneOnly = false } };
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Account!.LoginName = "k4market";
            player.SelectedCharacter!.Name = "K4Seller";
            var item = new HNMO.Persistence.BasicModel.Item
            {
                Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = valuable ? (short)13 : (short)1, Name = "Test", Width = 1, Height = 1, Durability = 1, IsTradable = true, IsPersonalStoreSellable = true, IsStorable = true },
                Durability = 1,
                Serial = Guid.NewGuid(),
            };
            await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

            await market.ListItemAsync(player, InventorySlot, MarketCurrency.Zen, 1_000).ConfigureAwait(false);
            var listing = market.GetEngine().Store.Read(d => d.Listings.Single());
            Assert.That(market.GetEngine().CancelListing("k4market", listing.Id, isAdmin: false, "game", DateTime.UtcNow), Is.True);
            await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            var moves = await ItemTraceRegistry.GetTimelineAsync(item.Serial!.Value).ConfigureAwait(false);
            Assert.That(moves.Select(m => m.EventKind), valuable ? Is.EqualTo(new[] { ItemMoveKinds.Market, ItemMoveKinds.Market }) : Is.Empty);
            if (valuable)
            {
                Assert.That(moves[0].Details, Does.StartWith("List"));
                Assert.That(moves[1].Details, Does.StartWith("Cancel"));
            }
        }
        finally
        {
            File.Delete(stateFile);
        }
    }

    /// <summary>
    /// A low-value monster drop gets its origin only when a player picks it up (so items nobody takes don't fill the
    /// table); a valuable drop gets it at once.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ALowValueDropGetsItsOriginAtPickupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var potion = new HNMO.Persistence.BasicModel.Item { Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 1, Name = "Potion", Width = 1, Height = 1 } };
        var jewel = CreateJewel();
        jewel.Serial = null;

        ItemTraceHelper.RecordMonsterDrop(potion, "Spider", "Lorencia");
        ItemTraceHelper.RecordMonsterDrop(jewel, "Spider", "Lorencia");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(await ItemTraceRegistry.GetOriginAsync(potion.Serial).ConfigureAwait(false), Is.Null, "not yet picked up");
        Assert.That((await ItemTraceRegistry.GetOriginAsync(jewel.Serial).ConfigureAwait(false))?.MonsterName, Is.EqualTo("Spider"));

        ItemTraceHelper.OnPickedUp(potion, player, "Lorencia");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var origin = await ItemTraceRegistry.GetOriginAsync(potion.Serial).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.MonsterDrop));
        Assert.That(origin!.OwnerCharacter, Is.EqualTo(player.SelectedCharacter!.Name));
        Assert.That(await ItemTraceRegistry.GetTimelineAsync(potion.Serial!.Value).ConfigureAwait(false), Is.Empty, "a potion gets its origin only, no moves");
    }

    /// <summary>Escrow holding, seizing, and returning bound items writes ItemMoveKinds.Escrow moves into ItemTrace.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task EscrowBoundItemTraceRecordsHoldSeizeAndAdminReturnAsync()
    {
        var serial = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Bound gift test", DateTimeOffset.UtcNow));
        var boundItem = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 0, Name = "Kris", Width = 1, Height = 2, Durability = 20, IsTradable = true, IsStorable = true },
            Level = 0,
            Serial = serial,
        };
        var snap = new EscrowItemSnapshot
        {
            Group = 0,
            Number = 0,
            Level = 0,
            Serial = serial,
            NameEn = "Kris",
        };

        EscrowContractsPlugIn.TraceEscrowItemMove(boundItem, snap, "seller", "SellerChar", "buyer", null, "Held in escrow contract C-TRACE1");
        EscrowContractsPlugIn.TraceEscrowSnapshotMove(snap, "buyer", "BuyerChar", "seller", null, "Seized/frozen paid escrow C-TRACE1: bound item held for admin");
        EscrowContractsPlugIn.TraceEscrowSnapshotMove(snap, "admin", null, "seller", null, "Admin returned frozen bound escrow item of D-1 (contract C-TRACE1) to holder");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var timeline = await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(false);
        Assert.That(timeline, Has.Count.EqualTo(3));
        Assert.That(timeline.Select(e => e.EventKind), Is.All.EqualTo(ItemMoveKinds.Escrow));
        Assert.That(timeline.Select(e => e.Details), Is.EqualTo(new[]
        {
            "Held in escrow contract C-TRACE1",
            "Seized/frozen paid escrow C-TRACE1: bound item held for admin",
            "Admin returned frozen bound escrow item of D-1 (contract C-TRACE1) to holder",
        }));
    }

    private static HNMO.Persistence.BasicModel.Item CreateJewel() => new()
    {
        Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsTradable = true, IsStorable = true },
        Durability = 1,
        Serial = Guid.NewGuid(),
    };

    private async ValueTask<IGameContext> GetSeasonSixContextAsync()
    {
        if (this._seasonSixContext is { } existing)
        {
            return existing;
        }

        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        this._seasonSix = (await contextProvider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var mapInitializer = new MapInitializer(this._seasonSix, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._seasonSix, contextProvider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        this._seasonSixContext = gameContext;
        return gameContext;
    }

    private async ValueTask<Item> AddToChaosMachineAsync(Player player, short number)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._seasonSix!.Items.Single(i => i.Group == 14 && i.Number == number);
        item.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        return item;
    }

    /// <summary>A trace store whose database is down: every call throws.</summary>
    private sealed class FailingStore : IItemTraceStore
    {
        private int _writeAttempts;

        public int WriteAttempts => Volatile.Read(ref this._writeAttempts);

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._writeAttempts);
            throw new InvalidOperationException("database down");
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    }

    /// <summary>A trace store whose writes hang until released.</summary>
    private sealed class HangingStore : IItemTraceStore
    {
        public ManualResetEventSlim Release { get; } = new(false);

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
            => Task.Run(() => this.Release.Wait(TimeSpan.FromSeconds(30)), CancellationToken.None);

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    /// <summary>A trace store that keeps what is written and counts reads.</summary>
    private sealed class RecordingStore : IItemTraceStore
    {
        private int _reads;

        public List<ItemTraceEvent> Moves { get; } = [];

        public int Reads
        {
            get => Volatile.Read(ref this._reads);
            set => Volatile.Write(ref this._reads, value);
        }

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            lock (this.Moves)
            {
                this.Moves.AddRange(moves);
            }

            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._reads);
            return Task.FromResult<ItemOriginRecord?>(null);
        }

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._reads);
            return Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);
        }

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._reads);
            return Task.FromResult<IReadOnlyList<Guid>>([]);
        }

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this._reads);
            return Task.FromResult<IReadOnlyList<Guid>>([]);
        }
    }
}
