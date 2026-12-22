// <copyright file="WorldDataMoveGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.IO;
using System.Threading;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// Reads whether HNMO 1.0.9 (or later) already moved the world data of Season 6.3 out of the shared database.
/// This version would go on with the old rows then, and everything played since the move would be missing. So it must
/// not start on such a database. The check only reads.
/// </summary>
public static class WorldDataMoveGuard
{
    private const string MovedSql = "SELECT EXISTS (SELECT 1 FROM hnmo.hnmo_split_migration WHERE status = 'completed');";

    /// <summary>
    /// Returns whether the shared database has the record of a completed move.
    /// </summary>
    /// <param name="ownerConnectionString">The connection string of this program's database, of any season.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/>, if the data was moved; <see langword="false"/>, if it wasn't, or if the database or the record table doesn't exist.</returns>
    /// <exception cref="DatabaseCheckFailedException">The database couldn't be read, so it isn't known.</exception>
    public static async Task<bool> IsMovedAsync(string ownerConnectionString, CancellationToken cancellationToken = default)
    {
        var builder = new NpgsqlConnectionStringBuilder(ownerConnectionString) { Pooling = false };
        builder.Database = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        try
        {
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(MovedSql, connection);
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
        {
            return false;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or IOException or System.Net.Sockets.SocketException)
        {
            throw new DatabaseCheckFailedException("Couldn't read whether a newer version moved the world data.", ex, (ex as PostgresException)?.SqlState);
        }
    }
}
