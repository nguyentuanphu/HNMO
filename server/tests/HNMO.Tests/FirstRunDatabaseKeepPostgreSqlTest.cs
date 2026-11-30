// <copyright file="FirstRunDatabaseKeepPostgreSqlTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// The first start of the packaged folder: the launcher has already created the database empty. The server keeps
/// and fills an empty database (no DROP DATABASE), still drops one with tables, and <c>-reinit</c> still drops.
/// Needs the PostgreSQL of the default ConnectionSettings.xml (localhost:5432, role postgres) and runs only with
/// <c>HNMO_TEST_POSTGRES</c> set. It recreates the database <c>hnmo</c> of that server.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FirstRunDatabaseKeepPostgreSqlTest
{
    private const string Maintenance = "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=postgres;Command Timeout=120;Pooling=false";

    private const string Game = "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;Pooling=false";

    /// <summary>Skips the fixture when no test database is configured.</summary>
    [OneTimeSetUp]
    public void CheckEnvironment()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the first-run database tests.");
        }
    }

    /// <summary>An empty existing database is kept (same oid) and filled by the migrations.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EmptyExistingDatabaseIsKeptAndMigratedAsync()
    {
        await CreateEmptyDatabaseAsync().ConfigureAwait(false);
        var oid = await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.False, "not built yet");
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.False);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false), Is.EqualTo(oid), "no DROP/CREATE");
        Assert.That(await ScalarAsync(Game, "SELECT count(*) FROM \"public\".\"__EFMigrationsHistory\"").ConfigureAwait(false), Is.GreaterThan(0));
        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.False, "it has tables now");
    }

    /// <summary>A database with a stray table (half built) takes the old drop-and-recreate path.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DatabaseWithATableIsDroppedAndRecreatedAsync()
    {
        await CreateEmptyDatabaseAsync().ConfigureAwait(false);
        await ScalarAsync(Game, "CREATE TABLE stray_table (id int); SELECT 1").ConfigureAwait(false);
        var oid = await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.False);
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.True);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false), Is.Not.EqualTo(oid), "dropped and created again");
        Assert.That(await ScalarAsync(Game, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'stray_table'").ConfigureAwait(false), Is.EqualTo(0));
        Assert.That(await ScalarAsync(Game, "SELECT count(*) FROM \"public\".\"__EFMigrationsHistory\"").ConfigureAwait(false), Is.GreaterThan(0));
    }

    /// <summary>A requested re-initialization still drops even an empty database.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReinitStillDropsAnEmptyDatabaseAsync()
    {
        await CreateEmptyDatabaseAsync().ConfigureAwait(false);
        var oid = await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false);
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);

        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.True);
        var drop = await provider.ShouldDropDatabaseForInitializationAsync(reinit: true, assumeExternallyProvisioned: false).ConfigureAwait(false);
        Assert.That(drop, Is.True);

        using (await provider.ReCreateDatabaseAsync(dropExistingDatabase: drop).ConfigureAwait(false))
        {
        }

        Assert.That(await ScalarAsync(Maintenance, "SELECT oid::bigint FROM pg_database WHERE datname = 'hnmo'").ConfigureAwait(false), Is.Not.EqualTo(oid));
    }

    /// <summary>The externally provisioned switch keeps even a database with tables, as before.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExternallyProvisionedNeverDropsAsync()
    {
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        Assert.That(await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: true).ConfigureAwait(false), Is.False);
    }

    private static async Task CreateEmptyDatabaseAsync()
    {
        // A fresh server process has no pooled connections to the old database; the test process has.
        NpgsqlConnection.ClearAllPools();
        await ScalarAsync(Maintenance, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'hnmo' AND pid <> pg_backend_pid()").ConfigureAwait(false);
        await using var connection = new NpgsqlConnection(Maintenance);
        await connection.OpenAsync().ConfigureAwait(false);
        foreach (var sql in new[] { "DROP DATABASE IF EXISTS hnmo", "CREATE DATABASE hnmo" })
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
}
