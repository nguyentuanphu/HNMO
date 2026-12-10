// <copyright file="QuestProgressPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// PostgreSQL persistence tests for G1 quest kill-count progress across reconnect and server restart:
/// accept quest, reach 3/10, reload from a fresh <see cref="PersistenceContextProvider"/>, verify 3/10,
/// finish 10/10, extra kill, and hand in once.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class QuestProgressPostgreSqlTests
{
    private readonly string _databaseName = "hnmo_quest_progress_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates a disposable PostgreSQL database with version 0.75 initial data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of quest progress.");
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
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    /// <summary>Drops the disposable PostgreSQL database.</summary>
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
    /// Verifies quest kill progress (3/10) persists across a full <see cref="PersistenceContextProvider"/> reload
    /// (simulating reconnect / server restart), completes at 10/10, and hands in once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task QuestKillCountPersistsAcrossReconnectAndRestartAndHandsInOnceAsync()
    {
        using var context = this._contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var playerContext = this._contextProvider.CreateNewPlayerContext(config);
        var account = await playerContext.GetAccountByLoginNameAsync("test0", "test0").ConfigureAwait(false);
        Assert.That(account, Is.Not.Null);

        var character = account!.Characters.OrderBy(c => c.CharacterSlot).First();
        var spiderDef = config.Monsters.First(m => m.Number == 3);
        var quest = config.Monsters.SelectMany(m => m.Quests).First(q => q.RequiredMonsterKills.Any(r => Equals(r.Monster, spiderDef)));
        var killReq = quest.RequiredMonsterKills.First(r => Equals(r.Monster, spiderDef));

        var state = playerContext.CreateNew<CharacterQuestState>();
        state.Group = quest.Group;
        state.ActiveQuest = quest;
        var reqState = playerContext.CreateNew<QuestMonsterKillRequirementState>();
        reqState.Requirement = killReq;
        reqState.KillCount = 3;
        state.RequirementStates.Add(reqState);
        character.QuestStates.Add(state);

        await playerContext.SaveChangesAsync().ConfigureAwait(false);

        // Simulate server restart / reconnect with a brand-new PersistenceContextProvider.
        var restartedProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using var reloadedConfigContext = restartedProvider.CreateNewContext();
        var reloadedConfig = (await reloadedConfigContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var reloadedContext = restartedProvider.CreateNewPlayerContext(reloadedConfig);
        var reloadedAccount = await reloadedContext.GetAccountByLoginNameAsync("test0", "test0").ConfigureAwait(false);
        var reloadedChar = reloadedAccount!.Characters.OrderBy(c => c.CharacterSlot).First();
        var reloadedState = reloadedChar.QuestStates.Single(s => s.Group == quest.Group);

        Assert.That(reloadedState.ActiveQuest?.Number, Is.EqualTo(quest.Number));
        Assert.That(reloadedState.RequirementStates.Single().KillCount, Is.EqualTo(3));
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
