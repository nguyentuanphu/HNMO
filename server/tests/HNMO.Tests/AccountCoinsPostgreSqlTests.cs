// <copyright file="AccountCoinsPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// Real PostgreSQL concurrency and <c>bigint</c> bounds tests for <see cref="PlayerContext.TryAdjustAccountCoinsAsync"/>.
/// Set <c>HNMO_TEST_POSTGRES</c> to a disposable PostgreSQL server connection string whose user may create databases.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class AccountCoinsPostgreSqlTests
{
    private const int DatabasePoolSize = 50;

    private readonly string _databaseName = "hnmo_coins_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates an isolated PostgreSQL database and applies migrations.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL account coin concurrency tests.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;Maximum Pool Size={DatabasePoolSize};";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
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

    /// <summary>Drops the disposable database and restores previous connection settings.</summary>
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
    /// Verifies concurrent relative debits and credits against real PostgreSQL never lose updates,
    /// never go negative, and enforce strict <c>0..int.MaxValue</c> <c>bigint</c> bounds.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TryAdjustAccountCoinsAsyncIsAtomicAndBoundedOnPostgreSqlAsync()
    {
        Guid accountId;
        using (var setup = this._contextProvider.CreateNewPlayerContext(this._configuration))
        {
            var account = setup.CreateNew<Account>();
            account.LoginName = "pgcoin_" + Guid.NewGuid().ToString("N")[..8];
            account.WCoinC = 100;
            account.WCoinP = int.MaxValue - 5;
            account.GoblinPoints = 0;
            Assert.That(await setup.SaveChangesAsync().ConfigureAwait(false), Is.True);
            accountId = account.GetId();
        }

        // Underflow on WCoinC and overflow on WCoinP must leave all three columns untouched.
        using (var checkBounds = this._contextProvider.CreateNewPlayerContext(this._configuration))
        {
            Assert.That(await checkBounds.TryAdjustAccountCoinsAsync(accountId, -101, 0, 5).ConfigureAwait(false), Is.Null);
            Assert.That(await checkBounds.TryAdjustAccountCoinsAsync(accountId, 1, 6, 5).ConfigureAwait(false), Is.Null);
            Assert.That(
                await checkBounds.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false),
                Is.EqualTo(new CoinBalances(100, int.MaxValue - 5, 0)));
            Assert.That(
                await checkBounds.TryAdjustAccountCoinsAsync(accountId, 0, 5, 0).ConfigureAwait(false),
                Is.EqualTo(new CoinBalances(100, int.MaxValue, 0)));
        }

        // Concurrent debits and credits from separate PlayerContext connections.
        const int debitCount = 40;
        const int creditCount = 20;
        var debitTasks = Enumerable.Range(0, debitCount).Select(_ => Task.Run(async () =>
        {
            using var ctx = this._contextProvider.CreateNewPlayerContext(this._configuration);
            return await ctx.TryAdjustAccountCoinsAsync(accountId, deltaC: -5, deltaP: 0, deltaG: 0).ConfigureAwait(false);
        }));
        var creditTasks = Enumerable.Range(0, creditCount).Select(_ => Task.Run(async () =>
        {
            using var ctx = this._contextProvider.CreateNewPlayerContext(this._configuration);
            return await ctx.TryAdjustAccountCoinsAsync(accountId, deltaC: 3, deltaP: 0, deltaG: 2).ConfigureAwait(false);
        }));

        var results = await Task.WhenAll(debitTasks.Concat(creditTasks)).ConfigureAwait(false);
        var acceptedDebits = results.Take(debitCount).Count(r => r.HasValue);
        Assert.That(results.Skip(debitCount).All(r => r.HasValue), Is.True);

        using var verify = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var finalBalances = await verify.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false);
        Assert.That(finalBalances, Is.EqualTo(new CoinBalances(100 + (creditCount * 3) - (acceptedDebits * 5), int.MaxValue, creditCount * 2)));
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
