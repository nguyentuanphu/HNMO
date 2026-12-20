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
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var existing = await ReadForUpdateAsync(conn, tx, roleKey, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return new HostLeaseDecision(false, null, "lease_missing");
        }

        if (!string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal))
        {
            return new HostLeaseDecision(false, existing, "held_by_other");
        }

        if (existing.FenceEpoch != expectedEpoch)
        {
            return new HostLeaseDecision(false, existing, "epoch_mismatch");
        }

        var updated = existing with
        {
            HeartbeatUtc = nowUtc,
            LeaseUntilUtc = nowUtc + ttl,
            Status = "active",
        };
        await UpsertAsync(conn, tx, updated, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new HostLeaseDecision(true, updated, "renewed");
    }

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        => this.AcquireOrPromoteAsync(roleKey, nodeId, ttl, nowUtc, incrementEpochOnSameHolder: true, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> BeginDrainAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE hnmo.host_lease
            SET status = 'draining'
            WHERE role_key = @roleKey AND holder_node_id = @nodeId;
            """;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("nodeId", nodeId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE hnmo.host_lease
            SET status = 'released', lease_until_utc = to_timestamp(0)
            WHERE role_key = @roleKey AND holder_node_id = @nodeId;
            """;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        cmd.Parameters.AddWithValue("nodeId", nodeId);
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

    private static async Task<HostLeaseRecord?> ReadForUpdateAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string roleKey, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status
            FROM hnmo.host_lease
            WHERE role_key = @roleKey
            FOR UPDATE;
            """;
        cmd.Parameters.AddWithValue("roleKey", roleKey);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadLease(reader) : null;
    }

    private static async Task UpsertAsync(NpgsqlConnection conn, NpgsqlTransaction tx, HostLeaseRecord lease, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO hnmo.host_lease (role_key, holder_node_id, fence_epoch, heartbeat_utc, lease_until_utc, status)
            VALUES (@roleKey, @holderNodeId, @fenceEpoch, @heartbeatUtc, @leaseUntilUtc, @status)
            ON CONFLICT (role_key) DO UPDATE SET
                holder_node_id = EXCLUDED.holder_node_id,
                fence_epoch = EXCLUDED.fence_epoch,
                heartbeat_utc = EXCLUDED.heartbeat_utc,
                lease_until_utc = EXCLUDED.lease_until_utc,
                status = EXCLUDED.status;
            """;
        cmd.Parameters.AddWithValue("roleKey", lease.RoleKey);
        cmd.Parameters.AddWithValue("holderNodeId", lease.HolderNodeId);
        cmd.Parameters.AddWithValue("fenceEpoch", lease.FenceEpoch);
        cmd.Parameters.AddWithValue("heartbeatUtc", lease.HeartbeatUtc.UtcDateTime);
        cmd.Parameters.AddWithValue("leaseUntilUtc", lease.LeaseUntilUtc.UtcDateTime);
        cmd.Parameters.AddWithValue("status", lease.Status);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostLeaseDecision> AcquireOrPromoteAsync(
        string roleKey,
        string nodeId,
        TimeSpan ttl,
        DateTimeOffset nowUtc,
        bool incrementEpochOnSameHolder,
        CancellationToken cancellationToken)
    {
        await using var conn = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var existing = await ReadForUpdateAsync(conn, tx, roleKey, cancellationToken).ConfigureAwait(false);
        if (!HostLeaseRules.CanAcquireOrRenew(existing, nodeId, nowUtc))
        {
            return new HostLeaseDecision(false, existing, "held_by_other");
        }

        var sameHolder = existing is not null && string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal);
        var nextEpoch = existing is null
            ? 1
            : sameHolder && !incrementEpochOnSameHolder
                ? existing.FenceEpoch
                : existing.FenceEpoch + 1;
        var updated = new HostLeaseRecord(
            roleKey,
            nodeId,
            nextEpoch,
            nowUtc,
            nowUtc + ttl,
            "active");
        await UpsertAsync(conn, tx, updated, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new HostLeaseDecision(true, updated, incrementEpochOnSameHolder ? "promoted" : sameHolder ? "renewed" : "acquired");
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
