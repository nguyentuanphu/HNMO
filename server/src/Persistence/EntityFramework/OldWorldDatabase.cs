// <copyright file="OldWorldDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// The databases of a world which were set aside when the Season 6.3 data moved. Nothing reads them, and nothing deletes them
/// without the host's click; they are listed with their size and date.
/// </summary>
public static class OldWorldDatabase
{
    private const string Infix = "_old_";

    private const string StampFormat = "yyyyMMddHHmmss";

    /// <summary>PostgreSQL cuts longer names off silently.</summary>
    private const int MaximumNameLength = 63;

    /// <summary>Gets the name under which a database is set aside.</summary>
    /// <param name="database">The database.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The name, e.g. <c>hnmo_s6_old_20261222120000</c>.</returns>
    public static string NameFor(string database, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        var suffix = Infix + nowUtc.ToString(StampFormat, CultureInfo.InvariantCulture);
        if (database.Length + suffix.Length > MaximumNameLength)
        {
            throw new InvalidOperationException($"The name of the database '{database}' is too long to set it aside.");
        }

        return database + suffix;
    }

    /// <summary>Gets when a database was set aside.</summary>
    /// <param name="name">The name of a database.</param>
    /// <param name="database">The database which was set aside.</param>
    /// <returns>The time (UTC), or <c>null</c> when the name isn't one of <see cref="NameFor"/>.</returns>
    public static DateTime? SetAsideAt(string name, string database)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        var prefix = database + Infix;
        return name.StartsWith(prefix, StringComparison.Ordinal)
            && DateTime.TryParseExact(name[prefix.Length..], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? time
            : null;
    }

    /// <summary>Lists the databases which were set aside, the newest first.</summary>
    /// <param name="connectionString">A connection string to the same PostgreSQL server.</param>
    /// <param name="databases">The databases whose old copies are listed, e.g. <c>hnmo</c> and <c>hnmo_s6</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The databases.</returns>
    public static async Task<IReadOnlyList<OldWorldDatabaseInfo>> ListAsync(string connectionString, IReadOnlyCollection<string> databases, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databases);
        await using var conn = await OpenMaintenanceAsync(connectionString, cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT datname::text, pg_database_size(oid) FROM pg_database WHERE NOT datistemplate;";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<OldWorldDatabaseInfo>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            foreach (var database in databases)
            {
                if (SetAsideAt(name, database) is { } time)
                {
                    result.Add(new OldWorldDatabaseInfo(name, database, time, reader.GetInt64(1)));
                    break;
                }
            }
        }

        result.Sort(static (a, b) => b.SetAsideAtUtc.CompareTo(a.SetAsideAtUtc));
        return result;
    }

    /// <summary>Deletes one database which was set aside. Every other name is refused.</summary>
    /// <param name="connectionString">A connection string to the same PostgreSQL server.</param>
    /// <param name="name">The name, as <see cref="ListAsync"/> gives it.</param>
    /// <param name="databases">The databases whose old copies may be deleted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it was deleted; <c>false</c>, if there is no such old copy.</returns>
    public static async Task<bool> DeleteAsync(string connectionString, string name, IReadOnlyCollection<string> databases, CancellationToken cancellationToken = default)
    {
        foreach (var old in await ListAsync(connectionString, databases, cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(old.Name, name, StringComparison.Ordinal))
            {
                await using var conn = await OpenMaintenanceAsync(connectionString, cancellationToken).ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"DROP DATABASE {Quote(old.Name)};";
                cmd.CommandTimeout = 0;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }

    /// <summary>Renames a database which nobody uses, so that it is kept as an old copy.</summary>
    /// <param name="connectionString">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new name.</returns>
    internal static async Task<string> SetAsideAsync(string connectionString, CancellationToken cancellationToken)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        await using var conn = await OpenMaintenanceAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var name = NameFor(database, DateTime.UtcNow);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"ALTER DATABASE {Quote(database)} RENAME TO {Quote(name)};";
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return name;
    }

    /// <summary>Copies a database which nobody uses. PostgreSQL refuses it while a program is still connected.</summary>
    /// <param name="connectionString">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The name of the copy.</returns>
    internal static async Task<string> CopyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        await using var conn = await OpenMaintenanceAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var name = NameFor(database, DateTime.UtcNow);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"CREATE DATABASE {Quote(name)} TEMPLATE {Quote(database)};";
        cmd.CommandTimeout = 0;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return name;
    }

    /// <summary>Deletes the copy which <see cref="CopyAsync"/> made for a try which changed nothing.</summary>
    /// <param name="connectionString">The connection string of the database which was copied.</param>
    /// <param name="name">The name of the copy.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The task.</returns>
    internal static async Task TryDeleteCopyAsync(string connectionString, string name, ILogger? logger)
    {
        try
        {
            await DeleteAsync(connectionString, name, [new NpgsqlConnectionStringBuilder(connectionString).Database!], CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.IO.IOException)
        {
            logger?.LogWarning(ex, "The copy '{Name}' isn't needed, but could not be deleted; the host can delete it with the other old copies.", name);
        }
    }

    private static async Task<NpgsqlConnection> OpenMaintenanceAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false }.ConnectionString);
        try
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}

/// <summary>A database which was set aside.</summary>
/// <param name="Name">The name.</param>
/// <param name="Database">The database it was.</param>
/// <param name="SetAsideAtUtc">When it was set aside.</param>
/// <param name="SizeBytes">The size.</param>
public sealed record OldWorldDatabaseInfo(string Name, string Database, DateTime SetAsideAtUtc, long SizeBytes);
