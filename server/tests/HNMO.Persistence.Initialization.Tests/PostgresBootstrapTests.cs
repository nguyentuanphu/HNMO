// <copyright file="PostgresBootstrapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Linq;
using System.Threading;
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

    /// <summary>
    /// A missing target database (3D000, for example <c>hnmo_s9</c> on a fresh install) is created through the
    /// maintenance database and the open is tried once more.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MissingDatabaseIsCreatedAndOpenedAgainAsync()
    {
        const string connString = "Host=localhost;Port=55432;Database=hnmo_s9;Username=postgres;Password=admin";
        var opens = 0;
        var created = new System.Collections.Generic.List<string>();
        await using var conn = await PostgresBootstrap.OpenCreatingDatabaseAsync(
            connString,
            (_, _) => ++opens == 1 ? throw MissingDatabase() : Task.CompletedTask,
            (cs, _) =>
            {
                created.Add(cs);
                return Task.CompletedTask;
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(opens, Is.EqualTo(2));
        Assert.That(created, Is.EqualTo(new[] { connString }));
        Assert.That(conn.ConnectionString, Does.Contain("hnmo_s9"));
    }

    /// <summary>An existing database is opened without creating anything.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExistingDatabaseIsOpenedWithoutCreatingAsync()
    {
        var created = 0;
        await using var conn = await PostgresBootstrap.OpenCreatingDatabaseAsync(
            "Host=localhost;Database=hnmo",
            (_, _) => Task.CompletedTask,
            (_, _) =>
            {
                created++;
                return Task.CompletedTask;
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(created, Is.Zero);
    }

    /// <summary>Other open errors (a wrong password) are not mistaken for a missing database.</summary>
    [Test]
    public void OtherOpenErrorsAreThrownWithoutCreating()
    {
        var created = 0;
        var ex = Assert.ThrowsAsync<PostgresException>(() => PostgresBootstrap.OpenCreatingDatabaseAsync(
            "Host=localhost;Database=hnmo_s9",
            (_, _) => throw new PostgresException("password authentication failed", "FATAL", "FATAL", PostgresErrorCodes.InvalidPassword),
            (_, _) =>
            {
                created++;
                return Task.CompletedTask;
            },
            CancellationToken.None));

        Assert.That(ex!.SqlState, Is.EqualTo(PostgresErrorCodes.InvalidPassword));
        Assert.That(created, Is.Zero);
    }

    /// <summary>The database is created and the open tried again only once; a second 3D000 is thrown.</summary>
    [Test]
    public void MissingDatabaseIsRetriedOnlyOnce()
    {
        var opens = 0;
        var created = 0;
        var ex = Assert.ThrowsAsync<PostgresException>(() => PostgresBootstrap.OpenCreatingDatabaseAsync(
            "Host=localhost;Database=hnmo_s9",
            (_, _) =>
            {
                opens++;
                throw MissingDatabase();
            },
            (_, _) =>
            {
                created++;
                return Task.CompletedTask;
            },
            CancellationToken.None));

        Assert.That(ex!.SqlState, Is.EqualTo(PostgresErrorCodes.InvalidCatalogName));
        Assert.That(opens, Is.EqualTo(2));
        Assert.That(created, Is.EqualTo(1));
    }

    /// <summary>The database is created through <c>postgres</c> with the same server and credentials, its name quoted as an identifier.</summary>
    [Test]
    public void CreateDatabaseCommandUsesTheMaintenanceDatabaseAndQuotesTheName()
    {
        var (maintenance, sql) = PostgresBootstrap.BuildCreateDatabaseCommand("Host=127.0.0.1;Port=55482;Database=hnmo_s9;Username=postgres;Password=admin");
        var builder = new NpgsqlConnectionStringBuilder(maintenance);
        Assert.That(builder.Database, Is.EqualTo("postgres"));
        Assert.That(builder.Host, Is.EqualTo("127.0.0.1"));
        Assert.That(builder.Port, Is.EqualTo(55482));
        Assert.That(builder.Username, Is.EqualTo("postgres"));
        Assert.That(builder.Password, Is.EqualTo("admin"));
        Assert.That(sql, Is.EqualTo("CREATE DATABASE \"hnmo_s9\";"));

        var (_, odd) = PostgresBootstrap.BuildCreateDatabaseCommand(
            new NpgsqlConnectionStringBuilder { Host = "localhost", Database = "a\"b; DROP DATABASE x;--" }.ConnectionString);
        Assert.That(odd, Is.EqualTo("CREATE DATABASE \"a\"\"b; DROP DATABASE x;--\";"));
    }

    /// <summary>The maintenance database itself, or no database at all, is never "created".</summary>
    [Test]
    public void CreateDatabaseCommandRefusesTheMaintenanceDatabase()
    {
        Assert.Throws<InvalidOperationException>(() => PostgresBootstrap.BuildCreateDatabaseCommand("Host=localhost;Database=postgres"));
        Assert.Throws<ArgumentException>(() => PostgresBootstrap.BuildCreateDatabaseCommand("Host=localhost"));
    }

    /// <summary>A database which another process created meanwhile (42P04, or 23505 when two creates race) counts as created.</summary>
    [Test]
    public void ARacingCreateCountsAsSuccess()
    {
        Assert.That(PostgresBootstrap.IsDatabaseCreatedElsewhere(PostgresErrorCodes.DuplicateDatabase), Is.True);
        Assert.That(PostgresBootstrap.IsDatabaseCreatedElsewhere(PostgresErrorCodes.UniqueViolation), Is.True);
        Assert.That(PostgresBootstrap.IsDatabaseCreatedElsewhere(PostgresErrorCodes.InsufficientPrivilege), Is.False);
        Assert.That(PostgresBootstrap.IsDatabaseCreatedElsewhere(null), Is.False);
    }

    /// <summary>Against a real PostgreSQL: the bootstrap lock creates a missing database, and a second run finds it.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BootstrapLockCreatesAMissingDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        if (!ConnectionConfigurator.IsInitialized)
        {
            ConnectionConfigurator.Initialize(new ConfigFileDatabaseConnectionStringProvider());
        }

        var builder = new NpgsqlConnectionStringBuilder(PersistenceContextProvider.ResolveConnectionString()!)
        {
            Database = "hnmo_bootstrap_test_" + Guid.NewGuid().ToString("N")[..8],
        };
        try
        {
            for (var run = 0; run < 2; run++)
            {
                var ran = false;
                await PostgresBootstrap.WithDatabaseBootstrapLockAsync(builder.ConnectionString, _ =>
                {
                    ran = true;
                    return Task.CompletedTask;
                }).ConfigureAwait(false);
                Assert.That(ran, Is.True);
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            var (maintenance, _) = PostgresBootstrap.BuildCreateDatabaseCommand(builder.ConnectionString);
            await using var conn = new NpgsqlConnection(maintenance);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var drop = conn.CreateCommand();
            drop.CommandText = $"DROP DATABASE IF EXISTS \"{builder.Database}\";";
            await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies DatabaseSnapshotService's maintenance-DB lock and PostgresBootstrap's lock share the exact same
    /// PostgreSQL database OID scope and therefore mutually exclude each other.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SnapshotLockAndBootstrapLockMutuallyExcludeOnSameDatabaseScopeAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        if (!ConnectionConfigurator.IsInitialized)
        {
            ConnectionConfigurator.Initialize(new ConfigFileDatabaseConnectionStringProvider());
        }

        var targetCs = PersistenceContextProvider.ResolveConnectionString()!;
        var maintenanceCs = DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(targetCs);
        var snapshotLockHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSnapshotLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bootstrapEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var snapshotTask = DatabaseMigrationLockKey.WithLockAsync(
            targetCs,
            DatabaseMigrationLockKey.MigrationPurpose,
            async _ =>
            {
                snapshotLockHeld.SetResult();
                await releaseSnapshotLock.Task.ConfigureAwait(false);
            },
            CancellationToken.None,
            lockConnectionString: maintenanceCs);

        await snapshotLockHeld.Task.ConfigureAwait(false);
        var bootstrapTask = PostgresBootstrap.WithDatabaseBootstrapLockAsync(
            targetCs,
            _ =>
            {
                bootstrapEntered.SetResult();
                return Task.CompletedTask;
            },
            CancellationToken.None);

        var enteredWhileHeld = await Task.WhenAny(bootstrapEntered.Task, Task.Delay(300)).ConfigureAwait(false) == bootstrapEntered.Task;
        releaseSnapshotLock.SetResult();
        await Task.WhenAll(snapshotTask, bootstrapTask).ConfigureAwait(false);

        Assert.That(enteredWhileHeld, Is.False, "bootstrap lock must block until snapshot maintenance-DB lock is released");
        Assert.That(bootstrapEntered.Task.IsCompletedSuccessfully, Is.True);
    }

    /// <summary>
    /// Verifies that <see cref="PostgresBootstrap.GetSnapshotPrefix"/> produces distinct, deterministic prefixes
    /// for 20+ character database names sharing the same leading prefix, keeps temporary database names within
    /// PostgreSQL's 63-byte identifier limit, and prevents <c>_old_</c>/<c>_rst_</c> cross-matching.
    /// </summary>
    [Test]
    public void SnapshotPrefix_LongSharedPrefixNames_AreDistinctAndWithinPgLimit()
    {
        const string baseDb = "very_long_host_database_name";
        const string s9Db = "very_long_host_database_name_s9";
        const string arenaDb = "very_long_host_database_name_arena";
        const string classicDb = "very_long_host_database_name_classic";

        var prefixes = new[]
        {
            PostgresBootstrap.GetSnapshotPrefix(baseDb),
            PostgresBootstrap.GetSnapshotPrefix(s9Db),
            PostgresBootstrap.GetSnapshotPrefix(arenaDb),
            PostgresBootstrap.GetSnapshotPrefix(classicDb),
        };

        Assert.That(prefixes.Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(4));
        Assert.That(PostgresBootstrap.GetSnapshotPrefix(baseDb), Is.EqualTo(prefixes[0]));

        var hex32 = new string('a', 32);
        foreach (var prefix in prefixes)
        {
            Assert.That(System.Text.Encoding.UTF8.GetByteCount($"{prefix}_old_{hex32}"), Is.LessThanOrEqualTo(63));
            Assert.That(System.Text.Encoding.UTF8.GetByteCount($"{prefix}_rst_{hex32}"), Is.LessThanOrEqualTo(63));
        }

        var baseOld = $"{prefixes[0]}_old_{hex32}";
        var s9Old = $"{prefixes[1]}_old_{hex32}";
        var baseRst = $"{prefixes[0]}_rst_{hex32}";
        var s9Rst = $"{prefixes[1]}_rst_{hex32}";

        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(baseOld, baseDb), Is.True);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(baseOld, s9Db), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(s9Old, baseDb), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(s9Old, s9Db), Is.True);

        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(baseRst, baseDb), Is.True);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(baseRst, s9Db), Is.False);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(s9Rst, baseDb), Is.False);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(s9Rst, s9Db), Is.True);

        // Legacy 20-char / unhashed prefix copies must not match any target so they are never restored or deleted.
        var legacyBaseOld = $"very_long_host_datab_old_{hex32}";
        var legacyBaseRst = $"very_long_host_datab_rst_{hex32}";
        var legacyShortOld = $"hnmo_s9_old_{hex32}";
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(legacyBaseOld, baseDb), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(legacyBaseOld, s9Db), Is.False);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(legacyBaseRst, baseDb), Is.False);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(legacyBaseRst, s9Db), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(legacyShortOld, "hnmo_s9"), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget(legacyShortOld, "hnmo"), Is.False);
    }

    /// <summary>Transient XX000 catalog update errors are retried and succeed without falling back.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ApplyHostGrantsConcurrentCatalogRetry_RetriesXX000AndSucceedsAsync()
    {
        var attempts = 0;
        var delays = new List<int>();
        var result = await PostgresSeasonLogins.ExecuteWithConcurrentCatalogRetryAsync(
            () =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new PostgresException("tuple concurrently updated", "ERROR", "ERROR", PostgresErrorCodes.InternalError);
                }

                return Task.FromResult("granted");
            },
            logger: null,
            CancellationToken.None,
            maxAttempts: 5,
            delayProvider: attempt =>
            {
                delays.Add(attempt);
                return TimeSpan.Zero;
            }).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo("granted"));
        Assert.That(attempts, Is.EqualTo(3));
        Assert.That(delays, Is.EqualTo(new[] { 1, 2 }));
    }

    /// <summary>Non-XX000 errors fail immediately, and persistent XX000 stops after maxAttempts.</summary>
    [Test]
    public void ApplyHostGrantsConcurrentCatalogRetry_DoesNotRetryNonXX000OrExceedMaxAttempts()
    {
        var nonTransientAttempts = 0;
        var nonTransientEx = Assert.ThrowsAsync<PostgresException>(() => PostgresSeasonLogins.ExecuteWithConcurrentCatalogRetryAsync<int>(
            () =>
            {
                nonTransientAttempts++;
                throw new PostgresException("permission denied", "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege);
            },
            logger: null,
            CancellationToken.None,
            maxAttempts: 5,
            delayProvider: _ => TimeSpan.Zero));
        Assert.That(nonTransientEx!.SqlState, Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));
        Assert.That(nonTransientAttempts, Is.EqualTo(1));

        var exhaustedAttempts = 0;
        var exhaustedEx = Assert.ThrowsAsync<PostgresException>(() => PostgresSeasonLogins.ExecuteWithConcurrentCatalogRetryAsync<int>(
            () =>
            {
                exhaustedAttempts++;
                throw new PostgresException("tuple concurrently updated", "ERROR", "ERROR", PostgresErrorCodes.InternalError);
            },
            logger: null,
            CancellationToken.None,
            maxAttempts: 3,
            delayProvider: _ => TimeSpan.Zero));
        Assert.That(exhaustedEx!.SqlState, Is.EqualTo(PostgresErrorCodes.InternalError));
        Assert.That(exhaustedAttempts, Is.EqualTo(3));
    }

    private static PostgresException MissingDatabase()
        => new("database \"hnmo_s9\" does not exist", "FATAL", "FATAL", PostgresErrorCodes.InvalidCatalogName);
}
