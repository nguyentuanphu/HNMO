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
    public static async Task<int> SettleAsync(string host, int port, string username, string password, IReadOnlyCollection<string> existingDatabases, CancellationToken cancellationToken)
    {
        if (!existingDatabases.Contains(DatabaseRestoreCoordinator.MainDatabaseName))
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
        List<string> open;
        try
        {
            connected = await OpenAsync(connectionString, DatabaseRestoreCoordinator.MainDatabaseName, cancellationToken).ConfigureAwait(false);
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
        foreach (var gid in open)
        {
            bool hasReceipt;
            try
            {
                hasReceipt = await HasReceiptAsync(connectionString, gid, existingDatabases, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                throw new InvalidOperationException(
                    "A coin purchase is still open and its season's database gives no answer, so nothing was restored. Start the server once, wait two minutes, then restore again. / Còn một giao dịch xu chưa xong và cơ sở dữ liệu của mùa đó không trả lời, nên chưa khôi phục gì. Hãy mở server một lần, chờ hai phút rồi khôi phục lại.",
                    ex);
            }

            // The identifier was checked by ReadGid: lower-case letters, digits, '-', '_' and ':' only.
            await using var finish = new NpgsqlCommand($"{(hasReceipt ? "COMMIT" : "ROLLBACK")} PREPARED '{gid}'", shared);
            await finish.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return open.Count;
    }

    /// <summary>Reads the season and the operation from the identifier of an open coin change.</summary>
    /// <param name="gid">The identifier, <c>hnmo:season:operation</c>.</param>
    /// <returns>Both; <c>null</c> when it isn't one of HNMO.</returns>
    internal static (string Season, Guid Operation)? ReadGid(string gid)
    {
        var parts = gid.Split(':');
        return parts.Length == 3 && parts[0] == "hnmo" && HnmoSeasonInstance.IsKnown(parts[1])
            && parts[1].All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            && Guid.TryParseExact(parts[2], "N", out var operation)
            ? (parts[1], operation) : null;
    }

    private static async Task<List<string>> ListAsync(NpgsqlConnection shared, CancellationToken cancellationToken)
    {
        var result = new List<string>();
        await using var command = new NpgsqlCommand("SELECT gid FROM pg_prepared_xacts WHERE database = current_database() ORDER BY prepared", shared);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static async Task<bool> HasReceiptAsync(NpgsqlConnectionStringBuilder connectionString, string gid, IReadOnlyCollection<string> existingDatabases, CancellationToken cancellationToken)
    {
        var (season, operation) = ReadGid(gid) ?? throw new InvalidOperationException("The open change isn't a coin change of HNMO.");
        var database = HnmoSeasonInstance.DatabaseNameFor(season, DatabaseRestoreCoordinator.MainDatabaseName, splitSeasonSix: true);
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
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
