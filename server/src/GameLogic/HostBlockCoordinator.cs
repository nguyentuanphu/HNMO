// <copyright file="HostBlockCoordinator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging;

/// <summary>Lifecycle state of a Hub-signed host block.</summary>
public enum HostBlockState
{
    /// <summary>No active Hub block.</summary>
    None = 0,

    /// <summary>A validly signed block is active and the 10-minute graceful shutdown countdown is running.</summary>
    NoticeCountdown = 1,

    /// <summary>The 10-minute countdown completed (or startup saw a valid block) and servers are stopped/refused.</summary>
    StoppedBlocked = 2,
}

/// <summary>
/// Coordinates Hub-signed host blocks: 10-minute EN/VI player notices (at 10, 5, and 1 minute),
/// blocking new logins during the countdown, graceful <see cref="IManageableServer.ShutdownAsync"/>,
/// start refusal, and cancellation/restart when unblocked.
/// </summary>
public sealed class HostBlockCoordinator
{
    /// <summary>Default 10-minute notice period before shutting down servers.</summary>
    public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromMinutes(10);

    private readonly Lock _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _gracePeriod;
    private readonly TimeSpan _firstReminderRemaining;
    private readonly TimeSpan _finalReminderRemaining;

    private Func<IReadOnlyList<IManageableServer>> _getServers = static () => [];
    private Func<CancellationToken, Task>? _onUnblockedRestartAsync;
    private ILogger? _logger;
    private CancellationTokenSource? _countdownCts;
    private Task? _countdownTask;
    private bool _subscribed;

    /// <summary>Initializes a new instance of the <see cref="HostBlockCoordinator"/> class.</summary>
    /// <param name="timeProvider">Optional time provider for countdown delays.</param>
    /// <param name="gracePeriod">Optional total grace period (defaults to 10 minutes).</param>
    /// <param name="firstReminderRemaining">Optional first reminder remaining time (defaults to 5 minutes).</param>
    /// <param name="finalReminderRemaining">Optional final reminder remaining time (defaults to 1 minute).</param>
    public HostBlockCoordinator(
        TimeProvider? timeProvider = null,
        TimeSpan? gracePeriod = null,
        TimeSpan? firstReminderRemaining = null,
        TimeSpan? finalReminderRemaining = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._gracePeriod = gracePeriod ?? DefaultGracePeriod;
        this._firstReminderRemaining = firstReminderRemaining ?? TimeSpan.FromMinutes(5);
        this._finalReminderRemaining = finalReminderRemaining ?? TimeSpan.FromMinutes(1);
    }

    /// <summary>Gets the shared process-wide coordinator used by runtime services.</summary>
    public static HostBlockCoordinator Shared { get; } = new();

    /// <summary>Raised whenever <see cref="State"/> changes.</summary>
    public event EventHandler<HostBlockState>? StateChanged;

    /// <summary>Gets the current block state.</summary>
    public HostBlockState State
    {
        get
        {
            lock (this._sync)
            {
                return this._state;
            }
        }
    }

    private HostBlockState _state;
    private SeasonSwitchEntry? _activeBlock;
    private DateTimeOffset? _shutdownAtUtc;
    private bool _isShuttingDown;
    private bool _restartAfterShutdown;
    private CancellationTokenSource? _untilCts;
    private DateTimeOffset? _scheduledUntilUtc;

    /// <summary>Gets a value indicating whether any Hub block is active (countdown or stopped).</summary>
    public bool IsBlocked => this.State != HostBlockState.None;

    /// <summary>Gets a value indicating whether new player logins must be refused.</summary>
    public bool AreLoginsBlocked => this.State != HostBlockState.None;

    /// <summary>Gets a value indicating whether starting game/connect/chat servers must be refused.</summary>
    public bool IsStartRefused => this.State != HostBlockState.None;

    /// <summary>Gets a value indicating whether remote control must be disabled.</summary>
    public bool IsRemoteControlDisabled => this.State != HostBlockState.None;

