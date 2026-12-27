// <copyright file="UpnpPortForwardingEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages automatic UPnP IGD / NAT-PMP / PCP router port forwarding with fail-closed port allowlisting,
/// CGNAT/double-NAT detection, IP-exposure acknowledgement gating, lease renewal, and HNMO-owned cleanup.
/// </summary>
internal sealed class UpnpPortForwardingEngine : IUpnpPortForwardingService, IDisposable
{
    internal const string NeedsGoogleMessageEn = "Opening ports in the router needs a Google account. Sign in with Google on the Host profile page.";
    internal const string NeedsGoogleMessageVi = "Cần đăng nhập Google để mở cổng trên router. Hãy đăng nhập ở trang Hồ sơ máy chủ.";
    internal const string DisabledMessageEn = "Automatic port forwarding (UPnP/NAT-PMP) is disabled.";
    internal const string DisabledMessageVi = "Tự động mở cổng (UPnP/NAT-PMP) đang tắt.";
    internal const string IpWarningMessageEn = "Enabling UPnP/NAT-PMP exposes your real public IP address directly to players. Confirm the IP exposure acknowledgement to continue, or use Cloudflare Tunnel instead.";
    internal const string IpWarningMessageVi = "Bật UPnP/NAT-PMP sẽ để lộ địa chỉ IP công khai thật của máy chạy HNMO. Vui lòng xác nhận cảnh báo lộ IP để tiếp tục, hoặc dùng Cloudflare Tunnel thay thế.";
    internal const string NoGatewayMessageEn = "No compatible UPnP/NAT-PMP/PCP gateway was found on this network. Use Cloudflare Tunnel or forward ports manually.";
    internal const string NoGatewayMessageVi = "Không tìm thấy router hỗ trợ UPnP/NAT-PMP/PCP trên mạng này. Hãy dùng Cloudflare Tunnel hoặc mở cổng thủ công.";
    internal const string CgnatMessageEn = "CGNAT or double NAT detected (non-public router WAN IP). Direct port forwarding cannot receive players; Cloudflare Tunnel is recommended instead.";
    internal const string CgnatMessageVi = "Phát hiện CGNAT hoặc NAT kép (IP WAN không công khai). Không thể mở cổng trực tiếp để đón người chơi; nên dùng Cloudflare Tunnel thay thế.";

