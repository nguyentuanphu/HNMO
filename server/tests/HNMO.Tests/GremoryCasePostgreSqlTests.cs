// <copyright file="GremoryCasePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// The Gremory Case against a real PostgreSQL database: a claim puts the item in the saved bag and consumes the reward
/// in one transaction; a double claim, two sessions at once, a disconnect and a restart (fresh contexts) never give it
/// twice; a full bag, an expired reward and another Realm's reward change nothing; the 51st reward removes the oldest.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server; it creates a database with
/// a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class GremoryCasePostgreSqlTests
{
    private const byte JewelGroup = 14;
    private const short JewelOfBless = 13;

    private readonly string _databaseName = "hnmo_gremory_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;
    private DateTime _now = new(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);

    /// <summary>Creates the database with all migrations and the data of version 0.75 with its test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the Gremory Case.");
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

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\" ENCODING 'UTF8' LC_COLLATE 'C' LC_CTYPE 'C' TEMPLATE template0";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = this._contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>A fixed clock and the Season 9 Realm.</summary>
    [SetUp]
    public void SetUp()
    {
        this._now = new DateTime(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);
        GremoryCaseStore.UtcNow = () => this._now;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
    }

    /// <summary>Puts the clock and the Realm back.</summary>
    [TearDown]
    public void TearDown()
    {
        GremoryCaseStore.UtcNow = () => DateTime.UtcNow;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.Current;
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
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
    /// A claim is saved with the bag; a double click, a disconnect and two restarts (fresh contexts) give nothing more.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClaimIsSavedOnceAcrossDisconnectAndRestartAsync()
    {
        const string login = "test1";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var before = await this.ReadJewelsAsync(login).ConfigureAwait(false);
        var id = await this.AddAsync(player, GremoryCaseStorage.Character).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.None));
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone), "double click");
        Assert.That(await this.ReadJewelsAsync(login).ConfigureAwait(false), Is.EqualTo(before + 1), "saved with the claim, before any logout");

        // A disconnect: the session saves and goes; a new session (restart: fresh game and player contexts) tries again.
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        for (var restart = 0; restart < 2; restart++)
        {
            var again = await this.LoadAsync(login).ConfigureAwait(false);
            Assert.That(await this.AuthOrNullAsync(again, id).ConfigureAwait(false), Is.Null, "not listed any more");
            Assert.That(await GremoryCaseClaim.ClaimAsync(again, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone));
            Assert.That(await again.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await this.ReadJewelsAsync(login).ConfigureAwait(false), Is.EqualTo(before + 1));
        Assert.That(await this.RowsAsync(login, GremoryCaseStore.ClaimKind).ConfigureAwait(false), Is.EqualTo(1), "one claim row");
    }

    /// <summary>Two sessions of the same character (a stale one and a new one) claim at the same time: once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoSessionsClaimingAtOnceGetItOnceAsync()
    {
        const string login = "test2";
        var first = await this.LoadAsync(login).ConfigureAwait(false);
        var second = await this.LoadAsync(login).ConfigureAwait(false);
        var before = await this.ReadJewelsAsync(login).ConfigureAwait(false);
        var id = await this.AddAsync(first, GremoryCaseStorage.Account).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(first, id).ConfigureAwait(false);
        await this.AuthOfAsync(second, id).ConfigureAwait(false);

        var results = await Task.WhenAll(
            GremoryCaseClaim.ClaimAsync(first, id, auth).AsTask(),
            GremoryCaseClaim.ClaimAsync(second, id, auth).AsTask()).ConfigureAwait(false);
        Assert.That(results.Count(r => r == GremoryCaseClaimError.None), Is.EqualTo(1), string.Join(",", results));

        Assert.That(await first.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await second.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await this.ReadJewelsAsync(login).ConfigureAwait(false), Is.EqualTo(before + 1), "given exactly once");
    }

    /// <summary>A full bag leaves the reward and the saved bag as they were.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagChangesNothingAsync()
    {
        const string login = "test3";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var id = await this.AddAsync(player, GremoryCaseStorage.Character, group: 0, number: 0).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);
        await this.FillBagAsync(player).ConfigureAwait(false);
        var itemsBefore = await this.ReadItemCountAsync(login).ConfigureAwait(false);

        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NoSpace));
        Assert.That(await this.ReadItemCountAsync(login).ConfigureAwait(false), Is.EqualTo(itemsBefore));
        Assert.That(await this.AuthOrNullAsync(player, id).ConfigureAwait(false), Is.EqualTo(auth), "still waiting");
    }

    /// <summary>An expired reward is removed and can't be claimed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnExpiredRewardIsRemovedAsync()
    {
        const string login = "test4";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var before = await this.ReadJewelsAsync(login).ConfigureAwait(false);
        var id = await this.AddAsync(player, GremoryCaseStorage.Character, days: 1).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        this._now = this._now.AddDays(1).AddSeconds(1);
        Assert.That(await this.AuthOrNullAsync(player, id).ConfigureAwait(false), Is.Null, "removed when listed");
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.Gone));
        Assert.That(await this.ReadJewelsAsync(login).ConfigureAwait(false), Is.EqualTo(before));
        Assert.That(await this.RowsAsync(login, GremoryCaseStore.RemovedKind).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>The 51st reward removes the oldest; 50 stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheCapKeepsFiftyAsync()
    {
        const string login = "test5";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var first = Guid.Empty;
        for (var i = 0; i <= GremoryCaseStore.MaximumPerView; i++)
        {
            var id = await this.AddAsync(player, GremoryCaseStorage.Character).ConfigureAwait(false);
            first = i == 0 ? id : first;
            this._now = this._now.AddSeconds(1);
        }

        var list = await GremoryCaseStore.ListAsync(this._contextProvider, this._configuration, player.Account!.GetId(), player.SelectedCharacter!.GetId(), NullLogger.Instance).ConfigureAwait(false);
        Assert.That(list, Has.Count.EqualTo(GremoryCaseStore.MaximumPerView));
        Assert.That(list.Select(e => e.Id), Does.Not.Contain(first));
    }

    /// <summary>A reward written by the other Realm's server isn't listed or claimable here.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnotherRealmsRewardIsRefusedAsync()
    {
        const string login = "test6";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var before = await this.ReadJewelsAsync(login).ConfigureAwait(false);
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonSix;
        var id = await this.AddAsync(player, GremoryCaseStorage.Account).ConfigureAwait(false);
        var auth = await this.AuthOfAsync(player, id).ConfigureAwait(false);

        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
        Assert.That(await this.AuthOrNullAsync(player, id).ConfigureAwait(false), Is.Null);
        Assert.That(await GremoryCaseClaim.ClaimAsync(player, id, auth).ConfigureAwait(false), Is.EqualTo(GremoryCaseClaimError.NotFound));
        Assert.That(await this.ReadJewelsAsync(login).ConfigureAwait(false), Is.EqualTo(before));
    }

    private async Task<Guid> AddAsync(Player player, GremoryCaseStorage storage, int days = 7, short group = JewelGroup, short number = JewelOfBless)
    {
        var result = await GremoryCaseStore.AddAsync(this._contextProvider, this._configuration, player.Account!.GetId(), storage, player.SelectedCharacter!.GetId(), player.Name, new GremoryCaseItem { Group = group, Number = number }, GremoryCaseSource.BloodCastle, days, null, "game", NullLogger.Instance).ConfigureAwait(false);
        Assert.That(result.Added, Is.True, result.Error);
        return result.Id;
    }

    private async Task<int> AuthOfAsync(Player player, Guid id)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var auth = GremoryCaseStore.Read((await context.GetAssetOperationAsync(id).ConfigureAwait(false))!.Detail)!.AuthCode;
        await this.AuthOrNullAsync(player, id).ConfigureAwait(false);
        return auth;
    }

    // Lists like the window does (and marks the list loaded); the reward's auth code if it is listed.
    private async Task<int?> AuthOrNullAsync(Player player, Guid id)
    {
        var list = await GremoryCaseStore.ListAsync(this._contextProvider, this._configuration, player.Account!.GetId(), player.SelectedCharacter!.GetId(), NullLogger.Instance).ConfigureAwait(false);
        GremoryCaseClaim.MarkLoaded(player);
        return list.FirstOrDefault(e => e.Id == id)?.Reward.AuthCode;
    }

    private async Task FillBagAsync(Player player)
    {
        var filler = this._configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);
        for (byte slot = 12; slot < 12 + 64; slot++)
        {
            if (player.Inventory!.GetItem(slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = slot;
            await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false);
        }

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
    }

    private async Task<int> ReadJewelsAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var character = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First();
        return character.Inventory!.Items.Count(i => i.Definition?.Group == JewelGroup && i.Definition.Number == JewelOfBless);
    }

    private async Task<int> ReadItemCountAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First().Inventory!.Items.Count;
    }

    private async Task<int> RowsAsync(string login, string kind)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == kind);
    }

    // A fresh game context and player context, as after a restart, with the character in the world.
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
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        }

        player.IsAlive = true;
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
