// <copyright file="PlayerPostgreSqlTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// The base of tests with players whose data is in a real PostgreSQL database.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run them. Each fixture creates a database with a unique name and drops it afterwards; it never touches
/// another database of that server.
/// </summary>
internal abstract class PlayerPostgreSqlTestBase
{
    /// <summary>The Zen of a loaded player.</summary>
    protected const int StartMoney = 100_000;

    private readonly string _databaseName = "hnmo_player_test_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;

    /// <summary>Gets a value indicating whether the database was created.</summary>
    protected bool HasDatabase => this._connectionSettings is not null;

    /// <summary>Gets the connection string of the database.</summary>
    protected string DatabaseConnection { get; private set; } = string.Empty;

    /// <summary>Gets the provider of the persistence contexts.</summary>
    protected PersistenceContextProvider ContextProvider { get; private set; } = null!;

    /// <summary>Gets the game configuration.</summary>
    protected GameConfiguration Configuration { get; private set; } = null!;

    /// <summary>Creates the database with all migrations and the initial data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests with players.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        this.DatabaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(this.DatabaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        // The migrations take an advisory lock in the database itself, so the new database is created first.
        await ExecuteAsync(new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString, $"CREATE DATABASE \"{this._databaseName}\"").ConfigureAwait(false);

        this.ContextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this.ContextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await this.CreateInitialDataAsync().ConfigureAwait(false);

        using var context = this.ContextProvider.CreateNewContext();
        this.Configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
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

    /// <summary>Executes a SQL command.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="sql">The command.</param>
    /// <returns>A task.</returns>
    protected static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>Creates the initial data. By default, it's the data of version 0.75 with its test accounts.</summary>
    /// <returns>A task.</returns>
    protected virtual async Task CreateInitialDataAsync()
    {
        await new Persistence.Initialization.Version075.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    /// <summary>Loads an account into a fresh game context and player context, up to the character selection.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="existingContext">The game context to use instead of a fresh one.</param>
    /// <returns>The player.</returns>
    protected async Task<Player> LoadAccountAsync(string login, IGameContext? existingContext = null)
    {
        var mapInitializer = new MapInitializer(this.Configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this.Configuration, this.ContextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = new TestPlayer(existingContext ?? gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        return player;
    }

    /// <summary>Loads an account with its first character by name in the world, the start money and no item.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="existingContext">The game context to use instead of a fresh one.</param>
    /// <returns>The player.</returns>
    protected async Task<Player> LoadAsync(string login, IGameContext? existingContext = null)
    {
        var player = await this.LoadAccountAsync(login, existingContext).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        foreach (var item in player.SelectedCharacter!.Inventory!.Items.ToList())
        {
            if (item.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex)
            {
                await player.ShopStorage!.RemoveItemAsync(item).ConfigureAwait(false);
            }
            else
            {
                await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            }

            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }

        player.Money = StartMoney;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        return player;
    }

    /// <summary>Creates an item with one option of the kind which jewels add, which isn't saved yet.</summary>
    /// <param name="owner">The player whose persistence context creates it.</param>
    /// <returns>The item.</returns>
    protected Item CreateItemWithOption(Player owner)
    {
        var definition = this.Configuration.Items.First(d => d is { Group: 0, IsTradable: true, IsPersonalStoreSellable: true, Height: <= 3 }
            && d.PossibleItemOptions.Any(o => o.PossibleOptions.Any(p => p.OptionType == ItemOptionTypes.Option)));
        var item = owner.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 5;
        var option = owner.PersistenceContext.CreateNew<ItemOptionLink>();
        option.ItemOption = definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).First(p => p.OptionType == ItemOptionTypes.Option);
        option.Level = 1;
        item.ItemOptions.Add(option);
        return item;
    }

    /// <summary>Counts the rows of a table of the account data.</summary>
    /// <param name="table">The table.</param>
    /// <param name="condition">The condition.</param>
    /// <returns>The number of rows.</returns>
    protected async Task<long> CountRowsAsync(string table, string condition = "true")
    {
        await using var connection = new NpgsqlConnection(this.DatabaseConnection);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM data.\"{table}\" WHERE {condition}";
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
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
