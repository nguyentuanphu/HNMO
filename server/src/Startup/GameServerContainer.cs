// <copyright file="GameServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer.Archive;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.PlugIns;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// A container which keeps all <see cref="IGameServer"/>s in one <see cref="IHostedService"/>.
/// </summary>
public sealed class GameServerContainer : ServerContainerBase, IGameServerInstanceManager, IDisposable
{
    private readonly ILogger<GameServerContainer> _logger;
    /// <summary>
    /// Environment variable providing the loopback shared host base URL when running in <see cref="HnmoHostMode.Realm"/> mode.
    /// </summary>
    public const string SharedHostUrlEnvVar = "HNMO_SHARED_HOST_URL";

    /// <summary>
    /// Environment variable providing the shared host authentication token when registering with a standalone shared host.
    /// </summary>
    public const string HostSetupTokenEnvVar = "HNMO_HOST_SETUP_TOKEN";

    private readonly ILoggerFactory _loggerFactory;
    private readonly IList<IManageableServer> _servers;
    private readonly IPersistenceContextProvider _persistenceContextProvider;
    private readonly ConnectServerContainer _connectServerContainer;
    private readonly IGuildServer _guildServer;
    private readonly ILoginServer _loginServer;
    private readonly IFriendServer _friendServer;
    private readonly IIpAddressResolver _ipResolver;
    private readonly PlugInManager _plugInManager;
    private readonly IConfigurationChangeMediator _changeMediator;
    private readonly IDictionary<int, IGameServer> _gameServers;
    private readonly IEventPublisher _eventPublisher;
    private readonly IMapHostLocator _mapHostLocator;

    private readonly IPacketArchive? _packetArchive;
    private readonly Dictionary<string, RemoteConnectServerStateObserver> _remoteObservers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _remoteObserverLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="GameServerContainer" /> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="servers">The servers.</param>
    /// <param name="gameServers">The game servers.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="connectServerContainer">The connect server container.</param>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="loginServer">The login server.</param>
    /// <param name="friendServer">The friend server.</param>
    /// <param name="ipResolver">The ip resolver.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    /// <param name="setupService">The setup service.</param>
    /// <param name="changeMediator">The change mediator.</param>
    /// <param name="gameEventListeners">The listeners for the game events.</param>
    /// <param name="packetArchive">The archive for the traffic of observed accounts.</param>
    public GameServerContainer(
        ILoggerFactory loggerFactory,
        IList<IManageableServer> servers,
        IDictionary<int, IGameServer> gameServers,
        IPersistenceContextProvider persistenceContextProvider,
        ConnectServerContainer connectServerContainer,
        IGuildServer guildServer,
        ILoginServer loginServer,
        IFriendServer friendServer,
        IIpAddressResolver ipResolver,
        PlugInManager plugInManager,
        SetupService setupService,
        IConfigurationChangeMediator changeMediator,
        IEnumerable<IGameEventListener> gameEventListeners,
        IPacketArchive? packetArchive = null)
        : base(setupService, loggerFactory.CreateLogger<GameServerContainer>())
    {
        this._loggerFactory = loggerFactory;
        this._servers = servers;
        this._gameServers = gameServers;
        this._persistenceContextProvider = persistenceContextProvider;
        this._connectServerContainer = connectServerContainer;
        this._guildServer = guildServer;
        this._loginServer = loginServer;
        this._friendServer = friendServer;
        this._ipResolver = ipResolver;
        this._plugInManager = plugInManager;
        this._changeMediator = changeMediator;

        this._logger = this._loggerFactory.CreateLogger<GameServerContainer>();
        this._eventPublisher = new InMemoryEventPublisher(this._gameServers, this._friendServer, this._guildServer, gameEventListeners, this._loggerFactory.CreateLogger<InMemoryEventPublisher>());
        this._mapHostLocator = new InProcessMapHostLocator(this._gameServers);
        this._packetArchive = packetArchive;
    }

    /// <summary>Gets the publisher of the events between the servers of this application.</summary>
    public IEventPublisher EventPublisher => this._eventPublisher;