    /// <summary>Gets the active signed block switch, if any.</summary>
    public SeasonSwitchEntry? ActiveBlock
    {
        get
        {
            lock (this._sync)
            {
                return this._activeBlock;
            }
        }
    }

    /// <summary>Gets the UTC timestamp when the current 10-minute countdown will shut down servers.</summary>
    public DateTimeOffset? ShutdownAtUtc
    {
        get
        {
            lock (this._sync)
            {
                return this._shutdownAtUtc;
            }
        }
    }

    /// <summary>Configures server discovery, unblock restart callback, and logger.</summary>
    /// <param name="getServers">Returns the managed servers in the host process.</param>
    /// <param name="onUnblockedRestartAsync">Optional callback invoked when unblocked after stopping.</param>
    /// <param name="logger">Optional logger.</param>
    public void Configure(
        Func<IReadOnlyList<IManageableServer>> getServers,
        Func<CancellationToken, Task>? onUnblockedRestartAsync = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(getServers);
        lock (this._sync)
        {
            this._getServers = getServers;
            this._onUnblockedRestartAsync = onUnblockedRestartAsync;
            this._logger = logger;
        }
    }

    /// <summary>Subscribes <see cref="Shared"/> to <see cref="DeveloperHub.FeaturePolicyChanged"/>.</summary>
    public void EnsureSubscribed()
    {
        lock (this._sync)
        {
            if (this._subscribed)
            {
                return;
            }

            DeveloperHub.FeaturePolicyChanged += this.OnFeaturePolicyChanged;
            this._subscribed = true;
        }
    }

