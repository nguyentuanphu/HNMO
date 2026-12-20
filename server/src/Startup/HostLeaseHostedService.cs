// <copyright file="HostLeaseHostedService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages active/standby PostgreSQL lease acquisition, periodic renewal with fail-closed listener fencing,
/// and manual promote/demote transitions for <c>HNMO.Startup</c>.
/// </summary>
public sealed class HostLeaseHostedService : IHostedService, IHostLeaseCoordinator, IDisposable
{
    private readonly IHostLeaseStore _store;
    private readonly string _roleKey;
    private readonly Func<string> _nodeIdProvider;
    private readonly Func<HnmoNodeRole> _configuredRoleProvider;
    private readonly Func<CancellationToken, Task> _startListenersAsync;
    private readonly Func<CancellationToken, Task> _stopListenersAsync;
    private readonly ILogger<HostLeaseHostedService> _logger;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _renewInterval;
    private readonly TimeSpan _expirySafetyMargin;
    private readonly TimeProvider _timeProvider;
    private readonly bool _enforceInitialAcquire;
    private readonly Action<HnmoNodeRole>? _onRoleChanged;
    private readonly SemaphoreSlim _transitionLock = new(1, 1);

    private HostLeaseStatusSnapshot _snapshot;
    private long? _leaseAttemptTimestamp;
    private bool _startupAcquired;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="HostLeaseHostedService"/> class.
    /// </summary>
    /// <param name="store">The lease store (typically <c>PostgresHostLeaseStore</c>).</param>
    /// <param name="nodeIdProvider">Provider returning the stable node identifier.</param>
    /// <param name="configuredRoleProvider">Provider returning the configured role from host settings.</param>
    /// <param name="startListenersAsync">Callback starting ConnectServer/ChatServer/GameServer listeners on promotion.</param>
    /// <param name="stopListenersAsync">Callback stopping ConnectServer/ChatServer/GameServer listeners on demotion or lease loss.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="leaseTtl">Optional lease TTL (defaults to <see cref="HostLeaseRules.DefaultLeaseTtl"/>).</param>
    /// <param name="renewInterval">Optional renewal interval (defaults to one-third of <paramref name="leaseTtl"/>).</param>
    /// <param name="enforceInitialAcquire">Whether startup must acquire a lease from <paramref name="store"/> before allowing listeners.</param>
    /// <param name="onRoleChanged">Optional callback notified whenever the authoritative node role changes.</param>
    /// <param name="roleKey">Optional scoped lease role key (defaults to <see cref="HostLeaseRules.PrimaryRoleKey"/>).</param>
    /// <param name="timeProvider">Optional monotonic clock provider used for lease-expiry fencing.</param>
    /// <param name="expirySafetyMargin">Optional safety margin subtracted from <paramref name="leaseTtl"/> when checking monotonic expiry.</param>
    public HostLeaseHostedService(
        IHostLeaseStore store,
        Func<string> nodeIdProvider,
        Func<HnmoNodeRole> configuredRoleProvider,
        Func<CancellationToken, Task> startListenersAsync,
        Func<CancellationToken, Task> stopListenersAsync,
        ILogger<HostLeaseHostedService> logger,
        TimeSpan? leaseTtl = null,
        TimeSpan? renewInterval = null,
        bool enforceInitialAcquire = true,
        Action<HnmoNodeRole>? onRoleChanged = null,
        string? roleKey = null,
        TimeProvider? timeProvider = null,
        TimeSpan? expirySafetyMargin = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(nodeIdProvider);
        ArgumentNullException.ThrowIfNull(configuredRoleProvider);
        ArgumentNullException.ThrowIfNull(startListenersAsync);
        ArgumentNullException.ThrowIfNull(stopListenersAsync);
        ArgumentNullException.ThrowIfNull(logger);

        this._store = store;
        this._roleKey = string.IsNullOrWhiteSpace(roleKey) ? HostLeaseRules.PrimaryRoleKey : roleKey.Trim();
        this._nodeIdProvider = nodeIdProvider;
        this._configuredRoleProvider = configuredRoleProvider;
        this._startListenersAsync = startListenersAsync;
        this._stopListenersAsync = stopListenersAsync;
        this._logger = logger;
        this._ttl = leaseTtl ?? HostLeaseRules.DefaultLeaseTtl;
        this._renewInterval = renewInterval ?? TimeSpan.FromSeconds(Math.Max(1, this._ttl.TotalSeconds / 3));
        this._timeProvider = timeProvider ?? TimeProvider.System;
        var defaultMargin = TimeSpan.FromSeconds(Math.Min(2, Math.Max(0.25, this._ttl.TotalSeconds * 0.1)));
        var resolvedMargin = expirySafetyMargin ?? defaultMargin;
        this._expirySafetyMargin = resolvedMargin < TimeSpan.Zero ? TimeSpan.Zero : (resolvedMargin >= this._ttl ? TimeSpan.Zero : resolvedMargin);
        this._enforceInitialAcquire = enforceInitialAcquire;
        this._onRoleChanged = onRoleChanged;
        this._snapshot = new HostLeaseStatusSnapshot(
            nodeIdProvider(),
            configuredRoleProvider(),
            LeaseHeld: false,
            FenceEpoch: null,
            Lease: null,
            Reason: "initializing",
            RoleKey: this._roleKey);
    }

