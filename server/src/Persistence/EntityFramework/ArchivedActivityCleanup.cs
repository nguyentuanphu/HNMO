// <copyright file="ArchivedActivityCleanup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence;
using Npgsql;

/// <summary>
/// Safely backs up, verifies, and deletes old archived activity log records from <c>hnmo.archived_feature_state</c>
/// in small batches, while preserving open trade, coin, and escrow records.
/// </summary>
public static class ArchivedActivityCleanup
{
    /// <summary>Default batch size per delete transaction so game servers do not block.</summary>
    public const int DefaultBatchSize = 500;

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
    /// Exports eligible rows to a compressed <c>.jsonl.gz</c> file in <paramref name="backupDirectory"/>,
    /// verifies the file by reading every line back, and only then deletes those rows in small batches.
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

        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
        var rows = new List<(string ScopeId, string PayloadJson, DateTime UpdatedAtUtc, DateTime ArchivedAtUtc)>();

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.CommandText = $"""
                SELECT a.scope_id, a.payload_json::text, a.updated_at_utc, a.archived_at_utc
                FROM hnmo.archived_feature_state a
                WHERE {EligibleWhereSql}
                ORDER BY a.archived_at_utc ASC, a.scope_id ASC;
                """;
            selectCmd.Parameters.AddWithValue("feature", ActivityFeatureKey);
            selectCmd.Parameters.AddWithValue("cutoff", cutoff);

            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetDateTime(2),
                    reader.GetDateTime(3)));
            }
        }

        if (rows.Count == 0)
        {
            return new ArchivedActivityCleanupResult(0, string.Empty, string.Empty);
        }

        Directory.CreateDirectory(backupDirectory);
        var slug = SanitizeSlug(seasonName);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var fileName = $"activity-archive-{slug}-{olderThanDays}d-{stamp}.jsonl.gz";
        var finalPath = Path.Combine(backupDirectory, fileName);
        var tempPath = finalPath + ".tmp";

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            await using (var gzip = new GZipStream(fs, CompressionLevel.Optimal))
            await using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            {
                foreach (var row in rows)
                {
                    var line = JsonSerializer.Serialize(new
                    {
                        feature = ActivityFeatureKey,
                        scopeId = row.ScopeId,
                        payloadJson = row.PayloadJson,
                        updatedAtUtc = row.UpdatedAtUtc,
                        archivedAtUtc = row.ArchivedAtUtc,
                    });
                    await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
                }

                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, finalPath, overwrite: true);

            if (beforeBackupVerifyAsync is not null)
            {
                await beforeBackupVerifyAsync(finalPath, rows.Count).ConfigureAwait(false);
            }

            var verifiedCount = await VerifyBackupAsync(finalPath, cancellationToken).ConfigureAwait(false);
            if (verifiedCount != rows.Count)
            {
                throw new InvalidDataException($"Backup verification failed: expected {rows.Count} rows, read back {verifiedCount}.");
            }
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }

            throw;
        }

        var totalDeleted = 0;
        for (var offset = 0; offset < rows.Count; offset += batchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batchScopeIds = rows.Skip(offset).Take(batchSize).Select(r => r.ScopeId).ToArray();

            await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var deleteCmd = conn.CreateCommand();
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = """
                DELETE FROM hnmo.archived_feature_state
                WHERE feature = @feature
                  AND archived_at_utc < @cutoff
                  AND scope_id = ANY(@scopeIds);
                """;
            deleteCmd.Parameters.AddWithValue("feature", ActivityFeatureKey);
            deleteCmd.Parameters.AddWithValue("cutoff", cutoff);
            deleteCmd.Parameters.AddWithValue("scopeIds", batchScopeIds);

            var deleted = await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            totalDeleted += deleted;

            if (onBatchDeletedAsync is not null)
            {
                await onBatchDeletedAsync(totalDeleted).ConfigureAwait(false);
            }
        }

        return new ArchivedActivityCleanupResult(totalDeleted, fileName, finalPath);
    }

    /// <summary>Decompresses and validates every JSON line in a backup file, returning the row count.</summary>
    public static async Task<int> VerifyBackupAsync(string backupPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        await using var fs = File.OpenRead(backupPath);
        await using var gzip = new GZipStream(fs, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);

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

            count++;
        }

        return count;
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
