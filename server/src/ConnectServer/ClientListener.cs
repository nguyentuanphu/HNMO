// <copyright file="ClientListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.ConnectServer.PacketHandler;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;

/// <summary>
/// The listener which is waiting for new connecting clients.
/// </summary>
internal class ClientListener
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ClientListener> _logger;
    private readonly Lock _clientListLock = new();
    private readonly IConnectServerSettings _connectServerSettings;
    private readonly IPacketHandler<Client> _packetHandler;
    private readonly PreAuthIpGate _preAuthIpGate;
    private Listener? _listener;
    private BridgeListenerHost? _bridgeListener;
    private IDisposable? _registration;
    private bool _closedPortReported;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientListener" /> class.
    /// </summary>
    /// <param name="connectServer">The connect server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="preAuthGateOptions">Optional pre-auth gate configuration; <see langword="null"/> resolves from host settings and environment.</param>
    public ClientListener(IConnectServer connectServer, ILoggerFactory loggerFactory, PreAuthGateOptions? preAuthGateOptions = null)
    {
        this._loggerFactory = loggerFactory;
        this._connectServerSettings = connectServer.Settings;
        this._logger = this._loggerFactory.CreateLogger<ClientListener>();
        this._preAuthIpGate = new PreAuthIpGate(preAuthGateOptions ?? ResolveDefaultPreAuthGateOptions());
        this._packetHandler = new ClientPacketHandler(connectServer, loggerFactory, this._preAuthIpGate);
        this.Clients = new List<Client>();
        this.ClientSocketAcceptPlugins = new List<IAfterSocketAcceptPlugin>();
        this.ClientSocketDisconnectPlugins = new List<IAfterDisconnectPlugin>();
    }

    /// <summary>
    /// Occurs when the number of connected clients changed.
    /// </summary>
    public event EventHandler? ConnectedClientsChanged;

    /// <summary>
    /// Gets the connected clients.
    /// </summary>
    public ICollection<Client> Clients { get; }

    /// <summary>
    /// Gets the current connected client count in a thread-safe manner.
    /// </summary>
    public int ClientCount
    {
        get
        {
            lock (this._clientListLock)
            {
                return this.Clients.Count;
            }
        }
    }

    /// <summary>
    /// Gets the client socket accept plugins.
    /// </summary>
    public IList<IAfterSocketAcceptPlugin> ClientSocketAcceptPlugins { get; }

    /// <summary>
    /// Gets the client socket disconnect plugins.
    /// </summary>
    public ICollection<IAfterDisconnectPlugin> ClientSocketDisconnectPlugins { get; }

    /// <summary>Gets or sets the delays between bounded bind retries when the primary port is temporarily in use.</summary>
    /// <remarks>68 seconds together: longer than the minute for which Linux keeps the port of a closed connection.</remarks>
    internal static IReadOnlyList<TimeSpan> BindRetryDelays { get; set; } =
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
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
    ];

    /// <summary>
    /// Fallback idle timeout applied when <see cref="IConnectServerSettings.Timeout"/> is not configured (<c>&lt;= 0</c>),
    /// ensuring half-open sockets still disconnect instead of triggering 50 ms premature drops or disabling timeouts.
    /// </summary>
    internal static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(60);

    internal TimeSpan EffectiveTimeout => this._connectServerSettings.Timeout > TimeSpan.Zero
        ? this._connectServerSettings.Timeout
        : DefaultIdleTimeout;

    /// <summary>
    /// Starts the listener.
    /// </summary>
    public void StartListener()
        => this.StartListenerAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Starts the listener, retrying boundedly if the primary port is temporarily in use (e.g. Linux ephemeral port clash).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the start operation.</returns>
    public async ValueTask StartListenerAsync(CancellationToken cancellationToken = default)
    {
        var port = this._connectServerSettings.ClientListenerPort;
        var delays = BindRetryDelays;
        var maxAttempts = delays.Count + 1;

        var timeout = this.EffectiveTimeout;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var listener = new Listener(port, null, null, this._loggerFactory, timeout);
            listener.ClientAccepting += this.OnRawClientAcceptingAsync;
            listener.ClientEndpointAccepting += this.OnClientAcceptingAsync;
            listener.ClientAccepted += this.OnClientAcceptedAsync;
            try
            {
                listener.Start(this._connectServerSettings.ListenerBacklog);
                this._listener = listener;
                break;
            }
            catch (SocketException ex) when (LaterStart.IsPortTaken(ex) && attempt < delays.Count)
            {
                listener.Stop();
                cancellationToken.ThrowIfCancellationRequested();
                if (attempt == 0)
                {
                    this.ReportClosedPort();
                }

                var delay = delays[attempt];
                this._logger.LogWarning(
                    ex,
                    "ConnectServer port {Port} is already in use (attempt {Attempt}/{MaxAttempts}); retrying in {DelayMs} ms.",
                    port,
                    attempt + 1,
                    maxAttempts,
                    (int)delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                listener.Stop();
                throw;
            }
        }

        this._bridgeListener?.Stop();
        this._bridgeListener = this.StartBridgeListener();
        this._registration?.Dispose();
        this._closedPortReported = false;
        this._registration = this.RegisterEndpoint(this._listener!, this._bridgeListener);

        this._logger.LogInformation("Client Listener started, Port {0}", port);
    }

    /// <summary>
    /// Stops the listener.
    /// </summary>
    public void StopListener()
    {
        this._listener?.Stop();
        this._bridgeListener?.Stop();
        this._bridgeListener = null;
        this._registration?.Dispose();
        this._registration = null;
        this._closedPortReported = false;
        this._logger.LogInformation("Client Listener stopped");
    }

    /// <summary>
    /// Returns a thread-safe snapshot of currently connected clients.
    /// </summary>
    /// <returns>A snapshot list of connected clients.</returns>
    internal IReadOnlyList<Client> SnapshotClients()
    {
        lock (this._clientListLock)
        {
            return this.Clients.ToList();
        }
    }

    /// <summary>
    /// Starts the listener of HNMO's web bridge (see <see cref="ProxyHeader"/>), if there is one: its connections
    /// carry the browser's address in a required "PROXY" line. A failed bind is tried again (<see cref="BridgeListenerHost"/>).
    /// </summary>
    private BridgeListenerHost StartBridgeListener()
    {
        var timeout = this.EffectiveTimeout;
        var host = new BridgeListenerHost(
            this._connectServerSettings.ClientListenerPort,
            bridgePort =>
            {
                var listener = new Listener(bridgePort, null, null, this._loggerFactory, bridge: true, idleTimeout: timeout);
                listener.ClientAccepting += this.OnRawClientAcceptingAsync;
                listener.ClientEndpointAccepting += this.OnClientAcceptingAsync;
                listener.ClientAccepted += this.OnClientAcceptedAsync;
                return listener;
            },
            this._logger,
            this._connectServerSettings.ListenerBacklog);
        host.Start();
        return host;
    }

    private string? ClientVariant => this._connectServerSettings.Client is { } client ? $"{client.Season}.{client.Episode} {client.Description}".TrimEnd() : null;

    /// <summary>Shows in <see cref="EndpointRegistry"/> that the players' port is closed, until it opens or the listener is stopped.</summary>
    private void ReportClosedPort()
    {
        var settings = this._connectServerSettings;
        if (this._closedPortReported)
        {
            return; // it stays shown between two tries, without a gap
        }

        this._closedPortReported = true;
        this._registration?.Dispose();
        this._registration = EndpointRegistry.Register(() => new EndpointSnapshot(
            "ConnectServer",
            settings.ServerId,
            this.ClientVariant,
            "0.0.0.0",
            settings.ClientListenerPort,
            EndpointBindState.Stopped,
            null,
            settings.ClientListenerPort,
            "127.0.0.1",
            ProxyHeader.BridgePortFor(settings.ClientListenerPort),
            ProxyHeader.BridgePortOffset == 0 ? EndpointBindState.Off : EndpointBindState.Stopped,
            null,
            0,
            null,
            "another program uses the port"));
    }

    private IDisposable RegisterEndpoint(Listener primary, BridgeListenerHost bridge)
    {
        var settings = this._connectServerSettings;
        return EndpointRegistry.Register(() => new EndpointSnapshot(
            "ConnectServer",
            settings.ServerId,
            this.ClientVariant,
            "0.0.0.0",
            settings.ClientListenerPort,
            primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
            null,
            settings.ClientListenerPort,
            "127.0.0.1",
            bridge.BridgePort,
            bridge.State,
            bridge.Error,
            bridge.Attempts,
            bridge.BoundUtc));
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

    private ValueTask OnRawClientAcceptingAsync(ClientAcceptingEventArgs e)
    {
        for (var i = 0; i < this.ClientSocketAcceptPlugins.Count; ++i)
        {
            if (this.ClientSocketAcceptPlugins[i] is CheckMaximumConnectionsPlugin maxConnectionsPlugin
                && !maxConnectionsPlugin.OnAfterSocketAccept(e))
            {
                e.Cancel = true;
                break;
            }
        }

        return ValueTask.CompletedTask;
    }

    private async ValueTask OnClientAcceptingAsync(ClientAcceptingEventArgs e)
    {
        if (!this._preAuthIpGate.TryAdmit(e))
        {
            return;
        }

        for (var i = 0; i < this.ClientSocketAcceptPlugins.Count; ++i)
        {
            var plugin = this.ClientSocketAcceptPlugins[i];
            if (!plugin.OnAfterSocketAccept(e))
            {
                e.Cancel = true;
                break;
            }
        }
    }

    private async ValueTask OnClientAcceptedAsync(ClientAcceptedEventArgs e)
    {
        var connection = e.AcceptedConnection;
        if (connection is Connection rawConnection
            && !await this._preAuthIpGate.AttachConnectionAsync(rawConnection, this._logger).ConfigureAwait(false))
        {
            return;
        }
        else if (this._preAuthIpGate.IsBlocked(connection, connection.EndPoint))
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var timeout = this.EffectiveTimeout;
        var client = new Client(connection, timeout, this._packetHandler, this._connectServerSettings.MaximumReceiveSize, this._loggerFactory.CreateLogger<Client>());
        var ipEndpoint = connection.EndPoint as IPEndPoint;
        client.Address = ipEndpoint?.Address ?? IPAddress.None;
        client.Port = ipEndpoint?.Port ?? 0;
        client.Timeout = timeout;

        int clientCount;
        lock (this._clientListLock)
        {
            this.Clients.Add(client);
            clientCount = this.Clients.Count;
        }

        client.Connection.Disconnected += async () => await this.OnClientDisconnectAsync(client).ConfigureAwait(false);
        this._logger.LogDebug("Client connected: {0}, current client count: {1}", connection.EndPoint, clientCount);
        await client.SendHelloAsync().ConfigureAwait(false);
        _ = Task.Run(() => client.Connection.BeginReceiveAsync());
        this.ConnectedClientsChanged?.Invoke(this, EventArgs.Empty);
    }

    private ValueTask OnClientDisconnectAsync(Client client)
    {
        try
        {
            foreach (var plugin in this.ClientSocketDisconnectPlugins)
            {
                plugin.OnAfterDisconnect(client);
            }

            this._logger.LogDebug("Connection to Client {0}:{1} disconnected.", client.Address, client.Port);
            lock (this._clientListLock)
            {
                this.Clients.Remove(client);
            }

            this.ConnectedClientsChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            client.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}