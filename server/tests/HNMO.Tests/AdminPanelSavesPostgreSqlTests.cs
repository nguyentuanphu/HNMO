// <copyright file="AdminPanelSavesPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Pages of the admin panel save into a real PostgreSQL database, with the caches and the change listener of a running server.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class AdminPanelSavesPostgreSqlTests
{
    private readonly string _databaseName = "hnmo_panel_saves_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates the database with all migrations, the data of version 0.75.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the admin panel.");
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

        // Like the server program: what a page saves goes to the objects which the running game uses.
        PersistenceContextProvider? provider = null;
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => provider!), IConfigurationChangePublisher.None);
        provider = new PersistenceContextProvider(new NullLoggerFactory(), listener);
        this._contextProvider = provider;
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        provider.ResetCache();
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
    /// The start loads the servers; then the admin panel adds one and lets only VIP players join, and the server program loads
    /// the list again to start it. The next start of the program finds it too.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ANewGameServerLoadsWhileTheOthersRunAsync()
    {
        GameConfiguration running;
        using (var start = this._contextProvider.CreateNewConfigurationContext())
        {
            running = (await start.GetAsync<GameServerDefinition>().ConfigureAwait(false)).First().GameConfiguration!;
        }

        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._contextProvider);
        var owner = await dataSource.GetOwnerAsync().ConfigureAwait(false) as GameConfiguration;
        byte newId;
        using (var save = this._contextProvider.CreateNewTypedContext(typeof(GameServerDefinition), true, owner))
        {
            var definitions = (await save.GetAsync<GameServerDefinition>().ConfigureAwait(false)).ToList();
            newId = (byte)(definitions.Max(d => d.ServerID) + 1);
            using var view = this._contextProvider.CreateNewContext(owner!);
            var definition = save.CreateNew<GameServerDefinition>();
            definition.ServerID = newId;
            definition.Description = "New server";
            definition.GameConfiguration = owner;
            definition.ServerConfiguration = (await view.GetAsync<GameServerConfiguration>().ConfigureAwait(false)).First();
            var endpoint = save.CreateNew<GameServerEndpoint>();
            endpoint.NetworkPort = 45999;
            endpoint.Client = (await view.GetAsync<GameClientDefinition>().ConfigureAwait(false)).First();
            definition.Endpoints.Add(endpoint);
            foreach (var server in definitions.Append(definition))
            {
                // Every server, so the one which is read first has a requirement, too.
                var requirement = save.CreateNew<HNMO.DataModel.Configuration.Items.AttributeRequirement>();
                requirement.Attribute = owner!.Attributes.First(a => a == Stats.IsVip);
                requirement.MinimumValue = 1;
                server.JoinRequirements.Add(requirement);
            }

            Assert.That(await save.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using var context = this._contextProvider.CreateNewConfigurationContext();
        var loaded = (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).Single(d => d.ServerID == newId);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.GameConfiguration, Is.SameAs(running), "all servers use the same configuration");
            Assert.That(loaded.ServerConfiguration?.Maps, Is.Not.Empty);
            Assert.That(loaded.Endpoints.Single().NetworkPort, Is.EqualTo(45999));
            Assert.That(loaded.JoinRequirements.Single().Attribute, Is.EqualTo(Stats.IsVip), "the requirement to join");
        });

        // The next start of the program: nothing is cached, no configuration was loaded before.
        using var restarted = new PersistenceContextProvider(new NullLoggerFactory(), null).CreateNewConfigurationContext();
        var afterRestart = (await restarted.GetAsync<GameServerDefinition>().ConfigureAwait(false)).ToList();
        Assert.That(afterRestart.Select(d => d.JoinRequirements.Single().Attribute), Is.All.EqualTo(Stats.IsVip));
    }

    /// <summary>
    /// Changed, new and removed rewards of an event are in the database, the running game has them at once, and the panel's
    /// own copy of the configuration still works (other pages load and save with it).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EventRewardsReachTheDatabaseAndTheRunningGameAsync()
    {
        GameConfiguration running;
        using (var start = this._contextProvider.CreateNewConfigurationContext())
        {
            running = (await start.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        }

        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._contextProvider);
        var operations = new EventRewardsOperations(this._contextProvider, dataSource, CreateExecutor());
        var rows = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards;
        var definitionId = rows.GroupBy(r => r.MiniGameDefinitionId).First(g => g.Count() > 1).Key;
        var edited = rows.Where(r => r.MiniGameDefinitionId == definitionId).ToList();
        var removed = edited[^1].RewardId;
        edited.RemoveAt(edited.Count - 1);
        edited[0].RewardAmount += 1;
        var (changed, amount) = (edited[0].RewardId, edited[0].RewardAmount);
        edited.Add(new MiniGameRewardEntryDto { MiniGameDefinitionId = definitionId, RewardType = MiniGameRewardType.Money, RewardAmount = 4321 });

        await operations.SaveRewardsForDefinitionAsync(definitionId, edited, default).ConfigureAwait(false);

        void Check(GameConfiguration configuration, string where)
        {
            var rewards = configuration.MiniGameDefinitions.Single(d => d.GetId() == definitionId).Rewards;
            Assert.Multiple(() =>
            {
                Assert.That(rewards, Has.Count.EqualTo(edited.Count), where);
                Assert.That(rewards.Single(r => r.GetId() == changed).RewardAmount, Is.EqualTo(amount), where);
                Assert.That(rewards.Count(r => r.RewardAmount == 4321), Is.EqualTo(1), where);
                Assert.That(rewards.Any(r => r.GetId() == removed), Is.False, where);
            });
        }

        using (var database = new PersistenceContextProvider(new NullLoggerFactory(), null).CreateNewContext())
        {
            Check((await database.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single(), "the database");
        }

        Check(running, "the running game");
        Assert.That((await dataSource.GetContextAsync(default).ConfigureAwait(false)).HasChanges, Is.False);
        await dataSource.InvalidateAsync().ConfigureAwait(false);
        Check((GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false), "the panel");

        // A second save finds the row which the first one added.
        edited = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards.Where(r => r.MiniGameDefinitionId == definitionId).ToList();
        await operations.SaveRewardsForDefinitionAsync(definitionId, edited, default).ConfigureAwait(false);
        Check(running, "the running game after the second save");
        var again = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards.Where(r => r.MiniGameDefinitionId == definitionId);
        Assert.That(again.Select(r => r.RewardId), Is.EqualTo(edited.Select(r => r.RewardId)), "the rows stay in their places");
    }

    private static AdminOperationExecutor CreateExecutor()
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "tester", "panel", [AdminRoles.Administrator])));
        return new AdminOperationExecutor(caller.Object, Mock.Of<IAdminAuditRepository>(), new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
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
