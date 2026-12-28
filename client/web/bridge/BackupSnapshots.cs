// <copyright file="BackupSnapshots.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace HNMO.Web;

/// <summary>
/// The state of all HNMO databases at one moment, for a backup while the games run. Coins and accounts are in the shared
/// database, items and characters in the seasons' databases, so all of them must be read as of the same moment.
/// <para>
/// A table lock on the shared accounts makes that moment. PostgreSQL grants it only when no coin change is open between
/// the shared database and a season (an open one keeps its own lock on that table), and holds new coin changes and new
/// accounts back while each database fixes its state. Then the lock goes, and pg_dump reads the fixed states as long as
/// it needs. No season has to answer. The lock belongs to a database connection: it ends with a crashed launcher, and
/// PostgreSQL ends it itself when the launcher freezes.
/// </para>
/// </summary>
internal sealed class BackupSnapshots : IAsyncDisposable
{
    private static readonly string[] SharedTables = ["data.\"Account\"", "data.\"HnmoArenaAccount\""];

    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private readonly List<NpgsqlConnection> _holders = [];

    private BackupSnapshots()
    {
    }

    /// <summary>Gets a value indicating whether coins and items agree in the fixed states.</summary>
    public bool CoinsAgree { get; private set; }

    /// <summary>Fixes the state of the databases. It never fails because of a database: without a hold it says so.</summary>
    /// <param name="port">The port of PostgreSQL.</param>
    /// <param name="password">The password of the database user.</param>
    /// <param name="databases">The databases of the backup.</param>
    /// <param name="limits">The time limits; <c>null</c> for the normal ones.</param>
    /// <param name="cancellationToken">Ends the backup.</param>
    /// <returns>The fixed states; dispose them when the dumps are done.</returns>
    public static async Task<BackupSnapshots> TakeAsync(int port, string password, IReadOnlyList<string> databases, BackupBarrierLimits? limits, CancellationToken cancellationToken, string? sharedDatabase = null)
    {
        limits ??= new BackupBarrierLimits();
        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = port,
            Username = "postgres",
            Password = password,
            Pooling = false,
            Timeout = 5,
            CommandTimeout = 10,
            CancellationTimeout = 500,
        };
        var watch = Stopwatch.StartNew();
        do
        {
            if (await TryTakeAsync(connectionString, databases, limits, hold: true, cancellationToken, sharedDatabase).ConfigureAwait(false) is { } held)
            {
                return held;
            }

            await Task.Delay(limits.RetryPause, cancellationToken).ConfigureAwait(false);
        }
        while (watch.Elapsed < limits.Total);

        return await TryTakeAsync(connectionString, databases, limits, hold: false, cancellationToken, sharedDatabase).ConfigureAwait(false)
            ?? new BackupSnapshots();
    }

    /// <summary>Gets the identifier of a database's fixed state for <c>pg_dump --snapshot</c>.</summary>
    /// <param name="database">The database.</param>
    /// <returns>The identifier; <c>null</c> when its state isn't fixed.</returns>
    public string? IdFor(string database) => this._ids.GetValueOrDefault(database);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var holder in this._holders)
        {
            await holder.DisposeAsync().ConfigureAwait(false);
        }

        this._holders.Clear();
    }

    private static async Task<BackupSnapshots?> TryTakeAsync(
        NpgsqlConnectionStringBuilder connectionString,
        IReadOnlyList<string> databases,
        BackupBarrierLimits limits,
        bool hold,
        CancellationToken cancellationToken,
        string? sharedDatabase = null)
    {
        var result = new BackupSnapshots();
        try
        {
            // Everything slow comes before the lock.
            foreach (var database in databases)
            {
                result._holders.Add(await OpenAsync(connectionString, database, cancellationToken).ConfigureAwait(false));
            }

            var gateDb = string.IsNullOrWhiteSpace(sharedDatabase)
                ? (databases.FirstOrDefault() ?? DatabaseRestoreCoordinator.MainDatabaseName)
                : sharedDatabase.Trim();
            await using var gate = hold ? await OpenAsync(connectionString, gateDb, cancellationToken).ConfigureAwait(false) : null;
            if (gate is not null)
            {
                await LockSharedTablesAsync(gate, limits, cancellationToken).ConfigureAwait(false);
            }

            // Only now: a state fixed before the lock could miss a coin change which another database already has.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(limits.SnapshotWait);
            var ids = await Task.WhenAll(result._holders.Select(holder => FixStateAsync(holder, limit.Token))).ConfigureAwait(false);
            for (var i = 0; i < databases.Count; i++)
            {
                result._ids[databases[i]] = ids[i];
            }

            if (gate is not null)
            {
                // An answer proves that the lock was there the whole time; PostgreSQL may have ended it (IdleLimit).
                await ExecuteAsync(gate, "COMMIT", cancellationToken).ConfigureAwait(false);
                result.CoinsAgree = true;
            }

            return result;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await result.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await result.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task LockSharedTablesAsync(NpgsqlConnection gate, BackupBarrierLimits limits, CancellationToken cancellationToken)
    {
        var tables = new List<string>();
        foreach (var table in SharedTables)
        {
            await using var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", gate);
            exists.Parameters.AddWithValue("table", table);
            if (await exists.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                tables.Add(table);
            }
        }

        await ExecuteAsync(gate, "BEGIN", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(gate, $"SET LOCAL lock_timeout = {Milliseconds(limits.LockWait)}", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(gate, $"SET LOCAL idle_in_transaction_session_timeout = {Milliseconds(limits.IdleLimit)}", cancellationToken).ConfigureAwait(false);
        if (tables.Count > 0)
        {
            await ExecuteAsync(gate, $"LOCK TABLE {string.Join(", ", tables)} IN SHARE MODE", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<string> FixStateAsync(NpgsqlConnection holder, CancellationToken cancellationToken)
    {
        await ExecuteAsync(holder, "BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(holder, "SET LOCAL idle_in_transaction_session_timeout = 0", cancellationToken).ConfigureAwait(false);
        await using var export = new NpgsqlCommand("SELECT pg_export_snapshot()", holder);
        return (string)(await export.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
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

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Milliseconds(TimeSpan time) => ((int)time.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
}
