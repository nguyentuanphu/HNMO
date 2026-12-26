// <copyright file="ConnectServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Xor;
using Microsoft.Extensions.Logging;

/// <summary>
/// Accepts player discovery connections, serves patch-version checks, publishes registered game-server loads, and returns game-server endpoints.
/// </summary>
public class ConnectServer : HNMO.Interfaces.IConnectServer, IConnectionSource
{
    private static readonly TimeSpan[] PrimaryBindBackoffSchedule =
    [
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
    ];

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ConnectServer> _logger;
    private readonly RealmGatewayDirectory _directory;
    private readonly PerAddressAdmissionLedger _addressLedger = new();
    private readonly ConcurrentDictionary<Guid, GatewayClientSession> _activeSessions = new();
    private readonly PreAuthIpGate _preAuthGate;
    private readonly byte[] _xor3Keys;
    private readonly Func<TimeSpan, CancellationToken, Task> _retryDelayFunc;
    private readonly Func<IPAddress?, IPAddress?, IPAddress?, IPAddress?>? _echoAddressOverride;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private Listener? _primaryListener;
    private BridgeListenerHost? _bridgeHost;
    private IDisposable? _endpointRegistration;
    private CancellationTokenSource? _startupRetryCts;
    private ServerState _serverState = ServerState.Stopped;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectServer"/> class.
    /// </summary>
    /// <param name="settings">The connect-server settings.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public ConnectServer(IConnectServerSettings settings, ILoggerFactory loggerFactory)
        : this(
            settings ?? throw new ArgumentNullException(nameof(settings)),
            new ClientVersion(
                settings.Client.Season,
                settings.Client.Episode,
                ClientLanguage.Invariant),
            loggerFactory)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectServer"/> class with an explicit <see cref="ClientVersion"/>.
    /// </summary>
    /// <param name="settings">The connect-server settings.</param>
    /// <param name="clientVersion">The client version used to determine server-list wire format.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="preAuthGateOptions">The limits for clients; the environment can change each of them.</param>
    public ConnectServer(IConnectServerSettings settings, ClientVersion clientVersion, ILoggerFactory loggerFactory, PreAuthGateOptions? preAuthGateOptions = null)
        : this(settings, clientVersion, loggerFactory, CreatePreAuthGate(preAuthGateOptions), xor3Keys: null, retryDelayFunc: null, echoAddressOverride: null)
    {
    }

