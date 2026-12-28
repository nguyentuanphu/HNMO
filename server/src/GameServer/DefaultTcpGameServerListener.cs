// <copyright file="DefaultTcpGameServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// A game server listener that listens on a TCP port.
/// To be visible in the server list, this listener also registers the game server at the connect server,
/// and keeps it informed about the number of logged in players.
/// </summary>
public class DefaultTcpGameServerListener : IGameServerListener
{
    private readonly ILogger<DefaultTcpGameServerListener> _logger;

    /// <summary>
    /// The lock for reading and reporting the number of logged in players, so that the last report
    /// has the latest number, also when it changes on several threads at the same time.
    /// </summary>
    private readonly Lock _reportLock = new();

    private readonly GameServerEndpoint _endPoint;
    private readonly ServerInfo _gameServerInfo;

    private readonly IGameServerContext _gameContext;

    private readonly IGameServerStateObserver _stateObserver;
    private readonly IIpAddressResolver _addressResolver;
    private readonly ILoggerFactory _loggerFactory;
    private readonly int? _listenerPort;
    private readonly TimeSpan? _idleTimeout;
    private readonly PreAuthIpGate _preAuthIpGate;
    private Listener? _listener;
    private CancellationTokenSource? _starting;
    private BridgeListenerHost? _bridgeListener;
    private IDisposable? _registration;
    private bool _closedPortReported;
    private volatile string? _advertisedHost;

