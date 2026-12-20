// <copyright file="PostgresSharedLoginTicketStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Npgsql;

/// <summary>The shared login tickets in the shared database: a replication-safe logged table of hashes.</summary>
/// <param name="connectionString">The connection string of the shared database.</param>
public sealed class PostgresSharedLoginTicketStore(string connectionString) : ISharedLoginTicketStore
{
    /// <summary>DDL statement creating the replication-safe logged <c>public.hnmo_login_ticket</c> table.</summary>
    internal const string CreateTableSql = """
        CREATE TABLE IF NOT EXISTS public.hnmo_login_ticket (hash text PRIMARY KEY, login_name text NOT NULL, expires_at timestamptz NOT NULL);
        """;

    /// <summary>Upgrades pre-existing <c>UNLOGGED</c> login ticket tables to <c>LOGGED</c> so replicas receive tickets safely.</summary>
    internal const string EnsureLoggedSql = """
        DO $$
        BEGIN
            IF EXISTS (
                SELECT 1
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public'
                  AND c.relname = 'hnmo_login_ticket'
                  AND c.relpersistence = 'u'
            ) THEN
                ALTER TABLE public.hnmo_login_ticket SET LOGGED;
            END IF;
        END
        $$;
        """;

    private readonly SemaphoreSlim _tableInitLock = new(1, 1);
    private volatile bool _tableReady;

    /// <summary>Ensures the login ticket table exists and is <c>LOGGED</c> under the database-wide bootstrap advisory lock.</summary>
    /// <param name="connectionString">The target shared database connection string.</param>
    /// <param name="withBootstrapLockAsync">Advisory-lock wrapper (defaults to <see cref="PostgresBootstrap.WithDatabaseBootstrapLockAsync"/>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing table initialization.</returns>
    internal static Task EnsureTableWithBootstrapLockAsync(
        string connectionString,
        Func<string, Func<NpgsqlConnection, Task>, CancellationToken, Task>? withBootstrapLockAsync = null,
        CancellationToken cancellationToken = default)
    {
        var lockRunner = withBootstrapLockAsync ?? PostgresBootstrap.WithDatabaseBootstrapLockAsync;
        return lockRunner(
            connectionString,
            async conn =>
            {
                await using var create = conn.CreateCommand();
                create.CommandText = CreateTableSql;
                await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                await using var ensureLogged = conn.CreateCommand();
                ensureLogged.CommandText = EnsureLoggedSql;
                await ensureLogged.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask AddAsync(string hash, string loginName, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM public.hnmo_login_ticket WHERE expires_at <= now();
            INSERT INTO public.hnmo_login_ticket (hash, login_name, expires_at) VALUES (@hash, @login, @expires) ON CONFLICT (hash) DO NOTHING;
            """;
        command.Parameters.AddWithValue("hash", hash);
        command.Parameters.AddWithValue("login", loginName);
        command.Parameters.AddWithValue("expires", expiresAtUtc.UtcDateTime);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<(string LoginName, DateTimeOffset ExpiresAtUtc)?> TakeAsync(string hash, CancellationToken cancellationToken = default)
    {
        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM public.hnmo_login_ticket WHERE hash = @hash RETURNING login_name, expires_at;";
        command.Parameters.AddWithValue("hash", hash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return (reader.GetString(0), new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)));
    }

    private async ValueTask<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (!this._tableReady)
        {
            await this._tableInitLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!this._tableReady)
                {
                    await EnsureTableWithBootstrapLockAsync(connectionString, cancellationToken: cancellationToken).ConfigureAwait(false);
                    this._tableReady = true;
                }
            }
            finally
            {
                this._tableInitLock.Release();
            }
        }

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }
}
