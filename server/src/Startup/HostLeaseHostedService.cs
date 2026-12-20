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
    private readonly Func<string> _nodeIdProvider;
    private readonly Func<HnmoNodeRole> _configuredRoleProvider;
    private readonly Func<CancellationToken, Task> _startListenersAsync;
    private readonly Func<CancellationToken, Task> _stopListenersAsync;
    private readonly ILogger<HostLeaseHostedService> _logger;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _renewInterval;
    private readonly bool _enforceInitialAcquire;
    private readonly Action<HnmoNodeRole>? _onRoleChanged;
    private readonly SemaphoreSlim _transitionLock = new(1, 1);

    private HostLeaseStatusSnapshot _snapshot;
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
        Action<HnmoNodeRole>? onRoleChanged = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(nodeIdProvider);
        ArgumentNullException.ThrowIfNull(configuredRoleProvider);
        ArgumentNullException.ThrowIfNull(startListenersAsync);
        ArgumentNullException.ThrowIfNull(stopListenersAsync);
        ArgumentNullException.ThrowIfNull(logger);

        this._store = store;
        this._nodeIdProvider = nodeIdProvider;
        this._configuredRoleProvider = configuredRoleProvider;
        this._startListenersAsync = startListenersAsync;
        this._stopListenersAsync = stopListenersAsync;
        this._logger = logger;
        this._ttl = leaseTtl ?? HostLeaseRules.DefaultLeaseTtl;
        this._renewInterval = renewInterval ?? TimeSpan.FromSeconds(Math.Max(1, this._ttl.TotalSeconds / 3));
        this._enforceInitialAcquire = enforceInitialAcquire;
        this._onRoleChanged = onRoleChanged;
        this._snapshot = new HostLeaseStatusSnapshot(
            nodeIdProvider(),
            configuredRoleProvider(),
            LeaseHeld: false,
            FenceEpoch: null,
            Lease: null,
            Reason: "initializing");
    }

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
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, configuredRole, false, null, null, "configured_non_active"), configuredRole);
                return;
            }

            if (!this._enforceInitialAcquire)
            {
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, false, null, null, "single_node_local"), HnmoNodeRole.Active);
                return;
            }

            try
            {
                var decision = await this._store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, nodeId, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                if (decision.Granted && decision.Lease is { } lease)
                {
                    this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, true, lease.FenceEpoch, lease, decision.Reason), HnmoNodeRole.Active);
                    this._logger.LogInformation("Acquired active host lease for node {NodeId} (epoch {Epoch}).", nodeId, lease.FenceEpoch);
                }
                else
                {
                    this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, decision.Lease, decision.Reason), HnmoNodeRole.Standby);
                    this._logger.LogWarning("Host lease denied on startup for node {NodeId} ({Reason}); staying in standby with listeners closed.", nodeId, decision.Reason);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, "lease_acquire_error"), HnmoNodeRole.Standby);
                this._logger.LogError(ex, "Failed to acquire active host lease on startup for node {NodeId}; failing closed to standby.", nodeId);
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
            if (current.LeaseHeld)
            {
                try
                {
                    await this._store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, current.NodeId, cancellationToken).ConfigureAwait(false);
                    await this._store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, current.NodeId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._logger.LogWarning(ex, "Failed to release host lease cleanly during shutdown for node {NodeId}.", current.NodeId);
                }

                this.UpdateSnapshot(new HostLeaseStatusSnapshot(current.NodeId, HnmoNodeRole.Standby, false, null, null, "released_on_shutdown"), HnmoNodeRole.Standby);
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
            var decision = await this._store.TryPromoteAsync(HostLeaseRules.PrimaryRoleKey, nodeId, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            if (!decision.Granted || decision.Lease is null)
            {
                var deniedSnapshot = current with
                {
                    NodeId = nodeId,
                    Lease = decision.Lease ?? current.Lease,
                    Reason = decision.Reason,
                };
                Volatile.Write(ref this._snapshot, deniedSnapshot);
                this._logger.LogWarning("Rejected promote request for node {NodeId}: {Reason}.", nodeId, decision.Reason);
                return new HostLeaseActionResult(false, StatusCodes.Status409Conflict, decision.Reason, deniedSnapshot);
            }

            var activeSnapshot = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Active, true, decision.Lease.FenceEpoch, decision.Lease, decision.Reason);
            this.UpdateSnapshot(activeSnapshot, HnmoNodeRole.Active);
            try
            {
                await this._startListenersAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to start listeners after acquiring lease for node {NodeId}; releasing lease.", nodeId);
                try
                {
                    await this._store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, nodeId, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception releaseEx)
                {
                    this._logger.LogWarning(releaseEx, "Failed to release lease after listener start error for node {NodeId}.", nodeId);
                }

                var reverted = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, "listener_start_failed");
                this.UpdateSnapshot(reverted, HnmoNodeRole.Standby);
                throw;
            }

            this._logger.LogInformation("Promoted node {NodeId} to active (epoch {Epoch}).", nodeId, decision.Lease.FenceEpoch);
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
            this.UpdateSnapshot(Volatile.Read(ref this._snapshot) with { NodeId = nodeId, Role = HnmoNodeRole.Draining, Reason = "draining" }, HnmoNodeRole.Draining);

            try
            {
                await this._store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, nodeId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogWarning(ex, "Could not mark lease draining for node {NodeId}; continuing listener shutdown.", nodeId);
            }

            await this._stopListenersAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await this._store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, nodeId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogWarning(ex, "Could not release host lease for node {NodeId} after stopping listeners.", nodeId);
            }

            var standbySnapshot = new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, null, "released");
            this.UpdateSnapshot(standbySnapshot, HnmoNodeRole.Standby);
            this._logger.LogInformation("Demoted node {NodeId} to standby; listeners stopped and lease released.", nodeId);
            return new HostLeaseActionResult(true, StatusCodes.Status200OK, "released", standbySnapshot);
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
                var decision = await this._store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, current.NodeId, expectedEpoch, this._ttl, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
                if (decision.Granted && decision.Lease is { } renewed)
                {
                    Volatile.Write(ref this._snapshot, current with { Lease = renewed, Reason = decision.Reason });
                    return true;
                }

                this._logger.LogError("Lost host lease for node {NodeId} ({Reason}); stopping listeners to prevent split-brain.", current.NodeId, decision.Reason);
                await this.FenceToStandbyUnlockedAsync(current.NodeId, decision.Lease, decision.Reason, cancellationToken).ConfigureAwait(false);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (current.Lease is { } lastLease && DateTimeOffset.UtcNow >= lastLease.LeaseUntilUtc)
                {
                    this._logger.LogError(ex, "Host lease renewal failed past expiry for node {NodeId}; stopping listeners to prevent split-brain.", current.NodeId);
                    await this.FenceToStandbyUnlockedAsync(current.NodeId, lastLease, "renew_failed_expired", cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    this._logger.LogWarning(ex, "Transient host lease renewal failure for node {NodeId}; will retry before expiry.", current.NodeId);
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
        this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Draining, false, null, lease, reason), HnmoNodeRole.Draining);
        try
        {
            await this._stopListenersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogError(ex, "Error while stopping listeners after losing host lease for node {NodeId}.", nodeId);
        }

        this.UpdateSnapshot(new HostLeaseStatusSnapshot(nodeId, HnmoNodeRole.Standby, false, null, lease, reason), HnmoNodeRole.Standby);
    }

    private void UpdateSnapshot(HostLeaseStatusSnapshot snapshot, HnmoNodeRole role)
    {
        Volatile.Write(ref this._snapshot, snapshot);
        this._onRoleChanged?.Invoke(role);
    }
}