    /// <summary>Evaluates an effective policy snapshot and updates the block lifecycle.</summary>
    /// <param name="policy">The effective policy state.</param>
    /// <param name="immediateStopIfBlocked">When <see langword="true"/> (e.g. cold startup), enter <see cref="HostBlockState.StoppedBlocked"/> immediately.</param>
    /// <param name="persistedStartedUtc">Optional persisted UTC timestamp when an in-progress countdown began before a restart.</param>
    public void EvaluatePolicy(
        EffectiveFeaturePolicyState? policy,
        bool immediateStopIfBlocked = false,
        DateTimeOffset? persistedStartedUtc = null)
    {
        var evalNow = this._timeProvider.GetUtcNow();
        var isValidPolicy = policy is { Status: FeaturePolicyStatus.Valid, IsVerified: true };
        var isValidBlock = SeasonSwitchEvaluator.IsAllSeasonsEmergencyStop(
            policy,
            evalNow,
            HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId,
            out var representative);

        CancellationTokenSource? ctsToCancel = null;
        CancellationTokenSource? untilCtsToCancel = null;
        Task? taskToStart = null;
        var shouldBroadcastCancel = false;
        Func<CancellationToken, Task>? restartCallback = null;
        HostBlockState? newState = null;

        lock (this._sync)
        {
            if (isValidBlock)
            {
                this._activeBlock = representative;
                this._restartAfterShutdown = false;
                if (this._state == HostBlockState.None && !this._isShuttingDown)
                {
                    if (immediateStopIfBlocked)
                    {
                        this._state = HostBlockState.StoppedBlocked;
                        this._shutdownAtUtc = null;
                        newState = this._state;
                        this.ScheduleUntilExpiryLocked(representative!);
                    }
                    else
                    {
                        var now = evalNow;
                        var startedAt = persistedStartedUtc is { } prior && prior <= now ? prior : now;
                        var remaining = (startedAt + this._gracePeriod) - now;
                        if (remaining <= TimeSpan.Zero)
                        {
                            if (this._getServers().Any(s => s.ServerState != ServerState.Stopped))
                            {
                                this._state = HostBlockState.NoticeCountdown;
                                this._shutdownAtUtc = evalNow;
                                this._countdownCts?.Cancel();
                                this._countdownCts?.Dispose();
                                var cts = new CancellationTokenSource();
                                this._countdownCts = cts;
                                this._countdownTask = taskToStart = this.RunCountdownAsync(cts, representative!, TimeSpan.Zero);
                            }
                            else
                            {
                                this._state = HostBlockState.StoppedBlocked;
                                this._shutdownAtUtc = null;
                                newState = this._state;
                                this.ScheduleUntilExpiryLocked(representative!);
                            }
                        }
                        else
                        {
                            this._state = HostBlockState.NoticeCountdown;
                            this._shutdownAtUtc = startedAt + this._gracePeriod;
                            this._countdownCts?.Cancel();
                            this._countdownCts?.Dispose();
                            var cts = new CancellationTokenSource();
                            this._countdownCts = cts;
                            this._countdownTask = taskToStart = this.RunCountdownAsync(cts, representative!, remaining);
                            newState = this._state;
                        }
                    }
                }
                else if (this._state == HostBlockState.NoticeCountdown
                    && persistedStartedUtc is { } prior
                    && prior <= evalNow
                    && Math.Abs(((prior + this._gracePeriod) - (this._shutdownAtUtc ?? DateTimeOffset.MinValue)).TotalSeconds) > 1.0)
                {
                    var remaining = (prior + this._gracePeriod) - evalNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        this._countdownCts?.Cancel();
                        this._countdownCts?.Dispose();
                        if (this._getServers().Any(s => s.ServerState != ServerState.Stopped))
                        {
                            this._shutdownAtUtc = evalNow;
                            var cts = new CancellationTokenSource();
                            this._countdownCts = cts;
                            this._countdownTask = taskToStart = this.RunCountdownAsync(cts, representative!, TimeSpan.Zero);
                        }
                        else
                        {
                            this._countdownCts = null;
                            this._countdownTask = null;
                            this._state = HostBlockState.StoppedBlocked;
                            this._shutdownAtUtc = null;
                            newState = this._state;
                            this.ScheduleUntilExpiryLocked(representative!);
                        }
                    }
                    else
                    {
                        this._shutdownAtUtc = prior + this._gracePeriod;
                        this._countdownCts?.Cancel();
                        this._countdownCts?.Dispose();
                        var cts = new CancellationTokenSource();
                        this._countdownCts = cts;
                        this._countdownTask = taskToStart = this.RunCountdownAsync(cts, representative!, remaining);
                    }
                }
                else if (this._state == HostBlockState.StoppedBlocked)
                {
                    this.ScheduleUntilExpiryLocked(representative!);
                }
            }
            else if (isValidPolicy)
            {
                untilCtsToCancel = this._untilCts;
                this._untilCts = null;
                this._scheduledUntilUtc = null;

                if (this._isShuttingDown)
                {
                    this._state = HostBlockState.None;
                    this._activeBlock = null;
                    this._shutdownAtUtc = null;
                    this._restartAfterShutdown = true;
                    newState = this._state;
                }
                else if (this._state == HostBlockState.NoticeCountdown)
                {
                    ctsToCancel = this._countdownCts;
                    this._countdownCts = null;
                    this._countdownTask = null;
                    this._state = HostBlockState.None;
                    this._activeBlock = null;
                    this._shutdownAtUtc = null;
                    shouldBroadcastCancel = true;
                    newState = this._state;
                }
                else if (this._state == HostBlockState.StoppedBlocked)
                {
                    this._state = HostBlockState.None;
                    this._activeBlock = null;
                    this._shutdownAtUtc = null;
                    restartCallback = this._onUnblockedRestartAsync;
                    newState = this._state;
                }
            }
        }

        if (untilCtsToCancel is not null)
        {
            untilCtsToCancel.Cancel();
            untilCtsToCancel.Dispose();
        }

        if (ctsToCancel is not null)
        {
            ctsToCancel.Cancel();
            ctsToCancel.Dispose();
        }

        if (newState is { } changed)
        {
            this.StateChanged?.Invoke(this, changed);
        }

        if (shouldBroadcastCancel)
        {
            _ = this.BroadcastCancelNoticeAsync();
        }