    /// <summary>
    /// The number of connections which were refused since a connection was accepted the last time.
    /// </summary>
    private int _refusedConnections;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultTcpGameServerListener" /> class.
    /// </summary>
    /// <param name="endPoint">The endpoint to which this listener is listening.</param>
    /// <param name="gameServerInfo">The game server information.</param>
    /// <param name="gameContext">The game context.</param>
    /// <param name="stateObserver">The connect server.</param>
    /// <param name="addressResolver">The address resolver which returns the address on which the listener will be bound to.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public DefaultTcpGameServerListener(GameServerEndpoint endPoint, ServerInfo gameServerInfo, IGameServerContext gameContext, IGameServerStateObserver stateObserver, IIpAddressResolver addressResolver, ILoggerFactory loggerFactory)
        : this(endPoint, gameServerInfo, gameContext, stateObserver, addressResolver, loggerFactory, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultTcpGameServerListener" /> class.
    /// </summary>
    /// <param name="endPoint">The endpoint to which this listener is listening.</param>
    /// <param name="gameServerInfo">The game server information.</param>
    /// <param name="gameContext">The game context.</param>
    /// <param name="stateObserver">The connect server.</param>
    /// <param name="addressResolver">The address resolver which returns the address on which the listener will be bound to.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="listenerPort">The port to listen on instead of the <see cref="ServerEndpoint.NetworkPort"/> of the endpoint, e.g.
    /// the same port in every container of the distributed deployment. When it's set, it's also the published port, unless
    /// the endpoint defines an <see cref="GameServerEndpoint.AlternativePublishedPort"/>.</param>
    public DefaultTcpGameServerListener(GameServerEndpoint endPoint, ServerInfo gameServerInfo, IGameServerContext gameContext, IGameServerStateObserver stateObserver, IIpAddressResolver addressResolver, ILoggerFactory loggerFactory, int? listenerPort)
        : this(endPoint, gameServerInfo, gameContext, stateObserver, addressResolver, loggerFactory, listenerPort, ResolveDefaultIdleTimeout())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultTcpGameServerListener" /> class.
    /// </summary>
    /// <param name="endPoint">The endpoint to which this listener is listening.</param>
    /// <param name="gameServerInfo">The game server information.</param>
    /// <param name="gameContext">The game context.</param>
    /// <param name="stateObserver">The connect server.</param>
    /// <param name="addressResolver">The address resolver which returns the address on which the listener will be bound to.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="listenerPort">The port to listen on instead of the <see cref="ServerEndpoint.NetworkPort"/> of the endpoint, e.g.
    /// the same port in every container of the distributed deployment. When it's set, it's also the published port, unless
    /// the endpoint defines an <see cref="GameServerEndpoint.AlternativePublishedPort"/>.</param>
    /// <param name="idleTimeout">Optional idle timeout after which silent connections are closed; <c>null</c> disables the idle watchdog.</param>
    /// <param name="preAuthGateOptions">Optional pre-auth gate configuration; <see langword="null"/> resolves from host settings and environment.</param>
    public DefaultTcpGameServerListener(GameServerEndpoint endPoint, ServerInfo gameServerInfo, IGameServerContext gameContext, IGameServerStateObserver stateObserver, IIpAddressResolver addressResolver, ILoggerFactory loggerFactory, int? listenerPort, TimeSpan? idleTimeout, PreAuthGateOptions? preAuthGateOptions = null)
    {
        this._listenerPort = listenerPort;
        this._idleTimeout = idleTimeout;
        this._endPoint = endPoint;
        this._gameServerInfo = gameServerInfo;
        this._gameContext = gameContext;
        this._stateObserver = stateObserver;
        this._addressResolver = addressResolver;
        this._loggerFactory = loggerFactory;
        this._logger = this._loggerFactory.CreateLogger<DefaultTcpGameServerListener>();
        this._preAuthIpGate = new PreAuthIpGate(preAuthGateOptions ?? ResolveDefaultPreAuthGateOptions());
    }

    /// <inheritdoc/>
    public event AsyncEventHandler<PlayerConnectedEventArgs>? PlayerConnected;

    private INetworkEncryptionFactoryPlugIn? EncryptionFactoryPlugIn { get; set; }

    private ClientVersion ClientVersion => new(this._endPoint.Client!.Season, this._endPoint.Client.Episode, this._endPoint.Client.Language);

    /// <summary>Gets or sets how often a taken port is tried again (68 seconds together, see <see cref="BridgeListenerHost.RetryDelay"/>).</summary>
    internal static int BindRetries { get; set; } = 17;

    /// <summary>
    /// Gets the port on which the listener listens.
    /// </summary>
    private int ListenerPort => this._listenerPort ?? this._endPoint.NetworkPort;

    private string? ClientVariant => this._endPoint.Client is { } client ? $"{client.Season}.{client.Episode} {client.Language}" : null;

    /// <summary>
    /// Gets the port which is published to the clients.
    /// </summary>
    private int PublishedPort => this._endPoint.AlternativePublishedPort > 0 ? this._endPoint.AlternativePublishedPort : this.ListenerPort;

    /// <inheritdoc/>
    public async ValueTask StartAsync()
    {
        if (this._listener is { IsBound: true })
        {
            this._logger.LogDebug("listener is already running.");
            return;
        }

        this.EncryptionFactoryPlugIn = this._gameContext.PlugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(this.ClientVersion)
                                       ?? this._gameContext.PlugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);
        if (this.EncryptionFactoryPlugIn is null)
        {
            this.Log(l => l.LogWarning("No network encryption plugin for version {clientVersion} available. It falls back to default encryption.", this.ClientVersion));
        }

        var port = this.ListenerPort;
        this._logger.LogInformation("Starting Server Listener, port {port}", port);
        this._listener = new Listener(port, this.CreateDecryptor, this.CreateEncryptor, this._loggerFactory, this._idleTimeout);
        this._listener.ClientAccepted += this.OnClientAcceptedAsync;
        this._listener.ClientAccepting += this.OnClientAcceptingAsync;
        this._listener.ClientEndpointAccepting += this.OnClientEndpointAcceptingAsync;
        if (this.PublishedPort != port)
        {
            this._logger.LogWarning("GameServer endpoint of port {0} has registered an alternative public port of {1}.", port, this.PublishedPort);
        }

        // Bind primary socket, WebSocket bridge listener, and EndpointRegistry first so a slow/blocked
        // external public-IP lookup never stalls listener readiness or ConnectServer startup.
        await this.BindAsync(this._listener, port).ConfigureAwait(false);
        this._bridgeListener?.Stop();
        this._bridgeListener = this.StartBridgeListener(port);
        this._registration?.Dispose();
        this._closedPortReported = false;
        this._registration = this.RegisterEndpoint(this._listener, this._bridgeListener, port);

        IPAddress advertised;
        if (this._addressResolver is ConfigurableIpResolver configurableIpResolver)
        {
            configurableIpResolver.ConfigurationChanged += this.OnResolverConfigurationChanged;
            configurableIpResolver.AddressChanged += this.OnResolverAddressChanged;
            advertised = await configurableIpResolver.ResolveInitialNonBlockingAsync().ConfigureAwait(false);
        }
        else
        {
            advertised = await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false);
        }

