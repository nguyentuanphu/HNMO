// <copyright file="DefaultTcpGameServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.IO.Pipelines;
using System.Net;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.SimpleModulus;
using Microsoft.Extensions.Logging;

/// <summary>Waits for players at the port of an endpoint, and at the port next to it for players of the web client.</summary>
public class DefaultTcpGameServerListener : IGameServerListener, IDisposable
{
    /// <summary>The time without a packet after which a client is asked whether it's still there.</summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(120);

    /// <summary>The shortest such time which the host can set.</summary>
    public static readonly TimeSpan MinimumIdleTimeout = TimeSpan.FromSeconds(5);

    private readonly GameServerEndpoint _endpoint;
    private readonly ServerInfo _serverInfo;
    private readonly IGameServerContext _gameContext;
    private readonly IGameServerStateObserver _stateObserver;
    private readonly IIpAddressResolver _addressResolver;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly int _port;
    private readonly TimeSpan _idleTimeout;
    private readonly PreAuthIpGate _gate;
    private readonly Lock _lock = new();
    private readonly Lock _reportLock = new();
    private Listener? _listener;
    private BridgeListenerHost? _bridge;
    private IDisposable? _registration;
    private IPAddress? _address;
    private bool _isStopped = true;
    private int _refused;

    /// <summary>Initializes a new instance of the <see cref="DefaultTcpGameServerListener"/> class.</summary>
    /// <param name="endpoint">The stored endpoint.</param>
    /// <param name="serverInfo">What the server list shows. The number of players in it is kept up to date.</param>
    /// <param name="gameContext">The game of the server.</param>
    /// <param name="stateObserver">Knows the servers which can be reached.</param>
    /// <param name="addressResolver">Knows the address for the clients.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    public DefaultTcpGameServerListener(
        GameServerEndpoint endpoint,
        ServerInfo serverInfo,
        IGameServerContext gameContext,
        IGameServerStateObserver stateObserver,
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory)
        : this(endpoint, serverInfo, gameContext, stateObserver, addressResolver, loggerFactory, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DefaultTcpGameServerListener"/> class.</summary>
    /// <param name="endpoint">The stored endpoint.</param>
    /// <param name="serverInfo">What the server list shows. The number of players in it is kept up to date.</param>
    /// <param name="gameContext">The game of the server.</param>
    /// <param name="stateObserver">Knows the servers which can be reached.</param>
    /// <param name="addressResolver">Knows the address for the clients.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    /// <param name="listenerPort">The port, if it's not the stored one.</param>
    public DefaultTcpGameServerListener(
        GameServerEndpoint endpoint,
        ServerInfo serverInfo,
        IGameServerContext gameContext,
        IGameServerStateObserver stateObserver,
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory,
        int? listenerPort)
        : this(endpoint, serverInfo, gameContext, stateObserver, addressResolver, loggerFactory, listenerPort, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DefaultTcpGameServerListener"/> class.</summary>
    /// <param name="endpoint">The stored endpoint.</param>
    /// <param name="serverInfo">What the server list shows. The number of players in it is kept up to date.</param>
    /// <param name="gameContext">The game of the server.</param>
    /// <param name="stateObserver">Knows the servers which can be reached.</param>
    /// <param name="addressResolver">Knows the address for the clients.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    /// <param name="listenerPort">The port, if it's not the stored one.</param>
    /// <param name="idleTimeout">The time after which a silent client is asked. Less than five seconds count as not set.</param>
    /// <param name="preAuthGateOptions">The limits for clients; the environment can change each of them.</param>
    public DefaultTcpGameServerListener(
        GameServerEndpoint endpoint,
        ServerInfo serverInfo,
        IGameServerContext gameContext,
        IGameServerStateObserver stateObserver,
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory,
        int? listenerPort,
        TimeSpan? idleTimeout,
        PreAuthGateOptions? preAuthGateOptions = null)
    {
        this._endpoint = endpoint;
        this._serverInfo = serverInfo;
        this._gameContext = gameContext;
        this._stateObserver = stateObserver;
        this._addressResolver = addressResolver;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<DefaultTcpGameServerListener>();
        this._port = listenerPort ?? endpoint.NetworkPort;
        this._idleTimeout = idleTimeout >= MinimumIdleTimeout ? idleTimeout.Value : DefaultIdleTimeout;
        this._gate = new(PreAuthGateOptions.ApplyEnvironmentOverrides(preAuthGateOptions ?? new PreAuthGateOptions()));
        this.ClientVersion = endpoint.Client is { } client ? new(client.Season, client.Episode, client.Language) : default;
    }

    /// <inheritdoc />
    public event AsyncEventHandler<PlayerConnectedEventArgs>? PlayerConnected;

    /// <summary>Gets the port at which it waits; 0 if it doesn't.</summary>
    public int BoundPort => this._listener?.BoundPort ?? 0;

    private ClientVersion ClientVersion { get; }

    private int PublishedPort => this._endpoint.AlternativePublishedPort > 0 ? this._endpoint.AlternativePublishedPort : this._port;

    /// <inheritdoc />
    /// <remarks>The port is open before the address is known, because finding the address can take long.</remarks>
    public async ValueTask StartAsync()
    {
        lock (this._lock)
        {
            if (!this._isStopped)
            {
                return;
            }

            var encryption = this.FindEncryption();
            var listener = this.CreateListener(this._port, false, encryption);
            listener.Start();
            this._listener = listener;
            this._bridge = new(this._port, port => this.CreateListener(port, true, encryption), this._logger);
            this._bridge.Start();
            this._registration = EndpointRegistry.Register(this.CreateSnapshot);
            this._isStopped = false;
        }

        if (this._addressResolver is ConfigurableIpResolver configurable)
        {
            configurable.ConfigurationChanged += this.OnAddressSettingChanged;
            configurable.AddressChanged += this.OnAddressChanged;
            var address = await configurable.ResolveInitialNonBlockingAsync().ConfigureAwait(false);
            this.Publish(configurable.LastGoodAddress ?? address);
        }
        else
        {
            this.Publish(await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false));
        }

        this._gameContext.LoggedInPlayerCountChanged += this.OnPlayerCountChanged;
        this.ReportPlayerCount();
        this._logger.LogInformation("Server {Id} waits for players at port {Port}.", this._gameContext.Id, this._port);
    }

    /// <inheritdoc />
    public void Stop()
    {
        Listener? listener;
        BridgeListenerHost? bridge;
        lock (this._lock)
        {
            if (this._isStopped)
            {
                return;
            }

            this._isStopped = true;
            (listener, this._listener) = (this._listener, null);
            (bridge, this._bridge) = (this._bridge, null);
            this._registration?.Dispose();
        }

        this._gameContext.LoggedInPlayerCountChanged -= this.OnPlayerCountChanged;
        if (this._addressResolver is ConfigurableIpResolver configurable)
        {
            configurable.ConfigurationChanged -= this.OnAddressSettingChanged;
            configurable.AddressChanged -= this.OnAddressChanged;
        }

        listener?.Stop();
        bridge?.Dispose();
        lock (this._reportLock)
        {
            if (this._address is not null)
            {
                this._address = null;
                this._stateObserver.UnregisterGameServer(this._gameContext.Id);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops the listener.</summary>
    /// <param name="disposing">If set to <c>true</c>, it's called by the owner.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Stop();
        }
    }

    private INetworkEncryptionFactoryPlugIn? FindEncryption()
        => this._gameContext.PlugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(this.ClientVersion)
            ?? this._gameContext.PlugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);

    private Listener CreateListener(int port, bool isBridge, INetworkEncryptionFactoryPlugIn? encryption)
    {
        var result = new EncryptedListener(port, this._loggerFactory, isBridge, this._idleTimeout, encryption);
        result.ClientAccepting += this.OnClientAccepting;
        result.ClientEndpointAccepting += this.OnClientEndpointAccepting;
        result.ClientAccepted += this.OnClientAccepted;
        return result;
    }

    private EndpointSnapshot CreateSnapshot()
    {
        lock (this._lock)
        {
            var bridge = this._bridge;
            return new(
                "GameServer",
                this._gameContext.Id,
                this._endpoint.Client?.Description,
                IPAddress.Any.ToString(),
                this._port,
                this._listener is { IsBound: true } ? EndpointBindState.Bound : EndpointBindState.Stopped,
                this._address?.ToString(),
                this.PublishedPort,
                IPAddress.Loopback.ToString(),
                bridge?.BridgePort,
                bridge?.State ?? EndpointBindState.Stopped,
                bridge?.Error,
                bridge?.Attempts ?? 0,
                bridge?.BoundUtc);
        }
    }

    private void Publish(IPAddress address)
    {
        lock (this._reportLock)
        {
            if (!this._isStopped)
            {
                this._address = address;
                this._serverInfo.CurrentConnections = this._gameContext.LoadIndicatorPlayerCount;
                this._stateObserver.RegisterGameServer(this._serverInfo, new IPEndPoint(address, this.PublishedPort));
            }
        }
    }

    private void OnAddressChanged(object? sender, AdvertisedAddressChangedEventArgs args) => this.PublishKnownAddress();

    private void OnAddressSettingChanged(object? sender, EventArgs args) => _ = this.PublishNewAddressAsync();

    private void PublishKnownAddress()
    {
        if ((this._addressResolver as ConfigurableIpResolver)?.LastGoodAddress is { } address)
        {
            this.Publish(address);
        }
    }

    private async Task PublishNewAddressAsync()
    {
        try
        {
            this.Publish(await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false));
        }
#pragma warning disable CA1031 // The old address stays.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "The new address of server {Id} couldn't be found.", this._gameContext.Id);
        }
    }

    private void OnPlayerCountChanged(object? sender, EventArgs args) => this.ReportPlayerCount();

    private void ReportPlayerCount()
    {
        // The number is read inside of the lock, so that an older one can't come after a newer one.
        lock (this._reportLock)
        {
            if (this._address is not null)
            {
                this._serverInfo.CurrentConnections = this._gameContext.LoadIndicatorPlayerCount;
                this._stateObserver.CurrentConnectionsChanged(this._gameContext.Id, this._serverInfo.CurrentConnections);
            }
        }
    }

    private void OnClientAccepting(object? sender, ClientAcceptingEventArgs args)
    {
        if (this._gameContext.WaitingForLoginCount < this._gameContext.ServerConfiguration.MaximumPlayers)
        {
            return;
        }

        args.Cancel = true;
        this._logger.Log(
            Interlocked.Increment(ref this._refused) == 1 ? LogLevel.Information : LogLevel.Debug,
            "A connection was refused, because too many clients wait for the login.");
    }

    private void OnClientEndpointAccepting(object? sender, ClientAcceptingEventArgs args)
    {
        if (!this._gate.TryAdmit(args.RemoteEndPoint, out var lease))
        {
            args.Cancel = true;
        }
        else if (lease is not null)
        {
            args.RegisterCleanup(lease.Dispose);
        }
    }

    private void OnClientAccepted(object? sender, ClientAcceptedEventArgs args) => _ = this.TakeInAsync(args.AcceptedConnection);

    private async Task TakeInAsync(IConnection connection)
    {
        try
        {
            if (Interlocked.Exchange(ref this._refused, 0) is > 0 and var refused)
            {
                this._logger.LogInformation("Clients can connect again. {Count} were refused before.", refused);
            }

            var player = new RemotePlayer(this._gameContext, connection, this.ClientVersion);
            await this._gate.AttachConnectionAsync(connection, () => player.PlayerState.CurrentState.IsWaitingForLogin(), true).ConfigureAwait(false);
            if (this.PlayerConnected is not { } playerConnected)
            {
                await player.DisposeAsync().ConfigureAwait(false);
                return;
            }

            await playerConnected.SafeInvokeAsync(new PlayerConnectedEventArgs(player)).ConfigureAwait(false);
            await connection.BeginReceiveAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The next client must be able to connect.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "A client couldn't be taken in.");
            await connection.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private sealed class EncryptedListener(int port, ILoggerFactory loggerFactory, bool isBridge, TimeSpan idleTimeout, INetworkEncryptionFactoryPlugIn? encryption)
        : Listener(port, loggerFactory, isBridge, idleTimeout)
    {
        protected override IPipelinedDecryptor? CreateDecryptor(PipeReader source)
            => encryption is null ? new PipelinedDecryptor(source) : encryption.CreateDecryptor(source, DataDirection.ClientToServer);

        protected override IPipelinedEncryptor? CreateEncryptor(PipeWriter target)
            => encryption is null ? new PipelinedEncryptor(target) : encryption.CreateEncryptor(target, DataDirection.ServerToClient);
    }
}
