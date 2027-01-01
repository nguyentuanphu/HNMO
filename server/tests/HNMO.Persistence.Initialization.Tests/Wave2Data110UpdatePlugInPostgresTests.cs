// <copyright file="Wave2Data110UpdatePlugInPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Verifies <see cref="Wave2Data110UpdatePlugIn"/> against a PostgreSQL database across two consecutive runs.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class Wave2Data110UpdatePlugInPostgresTests
{
    private readonly string _dbName = $"r35_{Guid.NewGuid():N}"[..16];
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
    public async Task ApplyUpdateTwice_FirstRunUpdates_SecondRunChangesNothing()
    {
        var dbConn = new NpgsqlConnectionStringBuilder(this._serverConnection) { Database = this._dbName }.ConnectionString;
        using var connScope = ConnectionConfigurator.UseTemporarily(new OneDatabase(dbConn));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var initializer = new DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        var plugIn = new Wave2Data110UpdatePlugIn();
        using (var ctx = provider.CreateNewContext())
        {
            var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            await plugIn.ApplyUpdateAsync(ctx, config).ConfigureAwait(false);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx2 = provider.CreateNewContext())
        {
            var config2 = (await ctx2.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(ctx2.HasChanges, Is.False, "HasChanges must be false immediately after loading GameConfiguration (before second update).");

            await plugIn.ApplyUpdateAsync(ctx2, config2).ConfigureAwait(false);
            if (ctx2 is EntityFrameworkContextBase efCtx)
            {
                var nonTimestampChanges = efCtx.Context.ChangeTracker.Entries()
                    .Where(e => e.State != EntityState.Unchanged)
                    .Where(e => !(e.Metadata.ClrType.Name == nameof(ConfigurationUpdate)
                                  && e.State == EntityState.Modified
                                  && e.Properties.Where(p => p.IsModified).All(p => p.Metadata.Name == nameof(ConfigurationUpdate.InstalledAt))))
                    .Select(e =>
                    {
                        var props = e.Properties
                            .Where(p => e.State == EntityState.Added || e.State == EntityState.Deleted || p.IsModified)
                            .Select(p => $"{p.Metadata.Name}: {p.OriginalValue} -> {p.CurrentValue}");
                        return $"{e.State} {e.Metadata.ClrType.Name} [{string.Join(", ", props)}]";
                    })
                    .ToList();

                Assert.That(
                    nonTimestampChanges,
                    Is.Empty,
                    $"Second run of Wave2Data110UpdatePlugIn must change nothing besides ConfigurationUpdate.InstalledAt.{Environment.NewLine}{string.Join(Environment.NewLine, nonTimestampChanges)}");
            }
            else
            {
                Assert.That(ctx2.HasChanges, Is.False);
            }
        }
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
