// <copyright file="HostBlockPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Security.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Verifies with PostgreSQL that stopping a server due to a Hub block saves player progress and coins with zero data loss.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class HostBlockPostgresTests
{
    private readonly string _dbName = $"hb_{Guid.NewGuid():N}"[..16];
    private string _serverConnection = string.Empty;
    private bool _created;

    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connection = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection) || connection.Trim() == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run these tests.");
        }

        this._serverConnection = connection!;
        this._created = true;
        await using var conn = new NpgsqlConnection(this._serverConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{this._dbName}\"", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (!this._created)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(this._serverConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task HubBlockShutdown_PreservesAccountCoinsAndCharacterProgressInPostgres()
    {
        var dbConn = new NpgsqlConnectionStringBuilder(this._serverConnection) { Database = this._dbName }.ConnectionString;
        using var connScope = ConnectionConfigurator.UseTemporarily(new OneDatabase(dbConn));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var initializer = new DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        HNMO.DataModel.Configuration.GameConfiguration gameConfig;
        using (var configCtx = provider.CreateNewContext())
        {
            gameConfig = (await configCtx.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        }

        using (var ctx = provider.CreateNewPlayerContext(gameConfig))
        {
            var account = ctx.CreateNew<Account>();
            account.LoginName = "hb_user";
            account.PasswordHash = "hash";
            account.WCoinC = 1234;
            account.GoblinPoints = 567;

            var character = ctx.CreateNew<Character>();
            character.Name = "HbHero";
            character.CharacterClass = gameConfig.CharacterClasses.First();
            character.Experience = 987654;
            account.Characters.Add(character);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        // Simulate a server that flushes a pending progress update during ShutdownAsync().
        var state = ServerState.Started;
        var gameServer = new Mock<IGameServer>();
        gameServer.Setup(s => s.Id).Returns(1);
        gameServer.Setup(s => s.ServerState).Returns(() => state);
        gameServer.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>())).Returns(ValueTask.CompletedTask);
        gameServer.Setup(s => s.ShutdownAsync()).Returns(async () =>
        {
            using var saveCtx = provider.CreateNewPlayerContext(gameConfig);
            var acc = (await saveCtx.GetAsync<Account>().ConfigureAwait(false)).First(a => a.LoginName == "hb_user");
            var ch = acc.Characters.First(c => c.Name == "HbHero");
            acc.WCoinC += 100;
            ch.Experience += 500;
            await saveCtx.SaveChangesAsync().ConfigureAwait(false);
            state = ServerState.Stopped;
        });

        var coordinator = new HostBlockCoordinator(
            gracePeriod: TimeSpan.FromMilliseconds(90),
            firstReminderRemaining: TimeSpan.FromMilliseconds(60),
            finalReminderRemaining: TimeSpan.FromMilliseconds(30));
        coordinator.Configure(() => [gameServer.Object]);

        var now = DateTimeOffset.UtcNow;
        var allFour = SeasonSwitchEntry.CanonicalSeasons
            .Select(s => new SeasonSwitchEntry(s, SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], "Test", "Kiểm tra", null, now, "hub"))
            .ToArray();
        coordinator.EvaluatePolicy(new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: allFour));

        await coordinator.GetCountdownTaskForTests()!.ConfigureAwait(false);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));

        using var verifyCtx = provider.CreateNewPlayerContext(gameConfig);
        var savedAcc = (await verifyCtx.GetAsync<Account>().ConfigureAwait(false)).FirstOrDefault(a => a.LoginName == "hb_user");
        Assert.That(savedAcc, Is.Not.Null);
        var savedChar = savedAcc!.Characters.FirstOrDefault(c => c.Name == "HbHero");
        Assert.That(savedChar, Is.Not.Null);
        Assert.That(savedAcc.WCoinC, Is.EqualTo(1334));
        Assert.That(savedAcc.GoblinPoints, Is.EqualTo(567));
        Assert.That(savedChar!.Experience, Is.EqualTo(988154));
    }

    private sealed class OneDatabase(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
