// <copyright file="JewelBankBoundPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// K3 (owner decision 12 Dec 2026): the Jewel Bank keeps bound jewels in a bound balance of their own (key
/// <c>bound:&lt;key&gt;</c>), against real PostgreSQL: the balance and its jewels' binding survive a restart (fresh contexts
/// and a fresh tag store), and two withdrawals at once can't take more bound jewels than are banked. The free balance is
/// the control: its jewels come out free and it is never touched by the bound ones.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server; each run makes its own
/// database and drops it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class JewelBankBoundPostgreSqlTests
{
    private const string BoundBless = "bound:bless";

    private readonly string _databaseName = "hnmo_jewelbound_" + Guid.NewGuid().ToString("N");
    private readonly string _stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-jewelbound-pg-{Guid.NewGuid():N}.json");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;
    private string _databaseConnection = string.Empty;

    /// <summary>Creates the database with all migrations and the data of version 0.75 with its test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the Jewel Bank's bound balance.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        this._databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(this._databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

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
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        GiftItemRegistry.ResetForTests();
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
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>Each test starts with a fresh tag store on the run's database.</summary>
    [SetUp]
    public void UseTagStore()
    {
        GiftItemRegistry.ResetForTests();
        this.RestartTags();
    }

    /// <summary>Leaves the in-memory tag store for other fixtures.</summary>
    [TearDown]
    public void ResetTags() => GiftItemRegistry.ResetForTests();

    /// <summary>
    /// A bound stack and a free stack are deposited; after a restart (fresh contexts, a fresh tag store, a new plug-in)
    /// the bound balance gives bound jewels with the trace of the deposit, the free balance gives free jewels.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BoundJewelsComeBackBoundAfterARestartAsync()
    {
        const string login = "test1";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var bound = await this.AddBlessAsync(player, 3).ConfigureAwait(false);
        GiftItemRegistry.Register(new GiftItemTag(bound.EnsureSerial(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", DateTimeOffset.UtcNow));
        var free = await this.AddBlessAsync(player, 2).ConfigureAwait(false);

        var plugIn = this.CreatePlugIn();
        await plugIn.DepositAsync(player, bound.ItemSlot, depositAll: false).ConfigureAwait(false);
        await plugIn.DepositAsync(player, free.ItemSlot, depositAll: false).ConfigureAwait(false);
        Assert.That(await this.BalanceAsync(accountId, BoundBless).ConfigureAwait(false), Is.EqualTo(3));
        Assert.That(await this.BalanceAsync(accountId, "bless").ConfigureAwait(false), Is.EqualTo(2));

        // Restart.
        this.RestartTags();
        player = await this.LoadAsync(login).ConfigureAwait(false);
        var before = Blesses(player).ToHashSet();
        plugIn = this.CreatePlugIn();
        await plugIn.WithdrawAsync(player, BoundBless, 3).ConfigureAwait(false);
        await plugIn.WithdrawAsync(player, "bless", 2).ConfigureAwait(false);

        // The test account has jewels of its own in the bag; only the withdrawn ones are looked at.
        var given = Blesses(player).Where(i => !before.Contains(i)).ToList();
        Assert.That(given, Has.Count.EqualTo(5));
        Assert.That(given.Count(i => GiftItemRegistry.IsBound(i.Serial)), Is.EqualTo(3), "the bound balance's jewels are bound");
        Assert.That(given.Where(i => GiftItemRegistry.IsBound(i.Serial)).All(i => GiftItemRegistry.GetTag(i.Serial)!.GrantedBy == "host"), Is.True, "with the deposit's trace");
        Assert.That(await this.BalanceAsync(accountId, BoundBless).ConfigureAwait(false), Is.Zero);
        Assert.That(await this.BalanceAsync(accountId, "bless").ConfigureAwait(false), Is.Zero);

        // And the binding of the given jewels is in the database too.
        this.RestartTags();
        Assert.That(given.Count(i => GiftItemRegistry.IsBound(i.Serial)), Is.EqualTo(3));
    }

    /// <summary>
    /// Two sessions of the same account withdraw the whole bound balance at the same time: the database lets only
    /// one take it, so no more bound jewels come out than went in, and the free balance is untouched.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentWithdrawalsCantTakeMoreThanTheBoundBalanceAsync()
    {
        const string login = "test2";
        var first = await this.LoadAsync(login).ConfigureAwait(false);
        var second = await this.LoadAsync(login).ConfigureAwait(false);
        var accountId = first.Account!.GetId();
        var seed = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-deposit", "seed-bound", "test", null, [new JewelBankDelta(BoundBless, 4, int.MaxValue), new JewelBankDelta("bless", 6, int.MaxValue)]);
        Assert.That(await first.PersistenceContext.SaveChangesWithAssetOperationAsync(seed).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var plugIn = this.CreatePlugIn();
        var before = Blesses(first).Count() + Blesses(second).Count();
        await Task.WhenAll(
            plugIn.WithdrawAsync(first, BoundBless, 4).AsTask(),
            plugIn.WithdrawAsync(second, BoundBless, 4).AsTask()).ConfigureAwait(false);

        var taken = Blesses(first).Count() + Blesses(second).Count() - before;
        Assert.That(taken, Is.EqualTo(4), "the bound balance is taken once");
        Assert.That(await this.BalanceAsync(accountId, BoundBless).ConfigureAwait(false), Is.Zero);
        Assert.That(await this.BalanceAsync(accountId, "bless").ConfigureAwait(false), Is.EqualTo(6), "the free balance is untouched");
    }

    /// <summary>Two debits of the same bound balance from two contexts at once: only one is committed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentDebitsOfTheBoundBalanceCommitOnceAsync()
    {
        using var reader = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = (await reader.GetAccountIdByLoginNameAsync("test3").ConfigureAwait(false))!.Value;
        using (var seedContext = this._contextProvider.CreateNewPlayerContext(this._configuration))
        {
            var seed = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-deposit", "seed-debit", "test", null, [new JewelBankDelta(BoundBless, 5, int.MaxValue)]);
            Assert.That(await seedContext.SaveChangesWithAssetOperationAsync(seed).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        }

        async Task<AssetCommitStatus> DebitAsync()
        {
            using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
            var debit = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-withdraw", Guid.NewGuid().ToString("N"), "test", null, [new JewelBankDelta(BoundBless, -5, int.MaxValue)]);
            return await context.SaveChangesWithAssetOperationAsync(debit).ConfigureAwait(false);
        }

        var results = await Task.WhenAll(DebitAsync(), DebitAsync()).ConfigureAwait(false);

        Assert.That(results.Count(r => r == AssetCommitStatus.Committed), Is.EqualTo(1));
        Assert.That(await this.BalanceAsync(accountId, BoundBless).ConfigureAwait(false), Is.Zero);
    }

    private static IEnumerable<Item> Blesses(Player player) => player.Inventory!.Items.Where(i => i.Definition is { Group: 14, Number: 13 });

    private void RestartTags() => GiftItemRegistry.Configure(new PostgresGiftItemStore(new NpgsqlConnectionStringBuilder(this._databaseConnection) { Pooling = false }.ConnectionString));

    private JewelBankPlugIn CreatePlugIn() => new()
    {
        Configuration = new JewelBankConfiguration
        {
            FileName = this._stateFile,
            SafeZoneOnly = false,
            DepositZenFee = 0,
            WithdrawZenFee = 0,
            Jewels = [new() { Key = "bless", NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện", Group = 14, Number = 13, Enabled = true, MaxCapacity = 1_000 }],
        },
    };

    private async Task<Item> AddBlessAsync(Player player, int count)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._configuration.Items.First(d => d.Group == 14 && d.Number == 13);
        item.Durability = (byte)count;
        var slot = player.Inventory!.CheckInvSpace(item);
        Assert.That(slot, Is.Not.Null);
        Assert.That(await player.Inventory.AddItemAsync(slot!.Value, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private async Task<int> BalanceAsync(Guid accountId, string key)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return (await context.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false)).GetValueOrDefault(key);
    }

    // A fresh game context and player context, as after a restart, with the character selected.
    private async Task<Player> LoadAsync(string login)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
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
