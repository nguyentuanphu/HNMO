// <copyright file="DatabaseSnapshotRoundTripPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// PostgreSQL integration tests for <see cref="DatabaseSnapshotService"/> covering S6.3, S9, Arena, and Classic
/// databases, all runtime-SQL tables (admin RBAC, gift/GM log, Arena, online/licensed/whisper, hnmo shared/trace),
/// and atomic rollback / preservation of the live database on restore failure.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DatabaseSnapshotRoundTripPostgresTests
{
    private static readonly string[] VerifiedTables =
    [
        "admin.\"Role\"",
        "admin.\"RoleGrant\"",
        "admin.\"UserRole\"",
        "admin.\"KeyRole\"",
        "data.\"GiftItemTag\"",
        "data.\"GmCommandLog\"",
        "data.\"HnmoArenaAccount\"",
        "data.\"HnmoArenaSchedule\"",
        "data.\"HnmoArenaGuildXp\"",
        "data.\"HnmoOnlinePlayer\"",
        "data.\"HnmoLicensedLogin\"",
        "data.\"HnmoSeasonLogin\"",
        "data.\"HnmoCrossWhisper\"",
        "hnmo.chat_log",
        "hnmo.player_feature_state",
        "hnmo.item_origin",
        "hnmo.item_trace_event",
        "hnmo.one_time_job",
    ];

    private string? _previousKeyOverride;
    private string _baseConnectionString = string.Empty;
    private string _maintenanceConnectionString = string.Empty;

    /// <summary>Checks for <c>HNMO_TEST_POSTGRES</c> before running the PostgreSQL snapshot tests.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn) || baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run the snapshot round-trip tests.");
        }

        // Snapshots are encrypted; the key of this computer must not be used or created by a test.
        this._previousKeyOverride = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes));

        this._baseConnectionString = baseConn;
        var builder = new NpgsqlConnectionStringBuilder(baseConn);
        this._maintenanceConnectionString = new NpgsqlConnectionStringBuilder(baseConn)
        {
            Database = string.IsNullOrEmpty(builder.Database) ? "postgres" : builder.Database,
        }.ConnectionString;
    }

    /// <summary>Restores the backup key.</summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        if (this._baseConnectionString.Length > 0)
        {
            BackupCrypto.EnvKeyOverrideForTests = this._previousKeyOverride;
        }
    }

    /// <summary>
    /// Verifies that <see cref="DatabaseSnapshotService"/> snapshots and restores all EF and runtime-SQL tables
    /// (admin RBAC, gift/GM log, Arena, online/licensed/whisper, and hnmo shared/trace) with exact row counts
    /// across S6.3, S9, Arena, and Classic databases.
    /// </summary>
    /// <param name="realmDatabase">The logical realm database name (<c>hnmo</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>).</param>
    /// <returns>The async test task.</returns>
    [TestCase("hnmo")]
    [TestCase("hnmo_s9")]
    [TestCase("hnmo_arena")]
    [TestCase("hnmo_classic")]
    public async Task SnapshotRoundTrip_AllRealmsAndRuntimeTables_RestoresExactRowCountsAsync(string realmDatabase)
    {
        var dbName = $"{realmDatabase}_{Guid.NewGuid():N}"[..Math.Min(48, realmDatabase.Length + 1 + 32)];
        var dbConn = new NpgsqlConnectionStringBuilder(this._baseConnectionString)
        {
            Database = dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        try
        {
            await InitializeSchemaAndRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            await SeedRuntimeTablesAsync(dbConn, realmDatabase).ConfigureAwait(false);

            var expectedCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            foreach (var table in VerifiedTables)
            {
                Assert.That(expectedCounts[table], Is.GreaterThan(0), $"Expected seeded rows in {table} for {realmDatabase}.");
            }

            var snapshotService = new DatabaseSnapshotService(dbConn);
            using var snapshotStream = new MemoryStream();
            await snapshotService.CreateSnapshotAsync(snapshotStream).ConfigureAwait(false);
            Assert.That(snapshotStream.Length, Is.GreaterThan(0));

            // Clear all runtime tables on the live DB so restore must recreate and repopulate them.
            await TruncateRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            var clearedCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            Assert.That(clearedCounts.Values.All(c => c == 0), Is.True);

            snapshotStream.Position = 0;
            Assert.That(await snapshotService.GetRestoreBlockingReasonAsync(snapshotStream).ConfigureAwait(false), Is.Null);
            snapshotStream.Position = 0;

            await snapshotService.RestoreSnapshotAsync(snapshotStream).ConfigureAwait(false);

            var restoredCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            Assert.That(restoredCounts, Is.EqualTo(expectedCounts));
        }
        finally
        {
            await this.DropDatabaseIfExistsAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that when dropping the <c>_old_</c> database fails after <c>SwapDatabasesAsync</c> has committed
    /// the swap, <see cref="DatabaseSnapshotService.RestoreSnapshotAsync"/> still succeeds, the restored database
    /// is active, a warning is logged, a retry/cleanup note is recorded, and subsequent cleanup removes <c>_old_</c>.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task RestoreSnapshot_WhenOldDatabaseDropFailsAfterSwap_SucceedsLogsWarningAndRecordsCleanupNoteAsync()
    {
        DatabaseRecoveryHealth.ClearAll();
        var dbName = $"hnmo_dropwarn_{Guid.NewGuid():N}"[..36];
        var dbConn = new NpgsqlConnectionStringBuilder(this._baseConnectionString)
        {
            Database = dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        string? leftoverOldDb = null;
        try
        {
            await InitializeSchemaAndRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            await SeedRuntimeTablesAsync(dbConn, "restored_state").ConfigureAwait(false);
            var expectedCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);

            var snapshotCreator = new DatabaseSnapshotService(dbConn);
            using var snapshotStream = new MemoryStream();
            await snapshotCreator.CreateSnapshotAsync(snapshotStream).ConfigureAwait(false);

            // Clear live data so we prove the restored DB is active after swap.
            await TruncateRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            Assert.That((await GetRowCountsAsync(dbConn).ConfigureAwait(false)).Values.All(c => c == 0), Is.True);

            var logger = new CapturingLogger();
            var snapshotService = new DatabaseSnapshotService(
                dbConn,
                logger,
                (_, backupDb, _) =>
                {
                    leftoverOldDb = backupDb;
                    throw new InvalidOperationException("Simulated active session blocking DROP DATABASE.");
                });

            snapshotStream.Position = 0;
            await snapshotService.RestoreSnapshotAsync(snapshotStream).ConfigureAwait(false);

            // Restored DB is active with exact snapshot row counts.
            var restoredCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            Assert.That(restoredCounts, Is.EqualTo(expectedCounts));

            // Warning logged and retry/cleanup note recorded.
            Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(dbName, StringComparison.Ordinal)), Is.True);
            Assert.That(leftoverOldDb, Is.Not.Null);
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups, Has.Count.EqualTo(1));
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups[0].BackupDatabase, Is.EqualTo(leftoverOldDb));
            Assert.That(await this.DatabaseExistsAsync(leftoverOldDb!).ConfigureAwait(false), Is.True);

            // Subsequent startup/cleanup safely removes leftover _old_ and clears the notice.
            await PostgresBootstrap.CleanupStaleSnapshotDatabasesAsync(this._maintenanceConnectionString, dbName, logger).ConfigureAwait(false);
            Assert.That(await this.DatabaseExistsAsync(leftoverOldDb!).ConfigureAwait(false), Is.False);
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups, Is.Empty);
        }
        finally
        {
            DatabaseRecoveryHealth.ClearAll();
            if (!string.IsNullOrEmpty(leftoverOldDb))
            {
                await this.DropDatabaseIfExistsAsync(leftoverOldDb).ConfigureAwait(false);
            }

            await this.DropDatabaseIfExistsAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Simulates a crash right after the first rename (<c>live -&gt; _old_</c>) in
    /// <see cref="DatabaseSnapshotService"/> on each realm database (<c>hnmo</c>, <c>hnmo_s9</c>,
    /// <c>hnmo_arena</c>, <c>hnmo_classic</c>) and verifies startup recovery renames <c>_old_</c> back
    /// instead of creating an empty database, cleans up stale <c>_rst_</c>, and emits an admin notice.
    /// </summary>
    /// <param name="realmDatabase">The logical realm database name.</param>
    /// <returns>The async test task.</returns>
    [TestCase("hnmo")]
    [TestCase("hnmo_s9")]
    [TestCase("hnmo_arena")]
    [TestCase("hnmo_classic")]
    public async Task StartupRecovery_InterruptedSwapAfterFirstRename_AllRealms_RestoresOriginalDatabaseAndEmitsNoticeAsync(string realmDatabase)
    {
        DatabaseRecoveryHealth.ClearAll();
        PostgresBootstrap.ResetCacheForTests();

        var dbName = $"{realmDatabase}_{Guid.NewGuid():N}"[..Math.Min(48, realmDatabase.Length + 1 + 32)];
        var dbConn = new NpgsqlConnectionStringBuilder(this._baseConnectionString)
        {
            Database = dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        var prefix = PostgresBootstrap.GetSnapshotPrefix(dbName);
        var oldDbName = $"{prefix}_old_{Guid.NewGuid():N}";
        var staleStagingDbName = $"{prefix}_rst_{Guid.NewGuid():N}";

        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        try
        {
            await InitializeSchemaAndRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            await SeedRuntimeTablesAsync(dbConn, $"crash_{realmDatabase}").ConfigureAwait(false);
            var expectedCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);

            // Simulate crash after first rename: live -> _old_, plus a stale _rst_ staging DB.
            await this.RenameDatabaseAsync(dbName, oldDbName).ConfigureAwait(false);
            await this.CreateDatabaseAsync(staleStagingDbName).ConfigureAwait(false);
            Assert.That(await this.DatabaseExistsAsync(dbName).ConfigureAwait(false), Is.False);
            Assert.That(await this.DatabaseExistsAsync(oldDbName).ConfigureAwait(false), Is.True);

            var logger = new CapturingLogger();
            await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
                dbConn,
                _ => Task.CompletedTask,
                logger,
                CancellationToken.None).ConfigureAwait(false);

            // Original DB is restored (not replaced by an empty DB) and stale _rst_ is cleaned up.
            Assert.That(await this.DatabaseExistsAsync(dbName).ConfigureAwait(false), Is.True);
            Assert.That(await this.DatabaseExistsAsync(oldDbName).ConfigureAwait(false), Is.False);
            Assert.That(await this.DatabaseExistsAsync(staleStagingDbName).ConfigureAwait(false), Is.False);

            var recoveredCounts = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            Assert.That(recoveredCounts, Is.EqualTo(expectedCounts));

            // Warning logged and admin notice emitted.
            Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(dbName, StringComparison.Ordinal)), Is.True);
            Assert.That(DatabaseRecoveryHealth.CurrentCrashRecoveries.Any(n => n.TargetDatabase == dbName && n.RecoveredFromDatabase == oldDbName), Is.True);
        }
        finally
        {
            DatabaseRecoveryHealth.ClearAll();
            PostgresBootstrap.ResetCacheForTests();
            await this.DropDatabaseIfExistsAsync(staleStagingDbName).ConfigureAwait(false);
            await this.DropDatabaseIfExistsAsync(oldDbName).ConfigureAwait(false);
            await this.DropDatabaseIfExistsAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that when a snapshot restore fails during validation or data loading in the staging database,
    /// the original target database remains completely intact and no temporary staging databases leak.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task FailedRestore_LeavesOriginalDatabaseIntactAsync()
    {
        var dbName = $"hnmo_fail_{Guid.NewGuid():N}";
        var dbConn = new NpgsqlConnectionStringBuilder(this._baseConnectionString)
        {
            Database = dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        try
        {
            await InitializeSchemaAndRuntimeTablesAsync(dbConn).ConfigureAwait(false);
            await SeedRuntimeTablesAsync(dbConn, "live_before_failure").ConfigureAwait(false);
            var liveCountsBefore = await GetRowCountsAsync(dbConn).ConfigureAwait(false);

            var snapshotService = new DatabaseSnapshotService(dbConn);
            using var badSnapshot = new MemoryStream();
            await snapshotService.CreateSnapshotAsync(badSnapshot, encryptionKey: null, allowUnencrypted: true).ConfigureAwait(false);

            // Inject an unknown table into manifest.json + its .bin entry so pre-checks pass
            // and failure occurs after staging DB creation/migration.
            badSnapshot.Position = 0;
            using (var archive = new ZipArchive(badSnapshot, ZipArchiveMode.Update, leaveOpen: true))
            {
                var manifestEntry = archive.GetEntry("manifest.json")!;
                string manifestJson;
                await using (var readStream = manifestEntry.Open())
                using (var reader = new StreamReader(readStream, Encoding.UTF8))
                {
                    manifestJson = await reader.ReadToEndAsync().ConfigureAwait(false);
                }

                using var doc = JsonDocument.Parse(manifestJson);
                var root = doc.RootElement;
                var tables = root.GetProperty("Tables").EnumerateArray().Select(e => e.GetString()!).ToList();
                tables.Add("data.NonExistentRuntimeTable");
                var dummyData = "PGCOPY\n\xff\r\n\0"u8.ToArray();
                var checksums = root.GetProperty("TableSha256").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
                checksums["data.NonExistentRuntimeTable.bin"] = Convert.ToHexStringLower(SHA256.HashData(dummyData));

                var updatedManifest = new
                {
                    FormatVersion = root.GetProperty("FormatVersion").GetInt32(),
                    CreatedAt = root.GetProperty("CreatedAt").GetDateTime(),
                    Migrations = root.GetProperty("Migrations").EnumerateArray().Select(e => e.GetString()!).ToArray(),
                    AdminPanelMigrations = root.GetProperty("AdminPanelMigrations").EnumerateArray().Select(e => e.GetString()!).ToArray(),
                    Tables = tables.ToArray(),
                    TableSha256 = checksums,
                };

                manifestEntry.Delete();
                var newManifest = archive.CreateEntry("manifest.json");
                await using (var writeStream = newManifest.Open())
                {
                    await JsonSerializer.SerializeAsync(writeStream, updatedManifest).ConfigureAwait(false);
                }

                var dummyBin = archive.CreateEntry("data.NonExistentRuntimeTable.bin");
                await using var binStream = dummyBin.Open();
                await binStream.WriteAsync(dummyData).ConfigureAwait(false);
            }

            badSnapshot.Position = 0;
            var ex = Assert.ThrowsAsync<InvalidOperationException>(
                async () => await snapshotService.RestoreSnapshotAsync(badSnapshot).ConfigureAwait(false));
            Assert.That(ex!.Message, Does.Contain("NonExistentRuntimeTable"));

            // Original live database must remain completely intact.
            var liveCountsAfter = await GetRowCountsAsync(dbConn).ConfigureAwait(false);
            Assert.That(liveCountsAfter, Is.EqualTo(liveCountsBefore));

            var prefix = PostgresBootstrap.GetSnapshotPrefix(dbName);
            var leakedStaging = await this.DatabaseWithPrefixExistsAsync($"{prefix}_rst_").ConfigureAwait(false);
            Assert.That(leakedStaging, Is.False, "Failed restore must clean up its temporary staging database.");
        }
        finally
        {
            await this.DropDatabaseIfExistsAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Simulates a crash right after <c>ALTER DATABASE ... WITH ALLOW_CONNECTIONS false</c> and before the
    /// first rename in <see cref="DatabaseSnapshotService"/>, and verifies startup recovery re-enables
    /// <c>ALLOW_CONNECTIONS true</c> so the server can open the database cleanly.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task StartupRecovery_InterruptedSwapWithAllowConnectionsFalse_ReenablesConnectionsAsync()
    {
        PostgresBootstrap.ResetCacheForTests();
        var dbName = $"hnmo_allowconn_{Guid.NewGuid():N}"[..36];
        var dbConn = new NpgsqlConnectionStringBuilder(this._baseConnectionString)
        {
            Database = dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        try
        {
            await using (var maint = new NpgsqlConnection(this._maintenanceConnectionString))
            {
                await maint.OpenAsync().ConfigureAwait(false);
                await using var cmd = maint.CreateCommand();
                cmd.CommandText = $"ALTER DATABASE \"{dbName}\" WITH ALLOW_CONNECTIONS false;";
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            NpgsqlConnection.ClearAllPools();
            var opened = false;
            await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
                dbConn,
                _ =>
                {
                    opened = true;
                    return Task.CompletedTask;
                },
                new CapturingLogger(),
                CancellationToken.None).ConfigureAwait(false);

            Assert.That(opened, Is.True);
        }
        finally
        {
            PostgresBootstrap.ResetCacheForTests();
            await this.DropDatabaseIfExistsAsync(dbName).ConfigureAwait(false);
        }
    }

    private static async Task InitializeSchemaAndRuntimeTablesAsync(string connectionString)
    {
        await using (var entityCtx = new EntityDataContext { ConnectionStringOverride = connectionString })
        {
            await entityCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        await using (var adminCtx = new AdminPanelContext { ConnectionStringOverride = connectionString })
        {
            await adminCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = DatabaseSnapshotService.RuntimeSchemaSql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task SeedRuntimeTablesAsync(string connectionString, string marker)
    {
        var roleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var keyId = Guid.NewGuid();
        var giftSerial = Guid.NewGuid();
        var giftId = Guid.NewGuid();
        var gmLogId = Guid.NewGuid();
        var guildId = Guid.NewGuid();
        var traceSerial = Guid.NewGuid();
        var traceEventId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $$"""
            INSERT INTO admin."Role" ("Id", "Name", "Description", "IsBuiltIn", "CreatedAt")
            VALUES ('{{roleId}}', 'Role_{{marker}}', 'Test role', false, NOW());

            INSERT INTO admin."RoleGrant" ("RoleId", "PermissionId", "Level")
            VALUES ('{{roleId}}', 'server.status', 1);

            INSERT INTO admin."UserRole" ("UserId", "RoleId")
            VALUES ('{{userId}}', '{{roleId}}');

            INSERT INTO admin."KeyRole" ("KeyId", "RoleId")
            VALUES ('{{keyId}}', '{{roleId}}');

            INSERT INTO data."GiftItemTag" ("Serial", "IsGift", "IsBound", "GiftId", "Source", "GrantedBy", "Reason", "CreatedAtUtc")
            VALUES ('{{giftSerial}}', true, true, '{{giftId}}', 'GiftBox', 'owner', '{{marker}}', NOW());

            INSERT INTO data."GmCommandLog" ("Id", "TimeUtc", "AccountLogin", "CharacterName", "Command", "Target", "Values", "Reason", "Outcome")
            VALUES ('{{gmLogId}}', NOW(), 'owner', 'HostGm', '/item', 'Hero', '0:1+0', '{{marker}}', 'Allowed');

            INSERT INTO data."HnmoArenaAccount" ("Login", "Points", "EarnedDay", "EarnedToday", "Rating")
            VALUES ('hero_{{marker}}', 100, '2026-12-21', 10, 1500);

            INSERT INTO data."HnmoArenaSchedule" ("Kind", "Days", "Times", "UpdatedUtc")
            VALUES ('daily', 'Mon,Wed', '20:00', NOW());

            INSERT INTO data."HnmoArenaGuildXp" ("Reference", "GuildId", "GuildName", "Xp", "Reason", "CreatedUtc")
            VALUES ('ref_{{marker}}', '{{guildId}}', 'Guild_{{marker}}', 500, 'Win', NOW());

            INSERT INTO data."HnmoOnlinePlayer" ("Login", "Character", "Season", "ServerId", "UpdatedUtc")
            VALUES ('hero_{{marker}}', 'Hero', '{{marker}}', 1, NOW());

            INSERT INTO data."HnmoLicensedLogin" ("Login", "Season", "UpdatedUtc")
            VALUES ('hero_{{marker}}', '{{marker}}', NOW());

            INSERT INTO data."HnmoSeasonLogin" ("Login", "Season", "Holder", "ExpiresAtUtc")
            VALUES ('hero_{{marker}}', '{{marker}}', 'holder_{{marker}}', NOW() + interval '10 minutes');

            INSERT INTO data."HnmoCrossWhisper" ("From", "FromSeason", "ToSeason", "ToCharacter", "Text", "CreatedUtc")
            VALUES ('Hero', 's6', '{{marker}}', 'Target', 'hello', NOW());

            INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text)
            VALUES (NOW(), 1, 'Lorencia', 'Hero', '{{accountId}}', 0, NULL, '{{marker}}');

            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc)
            VALUES ('test.feature', '{{marker}}', '{}'::jsonb, NOW());

            INSERT INTO hnmo.item_origin (serial, source_kind, source_detail, created_at_utc, item_group, item_number, item_level, item_name)
            VALUES ('{{traceSerial}}', 'Drop', '{{marker}}', NOW(), 0, 1, 0, 'Kris');

            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.one_time_job (name text PRIMARY KEY, done_utc timestamp with time zone NOT NULL, changed_rows integer NOT NULL DEFAULT 0);
            INSERT INTO hnmo.one_time_job (name, done_utc, changed_rows) VALUES ('job-{{marker}}', now(), 3);
            INSERT INTO hnmo.item_trace_event (id, serial, event_kind, occurred_at_utc)
            VALUES ('{{traceEventId}}', '{{traceSerial}}', 'Drop', NOW());
            """;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task TruncateRuntimeTablesAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"TRUNCATE {string.Join(", ", VerifiedTables)} CASCADE;";
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, long>> GetRowCountsAsync(string connectionString)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        foreach (var table in VerifiedTables)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
            counts[table] = Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        }

        return counts;
    }

    private async Task CreateDatabaseAsync(string dbName)
    {
        await using var conn = new NpgsqlConnection(this._maintenanceConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"CREATE DATABASE \"{dbName}\";";
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task DropDatabaseIfExistsAsync(string dbName)
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(this._maintenanceConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using (var term = conn.CreateCommand())
        {
            term.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()";
            term.Parameters.AddWithValue("name", dbName);
            await term.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await using var drop = conn.CreateCommand();
        drop.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\";";
        await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<bool> DatabaseExistsAsync(string dbName)
    {
        await using var conn = new NpgsqlConnection(this._maintenanceConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
        cmd.Parameters.AddWithValue("name", dbName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is not null;
    }

    private async Task RenameDatabaseAsync(string fromDb, string toDb)
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(this._maintenanceConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using (var term = conn.CreateCommand())
        {
            term.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()";
            term.Parameters.AddWithValue("name", fromDb);
            await term.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"ALTER DATABASE \"{fromDb}\" RENAME TO \"{toDb}\";";
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<bool> DatabaseWithPrefixExistsAsync(string prefix)
    {
        await using var conn = new NpgsqlConnection(this._maintenanceConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM pg_database WHERE datname LIKE @prefix";
        cmd.Parameters.AddWithValue("prefix", prefix + "%");
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is not null;
    }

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
