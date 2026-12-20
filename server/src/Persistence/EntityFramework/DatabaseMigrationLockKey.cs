// <copyright file="DatabaseMigrationLockKey.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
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

    /// <summary>Default PostgreSQL TCP port used when a connection string omits an explicit port.</summary>
    private const int DefaultPostgresPort = 5432;

    /// <summary>Normalizes a PostgreSQL host string so loopback aliases map to a single canonical identifier.</summary>
    /// <param name="host">Configured host name or IP address.</param>
    /// <returns><c>"loopback"</c> for loopback aliases; otherwise the trimmed, lowercased host.</returns>
    public static string NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return "loopback";
        }

        var trimmed = host.Trim();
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

    /// <summary>Builds the canonical normalized target identity (<c>host:port/database</c>) for a connection string.</summary>
    /// <param name="connectionString">Npgsql connection string.</param>
    /// <returns>Canonical database identity string.</returns>
    public static string NormalizeIdentity(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var host = NormalizeHost(builder.Host);
        var port = builder.Port > 0 ? builder.Port : DefaultPostgresPort;
        var database = (builder.Database ?? string.Empty).Trim().ToLowerInvariant();
        return $"{host}:{port}/{database}";
    }

    /// <summary>Computes a deterministic domain-separated 64-bit <c>pg_advisory_lock</c> key for the target database.</summary>
    /// <param name="connectionString">Npgsql connection string identifying the target database.</param>
    /// <param name="purpose">Advisory lock purpose (defaults to <see cref="MigrationPurpose"/>).</param>
    /// <returns>64-bit advisory lock key.</returns>
    public static long Compute(string connectionString, string purpose = MigrationPurpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        var identity = NormalizeIdentity(connectionString);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"hnmo:dblock:v1:{purpose.Trim().ToLowerInvariant()}:{identity}"));
        return BitConverter.ToInt64(hash, 0);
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
        var openString = new NpgsqlConnectionStringBuilder(lockConnectionString ?? targetConnectionString)
        {
            Pooling = false,
        }.ConnectionString;

        await using var conn = new NpgsqlConnection(openString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var lockCmd = conn.CreateCommand())
        {
            lockCmd.CommandText = "SELECT pg_advisory_lock(@key);";
            lockCmd.Parameters.AddWithValue("key", key);
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await action(conn).ConfigureAwait(false);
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
            catch (NpgsqlException)
            {
                // Closing the dedicated unpooled connection releases the session advisory lock automatically.
            }
        }
    }
}
