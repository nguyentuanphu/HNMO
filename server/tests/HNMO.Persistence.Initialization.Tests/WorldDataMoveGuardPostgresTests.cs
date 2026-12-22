// <copyright file="WorldDataMoveGuardPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Tests on a real PostgreSQL (<c>HNMO_TEST_POSTGRES=1</c>) how <see cref="WorldDataMoveGuard"/> reads the record of a newer version.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class WorldDataMoveGuardPostgresTests
{
    private const string DatabaseName = "hnmo_moveguard_test";

    private string _adminConnection = string.Empty;
    private string _connection = string.Empty;

    /// <summary>Creates an empty database of its own.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs PostgreSQL; set HNMO_TEST_POSTGRES=1.");
        }

        if (!ConnectionConfigurator.IsInitialized)
        {
            await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(default).ConfigureAwait(false);
        }

        var builder = new NpgsqlConnectionStringBuilder(PersistenceContextProvider.ResolveConnectionString()) { Pooling = false, Database = "postgres" };
        this._adminConnection = builder.ConnectionString;
        builder.Database = DatabaseName;
        this._connection = builder.ConnectionString;
        await ExecuteAsync(this._adminConnection, $"DROP DATABASE IF EXISTS {DatabaseName} WITH (FORCE)").ConfigureAwait(false);
        await ExecuteAsync(this._adminConnection, $"CREATE DATABASE {DatabaseName}").ConfigureAwait(false);
    }

    /// <summary>Removes the database.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        if (this._adminConnection.Length > 0)
        {
            await ExecuteAsync(this._adminConnection, $"DROP DATABASE IF EXISTS {DatabaseName} WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>A new computer, an empty database and a database of this version have no record.</summary>
    [Test]
    public async Task WithoutTheRecordItIsNotMovedAsync()
    {
        var missing = new NpgsqlConnectionStringBuilder(this._connection) { Database = DatabaseName + "_missing" }.ConnectionString;
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(missing).ConfigureAwait(false), Is.False);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._connection).ConfigureAwait(false), Is.False);

        await ExecuteAsync(this._connection, "CREATE SCHEMA hnmo").ConfigureAwait(false);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._connection).ConfigureAwait(false), Is.False);
    }

    /// <summary>Only a completed move counts, for the programs of all seasons.</summary>
    /// <param name="status">The status of the record.</param>
    /// <param name="moved">Whether the data counts as moved.</param>
    [TestCase("completed", true)]
    [TestCase("rolled_back", false)]
    [TestCase("in_progress", false)]
    [TestCase("copy_committed", false)]
    [TestCase("failed", false)]
    public async Task OnlyACompletedMoveCountsAsync(string status, bool moved)
    {
        await ExecuteAsync(this._connection, "CREATE SCHEMA hnmo; CREATE TABLE hnmo.hnmo_split_migration (migration_id text PRIMARY KEY, status text NOT NULL)").ConfigureAwait(false);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._connection).ConfigureAwait(false), Is.False);
        await ExecuteAsync(this._connection, $"INSERT INTO hnmo.hnmo_split_migration VALUES ('hnmo->hnmo_s6:v1', '{status}')").ConfigureAwait(false);

        foreach (var suffix in new[] { string.Empty, "_s9", "_arena", "_classic" })
        {
            var ofSeason = new NpgsqlConnectionStringBuilder(this._connection) { Database = DatabaseName + suffix }.ConnectionString;
            Assert.That(await WorldDataMoveGuard.IsMovedAsync(ofSeason).ConfigureAwait(false), Is.EqualTo(moved), suffix);
        }
    }

    /// <summary>A record this version can't read isn't taken for "not moved".</summary>
    [Test]
    public async Task AnUnreadableRecordIsAFailureAsync()
    {
        await ExecuteAsync(this._connection, "CREATE SCHEMA hnmo; CREATE TABLE hnmo.hnmo_split_migration (migration_id text PRIMARY KEY)").ConfigureAwait(false);
        Assert.ThrowsAsync<DatabaseCheckFailedException>(() => WorldDataMoveGuard.IsMovedAsync(this._connection));
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
