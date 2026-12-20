// <copyright file="HostLeaseContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Operational role of an HNMO host node participating in active/standby coordination.
/// </summary>
public enum HnmoNodeRole
{
    /// <summary>The node actively serves players and owns game/connect listeners.</summary>
    Active,

    /// <summary>The node stays warm without opening game/connect listeners or accepting player relays.</summary>
    Standby,

    /// <summary>The node is draining active traffic prior to stopping or demoting.</summary>
    Draining,
}

/// <summary>
/// Persisted lease record representing the fenced active owner of a host role.
/// </summary>
/// <param name="RoleKey">Logical role key (for example <c>primary</c>).</param>
/// <param name="HolderNodeId">Identifier of the node holding the lease.</param>
/// <param name="FenceEpoch">Monotonically increasing fencing epoch incremented on takeover/promotion.</param>
/// <param name="HeartbeatUtc">Last heartbeat timestamp in UTC.</param>
/// <param name="LeaseUntilUtc">UTC timestamp when the lease expires if not renewed.</param>
/// <param name="Status">Current lease state (<c>active</c>, <c>draining</c>, or <c>released</c>).</param>
public sealed record HostLeaseRecord(
    string RoleKey,
    string HolderNodeId,
    long FenceEpoch,
    DateTimeOffset HeartbeatUtc,
    DateTimeOffset LeaseUntilUtc,
    string Status);

/// <summary>
/// Outcome of an atomic lease acquisition, renewal, or promotion attempt.
/// </summary>
/// <param name="Granted">Whether the caller now holds the lease.</param>
/// <param name="Lease">The resulting lease record, if present.</param>
/// <param name="Reason">Short machine-readable reason code.</param>
public sealed record HostLeaseDecision(
    bool Granted,
    HostLeaseRecord? Lease,
    string Reason);

/// <summary>
/// Store managing fenced active/standby host leases across nodes sharing PostgreSQL.
/// </summary>
public interface IHostLeaseStore
{
    /// <summary>Reads the current lease for <paramref name="roleKey"/>.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The lease record, or <see langword="null"/> if none exists.</returns>
    Task<HostLeaseRecord?> GetAsync(string roleKey, CancellationToken cancellationToken = default);

    /// <summary>Attempts to acquire the lease for <paramref name="nodeId"/> (or renew if already held).</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="ttl">Lease duration.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Decision indicating whether the lease was granted.</returns>
    Task<HostLeaseDecision> TryAcquireAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Attempts to renew an active lease already held by <paramref name="nodeId"/> at <paramref name="expectedEpoch"/>.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="expectedEpoch">Expected fencing epoch.</param>
    /// <param name="ttl">Lease duration.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Decision indicating whether the renewal succeeded.</returns>
    Task<HostLeaseDecision> TryRenewAsync(string roleKey, string nodeId, long expectedEpoch, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Attempts to promote <paramref name="nodeId"/> to active, failing closed if another node holds an unexpired lease.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="ttl">Lease duration.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Decision indicating whether promotion succeeded with incremented fencing epoch.</returns>
    Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Marks the caller's lease as draining prior to graceful shutdown or demotion.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the caller owned the lease and transitioned to draining.</returns>
    Task<bool> BeginDrainAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default);

    /// <summary>Releases the lease held by <paramref name="nodeId"/> so a standby can promote immediately.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the lease was released.</returns>
    Task<bool> ReleaseAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure lease-fencing evaluation helpers shared by PostgreSQL lease storage, tests, and node startup gates.
/// </summary>
public static class HostLeaseRules
{
    /// <summary>Default role key for the primary active HNMO host lease.</summary>
    public const string PrimaryRoleKey = "primary";

    /// <summary>Default lease time-to-live.</summary>
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    /// <summary>Parses a node role string into <see cref="HnmoNodeRole"/> (defaulting empty to <see cref="HnmoNodeRole.Active"/>).</summary>
    /// <param name="raw">Raw role string (<c>active</c>, <c>standby</c>, or <c>draining</c>).</param>
    /// <param name="role">Parsed role when valid.</param>
    /// <returns><see langword="true"/> if valid or empty; otherwise <see langword="false"/>.</returns>
    public static bool TryParseNodeRole(string? raw, out HnmoNodeRole role)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            role = HnmoNodeRole.Active;
            return true;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "active":
                role = HnmoNodeRole.Active;
                return true;
            case "standby":
                role = HnmoNodeRole.Standby;
                return true;
            case "draining":
                role = HnmoNodeRole.Draining;
                return true;
            default:
                role = HnmoNodeRole.Active;
                return false;
        }
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="lease"/> is absent, released, or expired at <paramref name="nowUtc"/>.</summary>
    /// <param name="lease">The lease record.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> if expired or released.</returns>
    public static bool IsLeaseExpired(HostLeaseRecord? lease, DateTimeOffset nowUtc)
        => lease is null
           || string.Equals(lease.Status, "released", StringComparison.OrdinalIgnoreCase)
           || lease.LeaseUntilUtc <= nowUtc;

