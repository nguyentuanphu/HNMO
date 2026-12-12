// <copyright file="PostgresBootstrap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

/// <summary>
/// Coordinates all PostgreSQL schema, role, and migration bootstrap steps using a database-scoped
/// <c>pg_advisory_lock</c> so concurrent processes and feature stores never race on catalog DDL.
/// </summary>
public static class PostgresBootstrap
{
    private const string MaintenanceDatabase = "postgres";

    private static readonly ConcurrentDictionary<string, byte> EnsuredSharedSchema = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim ProcessGate = new(1, 1);

    /// <summary>Computes a stable 64-bit advisory lock key for the target PostgreSQL database.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <returns>A deterministic 64-bit key scoped to host, port, and database name.</returns>
    public static long ComputeAdvisoryLockKey(string connectionString) => ComputeAdvisoryLockKey(connectionString, "bootstrap");

    /// <summary>Computes a stable 64-bit advisory lock key for one purpose on the target PostgreSQL database.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="purpose">The purpose ("bootstrap" is the shared schema lock).</param>
    /// <returns>A deterministic 64-bit key scoped to the purpose, host, port, and database name.</returns>
    public static long ComputeAdvisoryLockKey(string connectionString, string purpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var identity = $"{(builder.Host ?? "localhost").Trim().ToLowerInvariant()}:{builder.Port}/{(builder.Database ?? string.Empty).Trim().ToLowerInvariant()}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"hnmo:{purpose}:" + identity));
        return BitConverter.ToInt64(hash, 0);
    }

    /// <summary>Executes <paramref name="action"/> while holding the database-level bootstrap advisory lock.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="action">The bootstrap action to run under the lock.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task WithDatabaseBootstrapLockAsync(
        string connectionString,
        Func<NpgsqlConnection, Task> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(action);