    internal ConnectServer(
        IConnectServerSettings settings,
        ClientVersion clientVersion,
        ILoggerFactory loggerFactory,
        PreAuthIpGate? preAuthGate,
        byte[]? xor3Keys = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelayFunc = null,
        Func<IPAddress?, IPAddress?, IPAddress?, IPAddress?>? echoAddressOverride = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        this.Settings = settings;
        this.ClientVersion = clientVersion;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ConnectServer>();
        this._directory = new RealmGatewayDirectory(clientVersion.Season);
        this._preAuthGate = preAuthGate ?? CreatePreAuthGate(null);
        this._xor3Keys = xor3Keys ?? DefaultKeys.Xor3Keys;
        this._retryDelayFunc = retryDelayFunc ?? Task.Delay;
        this._echoAddressOverride = echoAddressOverride;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => SpecialServerIds.ConnectServer + this.Settings.ServerId;

    /// <inheritdoc />
    public Guid ConfigurationId => this.Settings.ConfigurationId;

    /// <inheritdoc />
    public string Description => this.Settings.Description;

    /// <inheritdoc />
    public ServerType Type => ServerType.ConnectServer;

    /// <inheritdoc />
    public ServerState ServerState
    {
        get => this._serverState;
        private set
        {
            if (this._serverState == value)
            {
                return;
            }

            this._serverState = value;
            this.RaisePropertyChanged(nameof(this.ServerState));
        }
    }

    /// <inheritdoc />
    public int MaximumConnections => this.Settings.MaxConnections;

    /// <inheritdoc />
    public int CurrentConnections => this._activeSessions.Count;

    /// <summary>
    /// Gets the connect-server configuration settings.
    /// </summary>
    public IConnectServerSettings Settings { get; }

    /// <summary>
    /// Gets the invariant client version descriptor associated with this server.
    /// </summary>
    public ClientVersion ClientVersion { get; }

    /// <summary>
    /// Gets or sets an optional provider returning an effective maximum connection cap per game server; setting it refreshes all server loads immediately.
    /// </summary>
    public Func<int>? EffectiveMaximumConnectionsProvider
    {
        get => this._directory.CapOverrideProvider;
        set => this._directory.CapOverrideProvider = value;
    }

    /// <summary>
    /// Gets a snapshot of currently registered game-server entries sorted ascending by <see cref="IGameServerEntry.ServerId"/>.
    /// </summary>
    public IReadOnlyList<IGameServerEntry> GameServerEntries => this._directory.SnapshotEntries();

    /// <summary>
    /// Gets the bound local TCP port of the primary listener, or <c>0</c> when stopped.
    /// </summary>
    internal int BoundPrimaryPort => this._primaryListener?.BoundPort ?? 0;

    /// <summary>
    /// Gets the per-address admission ledger for deterministic testing.
    /// </summary>
    internal PerAddressAdmissionLedger AddressLedger => this._addressLedger;

    /// <summary>
    /// Gets the pre-authentication IP gate for deterministic testing.
    /// </summary>
    internal PreAuthIpGate PreAuthGate => this._preAuthGate;

    /// <summary>
    /// Gets the game-server directory for deterministic testing.
    /// </summary>
    internal RealmGatewayDirectory Directory => this._directory;

    /// <summary>
    /// Resolves the effective client listener port, shifting only the web connect server when <paramref name="hostConnectServerPort"/> overrides default port 44406.
    /// </summary>
    /// <param name="storedPort">The stored connect-server port from database configuration.</param>
    /// <param name="hostConnectServerPort">The configured host connect-server port.</param>
    /// <param name="seasonOffset">The realm port offset (0, 100, 200, 300).</param>
    /// <returns>The effective TCP listener port.</returns>
    public static int ResolveClientListenerPort(int storedPort, int hostConnectServerPort, int seasonOffset = 0) =>
        ConnectWireCodec.ResolveWebListenerPort(storedPort, hostConnectServerPort, seasonOffset);

    /// <summary>
    /// Resolves the effective client listener port for a named realm (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
    /// </summary>
    /// <param name="storedPort">The stored connect-server port from database configuration.</param>
    /// <param name="hostConnectServerPort">The configured host connect-server port.</param>
    /// <param name="season">The realm key.</param>
    /// <returns>The effective TCP listener port.</returns>
    public static int ResolveClientListenerPort(int storedPort, int hostConnectServerPort, string? season) =>
        ConnectWireCodec.ResolveWebListenerPort(storedPort, hostConnectServerPort, season);

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        CancellationTokenSource retryCts;
        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState != ServerState.Stopped)
            {
                return;
            }

