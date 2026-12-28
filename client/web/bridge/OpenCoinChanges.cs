// <copyright file="OpenCoinChanges.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Npgsql;

namespace HNMO.Web;

/// <summary>
/// Coin changes between the shared database and a season which a stopped program left open. PostgreSQL can't replace a
/// database that has one, so a restore settles them first, by the receipt in the season's database, as the server does.
/// </summary>
internal static class OpenCoinChanges
{
    /// <summary>Settles all of them. Only while no game program runs.</summary>
    /// <param name="host">The address of PostgreSQL.</param>
    /// <param name="port">The port of PostgreSQL.</param>
    /// <param name="username">The database user.</param>
    /// <param name="password">The password of the database user.</param>
    /// <param name="existingDatabases">The databases of HNMO which exist.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>How many were settled.</returns>
    /// <exception cref="InvalidOperationException">The outcome of one can't be read; it stays open and nothing else may be changed.</exception>
    public static async Task<int> SettleAsync(string host, int port, string username, string password, IReadOnlyCollection<string> existingDatabases, CancellationToken cancellationToken, string? mainDatabase = null)
    {
        var baseName = HnmoSeasonInstance.NormalizeBaseDatabaseName(mainDatabase);
        if (!existingDatabases.Contains(baseName))
        {
            return 0;
        }

        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Username = username,
            Password = password,
            Pooling = false,
            Timeout = 10,
            CommandTimeout = 30,
        };
        NpgsqlConnection? connected = null;
        List<PreparedTransactionRow> open;
        try
        {
            connected = await OpenAsync(connectionString, baseName, cancellationToken).ConfigureAwait(false);
            open = await ListAsync(connected, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            if (connected is not null)
            {
                await connected.DisposeAsync().ConfigureAwait(false);
            }

            throw new InvalidOperationException(
                "The database gives no answer, so nothing was restored. Restart HNMO, then restore again. / Cơ sở dữ liệu không trả lời, nên chưa khôi phục gì. Hãy khởi động lại HNMO rồi khôi phục lại.",
                ex);
        }

        await using var shared = connected;
        foreach (var item in open)
        {
            bool hasReceipt;
            try
            {
                hasReceipt = await HasReceiptAsync(connectionString, item.Gid, existingDatabases, baseName, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                throw new InvalidOperationException(
                    "A coin purchase is still open and its season's database gives no answer, so nothing was restored. Start the server once, wait two minutes, then restore again. / Còn một giao dịch xu chưa xong và cơ sở dữ liệu của mùa đó không trả lời, nên chưa khôi phục gì. Hãy mở server một lần, chờ hai phút rồi khôi phục lại.",
                    ex);
            }

            await FinishPreparedAsync(shared, item, hasReceipt, cancellationToken).ConfigureAwait(false);
        }

        return open.Count;
    }

    /// <summary>
    /// Settles open coin changes left by stopped seasons or previous database logins before new season processes start.
    /// Uses advisory locks so any season currently running is left untouched.
    /// </summary>
    /// <param name="host">The PostgreSQL host.</param>
    /// <param name="port">The PostgreSQL port.</param>
    /// <param name="username">The owner database user.</param>
    /// <param name="password">The password of the owner user.</param>
    /// <param name="mainDatabase">The shared main database name (default <c>hnmo</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many prepared coin changes were settled.</returns>
    public static async Task<int> SettleStoppedOnLaunchAsync(
        string host,
        int port,
        string username,
        string password,
        string mainDatabase,
        CancellationToken cancellationToken)
    {
        var baseName = string.IsNullOrWhiteSpace(mainDatabase) ? DatabaseRestoreCoordinator.MainDatabaseName : mainDatabase;
        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Username = username,
            Password = password,
            Pooling = false,
            Timeout = 5,
            CommandTimeout = 10,
        };

        await using var shared = await OpenAsync(connectionString, baseName, cancellationToken).ConfigureAwait(false);
        var open = await ListAsync(shared, cancellationToken).ConfigureAwait(false);
        if (open.Count == 0)
        {
            return 0;
        }

        var candidateDbs = new[]
        {
            baseName,
            HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, baseName, splitSeasonSix: true),
            HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonNine, baseName, splitSeasonSix: true),
            HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Arena, baseName, splitSeasonSix: true),
            HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, baseName, splitSeasonSix: true),
        }.Distinct(StringComparer.Ordinal).ToArray();

        var existingDatabases = new HashSet<string>(StringComparer.Ordinal);
        await using (var dbCmd = new NpgsqlCommand("SELECT datname FROM pg_database WHERE datname = ANY(@names);", shared))
        {
            dbCmd.Parameters.AddWithValue("names", candidateDbs);
            await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existingDatabases.Add(reader.GetString(0));
            }
        }

        var settled = 0;
        foreach (var group in open.GroupBy(item => ReadGid(item.Gid)?.Season ?? string.Empty, StringComparer.Ordinal))
        {
            if (group.Key.Length == 0)
            {
                continue;
            }

            if (!await TryAdvisoryLockAsync(shared, SharedCoinLockKeys.Running(group.Key), cancellationToken).ConfigureAwait(false)
                || !await TryAdvisoryLockAsync(shared, SharedCoinLockKeys.Recovery(group.Key), cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            foreach (var item in group)
            {
                if (!item.CanSettle && !item.CanSetRole)
                {
                    continue;
                }

                if (!await TryAdvisoryLockAsync(shared, SharedCoinLockKeys.Operation(item.Gid), cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                try
                {
                    var hasReceipt = await HasReceiptAsync(connectionString, item.Gid, existingDatabases, baseName, cancellationToken).ConfigureAwait(false);
                    await FinishPreparedAsync(shared, item, hasReceipt, cancellationToken).ConfigureAwait(false);
                    settled++;
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is NpgsqlException or InvalidOperationException or TimeoutException)
                {
                    // Missing realm DB or busy operation: keep prepared rather than guessing.
                }
            }
        }

        return settled;
    }

    /// <summary>Reads the season and the operation from the identifier of an open coin change.</summary>
    /// <param name="gid">The identifier, <c>hnmo:season:operation</c>.</param>
    /// <returns>Both; <c>null</c> when it isn't one of HNMO.</returns>
    internal static (string Season, Guid Operation)? ReadGid(string gid)
    {
        var parts = gid.Split(':');
        return parts.Length == 3 && parts[0] == "hnmo"
            && (HnmoSeasonInstance.IsKnown(parts[1]) || string.Equals(parts[1], "shared", StringComparison.Ordinal))
            && parts[1].All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            && Guid.TryParseExact(parts[2], "N", out var operation)
            ? (parts[1], operation) : null;
    }

    private static async Task<List<PreparedTransactionRow>> ListAsync(NpgsqlConnection shared, CancellationToken cancellationToken)
    {
        var result = new List<PreparedTransactionRow>();
        await using var command = new NpgsqlCommand(
            """
            SELECT gid,
                   owner::text,
                   (owner = current_user OR EXISTS (SELECT 1 FROM pg_roles r WHERE r.rolname = current_user AND r.rolsuper)) AS can_settle,
                   pg_has_role(current_user, owner, 'SET') AS can_set_role
            FROM pg_prepared_xacts
            WHERE database = current_database()
            ORDER BY prepared;
            """,
            shared);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new PreparedTransactionRow(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
        }

        return result;
    }

    private static async Task FinishPreparedAsync(NpgsqlConnection shared, PreparedTransactionRow item, bool hasReceipt, CancellationToken cancellationToken)
    {
        var sql = $"{(hasReceipt ? "COMMIT" : "ROLLBACK")} PREPARED '{item.Gid}'";
        if (item.CanSettle)
        {
            try
            {
                await using var finish = new NpgsqlCommand(sql, shared);
                await finish.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedObject)
            {
                // Already settled concurrently.
            }

            return;
        }

        if (!item.CanSetRole)
        {
            throw new InvalidOperationException(
                $"Open coin change '{item.Gid}' belongs to login '{item.Owner}' and cannot be settled by current login.");
        }

        var escapedOwner = item.Owner.Replace("\"", "\"\"", StringComparison.Ordinal);
        await using (var setRole = new NpgsqlCommand($"SET ROLE \"{escapedOwner}\";", shared))
        {
            await setRole.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            try
            {
                await using var finish = new NpgsqlCommand(sql, shared);
                await finish.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedObject)
            {
                // Already settled concurrently.
            }
        }
        finally
        {
            await using var resetRole = new NpgsqlCommand("RESET ROLE;", shared);
            await resetRole.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task<bool> TryAdvisoryLockAsync(NpgsqlConnection connection, long key, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key);", connection);
        cmd.Parameters.AddWithValue("key", key);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static Task<bool> HasReceiptAsync(NpgsqlConnectionStringBuilder connectionString, string gid, IReadOnlyCollection<string> existingDatabases, CancellationToken cancellationToken)
        => HasReceiptAsync(connectionString, gid, existingDatabases, DatabaseRestoreCoordinator.MainDatabaseName, cancellationToken);

    private static async Task<bool> HasReceiptAsync(NpgsqlConnectionStringBuilder connectionString, string gid, IReadOnlyCollection<string> existingDatabases, string baseDatabase, CancellationToken cancellationToken)
    {
        var (season, operation) = ReadGid(gid) ?? throw new InvalidOperationException("The open change isn't a coin change of HNMO.");
        var database = string.Equals(season, "shared", StringComparison.Ordinal)
            ? baseDatabase
            : HnmoSeasonInstance.DatabaseNameFor(season, baseDatabase, splitSeasonSix: true);
        if (!existingDatabases.Contains(database))
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The database {database} doesn't exist."));
        }

        await using var connection = await OpenAsync(connectionString, database, cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // The lock waits for a commit which PostgreSQL still finishes although its program is gone: after it, "no receipt" is certain.
        await using (var wait = new NpgsqlCommand("SET LOCAL lock_timeout = '10s'; LOCK TABLE data.\"AssetOperation\" IN SHARE MODE", connection, transaction))
        {
            await wait.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var read = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM data.\"AssetOperation\" WHERE \"Id\" = @id)", connection, transaction);
        read.Parameters.AddWithValue("id", operation);
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<NpgsqlConnection> OpenAsync(NpgsqlConnectionStringBuilder connectionString, string database, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString.ConnectionString) { Database = database }.ConnectionString);
        Task? openTask = null;
        try
        {
            openTask = connection.OpenAsync(cancellationToken);
            await openTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            if (openTask is { IsCompleted: false })
            {
                _ = openTask.ContinueWith(
                    static (completed, state) =>
                    {
                        _ = completed.Exception;
                        try
                        {
                            ((NpgsqlConnection)state!).Dispose();
                        }
                        catch
                        {
                        }
                    },
                    connection,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            else
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    private readonly record struct PreparedTransactionRow(string Gid, string Owner, bool CanSettle, bool CanSetRole);
}
