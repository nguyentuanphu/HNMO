// <copyright file="ArchivedActivityCleanupPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Real PostgreSQL integration tests for <see cref="ArchivedActivityCleanup"/>
/// (requires <c>HNMO_TEST_POSTGRES</c> pointing to a disposable PostgreSQL instance).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ArchivedActivityCleanupPostgresTests
{
    private string _baseConn = string.Empty;
    private string _backupDir = string.Empty;

    /// <summary>Checks <c>HNMO_TEST_POSTGRES</c> and prepares a temp backup directory.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn) || this._baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run real-PG archived activity cleanup tests.");
        }

        this._backupDir = Path.Combine(Path.GetTempPath(), $"hnmo_act_clean_{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._backupDir);
    }

    /// <summary>Cleans up the temp backup directory.</summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        if (!string.IsNullOrWhiteSpace(this._backupDir) && Directory.Exists(this._backupDir))
        {
            Directory.Delete(this._backupDir, recursive: true);
        }
    }

    /// <summary>When backup verification fails, nothing is deleted.</summary>
    [Test]
    public async Task CleanupAsync_WhenBackupVerifyFails_DeletesNothing()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("s63").ConfigureAwait(false);
        var backupDir = Path.Combine(this._backupDir, "verify");
        try
        {
            await InsertArchivedRowAsync(connStr, "old-1", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "old-2", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ArchivedActivityCleanup.CleanupAsync(
                    connStr,
                    "Season 6.3",
                    backupDir,
                    90,
                    beforeBackupVerifyAsync: async (path, _) =>
                    {
                        await File.WriteAllBytesAsync(path, [1, 2, 3, 4]).ConfigureAwait(false);
                    }).ConfigureAwait(false));

            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(2));
            Assert.That(Directory.GetFiles(backupDir, "activity-cleanup-*.jsonl.gz"), Is.Empty);
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>When backup content is altered even with the same row count, hash verification fails and nothing is deleted.</summary>
    [Test]
    public async Task CleanupAsync_WhenContentModifiedWithSameRowCount_FailsHashAndDeletesNothing()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("hash").ConfigureAwait(false);
        var backupDir = Path.Combine(this._backupDir, "hash");
        try
        {
            await InsertArchivedRowAsync(connStr, "old-1", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "old-2", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ArchivedActivityCleanup.CleanupAsync(
                    connStr,
                    "Season 6.3",
                    backupDir,
                    90,
                    beforeBackupVerifyAsync: async (path, _) =>
                    {
                        await using var fs = File.Create(path);
                        await using var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.SmallestSize);
                        await using var writer = new StreamWriter(gz);
                        await writer.WriteLineAsync("""{"scopeId":"tampered-1"}""").ConfigureAwait(false);
                        await writer.WriteLineAsync("""{"scopeId":"tampered-2"}""").ConfigureAwait(false);
                    }).ConfigureAwait(false));

            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(2));
            Assert.That(Directory.GetFiles(backupDir, "activity-cleanup-*.jsonl.gz"), Is.Empty);
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>When the commit of a deletion fails, nobody knows whether the rows are gone: the verified backup stays.</summary>
    [Test]
    public async Task CleanupAsync_WhenCommitFails_KeepsTheBackup()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("commit").ConfigureAwait(false);
        var backupDir = Path.Combine(this._backupDir, "commit");
        try
        {
            await InsertArchivedRowAsync(connStr, "old-1", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);
            await using (var connection = new NpgsqlConnection(connStr))
            {
                await connection.OpenAsync().ConfigureAwait(false);
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE FUNCTION hnmo.fail_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'commit failed'; END $$;
                    CREATE CONSTRAINT TRIGGER fail_at_commit AFTER DELETE ON hnmo.archived_feature_state
                        DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION hnmo.fail_at_commit();
                    """;
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            Assert.ThrowsAsync<PostgresException>(async () =>
                await ArchivedActivityCleanup.CleanupAsync(connStr, "Season 6.3", backupDir, 90).ConfigureAwait(false));

            Assert.That(Directory.GetFiles(backupDir, "activity-cleanup-*.jsonl.gz"), Has.Length.EqualTo(1));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>A second concurrent cleanup on the same season is rejected by the per-season advisory lock.</summary>
    [Test]
    public async Task CleanupAsync_WhenSameSeasonRunsConcurrently_SecondRunIsBlocked()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("lock").ConfigureAwait(false);
        try
        {
            await InsertArchivedRowAsync(connStr, "old-1", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-120)).ConfigureAwait(false);

            var result = await ArchivedActivityCleanup.CleanupAsync(
                connStr,
                "Season 6.3",
                this._backupDir,
                90,
                beforeBackupVerifyAsync: async (_, _) =>
                {
                    Assert.ThrowsAsync<InvalidOperationException>(async () =>
                        await ArchivedActivityCleanup.CleanupAsync(connStr, "Season 6.3", this._backupDir, 90).ConfigureAwait(false));
                    await Task.CompletedTask.ConfigureAwait(false);
                }).ConfigureAwait(false);

            Assert.That(result.DeletedRows, Is.EqualTo(1));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>100,000 rows stream through backup and batch delete within a tight memory bound.</summary>
    [Test]
    public async Task CleanupAsync_With100ThousandRows_StaysWithinMemoryBound()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("100k").ConfigureAwait(false);
        try
        {
            await using (var conn = new NpgsqlConnection(connStr))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandTimeout = 120;
                cmd.CommandText = """
                    INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc)
                    SELECT @f, 'row-' || g::text, '{"status":"settled"}'::jsonb, NOW() - INTERVAL '120 days', NOW() - INTERVAL '120 days'
                    FROM generate_series(1, 100000) AS g;
                    """;
                cmd.Parameters.AddWithValue("f", ArchivedActivityCleanup.ActivityFeatureKey);
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var beforeBytes = GC.GetTotalMemory(forceFullCollection: true);
            var result = await ArchivedActivityCleanup.CleanupAsync(connStr, "Season 6.3", this._backupDir, 90).ConfigureAwait(false);
            var afterBytes = GC.GetTotalMemory(forceFullCollection: true);

            Assert.That(result.DeletedRows, Is.EqualTo(100_000));
            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(afterBytes - beforeBytes, Is.LessThan(32L * 1024 * 1024));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>When cancelled mid-delete, the backup file is complete and remaining rows stay.</summary>
    [Test]
    public async Task CleanupAsync_WhenStoppedInMiddle_BackupIsCompleteAndRemainingRowsStay()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("s9").ConfigureAwait(false);
        try
        {
            for (var i = 0; i < 5; i++)
            {
                await InsertArchivedRowAsync(connStr, $"old-{i}", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-200)).ConfigureAwait(false);
            }

            using var cts = new CancellationTokenSource();
            var deletedBatches = 0;

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await ArchivedActivityCleanup.CleanupAsync(
                    connStr,
                    "Season 9",
                    this._backupDir,
                    180,
                    batchSize: 2,
                    onBatchDeletedAsync: _ =>
                    {
                        deletedBatches++;
                        cts.Cancel();
                        return Task.CompletedTask;
                    },
                    cancellationToken: cts.Token).ConfigureAwait(false));

            Assert.That(deletedBatches, Is.EqualTo(1));
            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(3));

            var backups = Directory.GetFiles(this._backupDir, "activity-cleanup-season-9-*.jsonl.gz");
            Assert.That(backups, Has.Length.EqualTo(1));
            var verifiedCount = await ArchivedActivityCleanup.VerifyBackupAsync(backups[0], CancellationToken.None).ConfigureAwait(false);
            Assert.That(verifiedCount, Is.EqualTo(5));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>Open trade, coin, and escrow records and newer rows are preserved.</summary>
    [Test]
    public async Task CleanupAsync_PreservesOpenTradeCoinAndEscrowRecords()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("pres").ConfigureAwait(false);
        try
        {
            var oldDate = DateTime.UtcNow.AddDays(-400);
            await InsertArchivedRowAsync(connStr, "del-1", """{"status":"settled"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "open-status", """{"status":"open"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "unsettled", """{"settled":"false"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "escrow-ref", """{"contractId":"c-100"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "recent-1", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-10)).ConfigureAwait(false);
            await InsertActiveStateAsync(connStr, "escrow.contract", "c-100", """{"state":"open"}""").ConfigureAwait(false);

            var preview = await ArchivedActivityCleanup.PreviewAsync(connStr, "Classic", 365).ConfigureAwait(false);
            Assert.That(preview.RowCount, Is.EqualTo(1));

            var result = await ArchivedActivityCleanup.CleanupAsync(connStr, "Classic", this._backupDir, 365).ConfigureAwait(false);
            Assert.That(result.DeletedRows, Is.EqualTo(1));
            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(4));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>Cleaning up one season leaves other seasons' databases untouched.</summary>
    [TestCase("s6_3")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task CleanupAsync_OnlyTouchesSelectedSeasonDatabase(string seasonSlug)
    {
        var (dbA, connA) = await this.CreateDisposableDbAsync(seasonSlug).ConfigureAwait(false);
        var (dbB, connB) = await this.CreateDisposableDbAsync("other").ConfigureAwait(false);
        try
        {
            var oldDate = DateTime.UtcNow.AddDays(-120);
            await InsertArchivedRowAsync(connA, "a-1", """{"status":"settled"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connB, "b-1", """{"status":"settled"}""", oldDate).ConfigureAwait(false);

            var result = await ArchivedActivityCleanup.CleanupAsync(connA, seasonSlug, this._backupDir, 90).ConfigureAwait(false);
            Assert.That(result.DeletedRows, Is.EqualTo(1));
            Assert.That(await CountArchivedRowsAsync(connA).ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await CountArchivedRowsAsync(connB).ConfigureAwait(false), Is.EqualTo(1));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbA).ConfigureAwait(false);
            await this.DropDisposableDbAsync(dbB).ConfigureAwait(false);
        }
    }

    /// <summary>A contract that ends after backup and before delete is NOT deleted.</summary>
    [Test]
    public async Task CleanupAsync_WhenContractEndsAfterBackupBeforeDelete_ContractRowsAreNotDeleted()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("end").ConfigureAwait(false);
        try
        {
            var oldDate = DateTime.UtcNow.AddDays(-120);
            await InsertArchivedRowAsync(connStr, "settled-1", """{"status":"settled"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "contract-row", """{"contractId":"c-200"}""", oldDate).ConfigureAwait(false);
            await InsertActiveStateAsync(connStr, "escrow.contract", "c-200", """{"state":"open"}""").ConfigureAwait(false);

            var result = await ArchivedActivityCleanup.CleanupAsync(
                connStr,
                "Season 6.3",
                this._backupDir,
                90,
                beforeBackupVerifyAsync: async (_, _) =>
                {
                    await using var conn = new NpgsqlConnection(connStr);
                    await conn.OpenAsync().ConfigureAwait(false);
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = "DELETE FROM hnmo.player_feature_state WHERE feature = 'escrow.contract' AND scope_id = 'c-200';";
                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }).ConfigureAwait(false);

            Assert.That(result.DeletedRows, Is.EqualTo(1));
            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(1));
            var remainingIds = await GetArchivedScopeIdsAsync(connStr).ConfigureAwait(false);
            Assert.That(remainingIds, Is.EqualTo(new[] { "contract-row" }));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>Two rows with the exact same scope_id and archived_at_utc are both saved and both deleted.</summary>
    [Test]
    public async Task CleanupAsync_WithDuplicateScopeIdAndTimestamp_SavesAndDeletesBoth()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("dup").ConfigureAwait(false);
        try
        {
            var oldDate = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            await InsertArchivedRowAsync(connStr, "dup-1", """{"status":"settled","seq":1}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "dup-1", """{"status":"settled","seq":2}""", oldDate).ConfigureAwait(false);

            var result = await ArchivedActivityCleanup.CleanupAsync(connStr, "Season 6.3", this._backupDir, 90).ConfigureAwait(false);
            Assert.That(result.DeletedRows, Is.EqualTo(2));
            Assert.That(await CountArchivedRowsAsync(connStr).ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await ArchivedActivityCleanup.VerifyBackupAsync(result.BackupPath, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(2));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    /// <summary>The exact IDs in the backup file equal the exact IDs removed from the table.</summary>
    [Test]
    public async Task CleanupAsync_BackedUpIdsEqualDeletedIds()
    {
        var (dbName, connStr) = await this.CreateDisposableDbAsync("ids").ConfigureAwait(false);
        try
        {
            var oldDate = DateTime.UtcNow.AddDays(-120);
            await InsertArchivedRowAsync(connStr, "del-a", """{"status":"settled"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "del-b", """{"status":"settled"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "keep-open", """{"status":"open"}""", oldDate).ConfigureAwait(false);
            await InsertArchivedRowAsync(connStr, "keep-recent", """{"status":"settled"}""", DateTime.UtcNow.AddDays(-5)).ConfigureAwait(false);

            var result = await ArchivedActivityCleanup.CleanupAsync(connStr, "Season 6.3", this._backupDir, 90).ConfigureAwait(false);
            var backedUpIds = await ReadBackupScopeIdsAsync(result.BackupPath).ConfigureAwait(false);
            var remainingIds = await GetArchivedScopeIdsAsync(connStr).ConfigureAwait(false);

            Assert.That(backedUpIds, Is.EquivalentTo(new[] { "del-a", "del-b" }));
            Assert.That(remainingIds, Is.EquivalentTo(new[] { "keep-open", "keep-recent" }));
            Assert.That(result.DeletedRows, Is.EqualTo(backedUpIds.Count));
        }
        finally
        {
            await this.DropDisposableDbAsync(dbName).ConfigureAwait(false);
        }
    }

    private static async Task<List<string>> GetArchivedScopeIdsAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT scope_id FROM hnmo.archived_feature_state WHERE feature = @f ORDER BY scope_id;";
        cmd.Parameters.AddWithValue("f", ArchivedActivityCleanup.ActivityFeatureKey);
        var ids = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    private static async Task<List<string>> ReadBackupScopeIdsAsync(string backupPath)
    {
        await using var fs = File.OpenRead(backupPath);
        await using var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        var ids = new List<string>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var doc = System.Text.Json.JsonDocument.Parse(line);
            ids.Add(doc.RootElement.GetProperty("scopeId").GetString()!);
        }

        return ids;
    }

    private async Task<(string DbName, string ConnStr)> CreateDisposableDbAsync(string tag)
    {
        var dbName = $"hnmo_cln_{tag}_{Guid.NewGuid():N}"[..28];
        await this.ExecMaintenanceAsync($"CREATE DATABASE \"{dbName}\"").ConfigureAwait(false);
        var connStr = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = dbName }.ConnectionString;
        var backend = new PostgresHnmoPlayerStateRowBackend(connStr);
        backend.EnsureSchema();
        return (dbName, connStr);
    }

    private async Task DropDisposableDbAsync(string dbName)
    {
        await this.ExecMaintenanceAsync(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
        await this.ExecMaintenanceAsync(
            $"DROP DATABASE IF EXISTS \"{dbName}\";").ConfigureAwait(false);
    }

    private async Task ExecMaintenanceAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(this._baseConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task InsertArchivedRowAsync(string connStr, string scopeId, string payloadJson, DateTime archivedAtUtc)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc)
            VALUES (@f, @s, @p::jsonb, @u, @a);
            """;
        cmd.Parameters.AddWithValue("f", ArchivedActivityCleanup.ActivityFeatureKey);
        cmd.Parameters.AddWithValue("s", scopeId);
        cmd.Parameters.AddWithValue("p", payloadJson);
        cmd.Parameters.AddWithValue("u", archivedAtUtc);
        cmd.Parameters.AddWithValue("a", archivedAtUtc);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task InsertActiveStateAsync(string connStr, string feature, string scopeId, string payloadJson)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc)
            VALUES (@f, @s, @p::jsonb, NOW());
            """;
        cmd.Parameters.AddWithValue("f", feature);
        cmd.Parameters.AddWithValue("s", scopeId);
        cmd.Parameters.AddWithValue("p", payloadJson);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<int> CountArchivedRowsAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*)::int FROM hnmo.archived_feature_state WHERE feature = @f;";
        cmd.Parameters.AddWithValue("f", ArchivedActivityCleanup.ActivityFeatureKey);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
    }
}
