// <copyright file="FirstRunDatabaseKeepPostgreSqlTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// The first start of the packaged folder: the launcher has already created the database empty. The server keeps
/// and fills an empty database (no DROP DATABASE), still drops one with tables, and <c>-reinit</c> still drops.
/// Runs only with <c>HNMO_TEST_POSTGRES</c> set to the connection string of a disposable PostgreSQL server whose user may
/// create databases; skipped otherwise. It drops and creates only a database of its own, with a unique name, on that
/// server, and drops it afterwards; it never touches another database or another server.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FirstRunDatabaseKeepPostgreSqlTest
{
    private readonly string _databaseName = "hnmo_firstrun_" + Guid.NewGuid().ToString("N");

    private string _maintenance = null!;

    private string _game = null!;

    private IDisposable? _connectionSettings;

    /// <summary>
    /// Skips the fixture when no test server is given; otherwise points the persistence at this fixture's own database
    /// on the given server.
    /// </summary>
    [OneTimeSetUp]
    public void CheckEnvironment()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the first-run database tests.");
        }

        // Not pooled: a dropped database leaves no pooled connection behind.
        this._maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false, CommandTimeout = 120 }.ConnectionString;
        this._game = new NpgsqlConnectionStringBuilder(connectionString) { Database = this._databaseName, Pooling = false, CommandTimeout = 120 }.ConnectionString;
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(this._game));
    }

    /// <summary>Drops this fixture's database and brings back the previous connection settings.</summary>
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
            await ScalarAsync(this._maintenance, $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{this._databaseName}' AND pid <> pg_backend_pid()").ConfigureAwait(false);
            await ScalarAsync(this._maintenance, $"DROP DATABASE IF EXISTS \"{this._databaseName}\"; SELECT 1").ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>An empty existing database is kept (same oid) and filled by the migrations.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EmptyExistingDatabaseIsKeptAndMigratedAsync()
    {
        await this.CreateEmptyDatabaseAsync().ConfigureAwait(false);
        var oid = await this.OidAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.False, "not built yet");
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.False);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await this.OidAsync().ConfigureAwait(false), Is.EqualTo(oid), "no DROP/CREATE");
        Assert.That(await ScalarAsync(this._game, "SELECT count(*) FROM \"public\".\"__EFMigrationsHistory\"").ConfigureAwait(false), Is.GreaterThan(0));
        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.False, "it has tables now");
    }

    /// <summary>A database with a stray table (half built) takes the old drop-and-recreate path.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DatabaseWithATableIsDroppedAndRecreatedAsync()
    {
        await this.CreateEmptyDatabaseAsync().ConfigureAwait(false);
        await ScalarAsync(this._game, "CREATE TABLE stray_table (id int); SELECT 1").ConfigureAwait(false);
        var oid = await this.OidAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.False);
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.True);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await this.OidAsync().ConfigureAwait(false), Is.Not.EqualTo(oid), "dropped and created again");
        Assert.That(await ScalarAsync(this._game, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'stray_table'").ConfigureAwait(false), Is.EqualTo(0));
        Assert.That(await ScalarAsync(this._game, "SELECT count(*) FROM \"public\".\"__EFMigrationsHistory\"").ConfigureAwait(false), Is.GreaterThan(0));
    }

    /// <summary>A requested re-initialization still drops even an empty database.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReinitStillDropsAnEmptyDatabaseAsync()
    {
        await this.CreateEmptyDatabaseAsync().ConfigureAwait(false);
        var oid = await this.OidAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.True);
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: true, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.True);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await this.OidAsync().ConfigureAwait(false), Is.Not.EqualTo(oid));
    }

    /// <summary>The externally provisioned switch keeps even a database with tables, as before.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExternallyProvisionedNeverDropsAsync()
    {
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        Assert.That(await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: true).ConfigureAwait(false), Is.False);
    }

    private Task<long> OidAsync()
        => ScalarAsync(this._maintenance, $"SELECT oid::bigint FROM pg_database WHERE datname = '{this._databaseName}'");

    // Only this fixture's own database, with its unique name, is dropped and created.
    private async Task CreateEmptyDatabaseAsync()
    {
        // A fresh server process has no pooled connections to the old database; the test process has.
        NpgsqlConnection.ClearAllPools();
        await ScalarAsync(this._maintenance, $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{this._databaseName}' AND pid <> pg_backend_pid()").ConfigureAwait(false);
        await using var connection = new NpgsqlConnection(this._maintenance);
        await connection.OpenAsync().ConfigureAwait(false);
        foreach (var sql in new[] { $"DROP DATABASE IF EXISTS \"{this._databaseName}\"", $"CREATE DATABASE \"{this._databaseName}\"" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        var result = await command.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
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
