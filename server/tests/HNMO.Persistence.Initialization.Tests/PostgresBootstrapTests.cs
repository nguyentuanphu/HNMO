// <copyright file="PostgresBootstrapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Tests for <see cref="PostgresBootstrap"/>: deterministic advisory lock keys, concurrent schema
/// initialization without catalog 23505 errors, and idempotent migration/seed runs.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class PostgresBootstrapTests
{
    /// <summary>Verifies <see cref="PostgresBootstrap.ComputeAdvisoryLockKey"/> is deterministic across equivalent connection strings.</summary>
    [Test]
    public void AdvisoryLockKeyIsDeterministicPerTargetDatabase()
    {
        var k1 = PostgresBootstrap.ComputeAdvisoryLockKey("Host=localhost;Port=55432;Database=hnmo;Username=postgres;Password=admin");
        var k2 = PostgresBootstrap.ComputeAdvisoryLockKey("Host=LOCALHOST;Port=55432;Database=HNMO;Username=other;Password=secret");
        var k3 = PostgresBootstrap.ComputeAdvisoryLockKey("Host=localhost;Port=55432;Database=hnmo_s9;Username=postgres;Password=admin");

        Assert.That(k1, Is.EqualTo(k2));
        Assert.That(k1, Is.Not.EqualTo(k3));
    }

    /// <summary>
    /// Verifies concurrent callers (simulating WorldBosses, ChatLog, PlayerState, and S6.3+S9+Arena)
    /// serialize cleanly under <c>pg_advisory_lock</c> with zero catalog 23505 errors.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentBootstrapCallersDoNotHitCatalog23505Async()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        var connString = PersistenceContextProvider.ResolveConnectionString()!;
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        PostgresBootstrap.ResetCacheForTests();
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            PostgresBootstrap.ResetCacheForTests();
            await PostgresBootstrap.EnsureSharedSchemaAsync(connString).ConfigureAwait(false);
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(connString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'hnmo' AND table_name IN ('player_feature_state', 'archived_feature_state', 'chat_log');";
        var count = Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
        Assert.That(count, Is.EqualTo(3));
    }
}
