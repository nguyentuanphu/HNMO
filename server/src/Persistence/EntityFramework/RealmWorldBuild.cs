// <copyright file="RealmWorldBuild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

/// <summary>
/// Building the world in the own database of a season: the mark which tells an interrupted build from a finished world, and
/// the removal of an interrupted one. See <see cref="RealmWorldProbe"/>.
/// </summary>
public static class RealmWorldBuild
{
    private const string LockPurpose = "world-build";

    /// <summary>Runs an action while no other program builds a world in the same database; it waits for the other one.</summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="action">The action. It must read the state of the database itself: the other program may have finished it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task WithLockAsync(string connectionString, Func<Task> action, CancellationToken cancellationToken = default)
    {
        // The other program may need minutes, more than the usual timeout of a command.
        var lockConnectionString = new NpgsqlConnectionStringBuilder(DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(connectionString))
        {
            CommandTimeout = 600,
        }.ConnectionString;
        return DatabaseMigrationLockKey.WithLockAsync(connectionString, LockPurpose, _ => action(), cancellationToken, lockConnectionString);
    }

    /// <summary>Marks the database: its world is being built now.</summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="false"/>, when the database user may not do it (a database of another owner).</returns>
    public static async Task<bool> MarkAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        try
        {
            await ExecuteAsync(connectionString, name => $"COMMENT ON DATABASE {name} IS '{RealmWorldProbe.BuildingMark}';", cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return false;
        }
    }

    /// <summary>Removes the mark, when there is one; another comment stays.</summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static async Task ClearMarkAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(connectionString));
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand("SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = @name;", connection))
        {
            command.Parameters.AddWithValue("name", GetDatabaseName(connectionString));
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not RealmWorldProbe.BuildingMark)
            {
                return;
            }
        }

        await ExecuteAsync(connectionString, name => $"COMMENT ON DATABASE {name} IS NULL;", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a database whose build was interrupted. The state is read again just before, and a database which another
    /// program uses isn't deleted. Call it within <see cref="WithLockAsync"/>.
    /// </summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The database isn't an interrupted build.</exception>
    public static async Task DropInterruptedAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        const int MaxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var state = await RealmWorldProbe.InspectAsync(connectionString, cancellationToken).ConfigureAwait(false);
            if (state != RealmWorldState.Interrupted)
            {
                throw new InvalidOperationException($"The database isn't deleted, because its state is '{state}'.");
            }

            NpgsqlConnection.ClearAllPools();
            try
            {
                await ExecuteAsync(connectionString, name => $"DROP DATABASE {name};", cancellationToken).ConfigureAwait(false);
                PostgresBootstrap.InvalidateSharedSchemaCache(connectionString);
                return;
            }
            catch (PostgresException ex) when (attempt < MaxAttempts && ex.SqlState == PostgresErrorCodes.ObjectInUse)
            {
                // PostgreSQL may still be closing the sessions of the program which ended.
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static string GetDatabaseName(string connectionString)
        => new NpgsqlConnectionStringBuilder(connectionString).Database is { Length: > 0 } name
            ? name
            : throw new ArgumentException("The connection string has no database.", nameof(connectionString));

    private static async Task ExecuteAsync(string connectionString, Func<string, string> getSql, CancellationToken cancellationToken)
    {
        var quotedName = "\"" + GetDatabaseName(connectionString).Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        await using var connection = new NpgsqlConnection(DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(connectionString));
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(getSql(quotedName), connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