        var key = ComputeAdvisoryLockKey(connectionString);
        await ProcessGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var conn = await OpenCreatingDatabaseAsync(
                connectionString,
                static (c, ct) => c.OpenAsync(ct),
                CreateDatabaseAsync,
                cancellationToken).ConfigureAwait(false);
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
                    // Closing the connection releases the session advisory lock automatically.
                }
            }
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    /// <summary>Ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    public static void EnsureSharedSchema(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var cacheKey = NormalizeCacheKey(connectionString);
        if (EnsuredSharedSchema.ContainsKey(cacheKey))
        {
            return;
        }

        EnsureSharedSchemaAsync(connectionString, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>Asynchronously ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task EnsureSharedSchemaAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var cacheKey = NormalizeCacheKey(connectionString);
        if (EnsuredSharedSchema.ContainsKey(cacheKey))
        {
            return;
        }

        await WithDatabaseBootstrapLockAsync(
            connectionString,
            async conn =>
            {
                if (EnsuredSharedSchema.ContainsKey(cacheKey))
                {
                    return;
                }

                await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = SharedSchemaSql + PostgresItemTraceStore.SchemaSql;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                EnsuredSharedSchema.TryAdd(cacheKey, 0);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a connection to the target database. When the database doesn't exist yet (SqlState 3D000, for example
    /// <c>hnmo_s9</c> on a fresh install) it is created through the maintenance database and the open is tried once more,
    /// so the bootstrap lock never stops EF's migration from creating the database.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <param name="open">Opens a connection (a seam for tests).</param>
    /// <param name="createDatabase">Creates the target database of a connection string (a seam for tests).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The open connection; the caller disposes it.</returns>
    internal static async Task<NpgsqlConnection> OpenCreatingDatabaseAsync(
        string connectionString,
        Func<NpgsqlConnection, CancellationToken, Task> open,
        Func<string, CancellationToken, Task> createDatabase,
        CancellationToken cancellationToken)
    {
        var conn = new NpgsqlConnection(connectionString);
        try
        {
            await open(conn, cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            await conn.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await createDatabase(connectionString, cancellationToken).ConfigureAwait(false);
        conn = new NpgsqlConnection(connectionString);
        try
        {
            await open(conn, cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Creates the target database of <paramref name="connectionString"/> through the maintenance database
    /// (<c>postgres</c>) with the same credentials. A database which another process created meanwhile counts as success.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static async Task CreateDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        var (maintenanceConnectionString, sql) = BuildCreateDatabaseCommand(connectionString);
        await using var conn = new NpgsqlConnection(maintenanceConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        try
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (IsDatabaseCreatedElsewhere(ex.SqlState))
        {
            // Another process (Season 9 and the Arena start together) created it first.
        }
    }

    /// <summary>Builds the maintenance connection string and the <c>CREATE DATABASE</c> command for a target database.</summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <returns>The connection string of the maintenance database and the command, with the name quoted as an identifier.</returns>
    internal static (string MaintenanceConnectionString, string Sql) BuildCreateDatabaseCommand(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database;
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("The connection string names no database.", nameof(connectionString));
        }

        if (string.Equals(database, MaintenanceDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The maintenance database itself doesn't exist.");
        }

        builder.Database = MaintenanceDatabase;
        builder.Pooling = false;
        return (builder.ConnectionString, $"CREATE DATABASE \"{database.Replace("\"", "\"\"", StringComparison.Ordinal)}\";");
    }

    /// <summary>Whether a <c>CREATE DATABASE</c> error means the database exists now (42P04, or 23505 when two creates race in the catalog).</summary>
    /// <param name="sqlState">The SqlState of the error.</param>
    /// <returns><c>true</c> if the database exists.</returns>
    internal static bool IsDatabaseCreatedElsewhere(string? sqlState)
        => sqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation;

    /// <summary>Clears the in-process schema cache (used by tests after recreating a database).</summary>
    internal static void ResetCacheForTests() => EnsuredSharedSchema.Clear();

    private static string NormalizeCacheKey(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        return $"{(builder.Host ?? "localhost").Trim().ToLowerInvariant()}:{builder.Port}/{(builder.Database ?? string.Empty).Trim().ToLowerInvariant()}";
    }

    private const string SharedSchemaSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (
            feature TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            payload_json JSONB NOT NULL,
            updated_at_utc TIMESTAMPTZ NOT NULL,
            expires_at_utc TIMESTAMPTZ NULL,
            PRIMARY KEY (feature, scope_id)
        );
        DO $$
        BEGIN
            -- Optimistic concurrency of rows which several processes change (account safety): incremented by every write.
            IF NOT EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'hnmo' AND table_name = 'player_feature_state' AND column_name = 'version') THEN
                ALTER TABLE hnmo.player_feature_state ADD COLUMN version BIGINT NOT NULL DEFAULT 0;
            END IF;
        END
        $$;
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_safety_login
            ON hnmo.player_feature_state (scope_id text_pattern_ops)
            WHERE feature = 'accountSafety.login';
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_expires
            ON hnmo.player_feature_state (expires_at_utc)
            WHERE expires_at_utc IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_feature_recent
            ON hnmo.player_feature_state (feature, updated_at_utc DESC, scope_id);
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_activity_item_serials
            ON hnmo.player_feature_state USING GIN (string_to_array(payload_json ->> 'itemSerials', ','))
            WHERE feature = 'activityLog.entry';
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_activity_combat
            ON hnmo.player_feature_state ((payload_json ->> 'kind'), (payload_json ->> 'pvpMode'), updated_at_utc DESC, scope_id DESC)
            WHERE feature = 'activityLog.entry';
        CREATE TABLE IF NOT EXISTS hnmo.archived_feature_state (
            feature TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            payload_json JSONB NOT NULL,
            updated_at_utc TIMESTAMPTZ NOT NULL,
            archived_at_utc TIMESTAMPTZ NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_afs_feature_archived
            ON hnmo.archived_feature_state (feature, archived_at_utc);
        CREATE TABLE IF NOT EXISTS hnmo.chat_log (
            id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            time_utc TIMESTAMPTZ NOT NULL,
            server_id INT NOT NULL,
            map_name TEXT NOT NULL,
            sender TEXT NOT NULL,
            account_id UUID NOT NULL,
            kind INT NOT NULL,
            receiver TEXT NULL,
            text TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_chat_log_time_utc ON hnmo.chat_log (time_utc);
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'account') THEN
                GRANT USAGE ON SCHEMA hnmo TO account;
                GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE hnmo.player_feature_state TO account;
            END IF;
        END
        $$;
        """;
}
