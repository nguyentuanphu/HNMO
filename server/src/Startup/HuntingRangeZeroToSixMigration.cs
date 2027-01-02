// <copyright file="HuntingRangeZeroToSixMigration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.MuHelper;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// One-time 1.1.0 startup migration that upgrades saved MU Helper blobs whose hunting range
/// (low nibble of byte <see cref="MuHelperBlobCodec.RangeFlagsOffset"/>) is strictly <c>0</c>
/// to <see cref="MuHelperBlobCodec.UpgradedDefaultHuntingRange"/> (<c>6</c>).
/// Runs in a single PostgreSQL transaction before players enter and records a season-scoped
/// marker file only after commit.
/// </summary>
public static class HuntingRangeZeroToSixMigration
{
    /// <summary>Unique identifier for this one-time migration.</summary>
    public const string MigrationId = "hunting-range-0-to-6-v1";

    /// <summary>
    /// PostgreSQL UPDATE statement matching <see cref="MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix"/>.
    /// <c>get_byte</c> and <c>set_byte</c> are 0-indexed, matching C# array indexing.
    /// </summary>
    public static readonly string UpdateSql =
        $"UPDATE data.\"Character\" " +
        $"SET \"MuHelperConfiguration\" = set_byte(\"MuHelperConfiguration\", {MuHelperBlobCodec.RangeFlagsOffset}, " +
        $"(get_byte(\"MuHelperConfiguration\", {MuHelperBlobCodec.RangeFlagsOffset}) & 240) | {MuHelperBlobCodec.UpgradedDefaultHuntingRange}) " +
        $"WHERE \"MuHelperConfiguration\" IS NOT NULL " +
        $"AND octet_length(\"MuHelperConfiguration\") >= {MuHelperBlobCodec.BlobLength} " +
        $"AND (get_byte(\"MuHelperConfiguration\", {MuHelperBlobCodec.RangeFlagsOffset}) & 15) = 0;";

    /// <summary>
    /// Resolves the season- and database-scoped marker file path.
    /// </summary>
    /// <param name="baseDirectory">Application base directory.</param>
    /// <param name="season">Season instance name (e.g. <c>season6</c>).</param>
    /// <param name="databaseName">Optional database name to avoid cross-database collisions.</param>
    /// <returns>The full path to the marker file.</returns>
    public static string ResolveMarkerPath(string baseDirectory, string? season, string? databaseName = null)
    {
        var safeSeason = SanitizeSegment(string.IsNullOrWhiteSpace(season) ? "default" : season);
        var suffix = string.Empty;
        if (!string.IsNullOrWhiteSpace(databaseName))
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(databaseName.Trim().ToLowerInvariant()));
            suffix = "-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        }

        return Path.Combine(baseDirectory, "data", "migrations", $"{MigrationId}-{safeSeason}{suffix}.done");
    }

    /// <summary>
    /// Runs the one-time hunting-range upgrade against PostgreSQL in a single transaction,
    /// writing the season-scoped marker file only after the transaction commits.
    /// </summary>
    /// <param name="connectionString">Season PostgreSQL connection string.</param>
    /// <param name="season">Current season instance name.</param>
    /// <param name="baseDirectory">Application base directory for marker storage.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of character rows upgraded, or <c>0</c> if already applied.</returns>
    public static Task<int> EnsureAppliedAsync(
        string connectionString,
        string? season,
        string baseDirectory,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(0);
        }

        string? databaseName = null;
        try
        {
            databaseName = new NpgsqlConnectionStringBuilder(connectionString).Database;
        }
        catch (ArgumentException)
        {
            // Keep databaseName null if the caller supplied a non-standard string.
        }

        var markerPath = ResolveMarkerPath(baseDirectory, season, databaseName);

        return EnsureAppliedAsync(
            async ct =>
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync(ct).ConfigureAwait(false);
                await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
                try
                {
                    await using var cmd = new NpgsqlCommand(UpdateSql, conn, tx);
                    var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    return affected;
                }
                catch
                {
                    try
                    {
                        await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Original exception takes precedence.
                    }

                    throw;
                }
            },
            markerPath,
            logger,
            cancellationToken);
    }

    /// <summary>
    /// Executes <paramref name="executeAtomicUpdateAsync"/> only when <paramref name="markerPath"/> does not exist,
    /// and writes the marker atomically only after the delegate succeeds.
    /// </summary>
    /// <param name="executeAtomicUpdateAsync">Delegate that executes the atomic update and returns rows changed.</param>
    /// <param name="markerPath">Path to the completion marker file.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of rows upgraded, or <c>0</c> if the marker already exists.</returns>
    public static async Task<int> EnsureAppliedAsync(
        Func<CancellationToken, Task<int>> executeAtomicUpdateAsync,
        string markerPath,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executeAtomicUpdateAsync);
        ArgumentException.ThrowIfNullOrWhiteSpace(markerPath);

        if (File.Exists(markerPath))
        {
            return 0;
        }

        var upgraded = await executeAtomicUpdateAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            WriteMarkerAtomically(markerPath, upgraded);
        }
        catch (IOException ex)
        {
            logger?.LogWarning(ex, "Upgraded {Count} character MU Helper hunting range(s) from 0 to 6, but could not write marker {MarkerPath}. The SQL update is idempotent and will affect 0 rows on next start.", upgraded, markerPath);
        }

        if (upgraded > 0)
        {
            logger?.LogInformation("One-time migration {MigrationId}: upgraded {Count} character MU Helper hunting range(s) from 0 to {TargetRange}.", MigrationId, upgraded, MuHelperBlobCodec.UpgradedDefaultHuntingRange);
        }

        return upgraded;
    }

    private static void WriteMarkerAtomically(string markerPath, int upgradedCount)
    {
        var directory = Path.GetDirectoryName(markerPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tmpPath = markerPath + ".tmp";
        var content = $"{MigrationId} appliedUtc={DateTimeOffset.UtcNow:O} upgraded={upgradedCount}{Environment.NewLine}";
        File.WriteAllText(tmpPath, content, Encoding.UTF8);
        File.Move(tmpPath, markerPath, overwrite: true);
    }

    private static string SanitizeSegment(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "default";
    }
}
