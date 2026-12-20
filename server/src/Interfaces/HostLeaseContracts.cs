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

    /// <summary>Marks the caller's active lease as draining prior to graceful shutdown or demotion.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="expectedEpoch">Expected fencing epoch held by the caller.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the caller owned the active lease at <paramref name="expectedEpoch"/> and transitioned to draining.</returns>
    Task<bool> BeginDrainAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default);

    /// <summary>Releases the lease held by <paramref name="nodeId"/> at <paramref name="expectedEpoch"/> so a standby can promote immediately.</summary>
    /// <param name="roleKey">The logical role key.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="expectedEpoch">Expected fencing epoch held by the caller.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the lease was released.</returns>
    Task<bool> ReleaseAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure lease-fencing evaluation helpers shared by PostgreSQL lease storage, tests, and node startup gates.
/// </summary>
public static class HostLeaseRules
{
    /// <summary>Default role key for the primary active HNMO host lease (<see cref="HnmoHostMode.AllInOne"/>).</summary>
    public const string PrimaryRoleKey = "primary";

    /// <summary>Role key for the standalone Shared Host process (<see cref="HnmoHostMode.Shared"/>).</summary>
    public const string SharedRoleKey = "shared";

    /// <summary>Default lease time-to-live.</summary>
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Resolves the lease <c>role_key</c> scoped to host mode and season so sibling split-realm processes
    /// (<c>shared</c>, <c>realm:s6</c>, <c>realm:s9</c>, <c>realm:arena</c>, <c>realm:classic</c>) never
    /// overwrite each other's leases while keeping <see cref="PrimaryRoleKey"/> for single-host <see cref="HnmoHostMode.AllInOne"/> Season 6.3.
    /// </summary>
    /// <param name="hostMode">The active host mode.</param>
    /// <param name="season">Optional season identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <returns>The scoped lease role key.</returns>
    public static string ResolveRoleKey(HnmoHostMode hostMode, string? season = null)
    {
        if (hostMode == HnmoHostMode.Shared)
        {
            return SharedRoleKey;
        }

        var canonical = HnmoSeasonInstance.TryParse(season, out var parsed)
            ? parsed
            : HnmoSeasonInstance.SeasonSix;

        if (hostMode == HnmoHostMode.Realm)
        {
            return $"realm:{canonical}";
        }

        return canonical == HnmoSeasonInstance.SeasonSix
            ? PrimaryRoleKey
            : $"realm:{canonical}";
    }

    /// <summary>
    /// Resolves a node identifier qualified by <paramref name="roleKey"/> for split-realm processes so sibling
    /// processes on the same host do not collide on <c>Environment.MachineName</c> or a shared configured <c>NodeId</c>.
    /// Keeps single-host <see cref="PrimaryRoleKey"/> identifiers unchanged.
    /// </summary>
    /// <param name="configuredNodeId">Optional configured node identifier from settings.</param>
    /// <param name="roleKey">Optional scoped lease role key.</param>
    /// <param name="machineNameFallback">Optional machine-name fallback (defaults to <see cref="Environment.MachineName"/>).</param>
    /// <returns>The resolved non-empty node identifier.</returns>
    public static string ResolveNodeId(string? configuredNodeId, string? roleKey = null, string? machineNameFallback = null)
    {
        var baseId = !string.IsNullOrWhiteSpace(configuredNodeId)
            ? configuredNodeId.Trim()
            : !string.IsNullOrWhiteSpace(machineNameFallback)
                ? machineNameFallback.Trim()
                : Environment.MachineName;

        if (string.IsNullOrWhiteSpace(roleKey)
            || string.Equals(roleKey.Trim(), PrimaryRoleKey, StringComparison.OrdinalIgnoreCase))
        {
            return baseId;
        }

        var normalizedRoleKey = roleKey.Trim().ToLowerInvariant();
        return baseId.EndsWith($":{normalizedRoleKey}", StringComparison.OrdinalIgnoreCase)
            ? baseId
            : $"{baseId}:{normalizedRoleKey}";
    }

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

    /// <summary>
    /// Validates whether <paramref name="existing"/> may be renewed by <paramref name="nodeId"/> at <paramref name="expectedEpoch"/>
    /// and <paramref name="nowUtc"/>. Returns a machine-readable failure reason, or <see langword="null"/> when renewal is allowed.
    /// </summary>
    /// <param name="existing">Existing lease record, or <see langword="null"/>.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="expectedEpoch">Expected fencing epoch.</param>
    /// <param name="nowUtc">Authoritative current UTC timestamp.</param>
    /// <returns>Failure reason code, or <see langword="null"/> if valid.</returns>
    public static string? EvaluateRenewal(HostLeaseRecord? existing, string nodeId, long expectedEpoch, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return "invalid_node_id";
        }

        if (existing is null)
        {
            return "lease_missing";
        }