    /// <summary>Returns <see langword="true"/> if <paramref name="nodeId"/> may acquire or renew <paramref name="existing"/> at <paramref name="nowUtc"/>.</summary>
    /// <param name="existing">Existing lease record, or <see langword="null"/>.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> if acquisition/renewal is permitted.</returns>
    public static bool CanAcquireOrRenew(HostLeaseRecord? existing, string nodeId, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return false;
        }

        return existing is null
               || string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal)
               || IsLeaseExpired(existing, nowUtc);
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="nodeId"/> may promote given <paramref name="existing"/> at <paramref name="nowUtc"/>.</summary>
    /// <param name="existing">Existing lease record, or <see langword="null"/>.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> when promotion will not cause split-brain.</returns>
    public static bool CanPromote(HostLeaseRecord? existing, string nodeId, DateTimeOffset nowUtc)
        => CanAcquireOrRenew(existing, nodeId, nowUtc);

    /// <summary>Returns <see langword="true"/> only when <paramref name="role"/> is permitted to open player-facing game/connect listeners.</summary>
    /// <param name="role">Current node role.</param>
    /// <returns><see langword="true"/> if listeners may start.</returns>
    public static bool CanStartGameListeners(HnmoNodeRole role) => role == HnmoNodeRole.Active;
}

/// <summary>
/// Thread-safe in-memory <see cref="IHostLeaseStore"/> for unit tests and local verification without PostgreSQL.
/// </summary>
public sealed class InMemoryHostLeaseStore : IHostLeaseStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, HostLeaseRecord> _leases = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<HostLeaseRecord?> GetAsync(string roleKey, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            return Task.FromResult(this._leases.GetValueOrDefault(roleKey));
        }
    }

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryAcquireAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        => Task.FromResult(this.AcquireOrPromote(roleKey, nodeId, ttl, nowUtc, incrementEpochOnSameHolder: false));

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryRenewAsync(string roleKey, string nodeId, long expectedEpoch, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            if (!this._leases.TryGetValue(roleKey, out var existing))
            {
                return Task.FromResult(new HostLeaseDecision(false, null, "lease_missing"));
            }

            if (!string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal))
            {
                return Task.FromResult(new HostLeaseDecision(false, existing, "held_by_other"));
            }

            if (existing.FenceEpoch != expectedEpoch)
            {
                return Task.FromResult(new HostLeaseDecision(false, existing, "epoch_mismatch"));
            }

            var updated = existing with
            {
                HeartbeatUtc = nowUtc,
                LeaseUntilUtc = nowUtc + ttl,
                Status = "active",
            };
            this._leases[roleKey] = updated;
            return Task.FromResult(new HostLeaseDecision(true, updated, "renewed"));
        }
    }

    /// <inheritdoc />
    public Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        => Task.FromResult(this.AcquireOrPromote(roleKey, nodeId, ttl, nowUtc, incrementEpochOnSameHolder: true));

    /// <inheritdoc />
    public Task<bool> BeginDrainAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            if (!this._leases.TryGetValue(roleKey, out var existing)
                || !string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            this._leases[roleKey] = existing with { Status = "draining" };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> ReleaseAsync(string roleKey, string nodeId, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            if (!this._leases.TryGetValue(roleKey, out var existing)
                || !string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            this._leases[roleKey] = existing with
            {
                LeaseUntilUtc = DateTimeOffset.UnixEpoch,
                Status = "released",
            };
            return Task.FromResult(true);
        }
    }

    private HostLeaseDecision AcquireOrPromote(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, bool incrementEpochOnSameHolder)
    {
        lock (this._lock)
        {
            this._leases.TryGetValue(roleKey, out var existing);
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
            this._leases[roleKey] = updated;
            return new HostLeaseDecision(true, updated, incrementEpochOnSameHolder ? "promoted" : sameHolder ? "renewed" : "acquired");
        }
    }
}
