// <copyright file="EventRewardPostgreSqlTests.cs" company="HNMO">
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
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// The item and Zen reward of an event against a real PostgreSQL database: it is given once, also when the character is
/// loaded again with a fresh context (a relog or a restart) and when two loads of the same character deliver at the same
/// time. REBUILD of 50ac2fb2.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards; it never touches another
/// database of that server.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class EventRewardPostgreSqlTests
{
    private const byte JewelGroup = 14;
    private const short JewelOfBless = 13;
    private const uint RewardZen = 1000;
    private const int RewardJewels = 2;

    private readonly string _databaseName = "hnmo_event_reward_" + Guid.NewGuid().ToString("N");
    private readonly string _stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-event-reward-pg-{Guid.NewGuid():N}.json");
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
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the event rewards.");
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
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// An online player gets the reward once; the retried grant, a relog with a fresh context and a second relog give
    /// nothing more. What a fresh context reads holds the jewels and the Zen exactly once, with one delivery receipt.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnOnlineRewardIsGrantedOnceAcrossReloadsAsync()
    {
        const string login = "test4";
        var (plugIn, player) = await this.LoadAsync(login).ConfigureAwait(false);
        var (jewelsBefore, moneyBefore) = await this.ReadCharacterAsync(login).ConfigureAwait(false);

        await GrantAsync(plugIn, player, "pg-online").ConfigureAwait(false);
        await GrantAsync(plugIn, player, "pg-online").ConfigureAwait(false);
        Assert.That(await this.ReadCharacterAsync(login).ConfigureAwait(false), Is.EqualTo((jewelsBefore + RewardJewels, moneyBefore + RewardZen)), "given once and saved with its delivery");

        for (var reload = 0; reload < 2; reload++)
        {
            var (again, reloaded) = await this.LoadAsync(login).ConfigureAwait(false);
            await again.PlayerStateChangedAsync(reloaded, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
            Assert.That(reloaded.Money, Is.EqualTo(moneyBefore + RewardZen), "a reload gives no Zen again");
            Assert.That(CountJewels(reloaded), Is.EqualTo(jewelsBefore + RewardJewels), "a reload gives no jewel again");
        }

        Assert.That(await this.ReadCharacterAsync(login).ConfigureAwait(false), Is.EqualTo((jewelsBefore + RewardJewels, moneyBefore + RewardZen)));
        Assert.That(await this.RowsAsync(login, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1), "one queued row");
        Assert.That(await this.RowsAsync(login, S6EventsPlugIn.WaitingRewardKind + "-delivery").ConfigureAwait(false), Is.EqualTo(1), "one delivery receipt");
    }

    /// <summary>
    /// A reward for a player who isn't online waits in the database; two loads of the character (two contexts, as two
    /// servers or a relog racing a stale session) enter the world at the same time and the reward is given once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnOfflineRewardIsGrantedOnceWhenTwoLoadsDeliverAtTheSameTimeAsync()
    {
        const string login = "test5";
        var (granter, offline) = await this.LoadAsync(login).ConfigureAwait(false);
        var characterName = offline.SelectedCharacter!.Name;
        var (jewelsBefore, moneyBefore) = await this.ReadCharacterAsync(login).ConfigureAwait(false);

        await granter.DeliverRewardAsync(offline.GameContext, null, login, characterName, RewardZen, 0, default, JewelGroup, JewelOfBless, 0, RewardJewels, "test", "thử", granter.Configuration!, "pg-offline").ConfigureAwait(false);
        Assert.That(await this.ReadCharacterAsync(login).ConfigureAwait(false), Is.EqualTo((jewelsBefore, moneyBefore)), "nothing is given while the player is offline");
        Assert.That(await this.RowsAsync(login, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1), "it waits in the database");

        var (first, firstPlayer) = await this.LoadAsync(login).ConfigureAwait(false);
        var (second, secondPlayer) = await this.LoadAsync(login).ConfigureAwait(false);
        await Task.WhenAll(
            first.PlayerStateChangedAsync(firstPlayer, PlayerState.EnteredWorld, PlayerState.EnteredWorld).AsTask(),
            second.PlayerStateChangedAsync(secondPlayer, PlayerState.EnteredWorld, PlayerState.EnteredWorld).AsTask()).ConfigureAwait(false);

        // Both sessions save their state later (a logout): the one whose delivery wasn't written must not save it.
        Assert.That(await firstPlayer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await secondPlayer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(CountJewels(firstPlayer) + CountJewels(secondPlayer), Is.EqualTo((2 * jewelsBefore) + RewardJewels), "only one session holds the reward");

        Assert.That(await this.ReadCharacterAsync(login).ConfigureAwait(false), Is.EqualTo((jewelsBefore + RewardJewels, moneyBefore + RewardZen)), "given exactly once");
        Assert.That(await this.RowsAsync(login, S6EventsPlugIn.WaitingRewardKind + "-delivery").ConfigureAwait(false), Is.EqualTo(1), "one delivery receipt");

        var (third, thirdPlayer) = await this.LoadAsync(login).ConfigureAwait(false);
        await third.PlayerStateChangedAsync(thirdPlayer, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(await this.ReadCharacterAsync(login).ConfigureAwait(false), Is.EqualTo((jewelsBefore + RewardJewels, moneyBefore + RewardZen)), "a later login gives nothing more");
    }

    private static ValueTask GrantAsync(S6EventsPlugIn plugIn, Player player, string reference)
        => plugIn.DeliverRewardAsync(player.GameContext, player, player.Account!.LoginName, player.SelectedCharacter!.Name, RewardZen, 0, default, JewelGroup, JewelOfBless, 0, RewardJewels, "test", "thử", plugIn.Configuration!, reference);

    private static int CountJewels(Player player)
        => player.Inventory!.Items.Count(i => i.Definition?.Group == JewelGroup && i.Definition.Number == JewelOfBless);

    // What a fresh context (a restart) reads of the character: its Jewels of Bless and its Zen.
    private async Task<(int Jewels, long Money)> ReadCharacterAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var character = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First();
        return (character.Inventory!.Items.Count(i => i.Definition?.Group == JewelGroup && i.Definition.Number == JewelOfBless), character.Inventory.Money);
    }

    private async Task<int> RowsAsync(string login, string kind)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == kind);
    }

    // A fresh game context and player context, as after a restart, with the character selected.
    private async Task<(S6EventsPlugIn PlugIn, Player Player)> LoadAsync(string login)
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
        var plugIn = new S6EventsPlugIn { Configuration = new S6EventsConfiguration { Enabled = true, FileName = this._stateFile } };
        return (plugIn, player);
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
