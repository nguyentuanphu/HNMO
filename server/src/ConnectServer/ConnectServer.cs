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
public class ConnectServer : IConnectServer, HNMO.Interfaces.IConnectServer, IConnectionSource, IRemoteConnectServerRegistry
{
    /// <summary>
    /// The default lease TTL reported by <see cref="Register(ConnectServerRegisterRequest)"/>.
    /// </summary>
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly ServerList _serverList;
    private readonly Dictionary<ushort, DateTime> _lastSeenUtc = new();
    private readonly HashSet<ushort> _remoteServerIds = new();
    private readonly Dictionary<ConnectServerEntryKey, RemoteRegistration> _remoteEntries = new();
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
    /// Gets or sets the optional realm key this ConnectServer listener is dedicated to (e.g. <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) in Shared Host mode.
    /// </summary>
    public string? Realm { get; set; }

    /// <summary>
    /// Gets the canonical client definition routing key (e.g. <c>s0.e97</c>, <c>s6.e3</c>, <c>s106.e3</c>) for this ConnectServer listener.
    /// </summary>
    public string ClientKey => ConnectServerClientKeys.For(this.Settings.Client);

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

    /// <summary>Gets a value indicating whether a game server is registered at this connect server.</summary>
    public bool HasRegisteredGameServers => !this.ConnectInfos.IsEmpty;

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
                this.RegisterGameServerUnlocked(gameServer, publicEndPoint);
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

    /// <summary>
    /// Gets the last UTC timestamp when the specified game server registered or reported a heartbeat, if known.
    /// </summary>
    /// <param name="gameServerId">The game server identifier.</param>
    /// <returns>The last seen UTC timestamp, or <see langword="null"/> if not tracked.</returns>
    public DateTime? GetLastSeenUtc(ushort gameServerId)
    {
        lock (this._registrationLock)
        {
            return this._lastSeenUtc.TryGetValue(gameServerId, out var lastSeen) ? lastSeen : null;
        }
    }

    /// <summary>
    /// Updates a registered game server's connection count and records a heartbeat timestamp.
    /// </summary>
    /// <param name="gameServerId">The game server identifier.</param>
    /// <param name="currentConnections">The current connection count.</param>
    /// <param name="nowUtc">The UTC timestamp of the heartbeat.</param>
    /// <param name="maximumConnections">Optional updated maximum connection count.</param>
    /// <returns><see langword="true"/> if the server was registered and updated; otherwise <see langword="false"/>.</returns>
    public bool RecordHeartbeat(ushort gameServerId, int currentConnections, DateTime nowUtc, int? maximumConnections = null, int? humanConnections = null)
    {
        lock (this._registrationLock)
        {
            var serverListItem = this._serverList.GetItem(gameServerId);
            if (serverListItem is null)
            {
                return false;
            }

            if (maximumConnections is > 0)
            {
                serverListItem.MaximumConnections = maximumConnections.Value;
            }

            serverListItem.UpdateConnections(currentConnections, humanConnections ?? currentConnections);
            var normalizedUtc = nowUtc.ToUniversalTime();
            this._lastSeenUtc[gameServerId] = normalizedUtc;
            this.UpdateRemoteEntryTimestampUnlocked(gameServerId, normalizedUtc);
            return true;
        }
    }

    /// <summary>
    /// Unregisters game servers whose last registration or heartbeat timestamp is older than <paramref name="ttl"/>
    /// relative to <paramref name="nowUtc"/>. A non-positive <paramref name="ttl"/> is a no-op.
    /// </summary>
    /// <param name="ttl">The maximum allowed silence duration before expiring an entry.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The number of stale game servers removed.</returns>
    public int ExpireStaleGameServers(TimeSpan ttl, DateTime nowUtc)
    {
        if (ttl <= TimeSpan.Zero)
        {
            return 0;
        }

        var cutoff = nowUtc.ToUniversalTime() - ttl;
        var removed = 0;
        lock (this._registrationLock)
        {
            List<ConnectServerEntryKey>? expiredEntries = null;
            foreach (var (key, entry) in this._remoteEntries)
            {
                if (entry.LastSeenUtc < cutoff)
                {
                    expiredEntries ??= new List<ConnectServerEntryKey>();
                    expiredEntries.Add(key);
                }
            }

            if (expiredEntries is not null)
            {
                foreach (var key in expiredEntries)
                {
                    if (this._remoteEntries.Remove(key, out var entry))
                    {
                        this._logger.LogInformation(
                            "GameServer {0} (realm={1}, client={2}, slot={3}) lease expired (cutoff {4:O}); unregistering",
                            key.ServerId,
                            key.Realm,
                            key.ClientKey,
                            entry.EffectiveServerId,
                            cutoff);
                        this.UnregisterGameServerCore(entry.EffectiveServerId);
                        removed++;
                    }
                }
            }

            List<ushort>? expiredFallback = null;
            foreach (var (serverId, lastSeenUtc) in this._lastSeenUtc)
            {
                // Only expire remote registrations; never expire local in-process AllInOne GameServers.
                if (this._remoteServerIds.Contains(serverId) && lastSeenUtc < cutoff)
                {
                    expiredFallback ??= new List<ushort>();
                    expiredFallback.Add(serverId);
                }
            }

            if (expiredFallback is not null)
            {
                foreach (var serverId in expiredFallback)
                {
                    this._logger.LogInformation("GameServer {0} lease expired (cutoff {1:O}); unregistering", serverId, cutoff);
                    this.UnregisterGameServerCore(serverId);
                    removed++;
                }
            }
        }

        return removed;
    }

