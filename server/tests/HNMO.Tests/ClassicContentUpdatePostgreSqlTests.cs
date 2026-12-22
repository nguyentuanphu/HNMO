// <copyright file="ClassicContentUpdatePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The update which switches on Marlon, the golden monsters, the jewelry and the other chosen content on an existing Classic database, and the difference between
/// shipped and host-made quests, against a real PostgreSQL database.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ClassicContentUpdatePostgreSqlTests
{
    private readonly string _databaseName = "hnmo_classic_content_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates the database with all migrations and the Classic data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL test of the Classic update.");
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
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version097d.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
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
    /// The update is offered once, switches the content on, and keeps the edited price of the scroll. The later quest which was
    /// shipped stays off after loading it again, and the quest which the host made with the same number works.
    /// </summary>
    [Test]
    public async Task UpdateAndHostMadeQuestSurviveAReloadAsync()
    {
        var update = new EnableClassic097pContentUpdatePlugIn();
        using (var context = this._contextProvider.CreateNewContext())
        {
            var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(ActiveOfUpdate(configuration), Has.Count.EqualTo(21).And.All.True, "A new database has the content.");
            var marlon = configuration.Monsters.Single(monster => monster.Number == 229);
            configuration.Monsters.Where(monster => IsMonsterOfUpdate(monster.Number)).ToList().ForEach(monster => monster.IsActive = false);
            foreach (var item in configuration.Items.Where(item => item is { Group: 4, Number: 19 } or { Group: 13, Number: >= 20 and <= 28 } or { Group: 15, Number: >= 16 and <= 18 }))
            {
                item.IsActive = false;
                item.Value = 4321;
            }

            var quest = context.CreateNew<QuestDefinition>();
            quest.Group = 18;
            quest.Number = 1;
            quest.QuestGiver = marlon;
            marlon.Quests.Add(quest);
            await context.DeleteAsync((await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(entry => entry.Key == update.Key)).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(update);
        var service = new DataUpdateService(this._contextProvider, manager);
        var pending = (await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).ToList();
        Assert.That(pending.Select(available => available.Key), Is.EqualTo(new[] { update.Key }));
        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
        Assert.That(await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), Is.Empty);

        using var reloadContext = new PersistenceContextProvider(new NullLoggerFactory(), null).CreateNewContext();
        var reloaded = (await reloadContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That(ActiveOfUpdate(reloaded), Has.Count.EqualTo(21).And.All.True);
        Assert.That(reloaded.Items.Where(item => item is { Group: 4, Number: 19 } or { Group: 13, Number: >= 20 and <= 28 } or { Group: 15, Number: >= 16 and <= 18 }).Select(item => item.Value), Has.All.EqualTo(4321));

        ClassicRules.ActiveOverride = true;
        try
        {
            var later = reloaded.Monsters.SelectMany(monster => monster.Quests).Where(quest => quest is { Group: 18, Number: 1 }).ToList();
            Assert.That(later, Has.Count.EqualTo(2));
            Assert.That(later.Where(ClassicRules.IsQuestAllowed).Select(quest => quest.QuestGiver!.Number), Is.EqualTo(new short[] { 229 }));
            Assert.That(
                reloaded.Monsters.SelectMany(monster => monster.Quests).Where(ClassicRules.IsQuestAllowed).Select(quest => (quest.Group, quest.Number)).Distinct(),
                Is.EquivalentTo(new (short, short)[] { (0, 0), (0, 1), (0, 2), (0, 3), (18, 1) }));
        }
        finally
        {
            ClassicRules.ActiveOverride = null;
        }
    }

    private static bool IsMonsterOfUpdate(short number) => number is 78 or (>= 80 and <= 83) or (>= 229 and <= 231);

    private static List<bool> ActiveOfUpdate(GameConfiguration configuration) =>
    [
        .. configuration.Monsters.Where(monster => IsMonsterOfUpdate(monster.Number)).Select(monster => monster.IsActive),
        .. configuration.Items.Where(item => item is { Group: 4, Number: 19 } or { Group: 13, Number: >= 20 and <= 28 } or { Group: 15, Number: >= 16 and <= 18 }).Select(item => item.IsActive),
    ];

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