    /// <summary>Gets the scoped lease role key managed by this service.</summary>
    internal string RoleKey => this._roleKey;

    /// <summary>
    /// Performs the initial startup lease check/acquisition idempotently before server containers bind listeners.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the startup lease evaluation.</returns>
    public async Task AcquireOnStartupAsync(CancellationToken cancellationToken = default)
    {
        await this._transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._startupAcquired)
            {
                return;
            }

            this._startupAcquired = true;
            var nodeId = this._nodeIdProvider();
            var configuredRole = this._configuredRoleProvider();

            if (!HostLeaseRules.CanStartGameListeners(configuredRole))
            {
                this._leaseAttemptTimestamp = null;
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, configuredRole, false, null, null, "configured_non_active", this._roleKey), configuredRole);
                return;
            }

            if (!this._enforceInitialAcquire)
            {
                this._leaseAttemptTimestamp = null;
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, false, null, null, "single_node_local", this._roleKey), HnmoNodeRole.Active);
                return;
            }

            try
            {
                var attemptTimestamp = this._timeProvider.GetTimestamp();
                var decision = await this._store.TryAcquireAsync(this._roleKey, nodeId, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                if (decision.Granted && decision.Lease is { } lease)
                {
                    this._leaseAttemptTimestamp = attemptTimestamp;
                    this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, true, lease.FenceEpoch, lease, decision.Reason, this._roleKey), HnmoNodeRole.Active);
                    this._logger.LogInformation("Acquired active host lease {RoleKey} for node {NodeId} (epoch {Epoch}).", this._roleKey, nodeId, lease.FenceEpoch);
                }
                else
                {
                    this._leaseAttemptTimestamp = null;
                    this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, decision.Lease, decision.Reason, this._roleKey), HnmoNodeRole.Standby);
                    this._logger.LogWarning("Host lease {RoleKey} denied on startup for node {NodeId} ({Reason}); staying in standby with listeners closed.", this._roleKey, nodeId, decision.Reason);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._leaseAttemptTimestamp = null;
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, "lease_acquire_error", this._roleKey), HnmoNodeRole.Standby);
                this._logger.LogError(ex, "Failed to acquire active host lease {RoleKey} on startup for node {NodeId}; failing closed to standby.", this._roleKey, nodeId);
            }
        }
        finally
        {
            this._transitionLock.Release();
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        return this.StartInternalAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref this._loopCts, null);
        var task = Interlocked.Exchange(ref this._loopTask, null);
        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
                if (task is not null)
                {
                    await task.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            finally
            {
                cts.Dispose();
            }
        }

        await this._transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref this._snapshot);
            if (current.LeaseHeld && current.FenceEpoch is { } expectedEpoch)
            {
                try
                {
                    await this._store.BeginDrainAsync(this._roleKey, current.NodeId, expectedEpoch, cancellationToken).ConfigureAwait(false);
                    await this._store.ReleaseAsync(this._roleKey, current.NodeId, expectedEpoch, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._logger.LogWarning(ex, "Failed to release host lease {RoleKey} cleanly during shutdown for node {NodeId}.", this._roleKey, current.NodeId);
                }

                this._leaseAttemptTimestamp = null;
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(current.NodeId, HnmoNodeRole.Standby, false, null, null, "released_on_shutdown", this._roleKey), HnmoNodeRole.Standby);
            }
        }
        finally
        {
            this._transitionLock.Release();
        }
    }

    /// <inheritdoc />
    public Task<HostLeaseStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Volatile.Read(ref this._snapshot));

    /// <inheritdoc />
    public async Task<HostLeaseActionResult> PromoteAsync(CancellationToken cancellationToken = default)
    {
        await this._transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nodeId = this._nodeIdProvider();
            var current = Volatile.Read(ref this._snapshot);
            var attemptTimestamp = this._timeProvider.GetTimestamp();
            var decision = await this._store.TryPromoteAsync(this._roleKey, nodeId, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            if (!decision.Granted || decision.Lease is null)
            {
                var deniedSnapshot = current with
                {
                    NodeId = nodeId,
                    Lease = decision.Lease ?? current.Lease,
                    Reason = decision.Reason,
                    RoleKey = this._roleKey,
                };
                Volatile.Write(ref this._snapshot, deniedSnapshot);
                this._logger.LogWarning("Rejected promote request for lease {RoleKey} on node {NodeId}: {Reason}.", this._roleKey, nodeId, decision.Reason);
                return new HostLeaseActionResult(false, StatusCodes.Status409Conflict, decision.Reason, deniedSnapshot);
            }

            this._leaseAttemptTimestamp = attemptTimestamp;
            var activeSnapshot = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, true, decision.Lease.FenceEpoch, decision.Lease, decision.Reason, this._roleKey);
            this.UpdateSnapshot(activeSnapshot, HnmoNodeRole.Active);
            try
            {
                await this._startListenersAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to start listeners after acquiring lease {RoleKey} for node {NodeId}; stopping partial listeners and releasing lease.", this._roleKey, nodeId);
                try
                {
                    await this._stopListenersAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception stopEx)
                {
                    this._logger.LogWarning(stopEx, "Failed to stop partially started listeners after promote failure for node {NodeId}.", nodeId);
                }

                try
                {
                    await this._store.ReleaseAsync(this._roleKey, nodeId, decision.Lease.FenceEpoch, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception releaseEx)
                {
                    this._logger.LogWarning(releaseEx, "Failed to release lease {RoleKey} after listener start error for node {NodeId}.", this._roleKey, nodeId);
                }

                this._leaseAttemptTimestamp = null;
                var reverted = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, "listener_start_failed", this._roleKey);
                this.UpdateSnapshot(reverted, HnmoNodeRole.Standby);
                throw;
            }

            this._logger.LogInformation("Promoted node {NodeId} to active on lease {RoleKey} (epoch {Epoch}).", nodeId, this._roleKey, decision.Lease.FenceEpoch);
            return new HostLeaseActionResult(true, StatusCodes.Status200OK, decision.Reason, activeSnapshot);
        }
        finally
        {
            this._transitionLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<HostLeaseActionResult> DemoteAsync(CancellationToken cancellationToken = default)
    {
        await this._transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nodeId = this._nodeIdProvider();
            var current = Volatile.Read(ref this._snapshot);
            var heldEpoch = current.LeaseHeld ? current.FenceEpoch : null;
            this.UpdateSnapshot(current with { NodeId = nodeId, Role = HnmoNodeRole.Draining, Reason = "draining", RoleKey = this._roleKey }, HnmoNodeRole.Draining);

            if (heldEpoch is { } drainEpoch)
            {
                try
                {
                    await this._store.BeginDrainAsync(this._roleKey, nodeId, drainEpoch, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._logger.LogWarning(ex, "Could not mark lease {RoleKey} draining for node {NodeId}; continuing listener shutdown.", this._roleKey, nodeId);
                }
            }

            await this._stopListenersAsync(cancellationToken).ConfigureAwait(false);

            var released = heldEpoch is null;
            if (heldEpoch is { } releaseEpoch)
            {
                try
                {
                    released = await this._store.ReleaseAsync(this._roleKey, nodeId, releaseEpoch, cancellationToken).ConfigureAwait(false);
                    if (!released)
                    {
                        this._logger.LogWarning("Lease {RoleKey} release returned false for node {NodeId} (epoch {Epoch}).", this._roleKey, nodeId, releaseEpoch);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    released = false;
                    this._logger.LogWarning(ex, "Could not release host lease {RoleKey} for node {NodeId} after stopping listeners.", this._roleKey, nodeId);
                }
            }

            this._leaseAttemptTimestamp = null;
            var reason = released ? "released" : "release_failed";
            var standbySnapshot = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, reason, this._roleKey);
            this.UpdateSnapshot(standbySnapshot, HnmoNodeRole.Standby);
            if (released)
            {
                this._logger.LogInformation("Demoted node {NodeId} to standby on lease {RoleKey}; listeners stopped and lease released.", nodeId, this._roleKey);
                return new HostLeaseActionResult(true, StatusCodes.Status200OK, reason, standbySnapshot);
            }

            this._logger.LogWarning("Demoted node {NodeId} locally to standby on lease {RoleKey}, but lease release failed.", nodeId, this._roleKey);
            return new HostLeaseActionResult(false, StatusCodes.Status503ServiceUnavailable, reason, standbySnapshot);
        }
        finally
        {
            this._transitionLock.Release();
        }
    }

    /// <summary>Executes a single lease renewal tick, fencing off listeners immediately if the lease is lost or expires.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when an active lease was renewed; otherwise <see langword="false"/>.</returns>
    internal async Task<bool> RunRenewalTickAsync(CancellationToken cancellationToken = default)
    {
        await this._transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref this._snapshot);
            if (!current.LeaseHeld || current.FenceEpoch is not { } expectedEpoch)
            {
                return false;
            }

            try
            {
                // Start the monotonic renewal clock BEFORE the RPC so network RTT counts against our budget.
                var attemptTimestamp = this._timeProvider.GetTimestamp();
                var decision = await this._store.TryRenewAsync(this._roleKey, current.NodeId, expectedEpoch, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                if (decision.Granted && decision.Lease is { } renewed)
                {
                    this._leaseAttemptTimestamp = attemptTimestamp;
                    Volatile.Write(ref this._snapshot, current with { Lease = renewed, Reason = decision.Reason, RoleKey = this._roleKey });
                    return true;
                }

                this._logger.LogError("Lost host lease {RoleKey} for node {NodeId} ({Reason}); stopping listeners to prevent split-brain.", this._roleKey, current.NodeId, decision.Reason);
                await this.FenceToStandbyUnlockedAsync(current.NodeId, decision.Lease, decision.Reason, cancellationToken).ConfigureAwait(false);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var elapsed = this._leaseAttemptTimestamp is { } grantedTs
                    ? this._timeProvider.GetElapsedTime(grantedTs)
                    : TimeSpan.MaxValue;
                var effectiveBudget = this._ttl - this._expirySafetyMargin;
                if (elapsed >= effectiveBudget)
                {
                    this._logger.LogError(ex, "Host lease {RoleKey} renewal failed past monotonic expiry budget ({Elapsed} >= {Budget}) for node {NodeId}; stopping listeners to prevent split-brain.", this._roleKey, elapsed, effectiveBudget, current.NodeId);
                    await this.FenceToStandbyUnlockedAsync(current.NodeId, current.Lease, "renew_failed_expired", cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    this._logger.LogWarning(ex, "Transient host lease {RoleKey} renewal failure for node {NodeId} ({Elapsed} elapsed of {Budget} budget); will retry before expiry.", this._roleKey, current.NodeId, elapsed, effectiveBudget);
                }

                return false;
            }
        }
        finally
        {
            this._transitionLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._loopCts?.Dispose();
        this._transitionLock.Dispose();
    }

    private async Task StartInternalAsync(CancellationToken cancellationToken)
    {
        await this.AcquireOnStartupAsync(cancellationToken).ConfigureAwait(false);
        if (this._loopTask is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        this._loopCts = cts;
        this._loopTask = Task.Run(() => this.RunRenewalLoopAsync(cts.Token), CancellationToken.None);
    }

    private async Task RunRenewalLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(this._renewInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await this.RunRenewalTickAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this._logger.LogError(ex, "Unexpected error in host lease renewal loop.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task FenceToStandbyUnlockedAsync(string nodeId, HostLeaseRecord? lease, string reason, CancellationToken cancellationToken)
    {
        this._leaseAttemptTimestamp = null;
        this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Draining, false, null, lease, reason, this._roleKey), HnmoNodeRole.Draining);
        try
        {
            await this._stopListenersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogError(ex, "Error while stopping listeners after losing host lease {RoleKey} for node {NodeId}.", this._roleKey, nodeId);
        }

        this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, lease, reason, this._roleKey), HnmoNodeRole.Standby);
    }

    private void UpdateSnapshot(HostLeaseStatusSnapshot snapshot, HnmoNodeRole role)
    {
        Volatile.Write(ref this._snapshot, snapshot);
        this._onRoleChanged?.Invoke(role);
    }
}
