// <copyright file="HuntingRangeZeroToSixMigration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.MuHelper;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// One-time 1.1.0 startup migration that upgrades saved MU Helper blobs whose hunting range
/// (low nibble of byte <see cref="MuHelperBlobCodec.RangeFlagsOffset"/>) is strictly <c>0</c>
/// to <see cref="MuHelperBlobCodec.UpgradedDefaultHuntingRange"/> (<c>6</c>).
/// Runs in a single PostgreSQL transaction with an advisory lock and stores its completion
/// marker inside the season database (<c>data."OneTimeDataMigrations"</c>) so replacing the
/// program folder never causes it to run again.
/// </summary>
public static class HuntingRangeZeroToSixMigration
{
    /// <summary>Unique identifier for this one-time migration.</summary>
    public const string MigrationId = "hunting-range-0-to-6-v1";

    /// <summary>Ensures the lightweight one-time data migration ledger table exists in the season DB.</summary>
    public const string EnsureMarkerTableSql =
        "CREATE TABLE IF NOT EXISTS data.\"OneTimeDataMigrations\" (" +
        "\"Id\" text PRIMARY KEY, " +
        "\"AppliedUtc\" timestamptz NOT NULL, " +
        "\"AffectedRows\" integer NOT NULL);";

    /// <summary>Serializes concurrent startups running the same migration within the transaction.</summary>
    public const string AdvisoryLockSql =
        "SELECT pg_advisory_xact_lock(hashtext(@id));";

    /// <summary>Checks whether this migration has already been recorded in the season database.</summary>
    public const string CheckMarkerSql =
        "SELECT 1 FROM data.\"OneTimeDataMigrations\" WHERE \"Id\" = @id LIMIT 1;";

    /// <summary>Records completion in the same transaction as the UPDATE.</summary>
    public const string InsertMarkerSql =
        "INSERT INTO data.\"OneTimeDataMigrations\" (\"Id\", \"AppliedUtc\", \"AffectedRows\") " +
        "VALUES (@id, now(), @affected);";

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
    /// Runs the one-time hunting-range upgrade against PostgreSQL in a single locked transaction,
    /// recording the marker inside the season database in that same transaction.
    /// Never throws on failure: logs an error and returns <c>0</c> so the server still starts and retries next time.
    /// </summary>
    /// <param name="connectionString">Season PostgreSQL connection string.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of character rows upgraded, or <c>0</c> if already applied or failed.</returns>
    public static Task<int> EnsureAppliedAsync(
        string connectionString,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(0);
        }

        return TryRunSafelyAsync(
            async ct =>
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync(ct).ConfigureAwait(false);
                await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
                try
                {
                    await using (var lockCmd = new NpgsqlCommand(AdvisoryLockSql, conn, tx))
                    {
                        lockCmd.Parameters.AddWithValue("id", MigrationId);
                        _ = await lockCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await using (var ensureCmd = new NpgsqlCommand(EnsureMarkerTableSql, conn, tx))
                    {
                        _ = await ensureCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await using (var checkCmd = new NpgsqlCommand(CheckMarkerSql, conn, tx))
                    {
                        checkCmd.Parameters.AddWithValue("id", MigrationId);
                        if (await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
                        {
                            await tx.CommitAsync(ct).ConfigureAwait(false);
                            return 0;
                        }
                    }

                    int affected;
                    await using (var updateCmd = new NpgsqlCommand(UpdateSql, conn, tx))
                    {
                        affected = await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await using (var insertCmd = new NpgsqlCommand(InsertMarkerSql, conn, tx))
                    {
                        insertCmd.Parameters.AddWithValue("id", MigrationId);
                        insertCmd.Parameters.AddWithValue("affected", affected);
                        _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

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
            logger,
            cancellationToken);
    }

    /// <summary>
    /// Executes a migration delegate safely so a failure logs an error instead of aborting server startup.
    /// </summary>
    /// <param name="executeTransactionAsync">Delegate executing the locked DB transaction (update + marker insert).</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of rows upgraded, or <c>0</c> if already applied or failed.</returns>
    public static async Task<int> TryRunSafelyAsync(
        Func<CancellationToken, Task<int>> executeTransactionAsync,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executeTransactionAsync);

        try
        {
            var upgraded = await executeTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (upgraded > 0)
            {
                logger?.LogInformation(
                    "One-time migration {MigrationId}: upgraded {Count} character MU Helper hunting range(s) from 0 to {TargetRange}.",
                    MigrationId,
                    upgraded,
                    MuHelperBlobCodec.UpgradedDefaultHuntingRange);
            }

            return upgraded;
        }
        catch (Exception ex)
        {
            logger?.LogError(
                ex,
                "One-time migration {MigrationId} failed; server startup will continue and retry on the next start.",
                MigrationId);
            return 0;
        }
    }
}
