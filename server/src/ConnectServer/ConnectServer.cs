// <copyright file="ConnectServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// The connect server.
/// </summary>
public class ConnectServer : IConnectServer, HNMO.Interfaces.IConnectServer, IConnectionSource
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly ServerList _serverList;
    private readonly Lock _registrationLock = new();
    private readonly LaterStart _laterStart = new();
    private ServerState _serverState;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectServer" /> class.
    /// </summary>
    /// <param name="connectServerSettings">The settings.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public ConnectServer(IConnectServerSettings connectServerSettings, ILoggerFactory loggerFactory)
    {
        this._loggerFactory = loggerFactory;
        this.Settings = connectServerSettings;
        this.ClientVersion = new ClientVersion(this.Settings.Client.Season, this.Settings.Client.Episode, ClientLanguage.Invariant);
        this.ConfigurationId = this.Settings.ConfigurationId;

        this._logger = this._loggerFactory.CreateLogger<ConnectServer>();

        this.ConnectInfos = new ConcurrentDictionary<ushort, byte[]>();
        this._serverList = new ServerList(this.ClientVersion);

        this.ClientListener = new ClientListener(this, loggerFactory);
        this.ClientListener.ConnectedClientsChanged += (_, _) =>
        {
            this.RaisePropertyChanged(nameof(this.CurrentConnections));
        };
        this.CreatePlugins();
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc/>
    public ServerState ServerState
    {
        get => this._serverState;
        private set
        {
            if (value != this._serverState)
            {
                this._serverState = value;
                this.RaisePropertyChanged();
            }
        }
    }

    /// <inheritdoc />
    public bool WaitsForPort => this._laterStart.IsPlanned;

    /// <summary>Gets or sets after how long a start is tried again whose port was still taken.</summary>
    internal TimeSpan StartAgainDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public ServerType Type => ServerType.ConnectServer;

    /// <inheritdoc/>
    public string Description => this.Settings.Description;

    /// <inheritdoc/>
    public int Id => SpecialServerIds.ConnectServer + this.Settings.ServerId;

    /// <inheritdoc />
    public Guid ConfigurationId { get; }

    /// <inheritdoc/>
    public ConcurrentDictionary<ushort, byte[]> ConnectInfos { get; }

    /// <inheritdoc/>
    ServerList IConnectServer.ServerList => this._serverList;

    /// <inheritdoc cref="IConnectServer"/>
    public IConnectServerSettings Settings { get; }

    /// <inheritdoc />
    public ClientVersion ClientVersion { get; }

    /// <summary>
    /// Gets the maximum allowed connections.
    /// </summary>
    public int MaximumConnections => this.Settings.MaxConnections;

    /// <summary>
    /// Gets the current connection count.
    /// </summary>
    public int CurrentConnections => this.ClientListener.ClientCount;

    /// <summary>
    /// Gets the current game server connection count.
    /// </summary>
    public int CurrentGameServerConnections => this._serverList.TotalConnectionCount;

    /// <summary>
    /// Gets the registered game servers.
    /// </summary>
    public IEnumerable<IGameServerEntry> RegisteredGameServers => this._serverList.Items;

    /// <summary>
    /// Gets or sets an optional provider returning the host's active licensed capacity cap,
    /// used when computing server load percentages shown in the server list.
    /// </summary>
    public Func<int>? EffectiveMaximumConnectionsProvider
    {
        get => this._serverList.EffectiveMaximumConnectionsProvider;
        set
        {
            this._serverList.EffectiveMaximumConnectionsProvider = value;
            this._serverList.RefreshLoads();
        }
    }

    /// <summary>
    /// Gets the client listener.
    /// </summary>
    internal ClientListener ClientListener { get; }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ICapturedConnectionInfo>> GetConnectionsAsync()
    {
        IReadOnlyList<ICapturedConnectionInfo> result = this.ClientListener.SnapshotClients()
            .Select(client => new ClientConnectionInfo(client, this.Id, this.ClientVersion, this.Description))
            .ToList();
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.StartAsyncCore(cancellationToken, null).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask StartAsync()
    {
        await this.StartAsyncCore(CancellationToken.None, null).ConfigureAwait(false);
    }

    private async ValueTask StartAsyncCore(CancellationToken cancellationToken, CancellationToken? planned)
    {
        if (this.ServerState != ServerState.Stopped)
        {
            return;
        }

        CancellationToken stopped;
        if (planned is not { } plannedToken)
        {
            stopped = this._laterStart.Begin();
        }
        else if (!this._laterStart.TryBeginAgain(plannedToken, out stopped))
        {
            return;
        }

        this._logger.LogInformation("Begin starting");
        this.ServerState = HNMO.Interfaces.ServerState.Starting;
        try
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopped);
            await this.ClientListener.StartListenerAsync(either.Token).ConfigureAwait(false);
            if (stopped.IsCancellationRequested)
            {
                // Stopped in the moment in which the port opened.
                this.EndCancelledStart(stopped);
                return;
            }

            this.ServerState = HNMO.Interfaces.ServerState.Started;
            this._logger.LogInformation("Finished starting");
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            // Stopped while it waited for its port.
            this.EndCancelledStart(stopped);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "ConnectServer failed to start on port {Port}: {Message}", this.Settings.ClientListenerPort, ex.Message);
            this.ServerState = HNMO.Interfaces.ServerState.Stopped;
            if (LaterStart.IsPortTaken(ex))
            {
                this._logger.LogInformation("ConnectServer goes on trying to open port {Port}. Another program uses it; players can't connect until it is free.", this.Settings.ClientListenerPort);
                this._laterStart.Schedule(this.StartAgainDelay, () => this.StartAsyncCore(CancellationToken.None, stopped), stopped);
                this.RaisePropertyChanged(nameof(this.WaitsForPort));
            }
        }
    }

    private void EndCancelledStart(CancellationToken stopped)
    {
        if (this._laterStart.HasNewerStart(stopped))
        {
            return;
        }

        this.ClientListener.StopListener();
        if (this.ServerState == HNMO.Interfaces.ServerState.Starting)
        {
            this.ServerState = HNMO.Interfaces.ServerState.Stopped;
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await this.ShutdownAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask ShutdownAsync()
    {
        this._logger.LogInformation("Begin stopping");
        this._laterStart.Cancel();
        this.ServerState = HNMO.Interfaces.ServerState.Stopping;
        this.ClientListener.StopListener();
        this.ServerState = HNMO.Interfaces.ServerState.Stopped;
        this._logger.LogInformation("Finished stopping");
    }

    /// <inheritdoc/>
    public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
    {
        this._logger.LogInformation("GameServer {0} is registering with endpoint {1}", gameServer, publicEndPoint);
        try
        {
            lock (this._registrationLock)
            {
                var existing = this._serverList.GetItem(gameServer.Id);
                if (existing is not null)
                {
                    existing.MaximumConnections = gameServer.MaximumConnections;
                    existing.EndPoint = publicEndPoint;
                    existing.CurrentConnections = gameServer.CurrentConnections;
                    this.ConnectInfos[gameServer.Id] = existing.ConnectInfo;
                }
                else
                {
                    if (this.ConnectInfos.ContainsKey(gameServer.Id))
                    {
                        this._logger.LogInformation("GameServer {0} was already registered and needs to be removed before...", gameServer);
                        this.UnregisterGameServerCore(gameServer.Id);
                    }

                    var serverListItem = new ServerListItem(this._serverList)
                    {
                        ServerId = gameServer.Id,
                        EndPoint = publicEndPoint,
                        MaximumConnections = gameServer.MaximumConnections,
                        CurrentConnections = gameServer.CurrentConnections,
                    };

                    if (this.ConnectInfos.TryAdd(serverListItem.ServerId, serverListItem.ConnectInfo))
                    {
                        this._serverList.Add(serverListItem);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error during registration process");
            throw;
        }

        this._logger.LogInformation("GameServer {0} has registered with endpoint {1}", gameServer, publicEndPoint);
    }

    /// <inheritdoc/>
    public void UnregisterGameServer(ushort gameServerId)
    {
        this._logger.LogInformation("GameServer {0} is unregistering", gameServerId);
        lock (this._registrationLock)
        {
            this.UnregisterGameServerCore(gameServerId);
        }

        this._logger.LogInformation("GameServer {0} has unregistered", gameServerId);
    }

    /// <summary>
    /// Recomputes load percentages of registered game servers from current connections and effective capacity.
    /// </summary>
    public void RefreshServerLoads()
    {
        this._serverList.RefreshLoads();
    }

    private void UnregisterGameServerCore(ushort gameServerId)
    {
        var serverListItem = this._serverList.GetItem(gameServerId);
        if (serverListItem != null)
        {
            this.ConnectInfos.Remove(serverListItem.ServerId, out _);
            this._serverList.Remove(serverListItem);
        }
    }

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
    {
        var serverListItem = this._serverList.GetItem(serverId);
        if (serverListItem is null)
        {
            return;
        }

        serverListItem.CurrentConnections = currentConnections;
    }

    private void CreatePlugins()
    {
        this._logger.LogDebug("Begin creating plugins");
        this.ClientListener.ClientSocketAcceptPlugins.Add(new CheckMaximumConnectionsPlugin(this, this._loggerFactory.CreateLogger<CheckMaximumConnectionsPlugin>()));
        var clientCountPlugin = new ClientConnectionCountPlugin(this.Settings, this._loggerFactory.CreateLogger<ClientConnectionCountPlugin>());
        this.ClientListener.ClientSocketAcceptPlugins.Add(clientCountPlugin);
        this._logger.LogDebug("Finished creating plugins");
    }

    /// <summary>
    /// Called when a property changed.
    /// </summary>
    /// <param name="propertyName">Name of the property.</param>
    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}