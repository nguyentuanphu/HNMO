// <copyright file="EntityFrameworkAndStoreConcurrencyPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real-PostgreSQL tests for:
/// <list type="bullet">
/// <item><description><see cref="EntityFrameworkContextBase.SaveChangesWithItemOriginsAsync"/> rolling back, disposing, and clearing <c>_configurationEditTransaction</c> on failure so the context does not remain in aborted transaction state (<c>25P02</c>).</description></item>
/// <item><description><see cref="PostgresGiftItemStore"/> and <see cref="PostgresGmCommandLogStore"/> concurrent first-time <c>EnsureTable</c> DDL not hitting PostgreSQL <c>23505</c>.</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EntityFrameworkAndStoreConcurrencyPostgresTests
{
    private readonly List<string> _createdDatabases = [];
    private string _baseConn = string.Empty;

    /// <summary>Ensures <c>HNMO_TEST_POSTGRES</c> is available before running real PostgreSQL tests.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run real-PostgreSQL EF transaction and store DDL concurrency tests.");
        }
    }

    /// <summary>Drops all temporary databases created during the fixture.</summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            return;
        }

        await using var conn = new NpgsqlConnection(this._baseConn);
        await conn.OpenAsync().ConfigureAwait(false);
        foreach (var dbName in this._createdDatabases)
        {
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE);", conn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// When <see cref="IContext.SaveChangesWithItemOriginsAsync"/> fails inside an active
    /// <see cref="IConfigurationEditContext.BeginConfigurationEditAsync"/> transaction, the transaction is rolled back,
    /// disposed, and cleared so the context is not stuck in aborted transaction state (<c>25P02</c>) and can begin
    /// a new configuration edit and save cleanly across all four seasons.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task SaveChangesWithItemOriginsAsync_FailureInConfigEditTransaction_CleansUpAndRecoversAsync(string season)
    {
        var dbName = $"hnmo_ef_tx_{season}_{Guid.NewGuid():N}"[..32];
        var dbConn = await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDbProvider(dbConn));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        GameConfiguration cfg;
        Guid existingAccountId;
        using (var setup = provider.CreateNewContext())
        {
            cfg = setup.CreateNew<GameConfiguration>();
            var existing = setup.CreateNew<Account>();
            existing.LoginName = "existing1";
            existing.PasswordHash = "hash";
            await setup.SaveChangesAsync().ConfigureAwait(false);
            existingAccountId = existing.GetId();
        }

        using var context = provider.CreateNewPlayerContext(cfg);
        var editContext = (IConfigurationEditContext)context;
        await editContext.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);

        // Force a 23505 primary-key conflict inside the active configuration edit transaction.
        var conflicting = (Account)context.CreateNewWithId(typeof(Account), existingAccountId);
        conflicting.LoginName = "conflict1";
        conflicting.PasswordHash = "hash";

        var origin = new ItemOriginRecord(
            Guid.NewGuid(),
            ItemOriginKinds.GiftBox,
            "Test",
            null,
            null,
            "host",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            14,
            13,
            0,
            "Jewel of Bless");

        Assert.ThrowsAsync<PersistenceConflictException>(async () =>
            await context.SaveChangesWithItemOriginsAsync([origin], CancellationToken.None).ConfigureAwait(false));

        // Removing the conflicting entity and retrying a save on the same context without BeginConfigurationEditAsync
        // must be refused in plain words so no write runs unprotected after the rolled-back transaction.
        await context.DeleteAsync(conflicting).ConfigureAwait(false);
        var valid = context.CreateNew<Account>();
        valid.LoginName = "recovered1";
        valid.PasswordHash = "hash";

        var retrySaveEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false));
        Assert.That(retrySaveEx!.Message, Does.Contain("Begin a new configuration edit"));

        var retryOriginsEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesWithItemOriginsAsync([origin], CancellationToken.None).ConfigureAwait(false));
        Assert.That(retryOriginsEx!.Message, Does.Contain("Begin a new configuration edit"));

        // Prove the context/transaction state is completely clean:
        // a new BeginConfigurationEditAsync + valid SaveChangesWithItemOriginsAsync must succeed without 25P02.
        await editContext.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(await context.SaveChangesWithItemOriginsAsync([origin], CancellationToken.None).ConfigureAwait(false), Is.True);

        var storedOrigin = await new PostgresItemTraceStore(dbConn).TryGetOriginAsync(origin.Serial, CancellationToken.None).ConfigureAwait(false);
        Assert.That(storedOrigin, Is.Not.Null);
    }

    /// <summary>
    /// When a <c>40001</c> serialization conflict aborts a serializable <see cref="IConfigurationEditContext.BeginConfigurationEditAsync"/>
    /// transaction inside <see cref="IContext.SaveChangesAsync"/>, <c>SaveChangesAsync</c> must not retry into
    /// <see cref="InvalidOperationException"/> and must throw <see cref="PersistenceConflictException"/> directly across all four seasons.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task SaveChangesAsync_SerializationConflictInConfigEditTransaction_ThrowsPersistenceConflictWithoutRetryingAsync(string season)
    {
        var dbName = $"hnmo_ef_40001_{season}_{Guid.NewGuid():N}"[..32];
        var dbConn = await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDbProvider(dbConn));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        Guid configId;
        using (var setup = provider.CreateNewContext())
        {
            var config = setup.CreateNew<GameConfiguration>();
            config.ExperienceRate = 3;
            await setup.SaveChangesAsync().ConfigureAwait(false);
            configId = config.GetId();
        }

        using var first = provider.CreateNewContext();
        using var second = provider.CreateNewContext();
        await ((IConfigurationEditContext)first).BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
        await ((IConfigurationEditContext)second).BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);

        var firstConfig = (await first.GetByIdAsync<GameConfiguration>(configId).ConfigureAwait(false))!;
        var secondConfig = (await second.GetByIdAsync<GameConfiguration>(configId).ConfigureAwait(false))!;
        firstConfig.ExperienceRate = 12;
        secondConfig.ExperienceRate = 14;

        await first.SaveChangesAsync().ConfigureAwait(false);

        Assert.ThrowsAsync<PersistenceConflictException>(async () =>
            await second.SaveChangesAsync().ConfigureAwait(false));

        var retryWithoutBeginEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await second.SaveChangesAsync().ConfigureAwait(false));
        Assert.That(retryWithoutBeginEx!.Message, Does.Contain("Begin a new configuration edit"));
    }

    /// <summary>
    /// Concurrent callers hitting <see cref="PostgresGiftItemStore"/> and <see cref="PostgresGmCommandLogStore"/>
    /// on a fresh PostgreSQL database without a pre-created <c>data</c> schema must serialize first-time
    /// <c>EnsureTable</c> DDL and never fail with PostgreSQL <c>23505</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task EnsureTable_ConcurrentCallersOnFreshDatabase_DoNotHit23505Async()
    {
        var dbName = $"hnmo_ddl_{Guid.NewGuid():N}"[..28];
        var dbConn = await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);

        const int workers = 16;
        var giftStore = new PostgresGiftItemStore(dbConn);
        var logStore = new PostgresGmCommandLogStore(dbConn);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var giftTasks = Enumerable.Range(0, workers).Select(i => Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            var serial = Guid.NewGuid();
            var store = i % 2 == 0 ? giftStore : new PostgresGiftItemStore(dbConn);
            store.Upsert(new GiftItemTag(serial, true, true, Guid.NewGuid(), "GiftBox", "host", "concurrent", DateTimeOffset.UtcNow));
            return store.TryGet(serial);
        })).ToArray();

        var logTasks = Enumerable.Range(0, workers).Select(i => Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            var store = i % 2 == 0 ? logStore : new PostgresGmCommandLogStore(dbConn);
            store.Append(new GmCommandLogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, "host", "GM", "/make", "p1", "14 13", "test", "Granted", null));
            return store.ReadPage(0, 50).Total;
        })).ToArray();

        gate.SetResult();
        var giftResults = await Task.WhenAll(giftTasks).ConfigureAwait(false);
        var logResults = await Task.WhenAll(logTasks).ConfigureAwait(false);

        Assert.That(giftResults, Is.All.Not.Null);
        Assert.That(logResults, Is.All.GreaterThanOrEqualTo(1));
        Assert.That(logStore.ReadPage(0, 50).Total, Is.EqualTo(workers));
    }

    private async Task<string> CreateDatabaseAsync(string dbName)
    {
        this._createdDatabases.Add(dbName);
        await using var conn = new NpgsqlConnection(this._baseConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\";", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        return new NpgsqlConnectionStringBuilder(this._baseConn) { Database = dbName, Pooling = false }.ConnectionString;
    }

    private sealed class SingleDbProvider(string connectionString) : IDatabaseConnectionSettingProvider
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
