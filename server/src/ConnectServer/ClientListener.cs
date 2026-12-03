// <copyright file="ClientListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;
using HNMO.ConnectServer.PacketHandler;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// The listener which is waiting for new connecting clients.
/// </summary>
internal class ClientListener
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ClientListener> _logger;
    private readonly AsyncLock _clientListLock = new();
    private readonly IConnectServerSettings _connectServerSettings;
    private readonly IPacketHandler<Client> _packetHandler;
    private Listener? _listener;
    private Listener? _bridgeListener;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientListener" /> class.
    /// </summary>
    /// <param name="connectServer">The connect server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public ClientListener(IConnectServer connectServer, ILoggerFactory loggerFactory)
    {
        this._loggerFactory = loggerFactory;
        this._connectServerSettings = connectServer.Settings;
        this._logger = this._loggerFactory.CreateLogger<ClientListener>();
        this._packetHandler = new ClientPacketHandler(connectServer, loggerFactory);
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
    /// Gets the client socket accept plugins.
    /// </summary>
    public IList<IAfterSocketAcceptPlugin> ClientSocketAcceptPlugins { get; }

    /// <summary>
    /// Gets the client socket disconnect plugins.
    /// </summary>
    public ICollection<IAfterDisconnectPlugin> ClientSocketDisconnectPlugins { get; }

    /// <summary>
    /// Starts the listener.
    /// </summary>
    public void StartListener()
    {
        this._listener = new Listener(this._connectServerSettings.ClientListenerPort, null, null, this._loggerFactory);
        this._listener.ClientAccepting += this.OnClientAcceptingAsync;
        this._listener.ClientAccepted += this.OnClientAcceptedAsync;
        this._listener.Start(this._connectServerSettings.ListenerBacklog);
        this._bridgeListener = this.StartBridgeListener();

        this._logger.LogInformation("Client Listener started, Port {0}", this._connectServerSettings.ClientListenerPort);
    }

    /// <summary>
    /// Stops the listener.
    /// </summary>
    public void StopListener()
    {
        this._listener?.Stop();
        this._bridgeListener?.Stop();
        this._bridgeListener = null;
        this._logger.LogInformation("Client Listener stopped");
    }

    /// <summary>
    /// Starts the listener of HNMO's web bridge (see <see cref="ProxyHeader"/>), if there is one: its connections
    /// carry the browser's address in a required "PROXY" line.
    /// </summary>
    private Listener? StartBridgeListener()
    {
        if (ProxyHeader.BridgePortFor(this._connectServerSettings.ClientListenerPort) is not { } bridgePort)
        {
            return null;
        }

        var listener = new Listener(bridgePort, null, null, this._loggerFactory, bridge: true);
        listener.ClientAccepting += this.OnClientAcceptingAsync;
        listener.ClientAccepted += this.OnClientAcceptedAsync;
        try
        {
            listener.Start(this._connectServerSettings.ListenerBacklog);
            this._logger.LogInformation("Web bridge listener started, port {0} (127.0.0.1 only)", bridgePort);
            return listener;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "The web bridge listener on port {0} could not start; web players can't connect to this connect server.", bridgePort);
            return null;
        }
    }

    private async ValueTask OnClientAcceptingAsync(ClientAcceptingEventArgs e)
    {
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
        var client = new Client(connection, this._connectServerSettings.Timeout, this._packetHandler, this._connectServerSettings.MaximumReceiveSize, this._loggerFactory.CreateLogger<Client>());
        var ipEndpoint = connection.EndPoint as IPEndPoint;
        client.Address = ipEndpoint?.Address ?? IPAddress.None;
        client.Port = ipEndpoint?.Port ?? 0;
        client.Timeout = this._connectServerSettings.Timeout;

        using (await this._clientListLock.LockAsync().ConfigureAwait(false))
        {
            this.Clients.Add(client);
        }

        client.Connection.Disconnected += async () => await this.OnClientDisconnectAsync(client).ConfigureAwait(false);
        this._logger.LogDebug("Client connected: {0}, current client count: {1}", connection.EndPoint, this.Clients.Count);
        await client.SendHelloAsync().ConfigureAwait(false);
        _ = Task.Run(() => client.Connection.BeginReceiveAsync());
        this.ConnectedClientsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async ValueTask OnClientDisconnectAsync(Client client)
    {
        foreach (var plugin in this.ClientSocketDisconnectPlugins)
        {
            plugin.OnAfterDisconnect(client);
        }

        this._logger.LogDebug("Connection to Client {0}:{1} disconnected.", client.Address, client.Port);
        using (await this._clientListLock.LockAsync().ConfigureAwait(false))
        {
            this.Clients.Remove(client);
        }

        this.ConnectedClientsChanged?.Invoke(this, EventArgs.Empty);
    }
}