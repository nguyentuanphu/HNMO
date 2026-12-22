// <copyright file="DatabaseSnapshotSwapRecoveryPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// PostgreSQL tests which stop a snapshot restore at every point of the database swap, and check that the next start of
/// the server puts the data back on its own, for the databases of Season 6.3, Season 9, the Arena and Classic 0.97d.
/// </summary>
/// <remarks>
/// A crash is simulated with the real restore: it's held at a step and never continued, and all its database sessions are
/// closed by the server, like for a process which is gone. So none of its error handling runs.
/// </remarks>
[TestFixture]
[NonParallelizable]
public sealed class DatabaseSnapshotSwapRecoveryPostgresTests
{
    private const string LiveMarker = "live";
    private const string SnapshotMarker = "snapshot";

    private static readonly string[] AllRealms = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

    private readonly System.Collections.Generic.List<string> _baseNames = [];
    private readonly CapturingLogger _logger = new();
    private string? _previousKeyOverride;
    private string _baseConnectionString = string.Empty;
    private string _templateDatabase = string.Empty;
    private byte[] _snapshot = [];

    /// <summary>The steps of the swap at which the tests stop it (names of the internal <c>SnapshotSwapStep</c>).</summary>
    public enum CrashPoint
    {
        /// <summary>Connections to the live database are refused, nothing is renamed.</summary>
        LiveConnectionsDisabled,

        /// <summary>Between the two renames.</summary>
        LiveRenamed,

        /// <summary>After the swap, before the cleanup.</summary>
        RestoredPromoted,
    }

