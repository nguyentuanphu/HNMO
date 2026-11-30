// <copyright file="MuunExchangePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// The Muun exchange against a real PostgreSQL database: the commit whose answer is lost (unknown outcome) is settled by the
/// receipt. A receipt found accepts the player's changes; a receipt missing takes the exchange back with the same items (ids,
/// slots, levels, durabilities), the deleted item included, which must be tracked again as the same row (the entity framework's
/// fix-up of the inventory relation), so a later save neither deletes nor inserts it twice.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class MuunExchangePostgreSqlTests
{
    private const byte Group = MuunCompanion.MuunGroup;

    private readonly string _databaseName = "hnmo_muun_exchange_" + Guid.NewGuid().ToString("N");
    private readonly string _stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-muun-pg-{Guid.NewGuid():N}.json");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database with all migrations, the data of version 0.75 with its test accounts and the Muun items.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the Muun exchange.");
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

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using (var context = this._contextProvider.CreateNewContext())
        {
            var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            foreach (var number in new short[] { MuunCompanion.EvolutionStoneNumber, MuunCompanion.WizardryStoneNumber, 278, 280, 282 })
            {
                var definition = context.CreateNew<ItemDefinition>();
                definition.Group = Group;
                definition.Number = number;
                definition.Width = 1;
                definition.Height = 1;
                definition.Durability = (byte)(number is MuunCompanion.WizardryStoneNumber or MuunCompanion.EvolutionStoneNumber ? 255 : 1);
                configuration.Items.Add(definition);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var context = this._contextProvider.CreateNewContext())
        {
            this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        }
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
    /// The commit is in the database but its answer is lost: the receipt is found, the player's changes are accepted as saved,
    /// the next save writes nothing again, and the same intent only answers what it did.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UnknownOutcomeWithReceiptIsAcceptedAsync()
    {
        var (plugIn, player) = await this.CreatePlayerAsync("test2", exchange: true).ConfigureAwait(false);
        var before = await this.SeedAsync(player).ConfigureAwait(false);
        Assert.That(await this.DatabaseSnapshotAsync("test2").ConfigureAwait(false), Is.EqualTo(before), "the seeded state is in the database");

        var intent = Guid.NewGuid();
        plugIn.Muuns.ExchangeCommitHook = async (p, request) =>
        {
            // The database took it, the answer was lost.
            Assert.That(await p.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
            return null;
        };

        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        Assert.That(LastResult(player), Is.EqualTo("Uncertain"));
        Assert.That(player.SuspectReconciler, Is.Not.Null);
        Assert.That(await this.HasReceiptAsync(intent).ConfigureAwait(false), Is.True);

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the receipt is read, the context settled, the save goes on");
        Assert.That(player.SuspectReconciler, Is.Null);
        Assert.That(LastResult(player), Is.EqualTo("Exchanged"));

        var after = Snapshot(player);
        Assert.That(after, Is.Not.EqualTo(before));
        Assert.That(await this.DatabaseSnapshotAsync("test2").ConfigureAwait(false), Is.EqualTo(after), "the database holds what the player has");
        AssertExchanged(player);

        // Another save writes nothing again; the same intent changes nothing.
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        plugIn.Muuns.ExchangeCommitHook = null;
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        Assert.That(LastResult(player), Is.EqualTo("Exchanged"));
        Assert.That(Snapshot(player), Is.EqualTo(after));
        Assert.That(await this.DatabaseSnapshotAsync("test2").ConfigureAwait(false), Is.EqualTo(after));
    }

    /// <summary>
    /// The commit never reached the database: no receipt, so the exchange is taken back with the same item ids, slots, levels and
    /// durabilities, the deleted stack tracked again as the same row; a save writes nothing, and the same intent can be tried again.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UnknownOutcomeWithoutReceiptIsTakenBackAsync()
    {
        var (plugIn, player) = await this.CreatePlayerAsync("test3", exchange: true).ConfigureAwait(false);
        var before = await this.SeedAsync(player).ConfigureAwait(false);
        var deletedStack = player.Inventory!.Items.Single(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber && i.Durability == 1);
        var deletedId = deletedStack.GetId();
        var deletedSlot = deletedStack.ItemSlot;

        var intent = Guid.NewGuid();
        plugIn.Muuns.ExchangeCommitHook = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(null);

        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        Assert.That(LastResult(player), Is.EqualTo("Uncertain"));
        Assert.That(player.SuspectReconciler, Is.Not.Null);
        Assert.That(Snapshot(player), Is.Not.EqualTo(before), "the context still holds the exchange until the receipt decides");
        Assert.That(await this.HasReceiptAsync(intent).ConfigureAwait(false), Is.False);

        Assert.That(await player.SuspectReconciler!().ConfigureAwait(false), Is.True);
        Assert.That(player.SuspectReconciler, Is.Null);
        Assert.That(LastResult(player), Is.EqualTo("SaveFailed"));

        Assert.That(Snapshot(player), Is.EqualTo(before), "same ids, slots, levels and durabilities");
        Assert.That(player.Inventory.Items.Count(i => i.GetId() == deletedId), Is.EqualTo(1));
        Assert.That(player.Inventory.GetItem(deletedSlot), Is.SameAs(deletedStack), "the deleted stack is back in its slot, the same object");
        Assert.That(deletedStack.Durability, Is.EqualTo(1));
        Assert.That(player.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == deletedId), Is.EqualTo(1), "and in the inventory relation exactly once");

        // The context writes nothing which would delete or duplicate a row.
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(Snapshot(player), Is.EqualTo(before));
        Assert.That(await this.DatabaseSnapshotAsync("test3").ConfigureAwait(false), Is.EqualTo(before), "the database is as it was");
        Assert.That(await this.HasReceiptAsync(intent).ConfigureAwait(false), Is.False);

        // A fresh context reads the same inventory a restart would.
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // The same intent is tried again and now commits.
        plugIn.Muuns.ExchangeCommitHook = null;
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        Assert.That(LastResult(player), Is.EqualTo("Exchanged"));
        Assert.That(await this.HasReceiptAsync(intent).ConfigureAwait(false), Is.True);
        var after = Snapshot(player);
        Assert.That(after, Is.Not.EqualTo(before));
        AssertExchanged(player);
        Assert.That(await this.DatabaseSnapshotAsync("test3").ConfigureAwait(false), Is.EqualTo(after));
    }

    private static string? LastResult(Player player)
    {
        var plugIn = Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoMuunViewPlugIn>()!);
        var json = (string)plugIn.Invocations.Last(i => i.Method.Name == nameof(IHnmoMuunViewPlugIn.ShowMuunAsync)).Arguments[0];
        return JsonDocument.Parse(json).RootElement.GetProperty("event").GetProperty("result").GetString();
    }

    private static string Snapshot(Player player) => Describe(player.Inventory!.Items);

    private static string Describe(IEnumerable<Item> items) => string.Join(
        ";",
        items.OrderBy(i => i.ItemSlot).Select(i => $"{i.GetId():N}@{i.ItemSlot}:{i.Definition?.Group}/{i.Definition?.Number}:L{i.Level}:D{i.Durability}"));

    // Exchange 0: 2 Wizardry Stones (the stack of 1 goes, the stack of 3 keeps 2) for Scolpy and the Evolution Stones.
    private static void AssertExchanged(Player player)
    {
        var items = player.Inventory!.Items;
        Assert.That(items.Count(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber), Is.EqualTo(1));
        Assert.That(items.Single(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber).Durability, Is.EqualTo(2));
        Assert.That(items.Count(i => i.Definition?.Number == 280 && i.Level == 1), Is.EqualTo(1), "Scolpy");
        Assert.That(items.Count(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber), Is.EqualTo(1), "the Evolution Stones are one stack");
    }

    // The player's inventory: a stack of 1 and a stack of 3 Wizardry Stones, and a stack of 5 Evolution Stones (all saved).
    private async Task<string> SeedAsync(Player player)
    {
        await AddAsync(player, MuunCompanion.WizardryStoneNumber, 1).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.WizardryStoneNumber, 3).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.EvolutionStoneNumber, 5).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        return Snapshot(player);
    }

    private static async Task AddAsync(Player player, short number, byte durability)
    {
        var definition = player.GameContext.Configuration.Items.First(d => d.Group == Group && d.Number == number);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = durability;
        var slot = player.Inventory!.CheckInvSpace(item);
        Assert.That(slot, Is.Not.Null, "the test character has room");
        Assert.That(await player.Inventory.AddItemAsync(slot!.Value, item).ConfigureAwait(false), Is.True);
    }

    // What a fresh context (a restart) reads of the character's inventory.
    private async Task<string> DatabaseSnapshotAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var account = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        return Describe(account!.Characters.First().Inventory!.Items);
    }

    private async Task<bool> HasReceiptAsync(Guid operationId)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return await context.GetAssetOperationAsync(operationId).ConfigureAwait(false) is not null;
    }

    private async Task<(SeasonNineSystemsPlugIn PlugIn, Player Player)> CreatePlayerAsync(string login, bool exchange)
    {
        var plugInConfiguration = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, MuunExchangeEnabled = exchange }),
        };
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([plugInConfiguration], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this._configuration, this._contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var plugIn = SeasonNineSystemsPlugIn.Get(gameContext)!;
        plugIn.IsSeasonNineRealm = () => true;
        plugIn.Muuns.StateFile = this._stateFile;

        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.First()).ConfigureAwait(false);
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