    private readonly Func<HostSettings> _loadSettings;
    private readonly Func<bool> _isAllowed;
    private readonly Action<HostSettings> _saveSettings;
    private readonly Func<int> _webPortProvider;
    private readonly Func<IReadOnlyList<RealmEndpointSnapshot>> _snapshotsProvider;
    private readonly IUpnpGatewayTransport _transport;
    private readonly bool _ownsTransport;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<int?> _actorPortProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<(int ExternalPort, string Protocol), OwnedMapping> _ownedMappings = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);
    private readonly object _stateGate = new();
    private CancellationToken _shutdownToken = CancellationToken.None;
    private Timer? _renewalTimer;
    private UpnpStatusSnapshot _snapshot;
    private int _disposed;

    // What the last run looked at, and when the next one is due at the latest.
    private HashSet<UpnpPortMappingRequest> _lastEligible = [];
    private DateTimeOffset _nextSyncUtc;

    // The host cleared the ports while forwarding stays on: the check only goes on closing, it opens nothing.
    private bool _isPaused;

    private sealed record OwnedMapping(
        UpnpDiscoveredGateway Gateway,
        UpnpPortMappingRequest Request,
        DateTimeOffset ExpiresAtUtc);

    public UpnpPortForwardingEngine(
        Func<HostSettings> loadSettings,
        Action<HostSettings> saveSettings,
        Func<int> webPortProvider,
        Func<IReadOnlyList<RealmEndpointSnapshot>> snapshotsProvider,
        IUpnpGatewayTransport transport,
        ILogger logger,
        TimeProvider? timeProvider = null,
        Func<int?>? actorPortProvider = null,
        bool ownsTransport = false,
        Func<bool>? isAllowed = null)
    {
        this._isAllowed = isAllowed ?? (static () => true);
        this._loadSettings = loadSettings ?? throw new ArgumentNullException(nameof(loadSettings));
        this._saveSettings = saveSettings ?? throw new ArgumentNullException(nameof(saveSettings));
        this._webPortProvider = webPortProvider ?? throw new ArgumentNullException(nameof(webPortProvider));
        this._snapshotsProvider = snapshotsProvider ?? throw new ArgumentNullException(nameof(snapshotsProvider));
        this._transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this._ownsTransport = ownsTransport;
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._actorPortProvider = actorPortProvider ?? UpnpPortAllowlist.ReadActorPortFromEnvironment;

        this._snapshot = CreateDisabledSnapshot(lastSyncUtc: null);
    }

    internal void SetShutdownToken(CancellationToken cancellationToken)
    {
        lock (this._stateGate)
        {
            this._shutdownToken = cancellationToken;
        }
    }

    /// <summary>Whether ports are to be opened: the host switched it on and may use it. The saved switch stays as it is.</summary>
    private bool IsSwitchedOn(HostSettings settings) => settings.UpnpEnabled && this._isAllowed();

    /// <summary>Returns whether <see cref="HostSettings.UpnpEnabled"/> is currently true and the host may open ports.</summary>
    public bool IsEnabledInSettings() => this.IsSwitchedOn(this._loadSettings());

    /// <summary>Returns the count of currently tracked HNMO-owned mappings.</summary>
    internal int OwnedMappingCount
    {
        get
        {
            lock (this._stateGate)
            {
                return this._ownedMappings.Count;
            }
        }
    }

    public Task<UpnpStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        lock (this._stateGate)
        {
            return Task.FromResult(this._snapshot);
        }
    }

    public Task<IReadOnlyList<UpnpPortMappingRequest>> ResolveEligiblePortsAsync(CancellationToken cancellationToken = default)
    {
        var settings = this._loadSettings();
        var context = this.BuildAllowlistContext(settings, settings.UpnpIncludeWebPort, settings.UpnpIncludeGamePorts);
        return Task.FromResult(UpnpPortAllowlist.ResolveEligible(context));
    }

    public async Task<UpnpStatusSnapshot> ApplyAsync(UpnpApplyOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.ThrowIfDisposed();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.ThrowIfDisposed();
            if (options.Enabled && !this._isAllowed())
            {
                // What the host chose before stays saved, for the time after the sign-in.
                return CreateDisabledSnapshot(this._timeProvider.GetUtcNow()) with
                {
                    ErrorCode = UpnpErrorCodes.NeedsGoogleAccount,
                    MessageEn = NeedsGoogleMessageEn,
                    MessageVi = NeedsGoogleMessageVi,
                };
            }

            if (options.Enabled && !options.AcknowledgeIpExposure)
            {
                var current = this.GetSnapshotCopy();
                return new UpnpStatusSnapshot(
                    Enabled: this.IsSwitchedOn(this._loadSettings()),
                    State: current.State,
                    ActiveProtocol: current.ActiveProtocol,
                    GatewayAddress: current.GatewayAddress,
                    ExternalIpAddress: current.ExternalIpAddress,
                    IsCgnatOrDoubleNat: current.IsCgnatOrDoubleNat,
                    LastSyncUtc: current.LastSyncUtc,
                    ErrorCode: UpnpErrorCodes.IpWarningRequired,
                    MessageEn: IpWarningMessageEn,
                    MessageVi: IpWarningMessageVi,
                    Mappings: current.Mappings);
            }

            var leaseSeconds = NormalizeLeaseDuration(options.LeaseDurationSeconds);
            var settings = this._loadSettings();
            settings.UpnpEnabled = options.Enabled;
            settings.UpnpIncludeWebPort = options.IncludeWebPort;
            settings.UpnpIncludeGamePorts = options.IncludeGamePorts;
            settings.UpnpLeaseDurationSeconds = leaseSeconds;
            this._saveSettings(settings);

            if (!options.Enabled)
            {
                return await this.SwitchOffInternalAsync(cancellationToken).ConfigureAwait(false);
            }

            return await this.SyncInternalAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    public async Task<UpnpStatusSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        this.ThrowIfDisposed();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.ThrowIfDisposed();
            var settings = this._loadSettings();
            if (!this.IsSwitchedOn(settings))
            {
                // Switched off in the settings file: what HNMO opened in the router is closed as well.
                return await this.SwitchOffInternalAsync(cancellationToken).ConfigureAwait(false);
            }

            return await this.SyncInternalAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Closes the ports which HNMO opened in the router. One which the router doesn't close stays in the list.</summary>
    private async Task<UpnpStatusSnapshot> SwitchOffInternalAsync(CancellationToken cancellationToken)
    {
        this.StopRenewalTimer();
        this._isPaused = false;
        var (removedCount, failures) = await this.ClearOwnedMappingsInternalAsync(cancellationToken).ConfigureAwait(false);
        this.TryClosingAgainLater(failures.Count);
        var now = this._timeProvider.GetUtcNow();
        var disabled = failures.Count == 0
            ? CreateDisabledSnapshot(now)
            : new UpnpStatusSnapshot(
                Enabled: false,
                State: removedCount > 0 ? UpnpServiceState.Partial : UpnpServiceState.Error,
                ActiveProtocol: this.GetSnapshotCopy().ActiveProtocol,
                GatewayAddress: this.GetSnapshotCopy().GatewayAddress,
                ExternalIpAddress: this.GetSnapshotCopy().ExternalIpAddress,
                IsCgnatOrDoubleNat: false,
                LastSyncUtc: now,
                ErrorCode: removedCount > 0 ? UpnpErrorCodes.PartialMapping : (failures[0].ErrorCode ?? UpnpErrorCodes.UnknownError),
                MessageEn: $"UPnP disabled; removed {removedCount} mapping(s), but {failures.Count} could not be removed from the gateway.",
                MessageVi: $"Đã tắt UPnP; đã xóa {removedCount} ánh xạ nhưng còn {failures.Count} ánh xạ không xóa được khỏi router.",
                Mappings: failures);
        this.SetSnapshot(disabled);
        return disabled;
    }

    public async Task<UpnpStatusSnapshot> ClearMappingsAsync(CancellationToken cancellationToken = default)
    {
        this.ThrowIfDisposed();

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.ThrowIfDisposed();
            this.StopRenewalTimer();
            var (removedCount, failures) = await this.ClearOwnedMappingsInternalAsync(cancellationToken).ConfigureAwait(false);
            this._isPaused = true;
            this.TryClosingAgainLater(failures.Count);
            var enabled = this.IsSwitchedOn(this._loadSettings());
            var current = this.GetSnapshotCopy();
            var now = this._timeProvider.GetUtcNow();
            var snapshot = failures.Count == 0
                ? new UpnpStatusSnapshot(
                    Enabled: enabled,
                    State: UpnpServiceState.Disabled,
                    ActiveProtocol: UpnpProtocolKind.None,
                    GatewayAddress: null,
                    ExternalIpAddress: null,
                    IsCgnatOrDoubleNat: false,
                    LastSyncUtc: now,
                    ErrorCode: enabled ? null : UpnpErrorCodes.Disabled,
                    MessageEn: enabled
                        ? "All HNMO-owned port mappings have been cleared; forwarding is paused until you refresh or re-apply."
                        : "All HNMO-owned port mappings have been cleared.",
                    MessageVi: enabled
                        ? "Đã xóa toàn bộ ánh xạ cổng do HNMO tạo; tự động mở cổng đang tạm dừng cho đến khi làm mới hoặc áp dụng lại."
                        : "Đã xóa toàn bộ ánh xạ cổng do HNMO tạo.",
                    Mappings: [])
                : new UpnpStatusSnapshot(
                    Enabled: enabled,
                    State: removedCount > 0 ? UpnpServiceState.Partial : UpnpServiceState.Error,
                    ActiveProtocol: current.ActiveProtocol,
                    GatewayAddress: current.GatewayAddress,
                    ExternalIpAddress: current.ExternalIpAddress,
                    IsCgnatOrDoubleNat: false,
                    LastSyncUtc: now,
                    ErrorCode: removedCount > 0 ? UpnpErrorCodes.PartialMapping : (failures[0].ErrorCode ?? UpnpErrorCodes.UnknownError),
                    MessageEn: $"Removed {removedCount} mapping(s); {failures.Count} mapping(s) could not be removed from the gateway.",
                    MessageVi: $"Đã xóa {removedCount} ánh xạ; không thể xóa {failures.Count} ánh xạ khỏi router.",
                    Mappings: failures);
            this.SetSnapshot(snapshot);
            return snapshot;
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Stops the renewal timer and attempts bounded best-effort removal of HNMO-owned mappings on shutdown.</summary>
    public async Task ClearMappingsBestEffortAsync(TimeSpan timeout)
    {
        this.StopRenewalTimer();
        if (this.OwnedMappingCount == 0)
        {
            return;
        }

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await this._gate.WaitAsync(cts.Token).ConfigureAwait(false);
            try
            {
                await this.ClearOwnedMappingsInternalAsync(cts.Token).ConfigureAwait(false);
            }
            finally
            {
                this._gate.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            this._logger.LogDebug("UPnP shutdown cleanup ended early: {Message}", ex.Message);
        }
    }

    public void StopRenewalTimer()
    {
        lock (this._stateGate)
        {
            this._renewalTimer?.Dispose();
            this._renewalTimer = null;
        }
    }

    private static int NormalizeLeaseDuration(int leaseDurationSeconds)
    {
        if (leaseDurationSeconds <= 0)
        {
            return UpnpErrorCodes.DefaultLeaseDurationSeconds;
        }

        return Math.Clamp(leaseDurationSeconds, UpnpErrorCodes.MinLeaseDurationSeconds, UpnpErrorCodes.MaxLeaseDurationSeconds);
    }

    private static UpnpStatusSnapshot CreateDisabledSnapshot(DateTimeOffset? lastSyncUtc) => new(
        Enabled: false,
        State: UpnpServiceState.Disabled,
        ActiveProtocol: UpnpProtocolKind.None,
        GatewayAddress: null,
        ExternalIpAddress: null,
        IsCgnatOrDoubleNat: false,
        LastSyncUtc: lastSyncUtc,
        ErrorCode: UpnpErrorCodes.Disabled,
        MessageEn: DisabledMessageEn,
        MessageVi: DisabledMessageVi,
        Mappings: []);

    private UpnpAllowlistContext BuildAllowlistContext(HostSettings settings, bool includeWeb, bool includeGame) => new(
        Settings: settings,
        WebPort: this._webPortProvider(),
        Snapshots: this._snapshotsProvider(),
        IncludeWebPort: includeWeb,
        IncludeGamePorts: includeGame,
        ActorPort: this._actorPortProvider(),
        UtcNow: this._timeProvider.GetUtcNow());

    private async Task<UpnpStatusSnapshot> SyncInternalAsync(HostSettings settings, CancellationToken cancellationToken)
    {
        // Without a router, or without a running season, it is tried again: a router restarts, and a season starts later.
        var next = RetryInterval;
        this._isPaused = false;
        try
        {
            this._lastEligible = [.. this.ResolveEligible(settings)];
            var snapshot = await this.SyncOnceAsync(settings, cancellationToken).ConfigureAwait(false);
            if (snapshot is { State: UpnpServiceState.Active, Mappings.Count: > 0 } && !this.HasPortsToClose())
            {
                next = TimeSpan.FromSeconds(Math.Clamp(snapshot.Mappings.Min(m => m.LeaseDurationSeconds) / 2, 60, 43200));
            }

            return snapshot;
        }
        finally
        {
            this._nextSyncUtc = this._timeProvider.GetUtcNow() + next;
            this.ScheduleCheck();
        }
    }

    /// <summary>Gets a value indicating whether a port of a stopped season is still open, because the router refused to close it.</summary>
    private bool HasPortsToClose()
    {
        var wanted = this._lastEligible.Select(e => (e.ExternalPort, e.Protocol)).ToHashSet();
        lock (this._stateGate)
        {
            return this._ownedMappings.Keys.Any(key => !wanted.Contains(key));
        }
    }

    /// <summary>The router refused to close a port: it's asked again, until it does or the port's time in the router is over.</summary>
    private void TryClosingAgainLater(int stillOpen)
    {
        if (stillOpen > 0)
        {
            this._nextSyncUtc = this._timeProvider.GetUtcNow() + RetryInterval;
            this.ScheduleCheck();
        }
    }

    /// <summary>A port whose time in the router is over is closed by the router itself, there is nothing left to ask for.</summary>
    private void ForgetExpiredMappings()
    {
        var now = this._timeProvider.GetUtcNow();
        lock (this._stateGate)
        {
            foreach (var key in this._ownedMappings.Where(kv => kv.Value.ExpiresAtUtc <= now).Select(kv => kv.Key).ToList())
            {
                this._ownedMappings.Remove(key);
            }
        }
    }

    private IReadOnlyList<UpnpPortMappingRequest> ResolveEligible(HostSettings settings) =>
        UpnpPortAllowlist.ResolveEligible(this.BuildAllowlistContext(settings, settings.UpnpIncludeWebPort, settings.UpnpIncludeGamePorts));

    private async Task<UpnpStatusSnapshot> SyncOnceAsync(HostSettings settings, CancellationToken cancellationToken)
    {
        var now = this._timeProvider.GetUtcNow();
        this.SetSnapshot(new UpnpStatusSnapshot(
            Enabled: true,
            State: UpnpServiceState.Discovering,
            ActiveProtocol: UpnpProtocolKind.None,
            GatewayAddress: null,
            ExternalIpAddress: null,
            IsCgnatOrDoubleNat: false,
            LastSyncUtc: now,
            ErrorCode: null,
            MessageEn: "Discovering router gateway...",
            MessageVi: "Đang dò tìm router...",
            Mappings: this.GetSnapshotCopy().Mappings));

        UpnpDiscoveredGateway? gateway;
        try
        {
            gateway = await this._transport.DiscoverGatewayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return this.FailAndStore(UpnpServiceState.Error, UpnpProtocolKind.None, null, null, false, UpnpErrorCodes.Timeout,
                "Gateway discovery timed out.", "Hết thời gian chờ khi dò tìm router.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogWarning(ex, "UPnP gateway discovery failed.");
            return this.FailAndStore(UpnpServiceState.Error, UpnpProtocolKind.None, null, null, false, UpnpErrorCodes.UnknownError,
                "Gateway discovery failed.", "Không thể dò tìm router.");
        }

        if (gateway is null)
        {
            return this.FailAndStore(UpnpServiceState.Unavailable, UpnpProtocolKind.None, null, null, false, UpnpErrorCodes.NoGateway,
                NoGatewayMessageEn, NoGatewayMessageVi);
        }

        var gatewayText = UpnpIpClassifier.Normalize(gateway.GatewayAddress).ToString();
        UpnpGatewayExternalIpResult extResult;
        try
        {
            extResult = await this._transport.GetExternalIpAsync(gateway, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return this.FailAndStore(UpnpServiceState.Error, gateway.Protocol, gatewayText, null, false, UpnpErrorCodes.Timeout,
                "Timed out querying gateway WAN IP.", "Hết thời gian chờ khi lấy IP WAN từ router.");
        }

        if (!extResult.Ok)
        {
            var errorCode = extResult.ErrorCode ?? UpnpErrorCodes.UnknownError;
            var state = errorCode == UpnpErrorCodes.Timeout ? UpnpServiceState.Error : UpnpServiceState.Unavailable;
            return this.FailAndStore(state, gateway.Protocol, gatewayText, null, false, errorCode,
                extResult.ErrorDetail ?? "Failed to query gateway WAN IP.",
                "Không thể lấy địa chỉ IP WAN từ router.");
        }

        var externalIp = extResult.ExternalIp is not null ? UpnpIpClassifier.Normalize(extResult.ExternalIp) : null;
        if (externalIp is not null && UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(externalIp))
        {
            await this.ClearOwnedMappingsInternalAsync(cancellationToken).ConfigureAwait(false);
            return this.FailAndStore(UpnpServiceState.Unavailable, gateway.Protocol, gatewayText, externalIp.ToString(), true,
                UpnpErrorCodes.CgnatDetected, CgnatMessageEn, CgnatMessageVi);
        }

        var localAddress = await this._transport.GetLocalAddressForGatewayAsync(gateway.GatewayAddress, cancellationToken).ConfigureAwait(false);
        if (localAddress is null)
        {
            return this.FailAndStore(UpnpServiceState.Error, gateway.Protocol, gatewayText, externalIp?.ToString(), false,
                UpnpErrorCodes.NoGateway, "Could not determine local LAN address for the gateway.", "Không xác định được địa chỉ LAN nội bộ.");
        }

        var allowlistContext = this.BuildAllowlistContext(settings, settings.UpnpIncludeWebPort, settings.UpnpIncludeGamePorts);
        var eligible = UpnpPortAllowlist.ResolveEligible(allowlistContext);
        var desiredKeys = eligible.Select(e => (e.ExternalPort, e.Protocol)).ToHashSet();

        // Remove any previously HNMO-owned mappings that are no longer eligible.
        await this.RemoveStaleOwnedMappingsAsync(desiredKeys, cancellationToken).ConfigureAwait(false);

        var leaseSeconds = NormalizeLeaseDuration(settings.UpnpLeaseDurationSeconds);
        var mappingStatuses = new List<UpnpPortMappingStatus>(eligible.Count);
        var mappedCount = 0;
        string? firstFailureCode = null;
        string? firstFailureDetail = null;

        foreach (var req in eligible)
        {
            if (!UpnpPortAllowlist.TryValidate(req, allowlistContext, out var validationError, out var validationDetail))
            {
                firstFailureCode ??= validationError ?? UpnpErrorCodes.InvalidPortRefused;
                firstFailureDetail ??= validationDetail;
                mappingStatuses.Add(new UpnpPortMappingStatus(
                    req.InternalPort, req.ExternalPort, req.Protocol, req.Role, req.RealmKey,
                    false, 0, null, validationError ?? UpnpErrorCodes.InvalidPortRefused, validationDetail));
                continue;
            }

            UpnpGatewayMapResult mapResult;
            try
            {
                mapResult = await this._transport.AddPortMappingAsync(gateway, req, localAddress, leaseSeconds, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                mapResult = new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.Timeout, "Port mapping timed out.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                mapResult = new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, ex.Message);
            }

            if (mapResult.Ok)
            {
                // For pure PCP routers that did not answer NAT-PMP external address queries, inspect the PCP-assigned external IP.
                if (externalIp is null && mapResult.AssignedExternalIp is not null)
                {
                    externalIp = UpnpIpClassifier.Normalize(mapResult.AssignedExternalIp);
                    if (UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(externalIp))
                    {
                        try
                        {
                            await this._transport.DeletePortMappingAsync(gateway, req, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                        }

                        await this.ClearOwnedMappingsInternalAsync(cancellationToken).ConfigureAwait(false);
                        return this.FailAndStore(UpnpServiceState.Unavailable, gateway.Protocol, gatewayText, externalIp.ToString(), true,
                            UpnpErrorCodes.CgnatDetected, CgnatMessageEn, CgnatMessageVi);
                    }
                }

                if (mapResult.GrantedLeaseSeconds <= 0)
                {
                    firstFailureCode ??= UpnpErrorCodes.UnknownError;
                    firstFailureDetail ??= "Gateway returned a zero lease duration; treating port as unmapped.";
                    mappingStatuses.Add(new UpnpPortMappingStatus(
                        req.InternalPort, req.ExternalPort, req.Protocol, req.Role, req.RealmKey,
                        false, 0, null, UpnpErrorCodes.UnknownError, "Gateway returned a zero lease duration."));
                    continue;
                }

                var grantedLease = Math.Min(mapResult.GrantedLeaseSeconds, UpnpErrorCodes.MaxLeaseDurationSeconds);
                var expiresAt = this._timeProvider.GetUtcNow().AddSeconds(grantedLease);
                lock (this._stateGate)
                {
                    this._ownedMappings[(req.ExternalPort, req.Protocol)] = new OwnedMapping(gateway, req, expiresAt);
                }

                mappedCount++;
                mappingStatuses.Add(new UpnpPortMappingStatus(
                    req.InternalPort, req.ExternalPort, req.Protocol, req.Role, req.RealmKey,
                    true, grantedLease, expiresAt, null, null));
            }
            else
            {
                firstFailureCode ??= mapResult.ErrorCode ?? UpnpErrorCodes.UnknownError;
                firstFailureDetail ??= mapResult.ErrorDetail;
                mappingStatuses.Add(new UpnpPortMappingStatus(
                    req.InternalPort, req.ExternalPort, req.Protocol, req.Role, req.RealmKey,
                    false, 0, null, mapResult.ErrorCode ?? UpnpErrorCodes.UnknownError, mapResult.ErrorDetail));
            }
        }

        UpnpServiceState finalState;
        string? finalErrorCode;
        string messageEn;
        string messageVi;

        if (eligible.Count == 0)
        {
            finalState = UpnpServiceState.Active;
            finalErrorCode = null;
            messageEn = "No eligible ports selected or active yet.";
            messageVi = "Chưa có cổng hợp lệ nào được chọn hoặc đang chạy.";
        }
        else if (mappedCount == eligible.Count)
        {
            finalState = UpnpServiceState.Active;
            finalErrorCode = null;
            messageEn = $"Forwarded {mappedCount} port(s) via {gateway.Protocol}.";
            messageVi = $"Đã mở {mappedCount} cổng qua {gateway.Protocol}.";
        }
        else if (mappedCount > 0)
        {
            finalState = UpnpServiceState.Partial;
            finalErrorCode = UpnpErrorCodes.PartialMapping;
            messageEn = $"Forwarded {mappedCount}/{eligible.Count} port(s); some failed ({firstFailureCode}).";
            messageVi = $"Chỉ mở được {mappedCount}/{eligible.Count} cổng; một số cổng lỗi ({firstFailureCode}).";
        }
        else
        {
            finalState = UpnpServiceState.Error;
            finalErrorCode = firstFailureCode ?? UpnpErrorCodes.UnknownError;
            messageEn = firstFailureDetail ?? "Failed to forward eligible ports.";
            messageVi = $"Không thể mở các cổng đã chọn ({finalErrorCode}).";
        }

        var snapshot = new UpnpStatusSnapshot(
            Enabled: true,
            State: finalState,
            ActiveProtocol: gateway.Protocol,
            GatewayAddress: gatewayText,
            ExternalIpAddress: externalIp?.ToString(),
            IsCgnatOrDoubleNat: false,
            LastSyncUtc: this._timeProvider.GetUtcNow(),
            ErrorCode: finalErrorCode,
            MessageEn: messageEn,
            MessageVi: messageVi,
            Mappings: mappingStatuses);
        this.SetSnapshot(snapshot);
        return snapshot;
    }

    private UpnpStatusSnapshot FailAndStore(
        UpnpServiceState state,
        UpnpProtocolKind protocol,
        string? gatewayAddress,
        string? externalIp,
        bool isCgnat,
        string errorCode,
        string messageEn,
        string messageVi)
    {
        var snapshot = new UpnpStatusSnapshot(
            Enabled: true,
            State: state,
            ActiveProtocol: protocol,
            GatewayAddress: gatewayAddress,
            ExternalIpAddress: externalIp,
            IsCgnatOrDoubleNat: isCgnat,
            LastSyncUtc: this._timeProvider.GetUtcNow(),
            ErrorCode: errorCode,
            MessageEn: messageEn,
            MessageVi: messageVi,
            Mappings: this.GetPossiblyOpenPorts());
        this.SetSnapshot(snapshot);
        return snapshot;
    }

    /// <summary>Gets the ports which HNMO opened before and whose time in the router isn't over: they may still be open.</summary>
    private List<UpnpPortMappingStatus> GetPossiblyOpenPorts()
    {
        var now = this._timeProvider.GetUtcNow();
        lock (this._stateGate)
        {
            return this._ownedMappings.Values
                .Where(m => m.ExpiresAtUtc > now)
                .OrderBy(m => m.Request.ExternalPort)
                .Select(m => new UpnpPortMappingStatus(
                    m.Request.InternalPort,
                    m.Request.ExternalPort,
                    m.Request.Protocol,
                    m.Request.Role,
                    m.Request.RealmKey,
                    Mapped: true,
                    LeaseDurationSeconds: (int)(m.ExpiresAtUtc - now).TotalSeconds,
                    ExpiresAtUtc: m.ExpiresAtUtc,
                    ErrorCode: null,
                    ErrorDetail: null))
                .ToList();
        }
    }

    private async Task RemoveStaleOwnedMappingsAsync(HashSet<(int ExternalPort, string Protocol)> desiredKeys, CancellationToken cancellationToken)
    {
        List<OwnedMapping> toRemove;
        lock (this._stateGate)
        {
            toRemove = this._ownedMappings
                .Where(kv => !desiredKeys.Contains(kv.Key))
                .Select(kv => kv.Value)
                .ToList();
        }

        foreach (var item in toRemove)
        {
            try
            {
                var unmapResult = await this._transport.DeletePortMappingAsync(item.Gateway, item.Request, cancellationToken).ConfigureAwait(false);
                if (unmapResult.Ok)
                {
                    lock (this._stateGate)
                    {
                        this._ownedMappings.Remove((item.Request.ExternalPort, item.Request.Protocol));
                    }
                }
                else
                {
                    this._logger.LogDebug("Stale UPnP unmap failed for port {Port}: {ErrorCode} {Message}", item.Request.ExternalPort, unmapResult.ErrorCode, unmapResult.ErrorDetail);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogDebug("Best-effort stale UPnP unmap failed for port {Port}: {Message}", item.Request.ExternalPort, ex.Message);
            }
        }
    }

    private async Task<(int RemovedCount, List<UpnpPortMappingStatus> Failures)> ClearOwnedMappingsInternalAsync(CancellationToken cancellationToken)
    {
        List<OwnedMapping> owned;
        lock (this._stateGate)
        {
            owned = [.. this._ownedMappings.Values];
        }

        var removedCount = 0;
        var failures = new List<UpnpPortMappingStatus>();
        foreach (var item in owned)
        {
            try
            {
                var unmapResult = await this._transport.DeletePortMappingAsync(item.Gateway, item.Request, cancellationToken).ConfigureAwait(false);
                if (unmapResult.Ok)
                {
                    lock (this._stateGate)
                    {
                        this._ownedMappings.Remove((item.Request.ExternalPort, item.Request.Protocol));
                    }

                    removedCount++;
                }
                else
                {
                    this._logger.LogDebug("UPnP unmap failed for port {Port}: {ErrorCode} {Message}", item.Request.ExternalPort, unmapResult.ErrorCode, unmapResult.ErrorDetail);
                    failures.Add(new UpnpPortMappingStatus(
                        item.Request.InternalPort,
                        item.Request.ExternalPort,
                        item.Request.Protocol,
                        item.Request.Role,
                        item.Request.RealmKey,
                        Mapped: true,
                        LeaseDurationSeconds: 0,
                        ExpiresAtUtc: item.ExpiresAtUtc,
                        ErrorCode: unmapResult.ErrorCode ?? UpnpErrorCodes.UnknownError,
                        ErrorDetail: unmapResult.ErrorDetail ?? "Gateway did not confirm mapping removal."));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogDebug("Best-effort UPnP unmap failed for port {Port}: {Message}", item.Request.ExternalPort, ex.Message);
                failures.Add(new UpnpPortMappingStatus(
                    item.Request.InternalPort,
                    item.Request.ExternalPort,
                    item.Request.Protocol,
                    item.Request.Role,
                    item.Request.RealmKey,
                    Mapped: true,
                    LeaseDurationSeconds: 0,
                    ExpiresAtUtc: item.ExpiresAtUtc,
                    ErrorCode: UpnpErrorCodes.UnknownError,
                    ErrorDetail: ex.Message));
            }
        }

        return (removedCount, failures);
    }

    private void ScheduleCheck()
    {
        lock (this._stateGate)
        {
            if (Volatile.Read(ref this._disposed) != 0 || this._shutdownToken.IsCancellationRequested)
            {
                return;
            }

            this._renewalTimer?.Dispose();
            // One-shot timer re-armed only after renewal sync completes so overlapping ticks cannot pile up.
            this._renewalTimer = new Timer(_ => _ = this.CheckSafeAsync(), null, CheckInterval, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Looks whether the ports have to be opened again: the lease runs out, or other seasons run than the last time.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when the router was asked.</returns>
    internal async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        var settings = this._loadSettings();
        var isOn = this.IsSwitchedOn(settings);
        var isWaiting = this._timeProvider.GetUtcNow() < this._nextSyncUtc;
        var isClosing = isOn ? this._isPaused : !this.GetSnapshotCopy().Enabled;
        if (isWaiting && (isClosing || (isOn && this._lastEligible.SetEquals(this.ResolveEligible(settings)))))
        {
            this.ScheduleCheck();
            return false;
        }

        this.ForgetExpiredMappings();
        await (isOn && this._isPaused ? this.ClearMappingsAsync(cancellationToken) : this.RefreshAsync(cancellationToken)).ConfigureAwait(false);
        return true;
    }

    private async Task CheckSafeAsync()
    {
        CancellationToken shutdownToken;
        CancellationToken disposeToken;
        lock (this._stateGate)
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            shutdownToken = this._shutdownToken;
            try
            {
                disposeToken = this._disposeCts.Token;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }

        if (shutdownToken.IsCancellationRequested || disposeToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken, disposeToken);
            await this.CheckAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            this._logger.LogDebug("Scheduled UPnP check failed: {Message}", ex.Message);
            this.ScheduleCheck();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);

    private UpnpStatusSnapshot GetSnapshotCopy()
    {
        lock (this._stateGate)
        {
            return this._snapshot;
        }
    }

    private void SetSnapshot(UpnpStatusSnapshot snapshot)
    {
        lock (this._stateGate)
        {
            this._snapshot = snapshot;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        lock (this._stateGate)
        {
            this._renewalTimer?.Dispose();
            this._renewalTimer = null;
        }

        try
        {
            this._disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        this._gate.Dispose();
        this._disposeCts.Dispose();
        if (this._ownsTransport && this._transport is IDisposable disposableTransport)
        {
            disposableTransport.Dispose();
        }
    }
}

/// <summary>
/// Hosted lifecycle wrapper for <see cref="UpnpPortForwardingEngine"/>. Performs zero network traffic when
/// <see cref="HostSettings.UpnpEnabled"/> is <see langword="false"/> and removes HNMO-owned mappings on shutdown.
/// </summary>
internal sealed class UpnpPortForwardingHostedService : IHostedService, IDisposable
{
    private static readonly TimeSpan ShutdownCleanupTimeout = TimeSpan.FromSeconds(3);

    private readonly UpnpPortForwardingEngine _engine;
    private readonly ILogger<UpnpPortForwardingHostedService> _logger;
    private readonly CancellationTokenSource _cts = new();

    public UpnpPortForwardingHostedService(
        UpnpPortForwardingEngine engine,
        ILogger<UpnpPortForwardingHostedService> logger)
    {
        this._engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        this._engine.SetShutdownToken(this._cts.Token);
        if (!this._engine.IsEnabledInSettings())
        {
            return Task.CompletedTask;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await this._engine.RefreshAsync(this._cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Initial UPnP port-forwarding sync failed.");
            }
        });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await this._cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        await this._engine.ClearMappingsBestEffortAsync(ShutdownCleanupTimeout).ConfigureAwait(false);
    }

    public void Dispose()
    {
        this._cts.Dispose();
    }
}

/// <summary>No-op fallback transport used when Bridge control endpoints are mapped without a live UPnP engine.</summary>
internal sealed class DisabledUpnpGatewayTransport : IUpnpGatewayTransport
{
    public Task<UpnpDiscoveredGateway?> DiscoverGatewayAsync(CancellationToken cancellationToken)
        => Task.FromResult<UpnpDiscoveredGateway?>(null);

    public Task<UpnpGatewayExternalIpResult> GetExternalIpAsync(UpnpDiscoveredGateway gateway, CancellationToken cancellationToken)
        => Task.FromResult(new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.Disabled, UpnpPortForwardingEngine.DisabledMessageEn));

    public Task<UpnpGatewayMapResult> AddPortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        System.Net.IPAddress localAddress,
        int leaseDurationSeconds,
        CancellationToken cancellationToken)
        => Task.FromResult(new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.Disabled, UpnpPortForwardingEngine.DisabledMessageEn));

    public Task<UpnpGatewayUnmapResult> DeletePortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        CancellationToken cancellationToken)
        => Task.FromResult(new UpnpGatewayUnmapResult(true, null, null));

    public Task<System.Net.IPAddress?> GetLocalAddressForGatewayAsync(System.Net.IPAddress gatewayAddress, CancellationToken cancellationToken)
        => Task.FromResult<System.Net.IPAddress?>(null);
}
