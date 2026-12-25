// <copyright file="PersonalStorePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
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
    /// The database refuses the sale (the buyer's Zen there doesn't cover the price): nothing of it is written, and the
    /// item goes back into its store slot with its price, and the Zen back to the buyer.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARefusedZenSaleIsTakenBackCompletelyAsync()
    {
        var (seller, buyer, item) = await this.PrepareAsync("test8", "test9", buyerMoneyInDatabase: 0).ConfigureAwait(false);
        buyer.Money = 200_000; // only in memory: the database still says 0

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

    private async Task<long> MoneyAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First().Inventory!.Money;
    }

    private async Task<string?> OwnerOfAsync(Guid itemId)
    {
        foreach (var login in new[] { "test1", "test2", "test3", "test6", "test7", "test8", "test9" })
        {
            using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
            var character = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First();
            if (character.Inventory!.Items.Any(i => i.GetId() == itemId))
            {
                return login;
            }
        }

        return null;
    }

    private async Task<int> ReceiptsAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == "personal-store");
    }

    // The seller (no Zen) has an open store with a Jewel of Bless for the price; the buyer sees the store.
    private async Task<(Player Seller, Player Buyer, Item Item)> PrepareAsync(string sellerLogin, string buyerLogin, int buyerMoneyInDatabase, PlugInConfiguration? plugIn = null, bool isSimpleGear = false)
    {
        var seller = await this.LoadAsync(sellerLogin, plugIn).ConfigureAwait(false);
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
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
    private async Task<Player> LoadAsync(string login, PlugInConfiguration? plugIn = null)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(plugIn is null ? [] : [plugIn], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this._configuration, this._contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.First()).ConfigureAwait(false);
        return player;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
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
}