        this._advertisedHost = advertised.ToString();
        this._stateObserver.RegisterGameServer(this._gameServerInfo, new IPEndPoint(advertised, this.PublishedPort));

        if (this._addressResolver is ConfigurableIpResolver postConfigurable
            && postConfigurable.LastGoodAddress is { } updatedAddress
            && !updatedAddress.Equals(advertised))
        {
            this._advertisedHost = updatedAddress.ToString();
            this._stateObserver.RegisterGameServer(this._gameServerInfo, new IPEndPoint(updatedAddress, this.PublishedPort));
        }

        // Only after the start succeeded, so that a failed start doesn't leave a subscription
        // behind, which a following start would add a second time.
        this._gameContext.LoggedInPlayerCountChanged += this.OnLoggedInPlayerCountChanged;
        this.ReportLoggedInPlayerCount();
        this._logger.LogInformation("Server listener started.");
    }

    /// <summary>Whether the players' port is open (for tests).</summary>
    /// <returns><c>true</c> when it is open.</returns>
    internal bool IsListening() => this._listener is { IsBound: true };

    /// <summary>
    /// Shows in <see cref="EndpointRegistry"/> that the players' port is closed, so that the launcher and the admin panel
    /// can name it. It is shown until the port opens or <see cref="Stop"/> is called.
    /// </summary>
    internal void ReportClosedPort()
    {
        var port = this.ListenerPort;
        if (this._closedPortReported)
        {
            return; // it stays shown between two tries, without a gap
        }

        this._closedPortReported = true;
        this._registration?.Dispose();
        this._registration = EndpointRegistry.Register(() => new EndpointSnapshot(
            "GameServer",
            (int)this._gameServerInfo.Id,
            this.ClientVariant,
            "0.0.0.0",
            port,
            EndpointBindState.Stopped,
            this._advertisedHost,
            this.PublishedPort,
            "127.0.0.1",
            ProxyHeader.BridgePortFor(port),
            ProxyHeader.BridgePortOffset == 0 ? EndpointBindState.Off : EndpointBindState.Stopped,
            null,
            0,
            null,
            "another program uses the port"));
    }

    /// <inheritdoc/>
    public void Stop()
    {
        if (this._addressResolver is ConfigurableIpResolver configurableIpResolver)
        {
            configurableIpResolver.ConfigurationChanged -= this.OnResolverConfigurationChanged;
            configurableIpResolver.AddressChanged -= this.OnResolverAddressChanged;
        }

        // A start which still waits for its port ends, too.
        this._starting?.Cancel();

        var port = this.ListenerPort;
        this._gameContext.LoggedInPlayerCountChanged -= this.OnLoggedInPlayerCountChanged;
        this._stateObserver.UnregisterGameServer(this._gameServerInfo.Id);
        this._logger.LogInformation($"Stopping listener on port {port}.");

        // The bridge listener and its retries end in any case (also when the players' listener closed by itself).
        this._bridgeListener?.Stop();
        this._bridgeListener = null;
        this._registration?.Dispose();
        this._registration = null;
        this._closedPortReported = false;
        if (this._listener is null || !this._listener.IsBound)
        {
            this._logger.LogDebug("listener not running, nothing to shut down.");
            return;
        }

        this._listener.Stop();

        this._logger.LogInformation($"Stopped listener on port {port}.");
        this.EncryptionFactoryPlugIn = null;
    }

    /// <summary>
    /// Opens the players' port. While something else holds it (on Linux also for a minute the port of a connection which
    /// was closed before), it is tried again, up to <see cref="BindRetries"/> times.
    /// </summary>
    private async ValueTask BindAsync(Listener listener, int port)
    {
        var starting = new CancellationTokenSource(); // not disposed: a stop may cancel it at any moment
        this._starting = starting;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    listener.Start();
                    return;
                }
                catch (SocketException ex) when (LaterStart.IsPortTaken(ex) && attempt <= BindRetries)
                {
                    starting.Token.ThrowIfCancellationRequested();
                    if (attempt == 1)
                    {
                        this.ReportClosedPort();
                    }

                    var delay = BridgeListenerHost.RetryDelay(attempt);
                    this._logger.LogWarning(
                        "Game server port {Port} is already in use (attempt {Attempt}/{MaxAttempts}); retrying in {DelayMs} ms.",
                        port,
                        attempt,
                        BindRetries + 1,
                        (int)delay.TotalMilliseconds);
                    await Task.Delay(delay, starting.Token).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            this._starting = null;
        }
    }