    /// <summary>Gets or sets a test override for whether GameServers are allowed for the current season.</summary>
    internal Func<bool>? ShouldStartGameServersOverride { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        List<RemoteConnectServerStateObserver> observers;
        lock (this._remoteObserverLock)
        {
            observers = this._remoteObservers.Values.ToList();
            this._remoteObservers.Clear();
        }

        foreach (var observer in observers)
        {
            observer.Dispose();
        }

        foreach (var gameServer in this._gameServers.Values)
        {
            (gameServer as IDisposable)?.Dispose();
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeGameServerAsync(byte serverId)
    {
        if (!this.IsGameServerStartAllowed())
        {
            this._logger.LogInformation("Season 6.3 is turned off (background AdminPanel and services mode); ignoring initialization for S6.3 game server {ServerId}.", serverId);
            return;
        }

        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        var gameServerDefinitions = await persistenceContext.GetAsync<GameServerDefinition>().ConfigureAwait(false);
        var gameServerDefinition = gameServerDefinitions.FirstOrDefault(def => def.ServerID == serverId)
                                   ?? throw new InvalidOperationException($"GameServerDefinition of server {serverId} was not found.");

        this.InitializeGameServer(gameServerDefinition);
    }

    /// <inheritdoc />
    public async ValueTask RemoveGameServerAsync(byte serverId)
    {
        using var loggerScope = this._logger.BeginScope("GameServer: {0}", serverId);
        if (this._gameServers.TryGetValue(serverId, out var gameServer))
        {
            await gameServer.ShutdownAsync().ConfigureAwait(false);
            this._gameServers.Remove(serverId);
            this._servers.Remove(gameServer);
            this._logger.LogInformation($"Game Server {gameServer.Id} - [{gameServer.Description}] removed");
        }
        else
        {
            this._logger.LogInformation($"Game Server {serverId} not found");
        }
    }

    /// <inheritdoc />
    protected override async ValueTask BeforeStartAsync(bool onDatabaseInit, CancellationToken cancellationToken)
    {
        await base.BeforeStartAsync(onDatabaseInit, cancellationToken).ConfigureAwait(false);
        if (!onDatabaseInit)
        {
            (this._persistenceContextProvider as IMigratableDatabaseContextProvider)?.ResetCache();
        }
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        if (!this.IsGameServerStartAllowed())
        {
            this._logger.LogInformation("Season 6.3 is turned off (background AdminPanel and services mode); keeping S6.3 game servers and ports closed.");
            return;
        }

        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        await this.LoadGameClientDefinitionsAsync(persistenceContext).ConfigureAwait(false);

        var gameServerDefinitions = await persistenceContext.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false);
        foreach (var gameServerDefinition in gameServerDefinitions)
        {
            this.InitializeGameServer(gameServerDefinition);
        }

        // The players can't connect yet, so nobody uses these items at the same time.
        if (this._gameServers.Values.OfType<GameServer>().FirstOrDefault() is { } firstGameServer)
        {
            await CashShopWaitingPurchases.SaveContentsAsync(this._persistenceContextProvider, firstGameServer.Context.Configuration, this._logger, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Gets or sets the maximum wait for each server to reach <see cref="ServerState.Started"/> after starting.</summary>
    internal TimeSpan ReadinessTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    protected override async Task StartListenersAsync(CancellationToken cancellationToken)
    {
        if (!this.IsGameServerStartAllowed())
        {
            return;
        }

        var failedServers = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Task.WhenAll(this._gameServers.Values.Select(async gameServer =>
        {
            var label = string.IsNullOrWhiteSpace(gameServer.Description) ? $"GameServer {gameServer.Id}" : gameServer.Description;
            try
            {
                await gameServer.StartAsync(cancellationToken).ConfigureAwait(false);
                var deadline = DateTime.UtcNow + this.ReadinessTimeout;
                while (gameServer.ServerState == ServerState.Starting && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }

                if (gameServer.ServerState != ServerState.Started)
                {
                    this._logger.LogError("Game Server {Server} did not reach Started state (current: {State}).", label, gameServer.ServerState);
                    failedServers.Add(label);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogError(ex, "Failed to start Game Server {Server}.", label);
                failedServers.Add(label);
            }
        })).ConfigureAwait(false);

        if (!failedServers.IsEmpty)
        {
            throw new GameServerRestartException(failedServers.Count, this._gameServers.Count, failedServers.ToList());
        }
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        foreach (var gameServer in this._gameServers.Values)
        {
            await gameServer.StopAsync(cancellationToken).ConfigureAwait(false);

            // The game servers are created again when this container is started, so we dispose them here.
            // Otherwise, the periodic tasks of their game context (e.g. of the castle siege) would still run.
            if (gameServer is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }

            this._servers.Remove(gameServer);
        }

        this._gameServers.Clear();
        List<RemoteConnectServerStateObserver> observers;
        lock (this._remoteObserverLock)
        {
            observers = this._remoteObservers.Values.ToList();
            this._remoteObservers.Clear();
        }

        foreach (var remoteObserver in observers)
        {
            await remoteObserver.StopAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void InitializeGameServer(GameServerDefinition gameServerDefinition)
    {
        using var loggerScope = this._logger.BeginScope("GameServer: {0}", gameServerDefinition.ServerID);
        var gameServer = new GameServer(gameServerDefinition, this._guildServer, this._eventPublisher, this._loginServer, this._persistenceContextProvider, this._friendServer, this._loggerFactory, this._plugInManager, this._changeMediator, this._packetArchive, this._mapHostLocator);
        gameServer.Context.ServerTimeZone = Program.ServerTimeZone;
        var runtimePortOffset = Program.RuntimePortsShiftedInMemory ? 0 : DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
        foreach (var endpoint in gameServerDefinition.Endpoints)
        {
            int? listenerPort = runtimePortOffset > 0
                ? DeveloperFolderPortPlanner.ApplyOffset(endpoint.NetworkPort, runtimePortOffset)
                : null;
            gameServer.AddListener(new DefaultTcpGameServerListener(endpoint, gameServer.CreateServerInfo(), gameServer.Context, this.ResolveStateObserver(endpoint.Client!), this._ipResolver, this._loggerFactory, listenerPort));
        }

        this._servers.Add(gameServer);
        this._gameServers.Add(gameServer.Id, gameServer);
        this._logger.LogInformation($"Game Server {gameServer.Id} - [{gameServer.Description}] initialized");
    }

    private async ValueTask LoadGameClientDefinitionsAsync(IContext persistenceContext)
    {
        var versions = (await persistenceContext.GetAsync<GameClientDefinition>().ConfigureAwait(false)).ToList();
        foreach (var gameClientDefinition in versions)
        {
            ClientVersionResolver.Register(
                gameClientDefinition.Version,
                new ClientVersion(gameClientDefinition.Season, gameClientDefinition.Episode, gameClientDefinition.Language));
        }

        if (versions.FirstOrDefault() is { } firstVersion)
        {
            ClientVersionResolver.DefaultVersion = ClientVersionResolver.Resolve(firstVersion.Version);
        }
    }

    private bool IsGameServerStartAllowed() =>
        !HostBlockCoordinator.Shared.IsStartRefused
        && (this.ShouldStartGameServersOverride?.Invoke() ?? Program.ShouldStartGameServersForCurrentSeason());

    private IGameServerStateObserver ResolveStateObserver(GameClientDefinition client)
    {
        if (Program.HostMode == HnmoHostMode.Realm
            && Environment.GetEnvironmentVariable(SharedHostUrlEnvVar) is { } rawUrl
            && !string.IsNullOrWhiteSpace(rawUrl))
        {
            var token = Environment.GetEnvironmentVariable(HostSetupTokenEnvVar);
            Program.ValidateRealmSharedHostConfiguration(Program.HostMode, rawUrl, token);
            var sharedUri = new Uri(rawUrl.Trim(), UriKind.Absolute);
            var realm = HnmoSeasonInstance.Current;
            var clientKey = ConnectServerClientKeys.For(client);
            var cacheKey = $"{realm}|{clientKey}";
            lock (this._remoteObserverLock)
            {
                if (!this._remoteObservers.TryGetValue(cacheKey, out var remoteObserver))
                {
                    remoteObserver = new RemoteConnectServerStateObserver(
                        sharedUri,
                        token!.Trim(),
                        this._loggerFactory.CreateLogger<RemoteConnectServerStateObserver>(),
                        realm: realm,
                        clientKey: clientKey);
                    this._remoteObservers[cacheKey] = remoteObserver;
                }

                return remoteObserver;
            }
        }

        return this._connectServerContainer.GetObserver(client);
    }
}