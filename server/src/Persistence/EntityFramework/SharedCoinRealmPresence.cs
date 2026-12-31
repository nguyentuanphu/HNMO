// <copyright file="SharedCoinRealmPresence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Npgsql;

/// <summary>
/// The mark in the shared database that a season's program runs: a shared advisory lock on a connection of its own.
/// PostgreSQL removes it by itself when the program ends or crashes.
/// </summary>
/// <param name="sharedConnectionString">The connection string of the shared database.</param>
/// <param name="realm">The season.</param>
/// <param name="resolveSharedConnectionString">Optional resolver returning the current shared connection string after live credential changes.</param>
public sealed class SharedCoinRealmPresence(string sharedConnectionString, string realm, Func<string>? resolveSharedConnectionString = null) : IAsyncDisposable
{
    // Longer than SharedCoinLeftoverRecovery.RealmLimit: a pass that is just settling this season's leftovers ends first.
    private const int LockTimeoutMilliseconds = 20_000;

    private NpgsqlConnection? _connection;

    /// <summary>Sets the mark, or sets it again when its connection was lost.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task EnsureHeldAsync(CancellationToken cancellationToken)
    {
        if (this._connection is { } held)
        {
            try
            {
                await using var check = new NpgsqlCommand("SELECT 1", held);
                await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                this._connection = null;
                await held.DisposeAsync().ConfigureAwait(false);
            }
        }

        var connection = new NpgsqlConnection(SharedCoinLeftoverRecovery.Direct(resolveSharedConnectionString?.Invoke() ?? sharedConnectionString));
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var timeout = new NpgsqlCommand($"SET lock_timeout = '{LockTimeoutMilliseconds}ms'", connection))
            {
                await timeout.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var take = new NpgsqlCommand("SELECT pg_advisory_lock_shared(@key)", connection) { CommandTimeout = (LockTimeoutMilliseconds / 1000) + 5 };
            take.Parameters.AddWithValue("key", SharedCoinGid.RunningLockKey(realm));
            await take.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            this._connection = connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._connection is { } connection)
        {
            this._connection = null;
            try
            {
                if (connection.State == System.Data.ConnectionState.Open)
                {
                    await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", connection) { CommandTimeout = 3 };
                    await unlock.ExecuteNonQueryAsync().ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort explicit unlock before closing; PostgreSQL also releases the lock on socket close.
            }

            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