    /// <inheritdoc />
    public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
    {
        if (!ConnectServerRegistryValidator.TryValidateRegister(request, out var endPoint, out var error) || endPoint is null)
        {
            throw new ArgumentException(error ?? "Invalid registration request.", nameof(request));
        }

        var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
        ushort effectiveServerId;
        DateTime registeredAt;
        lock (this._registrationLock)
        {
            effectiveServerId = this._remoteEntries.TryGetValue(key, out var existingEntry)
                ? existingEntry.EffectiveServerId
                : this.AllocateEffectiveServerIdUnlocked(key);

            var serverInfo = new ServerInfo(effectiveServerId, request.Description, request.CurrentConnections, request.MaximumConnections, request.HumanConnections);
            this._remoteServerIds.Add(effectiveServerId);
            this.RegisterGameServerUnlocked(serverInfo, endPoint);
            registeredAt = this._lastSeenUtc[effectiveServerId];
            this._remoteEntries[key] = new RemoteRegistration(key, effectiveServerId, registeredAt);
        }

        this._logger.LogInformation(
            "GameServer {ServerId} (realm={Realm}, client={ClientKey}, slot={EffectiveServerId}) has registered with endpoint {EndPoint}",
            request.ServerId,
            key.Realm,
            key.ClientKey,
            effectiveServerId,
            endPoint);
        return new ConnectServerRegisterResponse(true, effectiveServerId, registeredAt, (int)DefaultLeaseTtl.TotalSeconds);
    }

    /// <inheritdoc />
    public bool Heartbeat(ConnectServerHeartbeatRequest request)
    {
        if (!ConnectServerRegistryValidator.TryValidateHeartbeat(request, out var error))
        {
            throw new ArgumentException(error ?? "Invalid heartbeat request.", nameof(request));
        }

        var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
        lock (this._registrationLock)
        {
            if (this._remoteEntries.TryGetValue(key, out var entry))
            {
                var item = this._serverList.GetItem(entry.EffectiveServerId);
                if (item is null)
                {
                    return false;
                }

                if (request.MaximumConnections is > 0)
                {
                    item.MaximumConnections = request.MaximumConnections.Value;
                }

                item.UpdateConnections(request.CurrentConnections, request.HumanConnections ?? request.CurrentConnections);
                var now = DateTime.UtcNow;
                this._lastSeenUtc[entry.EffectiveServerId] = now;
                this._remoteEntries[key] = entry with { LastSeenUtc = now };
                return true;
            }

            if (key.IsScoped)
            {
                return false;
            }

            // Legacy untagged heartbeat may only target an unowned or untagged server slot.
            if (this._remoteEntries.Values.Any(e => e.EffectiveServerId == request.ServerId && e.Key.IsScoped))
            {
                return false;
            }

            var legacyItem = this._serverList.GetItem(request.ServerId);
            if (legacyItem is null)
            {
                return false;
            }

            if (request.MaximumConnections is > 0)
            {
                legacyItem.MaximumConnections = request.MaximumConnections.Value;
            }

            legacyItem.UpdateConnections(request.CurrentConnections, request.HumanConnections ?? request.CurrentConnections);
            this._lastSeenUtc[request.ServerId] = DateTime.UtcNow;
            return true;
        }
    }

    /// <inheritdoc />
    public bool Unregister(ConnectServerUnregisterRequest request)
    {
        if (!ConnectServerRegistryValidator.TryValidateUnregister(request, out var error))
        {
            throw new ArgumentException(error ?? "Invalid unregister request.", nameof(request));
        }

        var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
        lock (this._registrationLock)
        {
            if (this._remoteEntries.Remove(key, out var entry))
            {
                this.UnregisterGameServerCore(entry.EffectiveServerId);
                return true;
            }

            if (key.IsScoped)
            {
                return false;
            }

            if (this._remoteEntries.Values.Any(e => e.EffectiveServerId == request.ServerId && e.Key.IsScoped))
            {
                return false;
            }

            var existed = this._serverList.GetItem(request.ServerId) is not null
                || this._lastSeenUtc.ContainsKey(request.ServerId)
                || this.ConnectInfos.ContainsKey(request.ServerId);
            if (!existed)
            {
                return false;
            }

            this.UnregisterGameServerCore(request.ServerId);
            return true;
        }
    }

