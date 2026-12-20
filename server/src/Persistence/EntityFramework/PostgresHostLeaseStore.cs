// <copyright file="PostgresHostLeaseStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// PostgreSQL-backed active/standby lease store using a logged table (<c>hnmo.host_lease</c>)
/// and row-level locking (<c>FOR UPDATE</c>) to prevent split-brain promotions.
/// </summary>
/// <param name="connectionString">The shared database connection string.</param>
public sealed class PostgresHostLeaseStore(string connectionString) : IHostLeaseStore
{
    /// <summary>DDL statement creating the replication-safe logged <c>hnmo.host_lease</c> table.</summary>
    internal const string CreateTableSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.host_lease (
            role_key TEXT PRIMARY KEY,
            holder_node_id TEXT NOT NULL,
            fence_epoch BIGINT NOT NULL,
            heartbeat_utc TIMESTAMPTZ NOT NULL,
            lease_until_utc TIMESTAMPTZ NOT NULL,
            status TEXT NOT NULL
        );
        """;

    /// <summary>
    /// Ensures a placeholder row exists before <c>SELECT ... FOR UPDATE</c> so concurrent initial acquisitions
    /// under PostgreSQL <c>READ COMMITTED</c> serialize cleanly on the row lock instead of racing.
    /// </summary>
    internal const string EnsureSeedRowSql = """
        INSERT INTO hnmo.host_lease (role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status)
        VALUES (@roleKey, '', 0, to_timestamp(0), to_timestamp(0), 'released')
        ON CONFLICT (role_key) DO NOTHING;
        """;

    /// <summary>Locks the lease row and reads PostgreSQL's authoritative <c>clock_timestamp()</c>.</summary>
    internal const string SelectForUpdateSql = """
        SELECT role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status, clock_timestamp()
        FROM hnmo.host_lease
        WHERE role_key = @roleKey
        FOR UPDATE;
        """;

    /// <summary>Updates the locked lease row using PostgreSQL's <c>clock_timestamp()</c>.</summary>
    internal const string UpdateLeaseWithDbClockSql = """
        UPDATE hnmo.host_lease
        SET holder_node_id = @holderNodeId,
            fence_epoch = @fenceEpoch,
            heartbeat_utc = clock_timestamp(),
            lease_until_utc = clock_timestamp() + make_interval(secs => @ttlSeconds),
            status = @status
        WHERE role_key = @roleKey
        RETURNING role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status;
        """;

    /// <summary>Renews an active lease row atomically, refusing to resurrect <c>draining</c>/<c>released</c> rows or mismatched epochs.</summary>
    internal const string RenewActiveLeaseWithDbClockSql = """
        UPDATE hnmo.host_lease
        SET heartbeat_utc = clock_timestamp(),
            lease_until_utc = clock_timestamp() + make_interval(secs => @ttlSeconds),
            status = 'active'
        WHERE role_key = @roleKey
          AND holder_node_id = @holderNodeId
          AND fence_epoch = @expectedEpoch
          AND status = 'active'
          AND lease_until_utc > clock_timestamp()
        RETURNING role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status;
        """;

    /// <summary>Marks an active lease row as <c>draining</c> only when holder and fencing epoch match.</summary>
    internal const string BeginDrainSql = """
        UPDATE hnmo.host_lease
        SET status = 'draining'
        WHERE role_key = @roleKey
          AND holder_node_id = @nodeId
          AND fence_epoch = @expectedEpoch
          AND status = 'active';
        """;

    /// <summary>Releases a lease row only when holder and fencing epoch match.</summary>
    internal const string ReleaseSql = """
        UPDATE hnmo.host_lease
        SET status = 'released', lease_until_utc = to_timestamp(0)
        WHERE role_key = @roleKey
          AND holder_node_id = @nodeId
          AND fence_epoch = @expectedEpoch;
        """;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _tableReady;

    /// <summary>Ensures the lease table exists under the database-wide bootstrap advisory lock.</summary>
    /// <param name="connectionString">The target connection string.</param>
    /// <param name="withBootstrapLockAsync">Advisory-lock runner (defaults to <see cref="PostgresBootstrap.WithDatabaseBootstrapLockAsync"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing schema setup.</returns>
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
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = CreateTableSql;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<HostLeaseRecord?> GetAsync(string roleKey, CancellationToken cancellationToken = default)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status
            FROM hnmo.host_lease
            WHERE role_key = @roleKey;
            """;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadLease(reader) : null;
    }

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryAcquireAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        => this.AcquireOrPromoteAsync(roleKey, nodeId, ttl, nowUtc, incrementEpochOnSameHolder: false, cancellationToken);

    /// <inheritdoc />
    public async Task<HostLeaseDecision> TryRenewAsync(string roleKey, string nodeId, long expectedEpoch, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return new HostLeaseDecision(false, null, "invalid_node_id");
        }

        _ = nowUtc;
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var (existing, dbNowUtc) = await ReadForUpdateAsync(conn, tx, roleKey, cancellationToken).ConfigureAwait(false);
        if (HostLeaseRules.EvaluateRenewal(existing, nodeId, expectedEpoch, dbNowUtc) is { } reason)
        {
            return new HostLeaseDecision(false, existing, reason);
        }

        var updated = await TryRenewActiveWithDbClockAsync(conn, tx, roleKey, nodeId, expectedEpoch, ttl, cancellationToken).ConfigureAwait(false);
        if (updated is null)
        {
            return new HostLeaseDecision(false, existing, "lease_draining");
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new HostLeaseDecision(true, updated, "renewed");
    }

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        => this.AcquireOrPromoteAsync(roleKey, nodeId, ttl, nowUtc, incrementEpochOnSameHolder: true, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> BeginDrainAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = BeginDrainSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("nodeId", nodeId);
        cmd.Parameters.AddWithValue("expectedEpoch", expectedEpoch);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = ReleaseSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("nodeId", nodeId);
        cmd.Parameters.AddWithValue("expectedEpoch", expectedEpoch);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static HostLeaseRecord ReadLease(NpgsqlDataReader reader)
        => new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)),
            reader.GetString(5));

    private static async Task EnsureSeedRowAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string roleKey, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = EnsureSeedRowSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(HostLeaseRecord? Lease, DateTimeOffset DbNowUtc)> ReadForUpdateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string roleKey, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = SelectForUpdateSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var lease = ReadLease(reader);
            var dbNowUtc = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc));
            return (lease, dbNowUtc);
        }

        return (null, DateTimeOffset.UtcNow);
    }

    private static async Task<HostLeaseRecord?> TryRenewActiveWithDbClockAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string roleKey,
        string holderNodeId,
        long expectedEpoch,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = RenewActiveLeaseWithDbClockSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("holderNodeId", holderNodeId);
        cmd.Parameters.AddWithValue("expectedEpoch", expectedEpoch);
        cmd.Parameters.AddWithValue("ttlSeconds", ttl.TotalSeconds);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadLease(reader) : null;
    }

    private static async Task<HostLeaseRecord> UpdateWithDbClockAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string roleKey,
        string holderNodeId,
        long fenceEpoch,
        TimeSpan ttl,
        string status,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = UpdateLeaseWithDbClockSql;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("holderNodeId", holderNodeId);
        cmd.Parameters.AddWithValue("fenceEpoch", fenceEpoch);
        cmd.Parameters.AddWithValue("ttlSeconds", ttl.TotalSeconds);
        cmd.Parameters.AddWithValue("status", status);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Host lease row '{roleKey}' disappeared during update.");
        }

        return ReadLease(reader);
    }

    private async Task<HostLeaseDecision> AcquireOrPromoteAsync(
        string roleKey,
        string nodeId,
        TimeSpan ttl,
        DateTimeOffset nowUtc,
        bool incrementEpochOnSameHolder,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return new HostLeaseDecision(false, null, "invalid_node_id");
        }

        _ = nowUtc;
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await EnsureSeedRowAsync(conn, tx, roleKey, cancellationToken).ConfigureAwait(false);
        var (existing, dbNowUtc) = await ReadForUpdateAsync(conn, tx, roleKey, cancellationToken).ConfigureAwait(false);
        if (!HostLeaseRules.CanAcquireOrRenew(existing, nodeId, dbNowUtc))
        {
            return new HostLeaseDecision(false, existing, "held_by_other");
        }

        var (nextEpoch, reason) = HostLeaseRules.ComputeNextEpochAndReason(existing, nodeId, dbNowUtc, incrementEpochOnSameHolder);
        var updated = await UpdateWithDbClockAsync(conn, tx, roleKey, nodeId, nextEpoch, ttl, "active", cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new HostLeaseDecision(true, updated, reason);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (!this._tableReady)
        {
            await this._initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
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
                this._initLock.Release();
            }
        }

        var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        return conn;
    }
}