        if (!string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal))
        {
            return "held_by_other";
        }

        if (existing.FenceEpoch != expectedEpoch)
        {
            return "epoch_mismatch";
        }

        if (string.Equals(existing.Status, "released", StringComparison.OrdinalIgnoreCase))
        {
            return "lease_released";
        }

        if (string.Equals(existing.Status, "draining", StringComparison.OrdinalIgnoreCase))
        {
            return "lease_draining";
        }

        if (existing.LeaseUntilUtc <= nowUtc)
        {
            return "lease_expired";
        }

        return null;
    }

    /// <summary>
    /// Computes the next fencing epoch and decision reason for an acquisition or promotion that has already passed
    /// <see cref="CanAcquireOrRenew"/>. Always increments the epoch when re-acquiring a released, expired, or draining lease,
    /// even if the same node held it previously.
    /// </summary>
    /// <param name="existing">Existing lease record, or <see langword="null"/>.</param>
    /// <param name="nodeId">Caller node identifier.</param>
    /// <param name="nowUtc">Authoritative current UTC timestamp.</param>
    /// <param name="incrementEpochOnSameHolder">Whether to increment the epoch even on live same-holder renewal (promotion).</param>
    /// <returns>The next fencing epoch and machine-readable reason code.</returns>
    public static (long NextEpoch, string Reason) ComputeNextEpochAndReason(
        HostLeaseRecord? existing,
        string nodeId,
        DateTimeOffset nowUtc,
        bool incrementEpochOnSameHolder)
    {
        var sameHolder = existing is not null && string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal);
        var sameLiveActiveHolder = sameHolder
            && !IsLeaseExpired(existing, nowUtc)
            && !string.Equals(existing!.Status, "draining", StringComparison.OrdinalIgnoreCase);
        var nextEpoch = existing is null
            ? 1
            : sameLiveActiveHolder && !incrementEpochOnSameHolder
                ? existing.FenceEpoch
                : existing.FenceEpoch + 1;
        var reason = incrementEpochOnSameHolder
            ? "promoted"
            : sameLiveActiveHolder
                ? "renewed"
                : "acquired";
        return (nextEpoch, reason);
    }
}

/// <summary>
/// Runtime status snapshot returned by <see cref="IHostLeaseCoordinator"/>.
/// </summary>
/// <param name="NodeId">Node identifier.</param>
/// <param name="Role">Effective current operational role.</param>
/// <param name="LeaseHeld">Whether this node currently holds an active lease.</param>
/// <param name="FenceEpoch">Current fencing epoch held by this node, if any.</param>
/// <param name="Lease">Latest observed lease record, if any.</param>
/// <param name="Reason">Short machine-readable status/failure reason.</param>
/// <param name="RoleKey">Scoped lease role key (<c>primary</c>, <c>shared</c>, <c>realm:s6</c>, etc.).</param>
public sealed record HostLeaseStatusSnapshot(
    string NodeId,
    HnmoNodeRole Role,
    bool LeaseHeld,
    long? FenceEpoch,
    HostLeaseRecord? Lease,
    string Reason,
    string RoleKey = HostLeaseRules.PrimaryRoleKey);

/// <summary>
/// Result of a promote or demote request executed by <see cref="IHostLeaseCoordinator"/>.
/// </summary>
/// <param name="Ok">Whether the transition succeeded.</param>
/// <param name="StatusCode">HTTP status code representing the result (e.g. 200 or 409).</param>
/// <param name="Reason">Short machine-readable reason code.</param>
/// <param name="Status">Updated lease status snapshot.</param>
public sealed record HostLeaseActionResult(
    bool Ok,
    int StatusCode,
    string Reason,
    HostLeaseStatusSnapshot Status);

/// <summary>
/// Coordinates active/standby PostgreSQL lease acquisition, renewal, promotion, demotion, and listener lifecycle.
/// </summary>
public interface IHostLeaseCoordinator
{
    /// <summary>Returns the current lease and role snapshot for this host process.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The status snapshot.</returns>
    Task<HostLeaseStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Atomically promotes this node via the lease store and starts listeners when granted.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Outcome with HTTP status code (<c>409</c> when held by another node).</returns>
    Task<HostLeaseActionResult> PromoteAsync(CancellationToken cancellationToken = default);

    /// <summary>Drains, stops listeners, and releases this node's active lease.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Outcome with HTTP status code.</returns>
    Task<HostLeaseActionResult> DemoteAsync(CancellationToken cancellationToken = default);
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
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        lock (this._lock)
        {
            this._leases.TryGetValue(roleKey, out var existing);
            if (HostLeaseRules.EvaluateRenewal(existing, nodeId, expectedEpoch, nowUtc) is { } reason)
            {
                return Task.FromResult(new HostLeaseDecision(false, existing, reason));
            }

            var updated = existing! with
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
    public Task<bool> BeginDrainAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            if (!this._leases.TryGetValue(roleKey, out var existing)
                || !string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal)
                || existing.FenceEpoch != expectedEpoch
                || !string.Equals(existing.Status, "active", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(false);
            }

            this._leases[roleKey] = existing with { Status = "draining" };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    public Task<bool> ReleaseAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default)
    {
        lock (this._lock)
        {
            if (!this._leases.TryGetValue(roleKey, out var existing)
                || !string.Equals(existing.HolderNodeId, nodeId, StringComparison.Ordinal)
                || existing.FenceEpoch != expectedEpoch)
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
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return new HostLeaseDecision(false, null, "invalid_node_id");
        }

        lock (this._lock)
        {
            this._leases.TryGetValue(roleKey, out var existing);
            if (!HostLeaseRules.CanAcquireOrRenew(existing, nodeId, nowUtc))
            {
                return new HostLeaseDecision(false, existing, "held_by_other");
            }

            var (nextEpoch, reason) = HostLeaseRules.ComputeNextEpochAndReason(existing, nodeId, nowUtc, incrementEpochOnSameHolder);
            var updated = new HostLeaseRecord(
                roleKey,
                nodeId,
                nextEpoch,
                nowUtc,
                nowUtc + ttl,
                "active");
            this._leases[roleKey] = updated;
            return new HostLeaseDecision(true, updated, reason);
        }
    }
}