    private void RegisterGameServerUnlocked(ServerInfo gameServer, IPEndPoint publicEndPoint)
    {
        var humanConnections = gameServer.HumanConnections ?? gameServer.CurrentConnections;
        var existing = this._serverList.GetItem(gameServer.Id);
        if (existing is not null)
        {
            existing.MaximumConnections = gameServer.MaximumConnections;
            existing.EndPoint = publicEndPoint;
            existing.UpdateConnections(gameServer.CurrentConnections, humanConnections);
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
            };
            serverListItem.UpdateConnections(gameServer.CurrentConnections, humanConnections);

            if (this.ConnectInfos.TryAdd(serverListItem.ServerId, serverListItem.ConnectInfo))
            {
                this._serverList.Add(serverListItem);
            }
        }

        this._lastSeenUtc[gameServer.Id] = DateTime.UtcNow;
    }

    private bool IsServerIdOccupiedUnlocked(ushort serverId)
        => this._serverList.GetItem(serverId) is not null
           || this._lastSeenUtc.ContainsKey(serverId)
           || this.ConnectInfos.ContainsKey(serverId);

    private ushort AllocateEffectiveServerIdUnlocked(ConnectServerEntryKey key)
    {
        if (!this.IsServerIdOccupiedUnlocked(key.ServerId))
        {
            return key.ServerId;
        }

        var ownedByKeyedRemote = this._remoteEntries.Values.Any(e => e.EffectiveServerId == key.ServerId && e.Key != key);
        if (!key.IsScoped && !ownedByKeyedRemote)
        {
            return key.ServerId;
        }

        ushort maxId = this.ClientVersion.Season == 0 ? byte.MaxValue : (ushort)(ushort.MaxValue - 1);
        for (int candidate = 1; candidate <= maxId; candidate++)
        {
            var id = (ushort)candidate;
            if (!this.IsServerIdOccupiedUnlocked(id))
            {
                return id;
            }
        }

        throw new InvalidOperationException($"No free ConnectServer slot is available for realm '{key.Realm}' client '{key.ClientKey}' server {key.ServerId}.");
    }

    private void UpdateRemoteEntryTimestampUnlocked(ushort effectiveServerId, DateTime timestampUtc)
    {
        ConnectServerEntryKey? matchKey = null;
        RemoteRegistration? matchEntry = null;
        foreach (var (key, entry) in this._remoteEntries)
        {
            if (entry.EffectiveServerId == effectiveServerId)
            {
                matchKey = key;
                matchEntry = entry;
                break;
            }
        }

        if (matchKey is { } foundKey && matchEntry is not null)
        {
            this._remoteEntries[foundKey] = matchEntry with { LastSeenUtc = timestampUtc };
        }
    }

    private void UnregisterGameServerCore(ushort gameServerId)
    {
        this._lastSeenUtc.Remove(gameServerId);
        this._remoteServerIds.Remove(gameServerId);
        ConnectServerEntryKey? removeKey = null;
        foreach (var (key, entry) in this._remoteEntries)
        {
            if (entry.EffectiveServerId == gameServerId)
            {
                removeKey = key;
                break;
            }
        }

        if (removeKey is { } keyToRemove)
        {
            this._remoteEntries.Remove(keyToRemove);
        }

        var serverListItem = this._serverList.GetItem(gameServerId);
        if (serverListItem != null)
        {
            this.ConnectInfos.Remove(serverListItem.ServerId, out _);
            this._serverList.Remove(serverListItem);
        }
    }

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        => this.CurrentConnectionsChanged(serverId, currentConnections, currentConnections);

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections, int humanConnections)
    {
        lock (this._registrationLock)
        {
            var serverListItem = this._serverList.GetItem(serverId);
            if (serverListItem is null)
            {
                return;
            }

            serverListItem.UpdateConnections(currentConnections, humanConnections);
            var now = DateTime.UtcNow;
            this._lastSeenUtc[serverId] = now;
            this.UpdateRemoteEntryTimestampUnlocked(serverId, now);
        }
    }

    private sealed record RemoteRegistration(ConnectServerEntryKey Key, ushort EffectiveServerId, DateTime LastSeenUtc);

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