        if (restartCallback is not null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await restartCallback(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this._logger?.LogError(ex, "Failed to restart servers after Hub unblock.");
                }
            });
        }

        _ = taskToStart;
    }

    /// <summary>Waits for any active countdown task (used by tests).</summary>
    internal Task? GetCountdownTaskForTests()
    {
        lock (this._sync)
        {
            return this._countdownTask;
        }
    }

    private void OnFeaturePolicyChanged(object? sender, EffectiveFeaturePolicyState state)
    {
        _ = sender;
        this.EvaluatePolicy(state);
    }

    private async Task RunCountdownAsync(CancellationTokenSource cts, SeasonSwitchEntry block, TimeSpan? totalRemainingOverride = null)
    {
        var ct = cts.Token;
        var totalRemaining = totalRemainingOverride ?? this._gracePeriod;
        try
        {
            if (totalRemaining > TimeSpan.Zero)
            {
                await this.BroadcastShutdownNoticeAsync(totalRemaining, block).ConfigureAwait(false);

                var elapsed = TimeSpan.Zero;
                if (this._firstReminderRemaining > TimeSpan.Zero && this._firstReminderRemaining < totalRemaining)
                {
                    var waitFirst = totalRemaining - this._firstReminderRemaining;
                    await Task.Delay(waitFirst, this._timeProvider, ct).ConfigureAwait(false);
                    elapsed += waitFirst;
                    await this.BroadcastShutdownNoticeAsync(this._firstReminderRemaining, block).ConfigureAwait(false);
                }

                if (this._finalReminderRemaining > TimeSpan.Zero && this._finalReminderRemaining < totalRemaining - elapsed)
                {
                    var waitFinal = (totalRemaining - elapsed) - this._finalReminderRemaining;
                    await Task.Delay(waitFinal, this._timeProvider, ct).ConfigureAwait(false);
                    elapsed += waitFinal;
                    await this.BroadcastShutdownNoticeAsync(this._finalReminderRemaining, block).ConfigureAwait(false);
                }

                var remaining = totalRemaining - elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, this._timeProvider, ct).ConfigureAwait(false);
                }
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            lock (this._sync)
            {
                this._isShuttingDown = true;
            }

            await this.ShutdownServersAsync().ConfigureAwait(false);

            var transitioned = false;
            Func<CancellationToken, Task>? restartAfterShutdownCallback = null;
            lock (this._sync)
            {
                this._isShuttingDown = false;
                if (this._restartAfterShutdown)
                {
                    this._restartAfterShutdown = false;
                    this._state = HostBlockState.None;
                    this._activeBlock = null;
                    this._shutdownAtUtc = null;
                    this._countdownCts = null;
                    this._countdownTask = null;
                    restartAfterShutdownCallback = this._onUnblockedRestartAsync;
                }
                else if (ReferenceEquals(this._countdownCts, cts) && !ct.IsCancellationRequested)
                {
                    this._state = HostBlockState.StoppedBlocked;
                    this._shutdownAtUtc = null;
                    this._countdownCts = null;
                    this._countdownTask = null;
                    transitioned = true;
                    this.ScheduleUntilExpiryLocked(this._activeBlock ?? block);
                }
            }

            if (transitioned)
            {
                this.StateChanged?.Invoke(this, HostBlockState.StoppedBlocked);
            }

            if (restartAfterShutdownCallback is not null)
            {
                await restartAfterShutdownCallback(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled when the block was taken back within the notice period.
        }
        catch (Exception ex)
        {
            this._logger?.LogError(ex, "HostBlockCoordinator countdown failed.");
        }
    }

    private async Task BroadcastShutdownNoticeAsync(TimeSpan remaining, SeasonSwitchEntry block)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        var isInitial = remaining >= this._gracePeriod;
        var reasonEn = string.IsNullOrWhiteSpace(block.ReasonEn) ? string.Empty : $" Reason: {block.ReasonEn}";
        var reasonVi = string.IsNullOrWhiteSpace(block.ReasonVi) ? string.Empty : $" Lý do: {block.ReasonVi}";
        var en = isInitial
            ? $"[System] This server will shut down in {minutes} minutes to save all progress. New logins are paused.{reasonEn}"
            : $"[System] Server shutdown in {minutes} minute(s). All progress will be saved.";
        var vi = isInitial
            ? $"[Hệ thống] Máy chủ sẽ dừng sau {minutes} phút để lưu toàn bộ dữ liệu. Tạm ngừng đăng nhập mới.{reasonVi}"
            : $"[Hệ thống] Máy chủ sẽ dừng sau {minutes} phút. Toàn bộ dữ liệu sẽ được lưu.";

        await this.BroadcastToAllGameServersAsync(en, vi).ConfigureAwait(false);
    }

    private Task BroadcastCancelNoticeAsync()
    {
        const string en = "[System] The scheduled server shutdown has been cancelled. Logins are open again.";
        const string vi = "[Hệ thống] Lịch dừng máy chủ đã được hủy. Đăng nhập đã mở lại bình thường.";
        return this.BroadcastToAllGameServersAsync(en, vi);
    }

    private async Task BroadcastToAllGameServersAsync(string en, string vi)
    {
        IReadOnlyList<IManageableServer> servers;
        lock (this._sync)
        {
            servers = this._getServers();
        }

        foreach (var server in servers.OfType<IGameServer>())
        {
            if (server.ServerState != ServerState.Started)
            {
                continue;
            }

            try
            {
                await server.SendGlobalMessageAsync(en, MessageType.GoldenCenter).ConfigureAwait(false);
                await server.SendGlobalMessageAsync(vi, MessageType.GoldenCenter).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger?.LogWarning(ex, "Failed to send Hub block notice to GameServer {ServerId}.", server.Id);
            }
        }
    }

    private async Task ShutdownServersAsync()
    {
        IReadOnlyList<IManageableServer> servers;
        lock (this._sync)
        {
            servers = this._getServers();
        }

        // Stop game servers first so all players are saved cleanly, then other servers.
        var ordered = servers
            .OfType<IGameServer>()
            .Cast<IManageableServer>()
            .Concat(servers.Where(s => s is not IGameServer))
            .ToList();

        foreach (var server in ordered)
        {
            if (server.ServerState == ServerState.Stopped)
            {
                continue;
            }

            try
            {
                await server.ShutdownAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger?.LogError(ex, "Failed to shut down server {ServerId} during Hub block.", server.Id);
            }
        }
    }

    private void ScheduleUntilExpiryLocked(SeasonSwitchEntry block)
    {
        if (block.Until is not { } until)
        {
            this._untilCts?.Cancel();
            this._untilCts?.Dispose();
            this._untilCts = null;
            this._scheduledUntilUtc = null;
            return;
        }

        if (this._scheduledUntilUtc == until && this._untilCts is not null)
        {
            return;
        }

        this._untilCts?.Cancel();
        this._untilCts?.Dispose();
        var cts = new CancellationTokenSource();
        this._untilCts = cts;
        this._scheduledUntilUtc = until;
        var maxDelayChunk = TimeSpan.FromDays(20);
        _ = Task.Run(async () =>
        {
            try
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    var remaining = until - this._timeProvider.GetUtcNow();
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }

                    var chunk = remaining > maxDelayChunk ? maxDelayChunk : remaining;
                    await Task.Delay(chunk, this._timeProvider, cts.Token).ConfigureAwait(false);
                }

                if (cts.Token.IsCancellationRequested)
                {
                    return;
                }

                Func<CancellationToken, Task>? restart = null;
                var changed = false;
                lock (this._sync)
                {
                    if (ReferenceEquals(this._untilCts, cts) && this._state == HostBlockState.StoppedBlocked)
                    {
                        this._untilCts = null;
                        this._scheduledUntilUtc = null;
                        this._state = HostBlockState.None;
                        this._activeBlock = null;
                        this._shutdownAtUtc = null;
                        restart = this._onUnblockedRestartAsync;
                        changed = true;
                    }
                }

                if (changed)
                {
                    this.StateChanged?.Invoke(this, HostBlockState.None);
                }

                if (restart is not null)
                {
                    await restart(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                this._logger?.LogError(ex, "HostBlockCoordinator Until-expiry task failed.");
            }
        });
    }
}