    /// <summary>Creates a migrated template database and its snapshot, so that each test starts from a quick copy.</summary>
    /// <returns>The async task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn) || baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run the snapshot swap recovery tests.");
        }

        // Snapshots are encrypted; the key of this computer must not be used or created by a test.
        this._previousKeyOverride = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes));

        this._baseConnectionString = baseConn;
        this._templateDatabase = $"tpl_{Guid.NewGuid():N}"[..12];
        await this.ExecuteAsync($"CREATE DATABASE \"{this._templateDatabase}\"").ConfigureAwait(false);
        var connectionString = this.ConnectionStringFor(this._templateDatabase);
        await using (var entityContext = new EntityDataContext { ConnectionStringOverride = connectionString })
        {
            await entityContext.Database.MigrateAsync().ConfigureAwait(false);
        }

        await using (var adminContext = new AdminPanelContext { ConnectionStringOverride = connectionString })
        {
            await adminContext.Database.MigrateAsync().ConfigureAwait(false);
        }

        await ExecuteOnAsync(connectionString, DatabaseSnapshotService.RuntimeSchemaSql).ConfigureAwait(false);
        await SetMarkerAsync(connectionString, SnapshotMarker).ConfigureAwait(false);
        using var stream = new MemoryStream();
        await new DatabaseSnapshotService(connectionString).CreateSnapshotAsync(stream).ConfigureAwait(false);
        this._snapshot = stream.ToArray();

        await SetMarkerAsync(connectionString, LiveMarker).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
    }

    /// <summary>Drops the template database and restores the backup key.</summary>
    /// <returns>The async task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        if (this._templateDatabase.Length > 0)
        {
            BackupCrypto.EnvKeyOverrideForTests = this._previousKeyOverride;
            await this.DropDatabasesAsync(this._templateDatabase).ConfigureAwait(false);
        }
    }

    /// <summary>Clears the notices of earlier tests.</summary>
    [SetUp]
    public void SetUp()
    {
        PostgresBootstrap.ResetCacheForTests();
        this._logger.Entries.Clear();
    }

    /// <summary>Drops the databases of the test and all their copies.</summary>
    /// <returns>The async task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        PostgresBootstrap.ResetCacheForTests();
        foreach (var baseName in this._baseNames)
        {
            await this.DropDatabasesAsync(baseName).ConfigureAwait(false);
        }

        this._baseNames.Clear();
    }

    /// <summary>A crash at each step of the swap is recovered by the next start of the server, for every realm.</summary>
    /// <param name="realm">The realm whose database is restored.</param>
    /// <param name="crashAt">The last step which was done before the crash.</param>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task CrashDuringSwap_IsRecoveredAtNextStartAsync(
        [ValueSource(nameof(AllRealms))] string realm,
        [Values] CrashPoint crashAt)
    {
        var databases = await this.CreateRealmDatabasesAsync().ConfigureAwait(false);
        var database = databases[realm];
        await this.CrashRestoreAsync(database, crashAt).ConfigureAwait(false);

        // The state which the crash left behind.
        bool? expectedAccess = crashAt switch
        {
            CrashPoint.LiveConnectionsDisabled => false,
            CrashPoint.LiveRenamed => null,
            _ => true,
        };
        Assert.That(await this.GetAllowConnectionsAsync(database).ConfigureAwait(false), Is.EqualTo(expectedAccess));

        await this.StartServerAsync(database).ConfigureAwait(false);

        var expected = crashAt == CrashPoint.RestoredPromoted ? SnapshotMarker : LiveMarker;
        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty, "No copies are left behind.");
        Assert.That(DatabaseRecoveryHealth.CurrentCrashRecoveries.Any(n => n.TargetDatabase == database), Is.EqualTo(crashAt == CrashPoint.LiveRenamed));

        foreach (var other in databases.Values.Where(name => name != database))
        {
            Assert.That(await this.GetMarkerAsync(other).ConfigureAwait(false), Is.EqualTo(LiveMarker), $"{other} must not be affected.");
        }
    }

    /// <summary>
    /// The launcher creates a missing database empty before it starts the server. The data of the interrupted swap still comes back,
    /// also when the program of another realm, which only wants to use the shared database, starts first.
    /// </summary>
    /// <param name="realm">The realm whose database is restored.</param>
    /// <param name="throughBootstrapLock">Whether the first access is the bootstrap of the shared schema instead of the startup check.</param>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task CrashBetweenRenames_WhenLauncherCreatedEmptyDatabase_RestoresTheDataAsync(
        [ValueSource(nameof(AllRealms))] string realm,
        [Values] bool throughBootstrapLock)
    {
        var database = await this.CreateRealmDatabaseAsync(realm).ConfigureAwait(false);
        await this.CrashRestoreAsync(database, CrashPoint.LiveRenamed).ConfigureAwait(false);
        await this.ExecuteAsync($"CREATE DATABASE \"{database}\"").ConfigureAwait(false);

        // The cleanup alone must not take the empty database for the restored one.
        await PostgresBootstrap.CleanupStaleSnapshotDatabasesAsync(this._baseConnectionString, database, this._logger).ConfigureAwait(false);
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Has.Count.EqualTo(2));

        if (throughBootstrapLock)
        {
            await PostgresBootstrap.WithDatabaseBootstrapLockAsync(this.ConnectionStringFor(database), _ => Task.CompletedTask, this._logger).ConfigureAwait(false);
        }
        else
        {
            await this.StartServerAsync(database).ConfigureAwait(false);
        }

        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(LiveMarker));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A crash while the staging database is filled only leaves that copy behind, which the next start removes.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task CrashBeforeSwap_LeavesLiveUntouchedAndRemovesStagingAsync()
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        var (staging, _) = PostgresBootstrap.CreateSnapshotCopyNames(database);
        await this.ExecuteAsync($"CREATE DATABASE \"{staging}\"").ConfigureAwait(false);

        await this.StartServerAsync(database).ConfigureAwait(false);

        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(LiveMarker));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>When a step of the swap fails without a crash, the live database is put back right away.</summary>
    /// <param name="failAt">The step after which the swap fails.</param>
    /// <returns>The async test task.</returns>
    [TestCase(CrashPoint.LiveConnectionsDisabled)]
    [TestCase(CrashPoint.LiveRenamed)]
    public async Task FailureDuringSwap_PutsLiveDatabaseBackAsync(CrashPoint failAt)
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        var service = new DatabaseSnapshotService(
            this.ConnectionStringFor(database),
            this._logger,
            onSwapStepAsync: step => step.ToString() == failAt.ToString() ? throw new IOException("simulated failure") : Task.CompletedTask);

        using var stream = new MemoryStream(this._snapshot);
        Assert.ThrowsAsync<IOException>(() => service.RestoreSnapshotAsync(stream));

        Assert.That(await this.GetAllowConnectionsAsync(database).ConfigureAwait(false), Is.True);
        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(LiveMarker));

        // The live database is usable again at once. The staging copy may only go when it's no longer needed to find the data.
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The recovery of another process waits for a running swap instead of taking it for an interrupted one.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task RunningSwap_IsNotTakenForAnInterruptedOneAsync()
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new DatabaseSnapshotService(
            this.ConnectionStringFor(database),
            this._logger,
            onSwapStepAsync: async step =>
            {
                if (step == DatabaseSnapshotService.SnapshotSwapStep.LiveRenamed)
                {
                    reached.SetResult();
                    await proceed.Task.ConfigureAwait(false);
                }
            });

        using var stream = new MemoryStream(this._snapshot);
        var restore = service.RestoreSnapshotAsync(stream);
        await Task.WhenAny(reached.Task, restore).ConfigureAwait(false);
        var recovery = PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(this.ConnectionStringFor(database), this._logger);
        var recoveredTooEarly = await Task.WhenAny(recovery, Task.Delay(500)).ConfigureAwait(false) == recovery;
        proceed.SetResult();
        await restore.ConfigureAwait(false);

        Assert.That(recoveredTooEarly, Is.False);
        Assert.That(await recovery.ConfigureAwait(false), Is.False);
        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(SnapshotMarker));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>When a database with other data took the name of the live one, both copies are kept: nobody can tell which data is wanted.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task UnfinishedSwapNextToPopulatedLiveDatabase_KeepsBothCopiesAsync()
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        await this.CrashRestoreAsync(database, CrashPoint.LiveRenamed).ConfigureAwait(false);
        await this.ExecuteAsync($"CREATE DATABASE \"{database}\" TEMPLATE \"{this._templateDatabase}\"").ConfigureAwait(false);
        await SetMarkerAsync(this.ConnectionStringFor(database), "somebody else").ConfigureAwait(false);
        var copies = await this.GetCopiesAsync(database).ConfigureAwait(false);

        await this.StartServerAsync(database).ConfigureAwait(false);

        Assert.That(copies, Has.Count.EqualTo(2));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.EquivalentTo(copies));
        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo("somebody else"));
        Assert.That(this._logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("unfinished restore", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>Without the staging copy it's not certain which old copy is right: the newest is used, and the others are never dropped.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task SeveralOldCopiesWithoutLiveDatabase_UsesNewestAndKeepsTheOthersAsync()
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        var (_, older) = PostgresBootstrap.CreateSnapshotCopyNames(database);
        var (_, newer) = PostgresBootstrap.CreateSnapshotCopyNames(database);
        await this.ExecuteAsync($"ALTER DATABASE \"{database}\" RENAME TO \"{older}\"").ConfigureAwait(false);
        await this.ExecuteAsync($"CREATE DATABASE \"{newer}\" TEMPLATE \"{this._templateDatabase}\"").ConfigureAwait(false);
        await SetMarkerAsync(this.ConnectionStringFor(newer), "newest").ConfigureAwait(false);

        for (var start = 0; start < 2; start++)
        {
            await this.StartServerAsync(database).ConfigureAwait(false);
            Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo("newest"));
            Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.EqualTo(new[] { older }));
        }
    }

    /// <summary>When the live database was deleted on purpose (re-initialization), a leftover copy doesn't come back in its place.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task DeliberateReinitialization_DoesNotBringBackALeftoverCopyAsync()
    {
        var database = await this.CreateRealmDatabaseAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        var (_, leftover) = PostgresBootstrap.CreateSnapshotCopyNames(database);
        await this.ExecuteAsync($"ALTER DATABASE \"{database}\" RENAME TO \"{leftover}\"").ConfigureAwait(false);

        long? tables = null;
        await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
            this.ConnectionStringFor(database),
            async conn =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema')";
                tables = (long?)await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            },
            this._logger,
            recoverInterruptedSwap: false).ConfigureAwait(false);

        Assert.That(tables, Is.Zero);
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.EqualTo(new[] { leftover }), "The copy is kept while the new database is empty.");
    }

    /// <summary>A snapshot whose data doesn't match its checksums is refused before any database is created or changed.</summary>
    /// <param name="realm">The realm whose database is restored.</param>
    /// <returns>The async test task.</returns>
    [TestCaseSource(nameof(AllRealms))]
    public async Task ChecksumMismatch_IsRefusedBeforeAnythingIsTouchedAsync(string realm)
    {
        var database = await this.CreateRealmDatabaseAsync(realm).ConfigureAwait(false);
        var steps = 0;
        var service = new DatabaseSnapshotService(
            this.ConnectionStringFor(database),
            this._logger,
            onSwapStepAsync: _ =>
            {
                steps++;
                return Task.CompletedTask;
            });
        using var damaged = new MemoryStream();
        await service.CreateSnapshotAsync(damaged, encryptionKey: null, allowUnencrypted: true).ConfigureAwait(false);
        using (var archive = new ZipArchive(damaged, ZipArchiveMode.Update, leaveOpen: true))
        {
            const string EntryName = "hnmo.player_feature_state.bin";
            archive.GetEntry(EntryName)!.Delete();
            await using var entry = archive.CreateEntry(EntryName).Open();
            await entry.WriteAsync("changed"u8.ToArray()).ConfigureAwait(false);
        }

        damaged.Position = 0;
        Assert.That(await service.GetRestoreBlockingReasonAsync(damaged).ConfigureAwait(false), Does.Contain("SHA-256 mismatch"));
        damaged.Position = 0;
        var exception = Assert.ThrowsAsync<InvalidDataException>(() => service.RestoreSnapshotAsync(damaged));

        Assert.That(exception!.Message, Does.Contain("SHA-256 mismatch"));
        Assert.That(steps, Is.Zero);
        Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(LiveMarker));
        Assert.That(await this.GetCopiesAsync(database).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Realms of a long database name only differ at its end. A crash in one of them must not give it the data of another one.
    /// DEPENDS ON the hashed copy names of <see cref="PostgresBootstrap.GetSnapshotPrefix"/> (a separate change): with the
    /// prefix which is only cut at 20 characters, the copies can't be told apart, and the test is inconclusive.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task LongSimilarDatabaseNames_DoNotShareTheirCopiesAsync()
    {
        var baseName = $"hnmo_{Guid.NewGuid():N}"[..13] + "_my_long_server_name";
        Assume.That(
            AllRealms.Select(realm => PostgresBootstrap.GetSnapshotPrefix(HnmoSeasonInstance.DatabaseNameFor(realm, baseName))),
            Is.Unique,
            "Needs the hashed snapshot copy names (GetSnapshotPrefix).");

        var databases = await this.CreateRealmDatabasesAsync(AllRealms, baseName).ConfigureAwait(false);
        foreach (var (realm, database) in databases)
        {
            await SetMarkerAsync(this.ConnectionStringFor(database), realm).ConfigureAwait(false);
        }

        // Two realms crash at the same time; the program of a third one starts first and must leave their copies alone.
        await this.CrashRestoreAsync(databases[HnmoSeasonInstance.SeasonNine], CrashPoint.LiveRenamed).ConfigureAwait(false);
        await this.CrashRestoreAsync(databases[HnmoSeasonInstance.Classic], CrashPoint.LiveRenamed).ConfigureAwait(false);
        foreach (var realm in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic, HnmoSeasonInstance.Arena, HnmoSeasonInstance.SeasonNine })
        {
            await this.StartServerAsync(databases[realm]).ConfigureAwait(false);
        }

        foreach (var (realm, database) in databases)
        {
            Assert.That(await this.GetMarkerAsync(database).ConfigureAwait(false), Is.EqualTo(realm));
        }
    }

    private static async Task ExecuteOnAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static Task SetMarkerAsync(string connectionString, string marker)
        => ExecuteOnAsync(
            connectionString,
            $"DELETE FROM hnmo.player_feature_state; INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('test.marker', '{marker}', '{{}}'::jsonb, NOW());");

    private string ConnectionStringFor(string database) => new NpgsqlConnectionStringBuilder(this._baseConnectionString)
    {
        Database = database,
        CommandTimeout = 120,
        ApplicationName = $"test-{database}",
    }.ConnectionString;

    /// <summary>What the start of the server does with an existing database: check for an interrupted swap, then bootstrap it.</summary>
    private async Task StartServerAsync(string database)
    {
        var connectionString = this.ConnectionStringFor(database);
        await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(connectionString, this._logger).ConfigureAwait(false);
        PostgresBootstrap.InvalidateSharedSchemaCache(connectionString);
        await PostgresBootstrap.EnsureSharedSchemaAsync(connectionString, this._logger).ConfigureAwait(false);
    }

    private async Task CrashRestoreAsync(string database, CrashPoint crashAt)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectionString = this.ConnectionStringFor(database);
        var service = new DatabaseSnapshotService(
            connectionString,
            this._logger,
            onSwapStepAsync: step =>
            {
                if (step.ToString() != crashAt.ToString())
                {
                    return Task.CompletedTask;
                }

                reached.SetResult();
                return never.Task;
            });

        var restore = service.RestoreSnapshotAsync(new MemoryStream(this._snapshot));
        if (await Task.WhenAny(reached.Task, restore).ConfigureAwait(false) == restore)
        {
            await restore.ConfigureAwait(false);
            Assert.Fail($"The restore didn't stop at {crashAt}.");
        }

        // The process is gone: its sessions end, and with them its advisory lock.
        var applicationName = new NpgsqlConnectionStringBuilder(connectionString).ApplicationName;
        await this.ExecuteAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = '{applicationName}'").ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
    }

    private async Task<string> CreateRealmDatabaseAsync(string realm)
        => (await this.CreateRealmDatabasesAsync(realm).ConfigureAwait(false))[realm];

    private Task<Dictionary<string, string>> CreateRealmDatabasesAsync(params string[] realms)
        => this.CreateRealmDatabasesAsync(realms.Length == 0 ? AllRealms : realms, $"hnmo_{Guid.NewGuid():N}"[..11]);

    private async Task<Dictionary<string, string>> CreateRealmDatabasesAsync(string[] realms, string baseName)
    {
        this._baseNames.Add(baseName);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var realm in realms)
        {
            var database = HnmoSeasonInstance.DatabaseNameFor(realm, baseName);
            await this.ExecuteAsync($"CREATE DATABASE \"{database}\" TEMPLATE \"{this._templateDatabase}\"").ConfigureAwait(false);
            result.Add(realm, database);
        }

        return result;
    }

    private async Task<string?> GetMarkerAsync(string database)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this.ConnectionStringFor(database)) { Pooling = false }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT scope_id FROM hnmo.player_feature_state WHERE feature = 'test.marker'";
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }

    private async Task<bool?> GetAllowConnectionsAsync(string database)
    {
        await using var conn = new NpgsqlConnection(this._baseConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT datallowconn FROM pg_database WHERE datname = @name";
        cmd.Parameters.AddWithValue("name", database);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) as bool?;
    }

    private async Task<System.Collections.Generic.List<string>> GetCopiesAsync(string database)
        => (await this.GetDatabasesAsync().ConfigureAwait(false))
            .Where(name => PostgresBootstrap.IsOldSnapshotDatabaseForTarget(name, database) || PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(name, database))
            .ToList();

    private async Task<System.Collections.Generic.List<string>> GetDatabasesAsync()
    {
        await using var conn = new NpgsqlConnection(this._baseConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT datname FROM pg_database";
        var result = new System.Collections.Generic.List<string>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    /// <summary>Drops the realm databases of a unique base name of a test, and all copies of them.</summary>
    private async Task DropDatabasesAsync(string baseName)
    {
        NpgsqlConnection.ClearAllPools();
        var realmDatabases = AllRealms.Select(realm => HnmoSeasonInstance.DatabaseNameFor(realm, baseName)).ToList();
        foreach (var name in await this.GetDatabasesAsync().ConfigureAwait(false))
        {
            if (realmDatabases.Any(database => name == database
                || PostgresBootstrap.IsOldSnapshotDatabaseForTarget(name, database)
                || PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(name, database)))
            {
                await this.ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)").ConfigureAwait(false);
            }
        }
    }

    private Task ExecuteAsync(string sql) => ExecuteOnAsync(this._baseConnectionString, sql);

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }
}