            this.ServerState = ServerState.Starting;
            retryCts = new CancellationTokenSource();
            this._startupRetryCts = retryCts;
        }
        finally
        {
            this._lifecycleLock.Release();
        }

        Listener? primary = null;
        BridgeListenerHost? bridgeHost = null;
        try
        {
            var idleTimeout = GatewayClientSession.ResolveEffectiveIdleTimeout(this.Settings.Timeout);
            primary = this.CreateConfiguredListener(this.Settings.ClientListenerPort, bridge: false, idleTimeout);

            var bound = await this.TryBindPrimaryWithRetriesAsync(primary, retryCts.Token).ConfigureAwait(false);
            await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!bound || retryCts.IsCancellationRequested || this.ServerState != ServerState.Starting)
                {
                    primary.Stop();
                    this.CleanupStartupTokenUnlocked();
                    this.ServerState = ServerState.Stopped;
                    return;
                }

                var effectivePrimaryPort = primary.BoundPort > 0 ? primary.BoundPort : this.Settings.ClientListenerPort;
                bridgeHost = new BridgeListenerHost(
                    effectivePrimaryPort,
                    bridgePort => this.CreateConfiguredListener(bridgePort, bridge: true, idleTimeout),
                    this._logger,
                    this.Settings.ListenerBacklog);
                bridgeHost.Start();

                var variantLabel = $"{this.ClientVersion.Season}.{this.ClientVersion.Episode} {this.Settings.Client.Description}".Trim();
                this._primaryListener = primary;
                this._bridgeHost = bridgeHost;
                this._endpointRegistration = EndpointRegistry.Register(() => new EndpointSnapshot(
                    Role: "ConnectServer",
                    ServerId: this.Settings.ServerId,
                    ClientVariant: variantLabel,
                    PrimaryBindAddress: "0.0.0.0",
                    PrimaryPort: effectivePrimaryPort,
                    PrimaryState: primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
                    AdvertisedHost: null,
                    AdvertisedPort: effectivePrimaryPort,
                    BridgeBindAddress: "127.0.0.1",
                    BridgePort: bridgeHost.BridgePort,
                    BridgeState: bridgeHost.State,
                    BridgeError: bridgeHost.Error,
                    BridgeAttempts: bridgeHost.Attempts,
                    BridgeBoundUtc: bridgeHost.BoundUtc));

                this.CleanupStartupTokenUnlocked();
                this.ServerState = ServerState.Started;
                this._logger.LogInformation("Finished starting ConnectServer {ServerId} on port {Port}.", this.Settings.ServerId, effectivePrimaryPort);
            }
            finally
            {
                this._lifecycleLock.Release();
            }
        }
        catch
        {
            bridgeHost?.Dispose();
            primary?.Stop();
            await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                this.CleanupStartupTokenUnlocked();
                if (this.ServerState == ServerState.Starting)
                {
                    this.ServerState = ServerState.Stopped;
                }
            }
            finally
            {
                this._lifecycleLock.Release();
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask ShutdownAsync()
    {
        Listener? primary;
        BridgeListenerHost? bridge;
        IDisposable? registration;

        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState == ServerState.Stopped)
            {
                return;
            }

            this.ServerState = ServerState.Stopping;
            if (this._startupRetryCts is { } retryCts)
            {
                await retryCts.CancelAsync().ConfigureAwait(false);
            }

            registration = Interlocked.Exchange(ref this._endpointRegistration, null);
            bridge = Interlocked.Exchange(ref this._bridgeHost, null);
            primary = Interlocked.Exchange(ref this._primaryListener, null);
        }
        finally
        {
            this._lifecycleLock.Release();
        }

        registration?.Dispose();
        bridge?.Dispose();
        primary?.Stop();

        var sessions = this._activeSessions.Values.ToArray();
        foreach (var session in sessions)
        {
            try
            {
                await session.DisconnectAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Ignored disconnect error during ConnectServer shutdown.");
            }
        }

        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            this.CleanupStartupTokenUnlocked();
            this.ServerState = ServerState.Stopped;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StartAsync(CancellationToken cancellationToken) =>
        this.StartAsync().AsTask();

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StopAsync(CancellationToken cancellationToken) =>
        this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint) =>
        this._directory.RegisterOrUpdate(gameServer, publicEndPoint);

    /// <inheritdoc />
    public void UnregisterGameServer(ushort gameServerId) =>
        this._directory.Unregister(gameServerId);

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections) =>
        this._directory.UpdateConnections(serverId, currentConnections);

    /// <summary>
    /// Recomputes load percentages for all registered game servers immediately.
    /// </summary>
    public void RefreshServerLoads() =>
        this._directory.RefreshAllLoads();

    /// <inheritdoc />
    public IEnumerable<ICapturedConnectionInfo> GetConnections() => this._activeSessions.Values;

    /// <inheritdoc />
    public bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (!this._activeSessions.TryGetValue(connectionId, out var session))
        {
            return false;
        }

        session.AddCaptureSink(sink);
        return true;
    }

    /// <inheritdoc />
    public void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (this._activeSessions.TryGetValue(connectionId, out var session))
        {
            session.RemoveCaptureSink(sink);
        }
    }

    internal IPAddress? ResolveEchoAddress(IPAddress? registeredServerIp, IPAddress? clientLocalIp, IPAddress? clientRemoteIp)
    {
        if (this._echoAddressOverride is not null)
        {
            return this._echoAddressOverride(registeredServerIp, clientLocalIp, clientRemoteIp);
        }

        return AdvertisedAddressPolicy.SelectEchoAddress(registeredServerIp, clientLocalIp, clientRemoteIp);
    }

    internal GatewayClientSession AttachTestConnection(IConnection connection)
    {
        var session = new GatewayClientSession(
            this,
            connection,
            this._directory,
            this._preAuthGate,
            this._xor3Keys,
            this._logger,
            this.RemoveClosedSession);
        if (this._activeSessions.TryAdd(session.Id, session))
        {
            this.RaisePropertyChanged(nameof(this.CurrentConnections));
        }

        return session;
    }

    private static PreAuthIpGate CreatePreAuthGate(PreAuthGateOptions? options)
        => new(PreAuthGateOptions.ApplyEnvironmentOverrides(options ?? new()));

    private Listener CreateConfiguredListener(int port, bool bridge, TimeSpan idleTimeout)
    {
        var listener = new Listener(port, this._loggerFactory, bridge, idleTimeout);
        listener.ClientAccepting += this.OnRawSocketAccepting;
        listener.ClientEndpointAccepting += this.OnResolvedEndpointAccepting;
        listener.ClientAccepted += this.OnClientConnectionAccepted;
        return listener;
    }

    private void OnRawSocketAccepting(object? sender, ClientAcceptingEventArgs e)
    {
        if (this.CurrentConnections >= this.Settings.MaxConnections)
        {
            e.Cancel = true;
        }
    }

    private void OnResolvedEndpointAccepting(object? sender, ClientAcceptingEventArgs e)
    {
        if (!this._preAuthGate.TryAdmit(e.RemoteEndPoint, out var lease))
        {
            e.Cancel = true;
            return;
        }

        if (lease is not null)
        {
            e.RegisterCleanup(lease.Dispose);
        }

        if (this.CurrentConnections >= this.Settings.MaxConnections)
        {
            e.Cancel = true;
            return;
        }

        if (!this.Settings.CheckMaxConnectionsPerAddress)
        {
            return;
        }

        if (!this._addressLedger.TryAcquireAddressSlot(
                e.RemoteEndPoint,
                this.Settings.MaxConnectionsPerAddress,
                this._logger,
                out var releaseSlot))
        {
            e.Cancel = true;
        }
        else if (releaseSlot is not null)
        {
            e.RegisterCleanup(releaseSlot);
        }
    }

    private void OnClientConnectionAccepted(object? sender, ClientAcceptedEventArgs e) => _ = this.TakeInAsync(e.AcceptedConnection);

    private async Task TakeInAsync(IConnection connection)
    {
        try
        {
            await this.GreetAsync(connection).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The next client must be able to connect.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "A client couldn't be taken in.");
            await connection.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask GreetAsync(IConnection connection)
    {
        await this._preAuthGate.AttachConnectionAsync(connection).ConfigureAwait(false);
        if (this._preAuthGate.IsBlocked(connection.EndPoint))
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var session = new GatewayClientSession(
            this,
            connection,
            this._directory,
            this._preAuthGate,
            this._xor3Keys,
            this._logger,
            this.RemoveClosedSession);

        if (this._activeSessions.TryAdd(session.Id, session))
        {
            this.RaisePropertyChanged(nameof(this.CurrentConnections));
        }

        await session.SendHelloGreetingAsync().ConfigureAwait(false);
        _ = connection.BeginReceiveAsync();
    }

    private async Task<bool> TryBindPrimaryWithRetriesAsync(Listener primary, CancellationToken cancellationToken)
    {
        var totalAttempts = PrimaryBindBackoffSchedule.Length + 1;
        for (var attempt = 1; attempt <= totalAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                primary.Start(this.Settings.ListenerBacklog);
                return true;
            }
            catch (SocketException sockEx) when (sockEx.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                if (attempt >= totalAttempts)
                {
                    this._logger.LogError(
                        sockEx,
                        "ConnectServer {ServerId} failed to bind port {Port} after {Attempts} attempts.",
                        this.Settings.ServerId,
                        this.Settings.ClientListenerPort,
                        attempt);
                    return false;
                }

                var delay = PrimaryBindBackoffSchedule[attempt - 1];
                this._logger.LogWarning(
                    "ConnectServer {ServerId} port {Port} is busy (attempt {Attempt}/{TotalAttempts}); retrying in {DelayMs} ms.",
                    this.Settings.ServerId,
                    this.Settings.ClientListenerPort,
                    attempt,
                    totalAttempts,
                    delay.TotalMilliseconds);

                try
                {
                    await this._retryDelayFunc(delay, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                this._logger.LogError(
                    ex,
                    "ConnectServer {ServerId} encountered a non-retryable error binding port {Port}.",
                    this.Settings.ServerId,
                    this.Settings.ClientListenerPort);
                return false;
            }
        }

        return false;
    }

    private void RemoveClosedSession(GatewayClientSession session)
    {
        if (this._activeSessions.TryRemove(session.Id, out _))
        {
            this.RaisePropertyChanged(nameof(this.CurrentConnections));
        }
    }

    private void CleanupStartupTokenUnlocked()
    {
        this._startupRetryCts?.Dispose();
        this._startupRetryCts = null;
    }

    private void RaisePropertyChanged(string propertyName) =>
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
