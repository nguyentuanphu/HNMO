// <copyright file="ArchivedActivityCleanup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence;
using Npgsql;

/// <summary>
/// Safely backs up, verifies, and deletes old archived activity log records from <c>hnmo.archived_feature_state</c>
/// in small batches with O(1) streaming memory, session temp-table snapshotting, content-hash verification,
/// full disk flush after closing the compressor, and a per-season advisory lock, while preserving open trade,
/// coin, and escrow records.
/// </summary>
public static class ArchivedActivityCleanup
{
    /// <summary>Default batch size per delete transaction so game servers do not block.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>Command timeout in seconds for large archived-table count, export, and delete queries.</summary>
    public const int CommandTimeoutSeconds = 300;

    /// <summary>Feature key for activity log entries.</summary>
    public const string ActivityFeatureKey = "activityLog.entry";

    private const string EligibleWhereSql = """
        a.feature = @feature
        AND a.archived_at_utc < @cutoff
        AND COALESCE(LOWER(a.payload_json ->> 'status'), '') NOT IN ('open', 'pending', 'active')
        AND COALESCE(LOWER(a.payload_json ->> 'settled'), '') <> 'false'
        AND NOT EXISTS (
            SELECT 1 FROM hnmo.player_feature_state p
            WHERE p.feature IN ('escrow.contract', 'escrow.listing', 'coinChange.pending', 'trade.session')
              AND (
                  (a.payload_json ->> 'contractId' IS NOT NULL AND p.scope_id = a.payload_json ->> 'contractId')
                  OR (a.payload_json ->> 'tradeId' IS NOT NULL AND p.scope_id = a.payload_json ->> 'tradeId')
              )
        )
        """;

    /// <summary>Counts eligible archived activity rows and estimates their size.</summary>
    public static async Task<ArchivedActivityCleanupPreview> PreviewAsync(
        string connectionString,
        string seasonName,
        int olderThanDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentOutOfRangeException.ThrowIfLessThan(olderThanDays, 1);

        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = CommandTimeoutSeconds;
        cmd.CommandText = $"""
            SELECT COUNT(*)::int, COALESCE(SUM(pg_column_size(a.*)), 0)::bigint
            FROM hnmo.archived_feature_state a
            WHERE {EligibleWhereSql};
            """;
        cmd.Parameters.AddWithValue("feature", ActivityFeatureKey);
        cmd.Parameters.AddWithValue("cutoff", cutoff);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var count = reader.GetInt32(0);
            var bytes = reader.GetInt64(1);
            return new ArchivedActivityCleanupPreview(seasonName, count, bytes);
        }

