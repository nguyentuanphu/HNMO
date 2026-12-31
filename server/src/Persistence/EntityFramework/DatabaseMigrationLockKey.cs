// <copyright file="DatabaseMigrationLockKey.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

/// <summary>
/// Computes deterministic 64-bit PostgreSQL advisory lock keys scoped to the actual target database,
/// normalizing loopback aliases (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>, <c>[::1]</c>, IPv4-mapped loopback),
/// port, and lowercased database name so concurrent processes always serialize on the same target database.
/// </summary>
public static class DatabaseMigrationLockKey
{
    /// <summary>Default advisory lock purpose for schema migrations and snapshot restores.</summary>
    public const string MigrationPurpose = "migration";

    /// <summary>PostgreSQL maintenance database used as the uniform session scope for all advisory locks.</summary>
    public const string MaintenanceDatabase = "postgres";

    /// <summary>Default PostgreSQL TCP port used when a connection string omits an explicit port.</summary>
    private const int DefaultPostgresPort = 5432;

    /// <summary>
    /// Builds a dedicated unpooled connection string targeting the maintenance database (<c>postgres</c>) so
    /// <c>pg_advisory_lock(bigint)</c> always shares the same PostgreSQL database OID across migrations,
    /// schema bootstrap, admin-auth setup, and temp-DB snapshot swaps.
    /// </summary>
    /// <param name="targetConnectionString">Connection string for the target realm database.</param>
    /// <returns>Unpooled connection string targeting the maintenance database on the same PostgreSQL server.</returns>
    public static string BuildMaintenanceLockConnectionString(string targetConnectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetConnectionString);
        return new NpgsqlConnectionStringBuilder(targetConnectionString)
        {
            Database = MaintenanceDatabase,
            Pooling = false,
        }.ConnectionString;
    }

    /// <summary>Normalizes a PostgreSQL host string so loopback aliases map to a single canonical identifier.</summary>
    /// <param name="host">Configured host name, IP address, or Unix socket directory path.</param>
    /// <returns>
    /// <c>"loopback"</c> for loopback aliases; case-preserving trimmed path for Unix domain sockets starting with <c>/</c>;
    /// otherwise the trimmed, lowercased host.
    /// </returns>
    public static string NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return "loopback";
        }

        var trimmed = host.Trim();
        if (trimmed.StartsWith('/'))
        {
            var socket = trimmed.TrimEnd('/');
            return socket.Length == 0 ? "/" : socket;
        }

        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1].Trim();
        }

        trimmed = trimmed.TrimEnd('.').ToLowerInvariant();
        if (trimmed.Length == 0 || string.Equals(trimmed, "localhost", StringComparison.Ordinal))
        {
            return "loopback";
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ip))
            {
                return "loopback";
            }

            return ip.ToString().ToLowerInvariant();
        }

        return trimmed;
    }

    /// <summary>Builds the canonical normalized target identity (<c>host:port[,host:port]/database</c>) for a connection string.</summary>
    /// <param name="connectionString">Npgsql connection string.</param>
    /// <returns>Canonical database identity string.</returns>
    public static string NormalizeIdentity(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var defaultPort = builder.Port > 0 ? builder.Port : DefaultPostgresPort;
        var hosts = NormalizeHosts(builder.Host, defaultPort);
        var rawDatabase = string.IsNullOrWhiteSpace(builder.Database) ? builder.Username : builder.Database;
        var database = (rawDatabase ?? string.Empty).Trim().ToLowerInvariant();
        return $"{hosts}/{database}";
    }

    /// <summary>Computes a deterministic domain-separated 64-bit <c>pg_advisory_lock</c> key for the target database.</summary>
    /// <param name="connectionString">Npgsql connection string identifying the target database.</param>
    /// <param name="purpose">Advisory lock purpose without <c>:</c> (defaults to <see cref="MigrationPurpose"/>).</param>
    /// <returns>64-bit advisory lock key.</returns>
    public static long Compute(string connectionString, string purpose = MigrationPurpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        var normalizedPurpose = purpose.Trim().ToLowerInvariant();
        if (normalizedPurpose.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("Advisory lock purpose must not contain ':'.", nameof(purpose));
        }

        var identity = NormalizeIdentity(connectionString);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"hnmo:dblock:v1:{normalizedPurpose}:{identity}"));
        return BinaryPrimitives.ReadInt64BigEndian(hash.AsSpan(0, sizeof(long)));
    }

    private static string NormalizeHosts(string? hostValue, int defaultPort)
    {
        if (string.IsNullOrWhiteSpace(hostValue))
        {
            return $"loopback:{defaultPort}";
        }

        var parts = hostValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return $"loopback:{defaultPort}";
        }

        var normalized = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var (hostPart, portPart) = SplitHostAndPort(part, defaultPort);
            normalized.Add($"{NormalizeHost(hostPart)}:{portPart}");
        }

        return string.Join(
            ',',
            normalized.Distinct(StringComparer.Ordinal).OrderBy(static h => h, StringComparer.Ordinal));
    }

    private static (string Host, int Port) SplitHostAndPort(string entry, int defaultPort)
    {
        var trimmed = entry.Trim();
        if (trimmed.StartsWith('/'))
        {
            return (trimmed, defaultPort);
        }

        if (trimmed.StartsWith('['))
        {
            var closeBracket = trimmed.IndexOf(']');
            if (closeBracket > 1)
            {
                var inside = trimmed[1..closeBracket];
                var remainder = trimmed[(closeBracket + 1)..];
                if (remainder.StartsWith(':')
                    && int.TryParse(remainder[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var bracketPort)
                    && bracketPort is > 0 and <= 65535)
                {
                    return (inside, bracketPort);
                }

                return (inside, defaultPort);
            }
        }

        var firstColon = trimmed.IndexOf(':');
        var lastColon = trimmed.LastIndexOf(':');
        if (firstColon > 0 && firstColon == lastColon
            && int.TryParse(trimmed[(lastColon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port is > 0 and <= 65535)
        {
            return (trimmed[..lastColon], port);
        }

        return (trimmed, defaultPort);
    }

    /// <summary>
    /// Executes <paramref name="action"/> while holding the database-keyed PostgreSQL session advisory lock
    /// on <paramref name="lockConnectionString"/> (defaulting to <paramref name="targetConnectionString"/>).
    /// </summary>
    /// <param name="targetConnectionString">Connection string identifying the target database whose lock key is computed.</param>
    /// <param name="purpose">Advisory lock purpose.</param>
    /// <param name="action">Callback executed while the advisory lock is held.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="lockConnectionString">
    /// Optional separate connection string on which to open the lock session (for example, the maintenance
    /// database during a database rename/swap so terminating connections to the target DB does not drop the lock).
    /// </param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task WithLockAsync(
        string targetConnectionString,
        string purpose,
        Func<NpgsqlConnection, Task> action,
        CancellationToken cancellationToken = default,
        string? lockConnectionString = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetConnectionString);
        ArgumentNullException.ThrowIfNull(action);

        var key = Compute(targetConnectionString, purpose);
        var openString = lockConnectionString is not null
            ? new NpgsqlConnectionStringBuilder(lockConnectionString) { Pooling = false }.ConnectionString
            : BuildMaintenanceLockConnectionString(targetConnectionString);

        await using var conn = new NpgsqlConnection(openString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var lockCmd = conn.CreateCommand())
        {
            lockCmd.CommandTimeout = 120;
            lockCmd.CommandText = "SET lock_timeout = '120s'; SELECT pg_advisory_lock(@key);";
            lockCmd.Parameters.AddWithValue("key", key);
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        Exception? actionException = null;
        try
        {
            await action(conn).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            actionException = ex;
            throw;
        }
        finally
        {
            try
            {
                await using var unlockCmd = conn.CreateCommand();
                unlockCmd.CommandText = "SELECT pg_advisory_unlock(@key);";
                unlockCmd.Parameters.AddWithValue("key", key);
                await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NpgsqlException || actionException is not null)
            {
                // Closing the dedicated unpooled connection releases the session advisory lock automatically;
                // never mask an exception thrown by action.
            }
        }
    }
}