#pragma warning disable VSTHRD100 // Exceptions are handled.
    private async void OnResolverConfigurationChanged(object? sender, EventArgs e)
#pragma warning restore VSTHRD100
    {
        try
        {
            if (this._listener?.IsBound is not true)
            {
                return;
            }

            var newAddress = await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false);
            this.RegisterAgain(newAddress);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to re-register at game server state observer after the ip resolver has been changed.");
        }
    }

    private void OnResolverAddressChanged(object? sender, AdvertisedAddressChangedEventArgs e)
    {
        try
        {
            if (this._listener?.IsBound is not true)
            {
                return;
            }

            this.RegisterAgain(e.NewAddress);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to re-register at game server state observer after the advertised address changed.");
        }
    }

    private void RegisterAgain(IPAddress newAddress)
    {
        this._advertisedHost = newAddress.ToString();
        this._stateObserver.UnregisterGameServer(this._gameServerInfo.Id);
        this._stateObserver.RegisterGameServer(this._gameServerInfo, new IPEndPoint(newAddress, this.PublishedPort));
        this.ReportLoggedInPlayerCount();
    }

    private IPipelinedEncryptor? CreateEncryptor(PipeWriter arg)
    {
        return this.EncryptionFactoryPlugIn is { } plugin
            ? plugin.CreateEncryptor(arg, DataDirection.ServerToClient)
            : new PipelinedEncryptor(arg);
    }

    private IPipelinedDecryptor? CreateDecryptor(PipeReader arg)
    {
        return this.EncryptionFactoryPlugIn is { } plugin
            ? plugin.CreateDecryptor(arg, DataDirection.ClientToServer)
            : new PipelinedDecryptor(arg);
    }

    private void OnLoggedInPlayerCountChanged(object? sender, EventArgs e)
    {
        this.ReportLoggedInPlayerCount();
    }

    private void ReportLoggedInPlayerCount()
    {
        lock (this._reportLock)
        {
            var currentConnections = this._gameContext.LoadIndicatorPlayerCount;
            var humanConnections = this._gameContext.HumanLoggedInPlayerCount;
            this._gameServerInfo.CurrentConnections = currentConnections;
            this._gameServerInfo.HumanConnections = humanConnections;
            this._stateObserver.CurrentConnectionsChanged(
                this._gameContext.Id,
                currentConnections,
                humanConnections);
        }
    }

    /// <summary>
    /// Refuses a connection when as many connections wait for their login as players may log in.
    /// </summary>
    /// <param name="e">The event args of the accepting socket.</param>
    /// <returns>The completed task.</returns>
    /// <remarks>
    /// Only logged in players take a place, so a full server refuses the login (see LoginAction).
    /// Connections which didn't log in yet don't take a place, but each of them holds a player
    /// with its resources. They are limited by the maximum players as well, so that connections
    /// which never log in can't use up the memory of the server.
    /// </remarks>
    /// <summary>
    /// Starts the listener of HNMO's web bridge (see <see cref="ProxyHeader"/>), if there is one: its connections carry
    /// the browser's address in a required "PROXY" line, read before the decryptor and the player exist. It shares the
    /// admission (waiting logins) and the handlers of the players' listener.
    /// </summary>
    /// <remarks>
    /// The bridge listener is next to the port this listener is bound to (<see cref="ListenerPort"/>), also when an
    /// <see cref="GameServerEndpoint.AlternativePublishedPort"/> is told to the clients: the endpoint snapshot
    /// (<see cref="EndpointRegistry"/>) has both, and the web bridge's relay maps the published port to this one.
    /// A failed bind is tried again (<see cref="BridgeListenerHost"/>).
    /// </remarks>
    private BridgeListenerHost StartBridgeListener(int port)
    {
        var host = new BridgeListenerHost(
            port,
            bridgePort =>
            {
                var listener = new Listener(bridgePort, this.CreateDecryptor, this.CreateEncryptor, this._loggerFactory, bridge: true, idleTimeout: this._idleTimeout);
                listener.ClientAccepted += this.OnClientAcceptedAsync;
                listener.ClientAccepting += this.OnClientAcceptingAsync;
                listener.ClientEndpointAccepting += this.OnClientEndpointAcceptingAsync;
                return listener;
            },
            this._logger);
        host.Start();
        return host;
    }

    private IDisposable RegisterEndpoint(Listener primary, BridgeListenerHost bridge, int port)
    {
        var serverId = (int)this._gameServerInfo.Id;
        return EndpointRegistry.Register(() => new EndpointSnapshot(
            "GameServer",
            serverId,
            this.ClientVariant,
            "0.0.0.0",
            port,
            primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
            this._advertisedHost,
            this.PublishedPort,
            "127.0.0.1",
            bridge.BridgePort,
            bridge.State,
            bridge.Error,
            bridge.Attempts,
            bridge.BoundUtc));
    }

    private ValueTask OnClientAcceptingAsync(ClientAcceptingEventArgs e)
    {
        var maximum = this._gameContext.ServerConfiguration.MaximumPlayers;
        var waitingForLogin = this._gameContext.WaitingForLoginCount;
        if (waitingForLogin >= maximum)
        {
            e.Cancel = true;

            // Only the first refusal is logged at the Information level, so that a flood of connections doesn't flood the log.
            if (Interlocked.Increment(ref this._refusedConnections) == 1)
            {
                this.Log(l => l.LogInformation(
                    "Connection of {RemoteEndPoint} refused, because {WaitingConnections} connections are waiting for their login already, which is the maximum of {Maximum}. Further refusals are logged at the Debug level, until a connection is accepted again.",
                    e.AcceptingSocket.RemoteEndPoint,
                    waitingForLogin,
                    maximum));
            }
            else
            {
                this.Log(l => l.LogDebug("Connection of {RemoteEndPoint} refused, because {WaitingConnections} connections are waiting for their login already.", e.AcceptingSocket.RemoteEndPoint, waitingForLogin));
            }

            return ValueTask.CompletedTask;
        }

        if (Interlocked.Exchange(ref this._refusedConnections, 0) is var refused and > 0)
        {
            this.Log(l => l.LogInformation("Connections are accepted again, after {RefusedConnections} were refused because too many connections were waiting for their login.", refused));
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask OnClientEndpointAcceptingAsync(ClientAcceptingEventArgs e)
    {
        this._preAuthIpGate.TryAdmit(e);
        return ValueTask.CompletedTask;
    }

    private async ValueTask OnClientAcceptedAsync(ClientAcceptedEventArgs e)
    {
        var connection = e.AcceptedConnection;
        var remoteEndPoint = connection.EndPoint as IPEndPoint;
        this.Log(l => l.LogDebug($"Game Client connected, Address {remoteEndPoint}"));

        if (this._preAuthIpGate.IsBlocked(connection, connection.EndPoint))
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        // The remote player disconnects itself when the connection gets disconnected.
        var remotePlayer = new RemotePlayer(this._gameContext, connection, this.ClientVersion);
        if (connection is Connection tcpConnection)
        {
            tcpConnection.IdleProbeRequested += () => tcpConnection.SendPingRequestAsync();
            if (!await this._preAuthIpGate.AttachConnectionAsync(
                    tcpConnection,
                    this._logger,
                    () => remotePlayer.PlayerState.CurrentState.IsWaitingForLogin(),
                    enforceAuthenticatedRateLimit: true).ConfigureAwait(false))
            {
                return;
            }
        }

        await this.OnPlayerConnectedAsync(remotePlayer).ConfigureAwait(false);

        // we don't want to await the call.
        _ = Task.Run(connection.BeginReceiveAsync);
    }

    private async ValueTask OnPlayerConnectedAsync(Player player)
    {
        var eventHandler = this.PlayerConnected;
        if (eventHandler != null)
        {
            await eventHandler(new PlayerConnectedEventArgs(player)).ConfigureAwait(false);
        }
        else
        {
            this.Log(l => l.LogError($"Event {nameof(this.PlayerConnected)} was not handled."));
        }
    }

    private static TimeSpan ResolveDefaultIdleTimeout()
    {
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var seconds = hostSettings is { ConnectionIdleTimeoutSeconds: >= 5 }
            ? hostSettings.ConnectionIdleTimeoutSeconds
            : 120;
        return TimeSpan.FromSeconds(seconds);
    }

    private static PreAuthGateOptions ResolveDefaultPreAuthGateOptions()
    {
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var baseOptions = hostSettings is null
            ? new PreAuthGateOptions()
            : new PreAuthGateOptions
            {
                MaxConcurrentPerIp = Math.Max(1, hostSettings.PreAuthMaxConcurrentPerIp),
                BurstPerIp = Math.Max(1, hostSettings.PreAuthBurstPerIp),
                ReplenishPerSecond = hostSettings.PreAuthReplenishPerSecond > 0 ? hostSettings.PreAuthReplenishPerSecond : PreAuthIpGate.DefaultReplenishPerSecond,
                MalformedStrikeThreshold = Math.Max(1, hostSettings.PreAuthMalformedStrikeThreshold),
                MalformedIpStrikeThreshold = Math.Max(1, hostSettings.PreAuthMalformedIpStrikeThreshold),
                BanDuration = hostSettings.PreAuthBanSeconds > 0 ? TimeSpan.FromSeconds(hostSettings.PreAuthBanSeconds) : PreAuthIpGate.DefaultBanDuration,
                ConnectionRateBurst = Math.Max(1, hostSettings.PreAuthConnectionRateBurst),
                ConnectionRateReplenishPerSecond = hostSettings.PreAuthConnectionRateReplenishPerSecond > 0 ? hostSettings.PreAuthConnectionRateReplenishPerSecond : PreAuthIpGate.DefaultConnectionRateReplenishPerSecond,
                ExemptLoopback = hostSettings.PreAuthExemptLoopback,
                ExemptIps = hostSettings.PreAuthExemptIps ?? [],
            };
        return PreAuthGateOptions.ApplyEnvironmentOverrides(baseOptions);
    }

    private void Log(Action<ILogger<DefaultTcpGameServerListener>> logAction)
    {
        using var contextScope = this._logger.BeginScope(("GameServer", this._gameContext.Id), ("EndPoint", this._endPoint));
        logAction(this._logger);
    }
}