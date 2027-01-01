// <copyright file="PersonalStorePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// A personal store sale for Zen against a real PostgreSQL database: the item's new owner and the Zen of both players are
/// written in one transaction with the sale, before either player saves; a sale which the database refuses is taken back
/// completely (the item back into its store slot, the Zen back to the buyer).
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards; it never touches another
/// database of that server.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class PersonalStorePostgreSqlTests
{
    private const byte JewelGroup = 14;
    private const short JewelOfBless = 13;
    private const int Price = 50_000;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    private readonly string _databaseName = "hnmo_personal_store_" + Guid.NewGuid().ToString("N");
    private readonly string _stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-personal-store-pg-{Guid.NewGuid():N}.json");
    private readonly Dictionary<string, Guid> _loadedCharacterIds = new(StringComparer.Ordinal);
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database with all migrations and the data of version 0.75 with its test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the personal store.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        // The migrations take an advisory lock in the database itself, so the new database is created first (only this
        // one, with its unique name; the maintenance database of the server is only used to create and drop it).
        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = this._contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That(this._configuration.Items.Any(d => d.Group == JewelGroup && d.Number == JewelOfBless), Is.True, "the data of version 0.75 has the Jewel of Bless");
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (File.Exists(this._stateFile))
        {
            File.Delete(this._stateFile);
        }

        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>The sale is in the database before either player saves: the buyer owns the item and paid, the seller got the Zen.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AZenSaleIsWrittenWithTheMoneyOfBothPlayersAsync()
    {
        var (seller, buyer, item) = await this.PrepareAsync("test6", "test7", buyerMoneyInDatabase: 200_000).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Does.Contain(item), "the buyer has the item");
        Assert.That(buyer.Money, Is.EqualTo(200_000 - Price));
        Assert.That(seller.Money, Is.EqualTo(Price));
        Assert.That(await this.MoneyAsync("test7").ConfigureAwait(false), Is.EqualTo(200_000 - Price), "the buyer's payment is written with the sale");
        Assert.That(await this.MoneyAsync("test6").ConfigureAwait(false), Is.EqualTo(Price), "the seller's Zen is written with the sale");
        Assert.That(await this.OwnerOfAsync(item.GetId()).ConfigureAwait(false), Is.EqualTo("test7"), "the item belongs to the buyer");
        Assert.That(await this.ReceiptsAsync("test7").ConfigureAwait(false), Is.EqualTo(1), "one receipt of the sale");
    }

    /// <summary>
    /// Two players buy the same item of a bot at the same moment: one gets it and pays, the other one keeps the Zen.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABotSellsAnItemOnlyOnceAsync()
    {
        var plugIn = new PlugInConfiguration { TypeId = typeof(GameLogic.Bots.BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new GameLogic.Bots.BotConfiguration { PersonalStores = true }) };
        var (seller, first, item) = await this.PrepareAsync("test1", "test2", buyerMoneyInDatabase: 200_000, plugIn, isSimpleGear: true).ConfigureAwait(false);
        var second = await this.LoadAsync("test3").ConfigureAwait(false);
        second.Money = 200_000;
        Assert.That(await second.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await second.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await seller.AddObserverAsync(second).ConfigureAwait(false);
        seller.Account!.IsBot = true;
        var action = new BuyRequestAction();

        await Task.WhenAll(
            Task.Run(() => action.BuyItemAsync(first, seller, StoreSlot).AsTask()),
            Task.Run(() => action.BuyItemAsync(second, seller, StoreSlot).AsTask())).ConfigureAwait(false);

        var (buyer, other) = first.Inventory!.Items.Contains(item) ? (first, second) : (second, first);
        Assert.That(buyer.Inventory!.Items, Does.Contain(item));
        Assert.That(other.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(buyer.Money, Is.EqualTo(200_000 - Price));
        Assert.That(other.Money, Is.EqualTo(200_000));
        Assert.That(await this.OwnerOfAsync(item.GetId()).ConfigureAwait(false), Is.EqualTo(buyer.Account!.LoginName));
        Assert.That(await this.MoneyAsync("test2").ConfigureAwait(false) + await this.MoneyAsync("test3").ConfigureAwait(false), Is.EqualTo(400_000 - Price));
        Assert.That(await this.MoneyAsync("test1").ConfigureAwait(false), Is.EqualTo(Price));
        Assert.That(await this.ReceiptsAsync("test2").ConfigureAwait(false) + await this.ReceiptsAsync("test3").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Both players are saved all the time while the seller sells: the Zen in the database is the Zen in the game afterwards.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SavesDuringSalesKeepTheMoneyOfBothPlayersAsync()
    {
        const int sales = 50;
        const int buyerMoney = 2 * sales * Price;
        var (seller, buyer, item) = await this.PrepareAsync("test4", "test5", buyerMoney).ConfigureAwait(false);
        using var stop = new CancellationTokenSource();
        var saves = new[] { seller, buyer }.Select(player => Task.Run(async () =>
        {
            var count = 0;
            while (!stop.IsCancellationRequested)
            {
                await player.SaveProgressAsync().ConfigureAwait(false);
                count++;
            }

            return count;
        })).ToArray();

        for (var i = 0; i < sales; i++)
        {
            if (i > 0)
            {
                await seller.RunPersistenceExclusiveAsync(async () =>
                {
                    item = seller.PersistenceContext.CreateNew<Item>();
                    item.Definition = this._configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);
                    item.Durability = 1;
                    item.SetStorePrice(new ShopPrice(Price));
                    Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
                    seller.ShopStorage.StoreOpen = true;
                }).ConfigureAwait(false);
            }

            await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
            Assert.That(buyer.Inventory!.Items, Does.Contain(item), $"sale {i}");
        }

        await stop.CancelAsync().ConfigureAwait(false);
        Assert.That(await Task.WhenAll(saves).ConfigureAwait(false), Has.All.GreaterThan(sales), "the saves ran between the sales");
        Assert.Multiple(() =>
        {
            Assert.That(seller.Money, Is.EqualTo(sales * Price));
            Assert.That(buyer.Money, Is.EqualTo(buyerMoney - (sales * Price)));
        });
        Assert.That(await this.MoneyAsync("test4").ConfigureAwait(false), Is.EqualTo(seller.Money), "the seller's Zen in the database");
        Assert.That(await this.MoneyAsync("test5").ConfigureAwait(false), Is.EqualTo(buyer.Money), "the buyer's Zen in the database");
        Assert.That(await this.ReceiptsAsync("test5").ConfigureAwait(false), Is.EqualTo(sales));
    }

    /// <summary>
    /// Two players buy from each other's personal stores at the exact same moment: deterministic lock ordering prevents
    /// deadlocks and both sales complete cleanly in PostgreSQL.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoPlayersBuyFromEachOtherAtOnceAsync()
    {
        var playerA = await this.LoadAsync("test6").ConfigureAwait(false);
        var playerB = await this.LoadAsync("test7").ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(playerA).ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(playerB).ConfigureAwait(false);

        const int initialMoney = 200_000;
        playerA.Money = initialMoney;
        playerB.Money = initialMoney;

        var jewelDef = this._configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);
        var itemA = playerA.PersistenceContext.CreateNew<Item>();
        itemA.Definition = jewelDef;
        itemA.Durability = 1;
        itemA.SetStorePrice(new ShopPrice(Price));
        Assert.That(await playerA.ShopStorage!.AddItemAsync(StoreSlot, itemA).ConfigureAwait(false), Is.True);

        var itemB = playerB.PersistenceContext.CreateNew<Item>();
        itemB.Definition = jewelDef;
        itemB.Durability = 1;
        itemB.SetStorePrice(new ShopPrice(Price));
        Assert.That(await playerB.ShopStorage!.AddItemAsync(StoreSlot, itemB).ConfigureAwait(false), Is.True);

        Assert.That(await playerA.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await playerB.SaveProgressAsync().ConfigureAwait(false), Is.True);

        playerA.ShopStorage.StoreOpen = true;
        playerB.ShopStorage.StoreOpen = true;
        await playerA.AddObserverAsync(playerB).ConfigureAwait(false);
        await playerB.AddObserverAsync(playerA).ConfigureAwait(false);
        await playerA.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await playerB.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var action = new BuyRequestAction();
        var bothBuys = Task.WhenAll(
            Task.Run(() => action.BuyItemAsync(playerA, playerB, StoreSlot).AsTask()),
            Task.Run(() => action.BuyItemAsync(playerB, playerA, StoreSlot).AsTask()));

        var completed = await Task.WhenAny(bothBuys, Task.Delay(TimeSpan.FromSeconds(15))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(bothBuys), "Mutual personal-store purchases deadlocked.");
        await bothBuys.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(playerA.Inventory!.Items, Does.Contain(itemB));
            Assert.That(playerB.Inventory!.Items, Does.Contain(itemA));
            Assert.That(playerA.Money, Is.EqualTo(initialMoney));
            Assert.That(playerB.Money, Is.EqualTo(initialMoney));
        });

        Assert.That(await this.OwnerOfAsync(itemB.GetId()).ConfigureAwait(false), Is.EqualTo("test6"));
        Assert.That(await this.OwnerOfAsync(itemA.GetId()).ConfigureAwait(false), Is.EqualTo("test7"));
        Assert.That(await this.MoneyAsync("test6").ConfigureAwait(false), Is.EqualTo(initialMoney));
        Assert.That(await this.MoneyAsync("test7").ConfigureAwait(false), Is.EqualTo(initialMoney));
    }

    /// <summary>
    /// Verifies that when a sale fails after payment while background saves are running on both players,
    /// holding both persistence locks prevents a concurrent save from persisting mid-sale Zen without the item.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SaveFailsAfterPayment_ConcurrentSaveCannotPersistMidSaleMoneyAsync()
    {
        const int initialBuyerMoney = 200_000;
        var (failingProvider, providerProxy) = WrapTradeSaveFailure(this._contextProvider, SaveFailureMode.ThrowBeforeCommit);
        var (seller, buyer, soldItem, _) = await this.SetupStoreFailureScenarioAsync(failingProvider, initialBuyerMoney, jewelPrice: false).ConfigureAwait(false);

        using var stop = new CancellationTokenSource();
        var backgroundSaves = new[] { seller, buyer }.Select(p => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await p.SaveProgressAsync().ConfigureAwait(false);
                await Task.Delay(5, stop.Token).ConfigureAwait(false);
            }
        })).ToArray();

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(backgroundSaves).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Assert.That(providerProxy.CommitCalls, Is.GreaterThanOrEqualTo(1));
        Assert.That(await this.OwnerOfAsync(soldItem.GetId()).ConfigureAwait(false), Is.EqualTo("test8"));
        Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.MoneyAsync("test9").ConfigureAwait(false), Is.EqualTo(initialBuyerMoney));
        Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// Closing the store concurrently while a buyer purchases from it must not invert StoreLock and persistence locks
    /// or time out: either the sale completes cleanly before close or the close completes cleanly and refuses the sale.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CloseStoreWhileBuying_NoLockInversionOrTimeoutAsync()
    {
        var (seller, buyer, item) = await this.PrepareAsync("test4", "test5", buyerMoneyInDatabase: 200_000).ConfigureAwait(false);
        var buyAction = new BuyRequestAction();
        var closeAction = new CloseStoreAction();

        var both = Task.WhenAll(
            Task.Run(() => buyAction.BuyItemAsync(buyer, seller, StoreSlot).AsTask()),
            Task.Run(() => closeAction.CloseStoreAsync(seller).AsTask()));

        var completed = await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(both), "Concurrent BuyItemAsync and CloseStoreAsync deadlocked or timed out.");
        await both.ConfigureAwait(false);

        var buyerOwns = buyer.Inventory!.Items.Contains(item);
        Assert.That(seller.ShopStorage!.StoreOpen, Is.False, "the store must end closed");
        Assert.That(await this.OwnerOfAsync(item.GetId()).ConfigureAwait(false), Is.EqualTo(buyerOwns ? "test5" : "test4"));
        Assert.That(await this.MoneyAsync("test4").ConfigureAwait(false), Is.EqualTo(buyerOwns ? Price : 0));
        Assert.That(await this.MoneyAsync("test5").ConfigureAwait(false), Is.EqualTo(buyerOwns ? 200_000 - Price : 200_000));
    }

    /// <summary>
    /// The database refuses the sale (the buyer's Zen there doesn't cover the price any more): nothing of it is written, and the
    /// item goes back into its store slot with its price, and the Zen back to the buyer.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARefusedZenSaleIsTakenBackCompletelyAsync()
    {
        var (seller, buyer, item) = await this.PrepareAsync("test8", "test9", buyerMoneyInDatabase: 200_000).ConfigureAwait(false);
        var buyerCharacterId = buyer.SelectedCharacter!.GetId();

        // Both are saved before the sale. Right after that another program takes the buyer's Zen in the database.
        var buyerContext = buyer.PersistenceContext;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(buyer, onSave: () => SaveAndLoseMoneyAsync());

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Does.Not.Contain(item), "the buyer doesn't keep the item");
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item), "the item is back in its store slot");
        Assert.That(item.GetStorePrice()?.Amount, Is.EqualTo(Price), "with its price");
        Assert.That(seller.ShopStorage.StoreOpen, Is.True, "the store stays open");
        Assert.That(buyer.Money, Is.EqualTo(200_000), "the buyer's Zen comes back");
        Assert.That(seller.Money, Is.Zero, "the seller gets nothing");
        Assert.That(await this.OwnerOfAsync(item.GetId()).ConfigureAwait(false), Is.EqualTo("test8"), "the item still belongs to the seller");
        Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.Zero, "no receipt");

        async ValueTask<bool> SaveAndLoseMoneyAsync()
        {
            var isSaved = await buyerContext.SaveChangesAsync().ConfigureAwait(false);
            using var other = this._contextProvider.CreateNewPlayerContext(this._configuration);
            (await other.GetAccountByLoginNameAsync("test9").ConfigureAwait(false))!.Characters.Single(c => c.GetId() == buyerCharacterId).Inventory!.Money = 0;
            await other.SaveChangesAsync().ConfigureAwait(false);
            return isSaved;
        }
    }

    /// <summary>
    /// Pending personal-store coin reservations persist in PostgreSQL (<c>hnmo.player_feature_state</c>),
    /// reject duplicate item/slot reservations atomically across registry resets (simulating another process or restart),
    /// and release their owned lock rows on removal.
    /// </summary>
    [Test]
    public void PendingCoinSale_UsesPostgresAtomicLocksAndSurvivesRegistryReset()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        var op1 = Guid.NewGuid();
        var op2 = Guid.NewGuid();
        var op3 = Guid.NewGuid();
        var sellerCharId = Guid.NewGuid();
        var item1 = Guid.NewGuid();
        var item2 = Guid.NewGuid();
        try
        {
            this._contextProvider.EnableHnmoRowPersistence();
            Assert.That(HnmoPlayerStateRowStoreRegistry.HasPostgresFactory, Is.True);
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(PlayerStorePendingSaleStore.ResolveStateKey());
            Assert.That(backend, Is.TypeOf<PostgresHnmoPlayerStateRowBackend>());

            Assert.That(
                PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
                {
                    OperationId = op1,
                    ReceiptReference = $"playerstore-buy:{op1:N}",
                    SellerGrantReference = $"playerstore:{op1:N}",
                    BuyerAccountId = Guid.NewGuid(),
                    BuyerCharacterId = Guid.NewGuid(),
                    SellerAccountId = Guid.NewGuid(),
                    SellerCharacterId = sellerCharId,
                    ItemId = item1,
                    ItemSlot = StoreSlot,
                    CoinType = CashShopCoinType.WCoinC,
                    Price = 30,
                    CreatedAtUtc = DateTime.UtcNow,
                    State = PendingPlayerStoreSaleState.Pending,
                }),
                Is.True);

            // Simulate a second process / restart: reset the registry cache and re-wire Postgres.
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            this._contextProvider.EnableHnmoRowPersistence();

            Assert.That(PlayerStorePendingSaleStore.GetByOperationId(op1), Is.Not.Null);
            Assert.That(PlayerStorePendingSaleStore.HasPendingForCharacter(sellerCharId), Is.True);

            // Same item, different slot -> rejected atomically by Postgres.
            Assert.That(
                PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
                {
                    OperationId = op2,
                    SellerCharacterId = sellerCharId,
                    ItemId = item1,
                    ItemSlot = (byte)(StoreSlot + 1),
                    CreatedAtUtc = DateTime.UtcNow,
                }),
                Is.False);

            // Different item, same (sellerCharId, slot) -> rejected atomically by Postgres.
            Assert.That(
                PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
                {
                    OperationId = op3,
                    SellerCharacterId = sellerCharId,
                    ItemId = item2,
                    ItemSlot = StoreSlot,
                    CreatedAtUtc = DateTime.UtcNow,
                }),
                Is.False);

            // Removing op1 deletes its sale and owned companion lock rows so op2 can proceed.
            PlayerStorePendingSaleStore.Remove(op1);
            Assert.That(
                PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
                {
                    OperationId = op2,
                    SellerCharacterId = sellerCharId,
                    ItemId = item1,
                    ItemSlot = (byte)(StoreSlot + 1),
                    CreatedAtUtc = DateTime.UtcNow,
                }),
                Is.True);
        }
        finally
        {
            try
            {
                PlayerStorePendingSaleStore.Remove(op1);
                PlayerStorePendingSaleStore.Remove(op2);
                PlayerStorePendingSaleStore.Remove(op3);
            }
            catch
            {
                // Ignore cleanup errors if DB teardown already started.
            }

            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// Verifies in PostgreSQL that an offline-store coin sale with price 1 and 50 % fee deducts 1 coin from the buyer,
    /// creates no payout grant for the seller (1 - ceil/round-up fee = 0), and transfers item ownership cleanly.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OffTradeSaleFee_PriceOneFiftyPercent_PersistsZeroPayoutAndExactFeeAsync()
    {
        var offTradePlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                MinimumLevel = 0,
                SaleFeePercent = 50,
            }),
        };
        var currenciesPlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(PlayerShopCurrenciesFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new PlayerShopCurrenciesConfiguration
            {
                IsWCoinCAllowed = true,
            }),
        };

        var prevOverride = OfflineTradePlugIn.IsOffStoreHubEnabledOverride;
        OfflineTradePlugIn.IsOffStoreHubEnabledOverride = static () => true;
        try
        {
            var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager([offTradePlugInCfg, currenciesPlugInCfg], new NullLoggerFactory(), null, null);
            await using var gameContext = new GameContext(this._configuration, this._contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var seller = await this.LoadIntoContextAsync(gameContext, "test6").ConfigureAwait(false);
            var buyer = await this.LoadIntoContextAsync(gameContext, "test7").ConfigureAwait(false);
            await this.ClearStoragesAndReceiptsAsync(seller).ConfigureAwait(false);
            await this.ClearStoragesAndReceiptsAsync(buyer).ConfigureAwait(false);

            buyer.Account!.WCoinC = 10;
            Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

            var jewelDef = this._configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);
            var item = seller.PersistenceContext.CreateNew<Item>();
            item.Definition = jewelDef;
            item.Durability = 1;
            item.SetStorePrice(new ShopPrice(1, CoinType: CashShopCoinType.WCoinC));
            Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
            seller.SelectedCharacter!.StoreName = "OffTrade Test";
            seller.ShopStorage.StoreOpen = true;
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

            Assert.That(await OfflineTradePlugIn.TryStartAsync(seller).ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.TryGetPlayer("test6", out var offSeller), Is.True);

            await offSeller!.AddObserverAsync(buyer).ConfigureAwait(false);
            await new BuyRequestAction().BuyItemAsync(buyer, offSeller, StoreSlot).ConfigureAwait(false);

            var pendingGrants = (await seller.PersistenceContext.GetPendingCashShopCoinGrantsAsync(seller.Account!.GetId()).ConfigureAwait(false))
                .Where(g => g.Reference?.StartsWith("playerstore:", StringComparison.Ordinal) is true)
                .ToList();
            Assert.Multiple(() =>
            {
                Assert.That(buyer.Account.WCoinC, Is.EqualTo(9));
                Assert.That(buyer.Inventory!.Items, Does.Contain(item));
                Assert.That(pendingGrants.Sum(g => g.Amount), Is.EqualTo(0));
            });
            Assert.That(await this.OwnerOfAsync(item.GetId()).ConfigureAwait(false), Is.EqualTo("test7"));

            await gameContext.OfflinePlayerManager.StopAsync("test6").ConfigureAwait(false);
        }
        finally
        {
            OfflineTradePlugIn.IsOffStoreHubEnabledOverride = prevOverride;
        }
    }

    /// <summary>
    /// Verifies with PostgreSQL read-back that when <see cref="BuyRequestAction"/> exercises the atomic trade path
    /// (<see cref="IAtomicTradeContext"/>) and encounters a save failure (throws before commit, throws after commit, or
    /// refuses), the sold item and payment (Zen or Jewel) each exist exactly once in PostgreSQL and receipts match the
    /// committed state.
    /// </summary>
    /// <param name="failureMode">The simulated atomic commit failure mode.</param>
    /// <param name="jewelPrice">Whether the item price is in Jewel of Bless instead of Zen.</param>
    /// <returns>A task.</returns>
    [TestCase(SaveFailureMode.ThrowBeforeCommit, false)]
    [TestCase(SaveFailureMode.ThrowAfterCommit, false)]
    [TestCase(SaveFailureMode.ReturnFalse, false)]
    [TestCase(SaveFailureMode.ThrowBeforeCommit, true)]
    [TestCase(SaveFailureMode.ThrowAfterCommit, true)]
    [TestCase(SaveFailureMode.ReturnFalse, true)]
    public async Task SaveFailure_ReadBackFromPostgreSql_PreservesItemAndPaymentExactlyOnceAsync(
        SaveFailureMode failureMode,
        bool jewelPrice)
    {
        const int initialBuyerMoney = 200_000;
        var (failingProvider, providerProxy) = WrapTradeSaveFailure(this._contextProvider, failureMode);
        var (seller, buyer, soldItem, paymentJewel) = await this.SetupStoreFailureScenarioAsync(failingProvider, initialBuyerMoney, jewelPrice).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
        Assert.That(providerProxy.CommitCalls, Is.GreaterThanOrEqualTo(1), "buy request must reach the trade context commit path");

        // Even if sessions attempt a trailing save, stale in-memory state must not overwrite PostgreSQL.
        await seller.SaveProgressAsync().ConfigureAwait(false);
        await buyer.SaveProgressAsync().ConfigureAwait(false);

        var soldOwnerCount = await this.CountItemOwnersAsync(soldItem.GetId(), "test8", "test9").ConfigureAwait(false);
        Assert.That(soldOwnerCount, Is.EqualTo(1), "sold item must exist exactly once in PostgreSQL");

        var expectedSoldOwner = failureMode == SaveFailureMode.ThrowAfterCommit ? "test9" : "test8";
        Assert.That(await this.OwnerOfAsync(soldItem.GetId()).ConfigureAwait(false), Is.EqualTo(expectedSoldOwner));

        var totalZen = await this.MoneyAsync("test8").ConfigureAwait(false) + await this.MoneyAsync("test9").ConfigureAwait(false);
        Assert.That(totalZen, Is.EqualTo(initialBuyerMoney), "total Zen must be conserved");

        var expectedReceipts = failureMode == SaveFailureMode.ThrowAfterCommit ? 1 : 0;
        Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.EqualTo(expectedReceipts));

        if (jewelPrice)
        {
            var jewelOwnerCount = await this.CountItemOwnersAsync(paymentJewel!.GetId(), "test8", "test9").ConfigureAwait(false);
            Assert.That(jewelOwnerCount, Is.EqualTo(1), "payment jewel must exist exactly once in PostgreSQL");
            var expectedJewelOwner = failureMode == SaveFailureMode.ThrowAfterCommit ? "test8" : "test9";
            Assert.That(await this.OwnerOfAsync(paymentJewel!.GetId()).ConfigureAwait(false), Is.EqualTo(expectedJewelOwner));
        }
        else if (failureMode == SaveFailureMode.ThrowAfterCommit)
        {
            Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false), Is.EqualTo(Price));
            Assert.That(await this.MoneyAsync("test9").ConfigureAwait(false), Is.EqualTo(initialBuyerMoney - Price));
        }
        else
        {
            Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await this.MoneyAsync("test9").ConfigureAwait(false), Is.EqualTo(initialBuyerMoney));
        }
    }

    /// <summary>
    /// Verifies that when an atomic personal-store commit's receipt lookup cannot read the outcome, no undo is saved,
    /// both players are disconnected without saving, and a fresh login sees exactly one item and conserved total Zen.
    /// </summary>
    /// <param name="failureMode">Whether the simulated error occurs after or before PostgreSQL commits.</param>
    /// <returns>A task.</returns>
    [TestCase(SaveFailureMode.ThrowAfterCommit)]
    [TestCase(SaveFailureMode.ThrowBeforeCommit)]
    public async Task OutcomeUnreadable_NoUndoSavedBothDisconnectedAndNewLoginPreservesOneItemAndZenAsync(SaveFailureMode failureMode)
    {
        const int initialBuyerMoney = 200_000;
        var (failingProvider, providerProxy) = WrapTradeSaveFailure(this._contextProvider, failureMode);
        var (seller, buyer, soldItem, _) = await this.SetupStoreFailureScenarioAsync(failingProvider, initialBuyerMoney, jewelPrice: false).ConfigureAwait(false);
        var sellerAccountId = seller.Account!.GetId();
        var buyerAccountId = buyer.Account!.GetId();

        AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromMilliseconds(1);
        providerProxy.FailReceiptLookup = true;
        try
        {
            await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
            Assert.That(providerProxy.CommitCalls, Is.EqualTo(1), "buy request must invoke atomic trade commit once before unreadable receipt failure");
        }
        finally
        {
            providerProxy.FailReceiptLookup = false;
            AssetOperationCommitter.OutcomeReadDelay = TimeSpan.FromSeconds(2);
        }

        try
        {
            Assert.That(buyer.SavesDisabled, Is.True, "buyer saves must be disabled when outcome is lost");
            Assert.That(seller.SavesDisabled, Is.True, "seller saves must be disabled when outcome is lost");
            Assert.That(seller.ShopStorage!.StoreOpen, Is.False, "seller store must be closed without running in-memory undo");
            Assert.That(buyer.DisconnectWithoutSaveTask, Is.Not.Null, "buyer disconnect task must start");
            Assert.That(seller.DisconnectWithoutSaveTask, Is.Not.Null, "seller disconnect task must start");

            await Task.WhenAll(buyer.DisconnectWithoutSaveTask!, seller.DisconnectWithoutSaveTask!).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.False, "disconnected seller must not write undo");
            Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.False, "disconnected buyer must not write undo");

            var reloggedSeller = await this.LoadAsync("test8").ConfigureAwait(false);
            var reloggedBuyer = await this.LoadAsync("test9").ConfigureAwait(false);

            var soldId = soldItem.GetId();
            var sellerItemCount = reloggedSeller.ShopStorage!.Items.Count(i => i.GetId() == soldId)
                                  + reloggedSeller.Inventory!.Items.Count(i => i.GetId() == soldId);
            var buyerItemCount = reloggedBuyer.Inventory!.Items.Count(i => i.GetId() == soldId)
                                 + reloggedBuyer.ShopStorage!.Items.Count(i => i.GetId() == soldId);
            Assert.That(sellerItemCount + buyerItemCount, Is.EqualTo(1), "new login must show exactly one item");
            Assert.That(await this.CountItemOwnersAsync(soldId, "test8", "test9").ConfigureAwait(false), Is.EqualTo(1));

            var expectedOwner = failureMode == SaveFailureMode.ThrowAfterCommit ? "test9" : "test8";
            Assert.That(await this.OwnerOfAsync(soldId).ConfigureAwait(false), Is.EqualTo(expectedOwner));
            Assert.That(reloggedSeller.Money + reloggedBuyer.Money, Is.EqualTo(initialBuyerMoney), "total Zen must be conserved on new login");
            Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false) + await this.MoneyAsync("test9").ConfigureAwait(false), Is.EqualTo(initialBuyerMoney));

            if (failureMode == SaveFailureMode.ThrowAfterCommit)
            {
                Assert.That(buyerItemCount, Is.EqualTo(1), "committed item must remain with buyer after new login");
                Assert.That(reloggedSeller.Money, Is.EqualTo(Price));
                Assert.That(reloggedBuyer.Money, Is.EqualTo(initialBuyerMoney - Price));
                Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.EqualTo(1));
            }
            else
            {
                Assert.That(sellerItemCount, Is.EqualTo(1), "uncommitted item must stay with seller after new login");
                Assert.That(reloggedSeller.Money, Is.EqualTo(0));
                Assert.That(reloggedBuyer.Money, Is.EqualTo(initialBuyerMoney));
                Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.Zero);
            }
        }
        finally
        {
            AssetOperationCommitter.ClearUncertainAtLogin(sellerAccountId, NullLogger.Instance);
            AssetOperationCommitter.ClearUncertainAtLogin(buyerAccountId, NullLogger.Instance);
        }
    }

    /// <summary>
    /// Verifies the non-atomic trade context fallback path (<see cref="IContext"/> without <see cref="IAtomicTradeContext"/>):
    /// both throwing during <see cref="IContext.SaveChangesAsync"/> and returning <c>false</c> disconnect both sides
    /// without saving anything to PostgreSQL.
    /// </summary>
    /// <param name="failureMode">The fallback save failure mode.</param>
    /// <returns>A task.</returns>
    [TestCase(SaveFailureMode.ThrowBeforeCommit)]
    [TestCase(SaveFailureMode.ReturnFalse)]
    public async Task FallbackTradeContext_SaveFailure_DisconnectsBothSidesWithoutSavingAsync(SaveFailureMode failureMode)
    {
        const int initialBuyerMoney = 200_000;
        var (failingProvider, providerProxy) = WrapTradeSaveFailure(this._contextProvider, failureMode, wrapAsAtomic: false);
        using (var probe = failingProvider.CreateNewTradeContext())
        {
            Assert.That(probe, Is.Not.InstanceOf<IAtomicTradeContext>(), "fallback test context must not implement IAtomicTradeContext");
        }

        var (seller, buyer, soldItem, _) = await this.SetupStoreFailureScenarioAsync(failingProvider, initialBuyerMoney, jewelPrice: false).ConfigureAwait(false);
        var sellerAccountId = seller.Account!.GetId();
        var buyerAccountId = buyer.Account!.GetId();
        try
        {
            await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
            Assert.That(providerProxy.CommitCalls, Is.EqualTo(1), "buy request must invoke fallback SaveChangesAsync once");

            Assert.That(buyer.SavesDisabled, Is.True, "buyer saves must be disabled on fallback failure");
            Assert.That(seller.SavesDisabled, Is.True, "seller saves must be disabled on fallback failure");
            Assert.That(seller.ShopStorage!.StoreOpen, Is.False, "seller store must be closed on fallback failure");
            Assert.That(buyer.DisconnectWithoutSaveTask, Is.Not.Null);
            Assert.That(seller.DisconnectWithoutSaveTask, Is.Not.Null);

            await Task.WhenAll(buyer.DisconnectWithoutSaveTask!, seller.DisconnectWithoutSaveTask!).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.False);
            Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.False);

            Assert.That(await this.CountItemOwnersAsync(soldItem.GetId(), "test8", "test9").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.OwnerOfAsync(soldItem.GetId()).ConfigureAwait(false), Is.EqualTo("test8"), "nothing saved: sold item stays at seller");
            Assert.That(await this.MoneyAsync("test8").ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await this.MoneyAsync("test9").ConfigureAwait(false), Is.EqualTo(initialBuyerMoney));
            Assert.That(await this.ReceiptsAsync("test9").ConfigureAwait(false), Is.Zero);
        }
        finally
        {
            AssetOperationCommitter.ClearUncertainAtLogin(sellerAccountId, NullLogger.Instance);
            AssetOperationCommitter.ClearUncertainAtLogin(buyerAccountId, NullLogger.Instance);
        }
    }

    private async Task<int> CountItemOwnersAsync(Guid itemId, params string[] logins)
    {
        var count = 0;
        foreach (var login in logins)
        {
            using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
            var character = await this.FindLoadedCharacterAsync(context, login).ConfigureAwait(false);
            count += character.Inventory!.Items.Count(i => i.GetId() == itemId);
        }

        return count;
    }

    private async Task<long> MoneyAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var character = await this.FindLoadedCharacterAsync(context, login).ConfigureAwait(false);
        return character.Inventory!.Money;
    }

    private async Task<string?> OwnerOfAsync(Guid itemId)
    {
        foreach (var login in new[] { "test1", "test2", "test3", "test4", "test5", "test6", "test7", "test8", "test9" })
        {
            using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
            var character = await this.FindLoadedCharacterAsync(context, login).ConfigureAwait(false);
            if (character.Inventory!.Items.Any(i => i.GetId() == itemId))
            {
                return login;
            }
        }

        return null;
    }

    private async Task<Character> FindLoadedCharacterAsync(IPlayerContext context, string login)
    {
        var account = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        return this._loadedCharacterIds.TryGetValue(login, out var id)
            ? account.Characters.Single(c => c.GetId() == id)
            : account.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First();
    }

    private async Task<int> ReceiptsAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == "personal-store");
    }

    private async Task<(Player Seller, Player Buyer, Item SoldItem, Item? PaymentJewel)> SetupStoreFailureScenarioAsync(
        IPersistenceContextProvider provider,
        int initialBuyerMoney,
        bool jewelPrice)
    {
        var seller = await this.LoadAsync("test8", provider: provider).ConfigureAwait(false);
        var buyer = await this.LoadAsync("test9", provider: provider).ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(seller).ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(buyer).ConfigureAwait(false);
        seller.Money = 0;
        buyer.Money = initialBuyerMoney;

        var soldDef = this._configuration.Items.First(d => d.Group == 0 && d.Number == 1);
        var jewelDef = this._configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);
        Assume.That(soldDef.IsPersonalStoreSellable && soldDef.IsTradable);

        if (jewelPrice)
        {
            foreach (var player in new[] { seller, buyer })
            {
                var currenciesConfig = new PlayerShopCurrenciesConfiguration();
                currenciesConfig.PriceItems.Add(jewelDef);
                if (player.GameContext.FeaturePlugIns.GetPlugIn<PlayerShopCurrenciesFeaturePlugIn>() is { } plugIn)
                {
                    plugIn.Configuration = currenciesConfig;
                }
                else
                {
                    player.GameContext.FeaturePlugIns.AddPlugIn(new PlayerShopCurrenciesFeaturePlugIn { Configuration = currenciesConfig }, true);
                }
            }
        }

        var soldItem = seller.PersistenceContext.CreateNew<Item>();
        soldItem.Definition = soldDef;
        soldItem.Durability = 1;
        var price = jewelPrice ? new ShopPrice(1, jewelDef) : new ShopPrice(Price);
        soldItem.SetStorePrice(price);
        Assert.That(ShopPrices.IsAllowed(buyer.GameContext, price), Is.True);
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, soldItem).ConfigureAwait(false), Is.True);

        Item? paymentJewel = null;
        if (jewelPrice)
        {
            paymentJewel = buyer.PersistenceContext.CreateNew<Item>();
            paymentJewel.Definition = jewelDef;
            paymentJewel.Durability = 1;
            Assert.That(await buyer.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, paymentJewel).ConfigureAwait(false), Is.True);
        }

        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return (seller, buyer, soldItem, paymentJewel);
    }

    private async Task ClearStoragesAndReceiptsAsync(Player player)
    {
        if (player.ShopStorage is { } shop)
        {
            shop.StoreOpen = false;
            foreach (var existing in shop.Items.ToList())
            {
                await shop.RemoveItemAsync(existing).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(existing).ConfigureAwait(false);
            }
        }

        if (player.Inventory is { } inventory)
        {
            foreach (var existing in inventory.Items.ToList())
            {
                await inventory.RemoveItemAsync(existing).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(existing).ConfigureAwait(false);
            }
        }

        if (player.Account?.GetId() is { } accountId && accountId != Guid.Empty)
        {
            var operations = (await player.PersistenceContext.GetAsync<AssetOperation>().ConfigureAwait(false))
                .Where(op => op.AccountId == accountId && op.Kind == "personal-store")
                .ToList();
            foreach (var op in operations)
            {
                await player.PersistenceContext.DeleteAsync(op).ConfigureAwait(false);
            }
        }
    }

    // The seller (no Zen) has an open store with a Jewel of Bless for the price; the buyer sees the store.
    private async Task<(Player Seller, Player Buyer, Item Item)> PrepareAsync(string sellerLogin, string buyerLogin, int buyerMoneyInDatabase, PlugInConfiguration? plugIn = null, bool isSimpleGear = false)
    {
        var seller = await this.LoadAsync(sellerLogin, plugIn).ConfigureAwait(false);
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(seller).ConfigureAwait(false);
        await this.ClearStoragesAndReceiptsAsync(buyer).ConfigureAwait(false);
        seller.Money = 0;
        buyer.Money = buyerMoneyInDatabase;

        var definition = this._configuration.Items.First(d => isSimpleGear ? d.Group == 0 && d.Number == 1 : d.Group == JewelGroup && d.Number == JewelOfBless);
        Assume.That(definition.IsPersonalStoreSellable && definition.IsTradable, "the test item may be sold in a personal store");
        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        item.SetStorePrice(new ShopPrice(Price));
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);
        await buyer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return (seller, buyer, item);
    }

    // A fresh game context and player context, with the character selected.
    private async Task<Player> LoadAsync(string login, PlugInConfiguration? plugIn = null, IPersistenceContextProvider? provider = null)
    {
        var effectiveProvider = provider ?? this._contextProvider;
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(plugIn is null ? [] : [plugIn], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this._configuration, effectiveProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var selected = player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First();
        this._loadedCharacterIds[login] = selected.GetId();
        await player.SetSelectedCharacterAsync(selected).ConfigureAwait(false);
        return player;
    }

    private async Task<Player> LoadIntoContextAsync(GameContext gameContext, string login)
    {
        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var selected = player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First();
        this._loadedCharacterIds[login] = selected.GetId();
        await player.SetSelectedCharacterAsync(selected).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new WithShopCurrenciesViewPlugInContainer();
    }

    private sealed class WithShopCurrenciesViewPlugInContainer : ICustomPlugInContainer<IViewPlugIn>
    {
        private readonly MockViewPlugInContainer _inner = new();
        private readonly HNMO.GameLogic.Views.PlayerShop.IShowShopCurrenciesPlugIn _shopCurrencies = Moq.Mock.Of<HNMO.GameLogic.Views.PlayerShop.IShowShopCurrenciesPlugIn>();

        public TPlugIn? GetPlugIn<TPlugIn>()
            where TPlugIn : class, IViewPlugIn
        {
            if (typeof(TPlugIn) == typeof(HNMO.GameLogic.Views.PlayerShop.IShowShopCurrenciesPlugIn))
            {
                return (TPlugIn)(object)this._shopCurrencies;
            }

            return this._inner.GetPlugIn<TPlugIn>();
        }
    }

    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }

    /// <summary>Failure mode for simulated trade save failures.</summary>
    public enum SaveFailureMode
    {
        /// <summary>Throws before committing to PostgreSQL.</summary>
        ThrowBeforeCommit,

        /// <summary>Commits to PostgreSQL, then throws.</summary>
        ThrowAfterCommit,

        /// <summary>Returns <c>false</c> without committing.</summary>
        ReturnFalse,
    }

    private static (IPersistenceContextProvider Provider, TradeSaveProviderProxy Proxy) WrapTradeSaveFailure(
        IPersistenceContextProvider inner,
        SaveFailureMode mode,
        bool wrapAsAtomic = true)
    {
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, TradeSaveProviderProxy>();
        var typed = (TradeSaveProviderProxy)(object)proxy;
        typed.Inner = inner;
        typed.Mode = mode;
        typed.WrapAsAtomic = wrapAsAtomic;
        return (proxy, typed);
    }

    /// <summary>Composite interface so <see cref="FailingPlayerReceiptContextProxy"/> preserves save-blocking and saved-money behavior.</summary>
    public interface ITestPlayerPersistenceContext : IPlayerContext, ISaveBlockingContext, ISavedMoneyContext
    {
    }

    /// <summary>Proxy for <see cref="IPersistenceContextProvider"/> that wraps trade contexts and optionally receipt-lookup contexts.</summary>
    public class TradeSaveProviderProxy : DispatchProxy
    {
        private int _commitCalls;

        /// <summary>Gets or sets the inner provider.</summary>
        public IPersistenceContextProvider Inner { get; set; } = null!;

        /// <summary>Gets or sets the failure mode.</summary>
        public SaveFailureMode Mode { get; set; }

        /// <summary>Gets or sets a value indicating whether created trade contexts preserve <see cref="IAtomicTradeContext"/>.</summary>
        public bool WrapAsAtomic { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether <see cref="IPlayerContext.GetAssetOperationAsync"/> throws on created player contexts.</summary>
        public bool FailReceiptLookup { get; set; }

        /// <summary>Gets the number of simulated commit calls executed by wrapped trade contexts.</summary>
        public int CommitCalls => Volatile.Read(ref this._commitCalls);

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            object? result;
            try
            {
                result = targetMethod!.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewTradeContext) && result is IContext tradeCtx)
            {
                var ctxProxy = this.WrapAsAtomic && tradeCtx is IAtomicTradeContext
                    ? (object)DispatchProxy.Create<IAtomicTradeContext, FailingTradeContextProxy>()
                    : DispatchProxy.Create<IContext, FailingTradeContextProxy>();
                var typed = (FailingTradeContextProxy)ctxProxy;
                typed.Inner = tradeCtx;
                typed.Mode = this.Mode;
                typed.OnCommit = () => Interlocked.Increment(ref this._commitCalls);
                return ctxProxy;
            }

            if (this.FailReceiptLookup
                && targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext)
                && result is IPlayerContext playerCtx)
            {
                var playerProxy = DispatchProxy.Create<ITestPlayerPersistenceContext, FailingPlayerReceiptContextProxy>();
                var typed = (FailingPlayerReceiptContextProxy)(object)playerProxy;
                typed.Inner = playerCtx;
                return playerProxy;
            }

            return result;
        }
    }

    /// <summary>Proxy for <see cref="IPlayerContext"/> that fails <see cref="IPlayerContext.GetAssetOperationAsync"/> to simulate unreadable receipts.</summary>
    public class FailingPlayerReceiptContextProxy : DispatchProxy
    {
        /// <summary>Gets or sets the inner player context.</summary>
        public IPlayerContext Inner { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPlayerContext.GetAssetOperationAsync))
            {
                return ValueTask.FromException<AssetOperation?>(new IOException("Simulated broken connection reading receipt"));
            }

            try
            {
                return targetMethod!.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    /// <summary>Proxy for <see cref="IContext"/> / <see cref="IAtomicTradeContext"/> that injects save failures.</summary>
    public class FailingTradeContextProxy : DispatchProxy
    {
        /// <summary>Gets or sets the inner context.</summary>
        public IContext Inner { get; set; } = null!;

        /// <summary>Gets or sets the failure mode.</summary>
        public SaveFailureMode Mode { get; set; }

        /// <summary>Gets or sets an optional callback invoked once per trade commit attempt.</summary>
        public Action? OnCommit { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                return this.HandleSaveAsync();
            }

            if (targetMethod?.Name == nameof(IAtomicTradeContext.SaveTradeWithAssetOperationAsync))
            {
                return this.HandleAtomicSaveAsync(
                    (AssetOperationRequest)args![0]!,
                    (IReadOnlyList<TradeMoneyDelta>)args[1]!,
                    (CancellationToken)args[2]!);
            }

            try
            {
                return targetMethod!.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private async ValueTask<bool> HandleSaveAsync()
        {
            this.OnCommit?.Invoke();
            switch (this.Mode)
            {
                case SaveFailureMode.ThrowBeforeCommit:
                    throw new IOException("Simulated broken connection before commit");
                case SaveFailureMode.ThrowAfterCommit:
                    await this.Inner.SaveChangesAsync().ConfigureAwait(false);
                    throw new IOException("Simulated broken connection after commit");
                case SaveFailureMode.ReturnFalse:
                    return false;
                default:
                    return await this.Inner.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        private async ValueTask<AssetCommitStatus> HandleAtomicSaveAsync(
            AssetOperationRequest request,
            IReadOnlyList<TradeMoneyDelta> moneyChanges,
            CancellationToken cancellationToken)
        {
            this.OnCommit?.Invoke();
            var atomic = (IAtomicTradeContext)this.Inner;
            switch (this.Mode)
            {
                case SaveFailureMode.ThrowBeforeCommit:
                    throw new IOException("Simulated broken connection before commit");
                case SaveFailureMode.ThrowAfterCommit:
                    var status = await atomic.SaveTradeWithAssetOperationAsync(request, moneyChanges, cancellationToken).ConfigureAwait(false);
                    if (status != AssetCommitStatus.Committed)
                    {
                        throw new InvalidOperationException($"Expected atomic trade commit to succeed before simulated throw, got {status}.");
                    }

                    throw new IOException("Simulated broken connection after commit");
                case SaveFailureMode.ReturnFalse:
                    return AssetCommitStatus.Refused;
                default:
                    return await atomic.SaveTradeWithAssetOperationAsync(request, moneyChanges, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