        return new ArchivedActivityCleanupPreview(seasonName, 0, 0);
    }

    /// <summary>
    /// Acquires a per-season PostgreSQL advisory lock, snapshots eligible rows once into a session temporary table,
    /// streams those exact rows to a compressed <c>.jsonl.gz</c> file in <paramref name="backupDirectory"/>,
    /// closes the writer and compressor, flushes the file to disk, verifies both row count and row-by-row SHA-256
    /// content hash by reading the file back, and only then deletes those exact snapshotted rows in small batches.
    /// </summary>
    public static async Task<ArchivedActivityCleanupResult> CleanupAsync(
        string connectionString,
        string seasonName,
        string backupDirectory,
        int olderThanDays,
        int batchSize = DefaultBatchSize,
        Func<string, int, Task>? beforeBackupVerifyAsync = null,
        Func<int, Task>? onBatchDeletedAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        ArgumentOutOfRangeException.ThrowIfLessThan(olderThanDays, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var lockKey = ComputeSeasonLockKey(seasonName);
        await using var sessionConn = new NpgsqlConnection(connectionString);
        await sessionConn.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var lockCmd = sessionConn.CreateCommand())
        {
            lockCmd.CommandText = "SELECT pg_try_advisory_lock(@lockKey);";
            lockCmd.Parameters.AddWithValue("lockKey", lockKey);
            var acquired = Convert.ToBoolean(await lockCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (!acquired)
            {
                throw new InvalidOperationException($"Archived activity cleanup is already running for {seasonName}.");
            }
        }

        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);

            // Snapshot the exact eligible rows once into a session temp table so nothing added or unlocked
            // after backup starts can ever be deleted without being backed up.
            await using (var tempCmd = sessionConn.CreateCommand())
            {
                tempCmd.CommandTimeout = CommandTimeoutSeconds;
                tempCmd.CommandText = $"""
                    CREATE TEMP TABLE _cleanup_targets (
                        seq BIGINT NOT NULL,
                        row_ctid TID NOT NULL,
                        scope_id TEXT NOT NULL,
                        archived_at_utc TIMESTAMPTZ NOT NULL
                    );
                    INSERT INTO _cleanup_targets (seq, row_ctid, scope_id, archived_at_utc)
                    SELECT ROW_NUMBER() OVER (ORDER BY a.archived_at_utc ASC, a.scope_id ASC, a.ctid ASC),
                           a.ctid,
                           a.scope_id,
                           a.archived_at_utc
                    FROM hnmo.archived_feature_state a
                    WHERE {EligibleWhereSql};
                    CREATE INDEX idx_cleanup_targets_seq ON _cleanup_targets (seq);
                    """;
                tempCmd.Parameters.AddWithValue("feature", ActivityFeatureKey);
                tempCmd.Parameters.AddWithValue("cutoff", cutoff);
                await tempCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            Directory.CreateDirectory(backupDirectory);
            var slug = SanitizeSlug(seasonName);
            var uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
            var fileName = $"activity-cleanup-{slug}-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture)}-{uniqueSuffix}.jsonl.gz";
            var backupPath = Path.Combine(backupDirectory, fileName);

            var writtenCount = 0L;
            var isBackupVerified = false;
            string expectedHashHex;

            try
            {
                await using (var selectCmd = sessionConn.CreateCommand())
                {
                    selectCmd.CommandTimeout = CommandTimeoutSeconds;
                    selectCmd.CommandText = """
                        SELECT a.scope_id, a.payload_json::text, a.updated_at_utc, a.archived_at_utc
                        FROM _cleanup_targets c
                        JOIN hnmo.archived_feature_state a
                          ON a.ctid = c.row_ctid
                         AND a.scope_id = c.scope_id
                         AND a.archived_at_utc = c.archived_at_utc
                        ORDER BY c.seq ASC;
                        """;

                    await using var reader = await selectCmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
                    await using var fs = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 65536, useAsync: true);
                    using var writeHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                    await using (var gzip = new GZipStream(fs, CompressionLevel.SmallestSize, leaveOpen: true))
                    await using (var writer = new StreamWriter(gzip, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 65536, leaveOpen: true))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            var scopeId = reader.GetString(0);
                            var payloadJson = reader.GetString(1);
                            var updatedAtUtc = reader.GetDateTime(2);
                            var archivedAtUtc = reader.GetDateTime(3);

                            var line = FormatBackupLine(scopeId, payloadJson, updatedAtUtc, archivedAtUtc);
                            var lineBytes = Encoding.UTF8.GetBytes(line);
                            writeHash.AppendData(lineBytes);
                            await writer.WriteAsync(line).ConfigureAwait(false);
                            await writer.WriteAsync('\n').ConfigureAwait(false);

                            writtenCount++;
                        }
                    }

                    // Writer and GZipStream are now closed so the final deflate block and gzip trailer are written before flushing to disk.
                    await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                    await Task.Run(() => fs.Flush(flushToDisk: true), cancellationToken).ConfigureAwait(false);

                    expectedHashHex = Convert.ToHexString(writeHash.GetHashAndReset());
                }

                if (writtenCount == 0)
                {
                    File.Delete(backupPath);
                    return new ArchivedActivityCleanupResult(0, string.Empty, string.Empty);
                }

                if (beforeBackupVerifyAsync is not null)
                {
                    await beforeBackupVerifyAsync(backupPath, checked((int)Math.Min(writtenCount, int.MaxValue))).ConfigureAwait(false);
                }

                var (verifiedCount, verifiedHashHex) = await VerifyBackupWithHashAsync(backupPath, cancellationToken).ConfigureAwait(false);
                if (verifiedCount != writtenCount)
                {
                    throw new InvalidDataException($"Backup verification failed: expected {writtenCount} rows, found {verifiedCount}.");
                }

                if (!string.Equals(verifiedHashHex, expectedHashHex, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Backup verification failed: content hash mismatch.");
                }

                // From here on rows may be gone, even when an error is reported: a commit whose answer gets lost may have worked.
                isBackupVerified = true;
                var totalDeleted = 0;
                for (long afterSeq = 0; afterSeq < writtenCount; afterSeq += batchSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var upToSeq = afterSeq + batchSize;

                    await using var tx = await sessionConn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using var deleteCmd = sessionConn.CreateCommand();
                    deleteCmd.Transaction = tx;
                    deleteCmd.CommandTimeout = CommandTimeoutSeconds;
                    deleteCmd.CommandText = """
                        WITH deleted_rows AS (
                            DELETE FROM hnmo.archived_feature_state t
                            USING _cleanup_targets c
                            WHERE c.seq > @afterSeq
                              AND c.seq <= @upToSeq
                              AND t.ctid = c.row_ctid
                              AND t.scope_id = c.scope_id
                              AND t.archived_at_utc = c.archived_at_utc
                            RETURNING 1
                        )
                        SELECT COUNT(*)::int FROM deleted_rows;
                        """;
                    deleteCmd.Parameters.AddWithValue("afterSeq", afterSeq);
                    deleteCmd.Parameters.AddWithValue("upToSeq", upToSeq);

                    var deleted = Convert.ToInt32(await deleteCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
                    await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

                    if (deleted > 0)
                    {
                        totalDeleted += deleted;

                        if (onBatchDeletedAsync is not null)
                        {
                            await onBatchDeletedAsync(deleted).ConfigureAwait(false);
                        }
                    }
                }

                return new ArchivedActivityCleanupResult(totalDeleted, fileName, backupPath);
            }
            catch
            {
                if (!isBackupVerified && File.Exists(backupPath))
                {
                    try
                    {
                        File.Delete(backupPath);
                    }
                    catch
                    {
                        // Best-effort cleanup of incomplete or unverified backup file.
                    }
                }

                throw;
            }
        }
        finally
        {
            try
            {
                await using var dropCmd = sessionConn.CreateCommand();
                dropCmd.CommandText = "DROP TABLE IF EXISTS _cleanup_targets;";
                await dropCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Session temp table is dropped on connection disposal.
            }

            try
            {
                await using var unlockCmd = sessionConn.CreateCommand();
                unlockCmd.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
                unlockCmd.Parameters.AddWithValue("lockKey", lockKey);
                await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Connection disposal releases the session advisory lock automatically.
            }
        }
    }

    /// <summary>Reads back and validates every JSONL line in a compressed backup file, returning row count.</summary>
    public static async Task<int> VerifyBackupAsync(string backupPath, CancellationToken cancellationToken)
    {
        var (count, _) = await VerifyBackupWithHashAsync(backupPath, cancellationToken).ConfigureAwait(false);
        return count;
    }

    /// <summary>
    /// Reads back and validates every JSONL line in a compressed backup file, returning both row count and SHA-256 content hash.
    /// </summary>
    public static async Task<(int RowCount, string Sha256Hex)> VerifyBackupWithHashAsync(string backupPath, CancellationToken cancellationToken)
    {
        await using var fs = File.OpenRead(backupPath);
        await using var gzip = new GZipStream(fs, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        using var readHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var count = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("scopeId", out _))
            {
                throw new InvalidDataException("Backup entry is missing scopeId.");
            }

            readHash.AppendData(Encoding.UTF8.GetBytes(line));
            count++;
        }

        return (count, Convert.ToHexString(readHash.GetHashAndReset()));
    }

    /// <summary>Formats one backup line deterministically for streaming write and hash verification.</summary>
    internal static string FormatBackupLine(string scopeId, string payloadJson, DateTime updatedAtUtc, DateTime archivedAtUtc)
        => $"{{\"scopeId\":{JsonSerializer.Serialize(scopeId)},\"payload\":{payloadJson},\"updatedAtUtc\":{JsonSerializer.Serialize(updatedAtUtc)},\"archivedAtUtc\":{JsonSerializer.Serialize(archivedAtUtc)}}}";

    private static long ComputeSeasonLockKey(string seasonName)
    {
        unchecked
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            var hash = offsetBasis;
            foreach (var ch in (seasonName ?? string.Empty).ToLowerInvariant())
            {
                hash ^= ch;
                hash *= prime;
            }

            return (long)hash;
        }
    }

    private static string SanitizeSlug(string seasonName)
    {
        var sb = new StringBuilder(seasonName.Length);
        foreach (var ch in seasonName.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        var trimmed = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(trimmed) ? "season" : trimmed;
    }
}
