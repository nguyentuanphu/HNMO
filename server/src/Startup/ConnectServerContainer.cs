// <copyright file="ConnectServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections;
using System.Threading;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// A container which keeps all <see cref="Interfaces.IConnectServer"/>s in one <see cref="IHostedService"/>.
/// </summary>
public class ConnectServerContainer : ServerContainerBase, IEnumerable<IConnectServer>, IConnectServerInstanceManager, IDisposable, IAsyncDisposable
{
    /// <summary>
    /// The default interval between stale remote game server expiration sweeps.
    /// </summary>
    internal static readonly TimeSpan DefaultReaperInterval = TimeSpan.FromSeconds(10);

    private const int DefaultWebConnectServerPort = 44406;

    /// <summary>The web game's client, whose Season 6.3 listener is the Shared Host's own fixed port.</summary>
    private static readonly string SharedHostWebClientKey = ConnectServerClientKeys.Format(106, 3);

    private readonly IList<IManageableServer> _servers;
    private readonly IPersistenceContextProvider _persistenceContextProvider;
    private readonly ILogger<ConnectServerContainer> _logger;
    private readonly ConnectServerFactory _connectServerFactory;
    private readonly IList<IConnectServer> _connectServers = new List<IConnectServer>();
    private readonly Dictionary<IConnectServer, ConnectServerRoute> _routes = new();
    private readonly Dictionary<GameClientDefinition, MulticastConnectionServerStateObserver> _observers = new();
    private readonly Lock _syncRoot = new();
    private readonly SemaphoreSlim _missingListenerGate = new(1, 1);

    /// <summary>Listeners of seasons which are switched off; a season which is switched on again gets its own back.</summary>
    private readonly Dictionary<(string Realm, string ClientKey), ClosedListener> _closedListeners = new();
    private CancellationTokenSource? _reaperCts;
    private Task? _reaperTask;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectServerContainer" /> class.
    /// </summary>
    /// <param name="servers">The servers.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="connectServerFactory">The connect server factory.</param>
    /// <param name="setupService">The setup service.</param>
    public ConnectServerContainer(IList<IManageableServer> servers, IPersistenceContextProvider persistenceContextProvider, ILogger<ConnectServerContainer> logger, ConnectServerFactory connectServerFactory, SetupService setupService)
        : base(setupService, logger)
    {
        this._servers = servers;
        this._persistenceContextProvider = persistenceContextProvider;
        this._logger = logger;
        this._connectServerFactory = connectServerFactory;
    }

    /// <inheritdoc />
    public async ValueTask InitializeConnectServerAsync(Guid connectServerDefinitionId)
    {
        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        var definition = await persistenceContext
            .GetByIdAsync<ConnectServerDefinition>(connectServerDefinitionId)
            .ConfigureAwait(false);

        var newConnectServer = this.InitializeConnectServer(
            definition ?? throw new InvalidOperationException($"ConnectServerDefinition with id {connectServerDefinitionId} was not found."),
            realm: Program.HostMode == HnmoHostMode.Shared ? HnmoSeasonInstance.SeasonSix : null);
        MulticastConnectionServerStateObserver? observer;
        lock (this._syncRoot)
        {
            this._observers.TryGetValue(definition.Client!, out observer);
        }

        if (observer is not null)
        {
            observer.PullRegistrations(newConnectServer);
        }
    }

    /// <inheritdoc />
    public async ValueTask RemoveConnectServerAsync(Guid connectServerDefinitionId)
    {
        IConnectServer connectServer;
        lock (this._syncRoot)
        {
            connectServer = this._connectServers
                .FirstOrDefault(server => server.ConfigurationId == connectServerDefinitionId)
                ?? throw new InvalidOperationException($"ConnectServer with Definition with id {connectServerDefinitionId} was not found.");
        }

        await connectServer.StopAsync(default).ConfigureAwait(false);
        this.Detach(connectServer);
    }

    /// <summary>
    /// Gets the observer.
    /// </summary>
    /// <param name="gameClient">The game client.</param>
    /// <returns>The observer for the client.</returns>
    public IGameServerStateObserver GetObserver(GameClientDefinition gameClient)
    {
        lock (this._syncRoot)
        {
            if (!this._observers.TryGetValue(gameClient, out var observer))
            {
                // In this case, most probably the game server gets started before the connection server.
                observer = new MulticastConnectionServerStateObserver();
                this._observers[gameClient] = observer;
            }

            return observer;
        }
    }

    /// <inheritdoc />
    public IEnumerator<IConnectServer> GetEnumerator()
    {
        List<IConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.ToList();
        }

        return snapshot.GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    /// <summary>
    /// The port the web connect server listens on. Its definition keeps the default port (44406; Season 9's database
    /// 44506 and the Arena's 44606, moved once on their first start); a different port in the host settings applies to
    /// it here, plus the season's offset, the port the launcher and seasons.json expect (ConnectServerPort + 100 / 200).
    /// A port an administrator set on the definition itself stays.
    /// </summary>
    /// <param name="storedPort">The definition's port.</param>
    /// <param name="hostConnectServerPort">The host settings' connect server port (Season 6.3's), if there are settings.</param>
    /// <param name="seasonOffset">The season's port offset (HnmoSeasonInstance.PortOffsetFor).</param>
    /// <param name="runtimePortOffset">Optional runtime folder port offset.</param>
    /// <returns>The port to listen on.</returns>
    internal static int ResolveClientListenerPort(int storedPort, int? hostConnectServerPort, int seasonOffset, int runtimePortOffset = 0)
    {
        var port = storedPort;
        if (hostConnectServerPort is > 0 and not DefaultWebConnectServerPort
            && storedPort == DefaultWebConnectServerPort + seasonOffset)
        {
            port = hostConnectServerPort.Value + seasonOffset;
        }

        return DeveloperFolderPortPlanner.ApplyOffset(port, runtimePortOffset);
    }

    /// <summary>
    /// Gets or sets the interval between background stale remote game server expiration sweeps.
    /// </summary>
    internal TimeSpan ReaperInterval { get; set; } = DefaultReaperInterval;

    /// <summary>
    /// Gets or sets the lease TTL used when expiring stale remote game servers.
    /// </summary>
    internal TimeSpan ReaperLeaseTtl { get; set; } = HNMO.ConnectServer.ConnectServer.DefaultLeaseTtl;

    /// <summary>
    /// Gets or sets the UTC clock provider used during expiration sweeps.
    /// </summary>
    internal Func<DateTime> UtcNowProvider { get; set; } = static () => DateTime.UtcNow;

    /// <summary>
    /// Cancels and waits briefly for the background reaper loop to exit. Prefer <see cref="DisposeAsync"/> to avoid blocking the calling thread.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        CancellationTokenSource? cts;
        Task? loopTask;
        lock (this._syncRoot)
        {
            cts = this._reaperCts;
            loopTask = this._reaperTask;
            this._reaperCts = null;
            this._reaperTask = null;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        var loopCompleted = loopTask is null;
        if (loopTask is not null)
        {
            try
            {
                loopCompleted = loopTask.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
            {
                loopCompleted = true;
            }
            catch (OperationCanceledException)
            {
                loopCompleted = true;
            }
        }

        if (loopCompleted)
        {
            cts?.Dispose();
        }
        else
        {
            this._logger.LogWarning("ConnectServerContainer reaper loop did not exit within 5s during synchronous Dispose(); prefer DisposeAsync().");
        }

        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.StopReaperLoopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Runs a single stale remote game server expiration sweep across all managed connect servers.
    /// </summary>
    /// <returns>The total number of expired remote game server entries removed.</returns>
    internal int ExpireStaleGameServersOnce()
    {
        List<HNMO.ConnectServer.ConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.OfType<HNMO.ConnectServer.ConnectServer>().ToList();
        }

        if (snapshot.Count == 0)
        {
            return 0;
        }

        var nowUtc = this.UtcNowProvider();
        var ttl = this.ReaperLeaseTtl;
        var totalRemoved = 0;
        foreach (var connectServer in snapshot)
        {
            totalRemoved += connectServer.ExpireStaleGameServers(ttl, nowUtc);
        }

        return totalRemoved;
    }

    /// <inheritdoc />
    protected override Task StartListenersAsync(CancellationToken cancellationToken)
    {
        if (HNMO.GameLogic.HostBlockCoordinator.Shared.IsStartRefused)
        {
            return Task.CompletedTask;
        }

        List<IConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.ToList();
        }

        return Task.WhenAll(snapshot.Select(server => server.StartAsync(cancellationToken)));
    }

    /// <summary>
    /// Builds missing per-(realm, clientKey) ConnectServer definitions for standalone Shared Host mode,
    /// skipping any listener port already present in <paramref name="existingDefinitions"/>.
    /// </summary>
    /// <param name="hostSettings">Optional host settings controlling base port and enabled realms.</param>
    /// <param name="existingDefinitions">Definitions already loaded from the database.</param>
    /// <returns>Synthesized realm-tagged ConnectServer definitions.</returns>
    internal static List<(string Realm, ConnectServerDefinition Definition)> BuildSharedHostDefinitions(
        HostSettings? hostSettings,
        IReadOnlyCollection<ConnectServerDefinition> existingDefinitions)
    {
        var runtimePortOffset = ResolveEffectivePortOffset(hostSettings);
        var baseWebPort = DeveloperFolderPortPlanner.ApplyOffset(
            hostSettings is { ConnectServerPort: > 0 } ? hostSettings.ConnectServerPort : DefaultWebConnectServerPort,
            runtimePortOffset);
        var baseClassicPort = Math.Max(1, baseWebPort - 1);
        var idleTimeout = TimeSpan.FromSeconds(hostSettings is { ConnectionIdleTimeoutSeconds: >= 5 } ? hostSettings.ConnectionIdleTimeoutSeconds : 120);
        var seasonOffset = HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Current);
        var usedPorts = new HashSet<int>(existingDefinitions.Select(d => ResolveClientListenerPort(d.ClientListenerPort, hostSettings?.ConnectServerPort, seasonOffset, runtimePortOffset)));
        var usedServerIds = new HashSet<int>(existingDefinitions.Select(d => (int)d.ServerId));
        var result = new List<(string Realm, ConnectServerDefinition Definition)>();

        byte AllocateServerId(string realm, int port)
        {
            for (var candidate = 0; candidate <= byte.MaxValue; candidate++)
            {
                if (usedServerIds.Add(candidate))
                {
                    return (byte)candidate;
                }
            }

            throw new InvalidOperationException($"No free ConnectServer ID (0..255) available while synthesizing listener for realm '{realm}' on port {port}.");
        }

        void TryAdd(string realm, byte season, byte episode, int port, string description)
        {
            if (usedPorts.Contains(port))
            {
                return;
            }

            var definition = new ConnectServerDefinition
            {
                ServerId = AllocateServerId(realm, port),
                Description = description,
                ClientListenerPort = port,
                Client = new GameClientDefinition { Season = season, Episode = episode, Language = ClientLanguage.English },
                Timeout = idleTimeout,
            };
            definition.InitializeDefaults();
            usedPorts.Add(port);
            result.Add((realm, definition));
        }

        // Pinned Shared Host offset 0 web listener stays available even when S6 gameplay is disabled.
        TryAdd(HnmoSeasonInstance.SeasonSix, 106, 3, baseWebPort, "Shared Host Web ConnectServer (s6)");
        if (hostSettings is null || hostSettings.SeasonSixEnabled)
        {
            TryAdd(HnmoSeasonInstance.SeasonSix, 6, 3, baseClassicPort, "Shared Host Classic Client ConnectServer (s6)");
        }

        if (hostSettings?.SeasonNineEnabled == true)
        {
            TryAdd(HnmoSeasonInstance.SeasonNine, 6, 3, baseClassicPort + HnmoSeasonInstance.SeasonNinePortOffset, "Shared Host Classic Client ConnectServer (s9)");
            TryAdd(HnmoSeasonInstance.SeasonNine, 106, 3, baseWebPort + HnmoSeasonInstance.SeasonNinePortOffset, "Shared Host Web ConnectServer (s9)");
        }

        if (hostSettings?.ArenaEnabled == true && HnmoSeasonInstance.HasArenaDependencies(hostSettings))
        {
            TryAdd(HnmoSeasonInstance.Arena, 6, 3, baseClassicPort + HnmoSeasonInstance.ArenaPortOffset, "Shared Host Classic Client ConnectServer (arena)");
            TryAdd(HnmoSeasonInstance.Arena, 106, 3, baseWebPort + HnmoSeasonInstance.ArenaPortOffset, "Shared Host Web ConnectServer (arena)");
        }

        if (hostSettings?.ClassicEnabled == true)
        {
            TryAdd(HnmoSeasonInstance.Classic, 0, 97, baseClassicPort + HnmoSeasonInstance.ClassicPortOffset, "Shared Host Classic 0.97d Client ConnectServer (classic)");
            TryAdd(HnmoSeasonInstance.Classic, 106, 3, baseWebPort + HnmoSeasonInstance.ClassicPortOffset, "Shared Host Web ConnectServer (classic)");
        }

        return result;
    }

    /// <summary>
    /// Resolves the <see cref="IRemoteConnectServerRegistry"/> listener(s) matching the originating
    /// <paramref name="realm"/> and <paramref name="clientKey"/> so each client version sees its own server list.
    /// </summary>
    /// <param name="realm">Optional originating realm key.</param>
    /// <param name="clientKey">Optional normalized client definition key.</param>
    /// <returns>Matching registries (empty when no compatible listener exists).</returns>
    internal IReadOnlyList<IRemoteConnectServerRegistry> ResolveRegistries(string? realm, string? clientKey)
    {
        var normRealm = ConnectServerClientKeys.Normalize(realm);
        var normClientKey = ConnectServerClientKeys.Normalize(clientKey);

        List<ConnectServerRoute> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._routes.Values.ToList();
        }

        if (snapshot.Count == 0)
        {
            return [];
        }

        static IReadOnlyList<IRemoteConnectServerRegistry> ToRegistries(IEnumerable<ConnectServerRoute> routes)
            => routes.Select(r => r.Server).OfType<IRemoteConnectServerRegistry>().ToList();

        if (normRealm.Length > 0 && normClientKey.Length > 0)
        {
            var exact = snapshot.Where(r => r.Realm == normRealm && r.ClientKey == normClientKey).ToList();
            if (exact.Count > 0)
            {
                return ToRegistries(exact);
            }
        }

        if (normClientKey.Length > 0)
        {
            var untaggedByClient = snapshot.Where(r => r.Realm.Length == 0 && r.ClientKey == normClientKey).ToList();
            if (untaggedByClient.Count > 0)
            {
                return ToRegistries(untaggedByClient);
            }
        }

        if (normRealm.Length > 0 && normClientKey.Length == 0)
        {
            var byRealm = snapshot.Where(r => r.Realm == normRealm).ToList();
            if (byRealm.Count > 0)
            {
                return ToRegistries(byRealm);
            }
        }

        if (normRealm.Length == 0 && normClientKey.Length == 0)
        {
            var untagged = snapshot.Where(r => r.Realm.Length == 0).ToList();
            return ToRegistries(untagged.Count > 0 ? untagged : snapshot.Take(1));
        }

        if (snapshot.Count == 1 && snapshot[0].Realm.Length == 0)
        {
            return ToRegistries(snapshot);
        }

        return [];
    }

    /// <summary>
    /// Opens the listener of a season which was switched on after the Shared Host started, when its realm registers its
    /// first game server. Seasons the host settings have off, and unknown clients, get none.
    /// </summary>
    /// <param name="realm">The registering realm.</param>
    /// <param name="clientKey">The game client of the registering server.</param>
    /// <param name="hostSettings">The current host settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when a listener for the realm and client exists now.</returns>
    internal async Task<bool> EnsureSharedHostListenerAsync(string? realm, string? clientKey, HostSettings? hostSettings, CancellationToken cancellationToken = default)
    {
        var normalizedRealm = ConnectServerClientKeys.Normalize(realm);
        var normalizedClientKey = ConnectServerClientKeys.Normalize(clientKey);
        if (normalizedRealm.Length == 0 || normalizedClientKey.Length == 0 || hostSettings is null || !HnmoSeasonInstance.IsEnabled(hostSettings, normalizedRealm))
        {
            return false;
        }

        await this._missingListenerGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ConnectServerDefinition> existing;
            ClosedListener? reopened = null;
            lock (this._syncRoot)
            {
                if (this._routes.Values.Any(r => r.Realm == normalizedRealm && r.ClientKey == normalizedClientKey))
                {
                    return true;
                }

                existing = this._routes.Values.Select(r => r.Definition).OfType<ConnectServerDefinition>()
                    .Concat(this._closedListeners.Values.Select(c => c.Definition))
                    .ToList();
                if (this._closedListeners.TryGetValue((normalizedRealm, normalizedClientKey), out var closed))
                {
                    reopened = closed;
                }
            }

            var definition = reopened?.Definition
                ?? BuildSharedHostDefinitions(hostSettings, existing)
                    .FirstOrDefault(d => d.Realm == normalizedRealm && ConnectServerClientKeys.For(d.Definition.Client) == normalizedClientKey)
                    .Definition;
            if (definition is null)
            {
                return false;
            }

            var connectServer = this.InitializeConnectServer(definition, normalizedRealm, isSynthesizedPort: reopened?.IsSynthesizedPort ?? true);
            await connectServer.StartAsync(cancellationToken).ConfigureAwait(false);
            lock (this._syncRoot)
            {
                this._closedListeners.Remove((normalizedRealm, normalizedClientKey));
            }

            this._logger.LogInformation("Opened the connect server listener of {Realm} ({ClientKey}) on port {Port}: the season was switched on.", normalizedRealm, normalizedClientKey, definition.ClientListenerPort);
            return true;
        }
        finally
        {
            this._missingListenerGate.Release();
        }
    }

    /// <summary>
    /// Whether the Shared Host keeps a listener open: those of the seasons which are switched on, and always Season
    /// 6.3's web listener, the Shared Host's own fixed port.
    /// </summary>
    /// <param name="hostSettings">The current host settings; <see langword="null"/> when they can't be read, which closes nothing.</param>
    /// <param name="realm">The listener's realm.</param>
    /// <param name="clientKey">The listener's game client.</param>
    /// <returns><see langword="true"/> when the listener stays open.</returns>
    internal static bool IsSharedHostListenerWanted(HostSettings? hostSettings, string? realm, string? clientKey)
    {
        var normalizedRealm = ConnectServerClientKeys.Normalize(realm);
        return hostSettings is null
            || normalizedRealm.Length == 0
            || (normalizedRealm == HnmoSeasonInstance.SeasonSix && ConnectServerClientKeys.Normalize(clientKey) == SharedHostWebClientKey)
            || HnmoSeasonInstance.IsEnabled(hostSettings, normalizedRealm);
    }

    /// <summary>
    /// Closes the listeners of seasons which were switched off, so that a client gets no connection instead of an empty
    /// server list. A listener with a registered game server stays until that server is gone (it stopped, or its lease ran out).
    /// </summary>
    /// <param name="hostSettings">The current host settings; <see langword="null"/> closes nothing.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of closed listeners.</returns>
    internal async Task<int> CloseSwitchedOffListenersAsync(HostSettings? hostSettings, CancellationToken cancellationToken = default)
    {
        if (hostSettings is null)
        {
            return 0;
        }

        await this._missingListenerGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ConnectServerRoute> unwanted;
            lock (this._syncRoot)
            {
                unwanted = this._routes.Values
                    .Where(r => !IsSharedHostListenerWanted(hostSettings, r.Realm, r.ClientKey)
                        && r.Server is not HNMO.ConnectServer.ConnectServer { HasRegisteredGameServers: true })
                    .ToList();
            }

            foreach (var route in unwanted)
            {
                await route.Server.StopAsync(cancellationToken).ConfigureAwait(false);
                this.Detach(route.Server);
                if (route.Definition is { } definition)
                {
                    lock (this._syncRoot)
                    {
                        this._closedListeners[(route.Realm, route.ClientKey)] = new ClosedListener(definition, route.IsSynthesizedPort);
                    }
                }

                this._logger.LogInformation("Closed the connect server listener of {Realm} ({ClientKey}): the season is switched off.", route.Realm, route.ClientKey);
            }

            return unwanted.Count;
        }
        finally
        {
            this._missingListenerGate.Release();
        }
    }

    /// <summary>
    /// Registers an already-created ConnectServer instance with explicit route metadata (for unit tests).
    /// </summary>
    /// <param name="connectServer">The ConnectServer instance.</param>
    /// <param name="realm">Optional realm key.</param>
    /// <param name="clientKey">Optional client definition key.</param>
    internal void RegisterRouteForTest(IConnectServer connectServer, string? realm, string? clientKey)
    {
        lock (this._syncRoot)
        {
            this._connectServers.Add(connectServer);
            this._routes[connectServer] = new ConnectServerRoute(
                ConnectServerClientKeys.Normalize(realm),
                ConnectServerClientKeys.Normalize(clientKey),
                connectServer);
        }
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        if (HNMO.GameLogic.HostBlockCoordinator.Shared.IsStartRefused)
        {
            this._logger.LogWarning("Hub host block is active; keeping connect servers closed.");
            return;
        }

        LicensedPlayerLimit.MaximumChanged -= this.OnLicensedMaximumChanged;
        LicensedPlayerLimit.MaximumChanged += this.OnLicensedMaximumChanged;
        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        var definitions = (await persistenceContext.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false)).ToList();
        var isSharedHost = Program.HostMode == HnmoHostMode.Shared;
        var existingSet = new HashSet<ConnectServerDefinition>(definitions);
        var taggedDefinitions = definitions
            .Select(def => (Realm: isSharedHost ? (string?)HnmoSeasonInstance.SeasonSix : null, Definition: def))
            .ToList();
        var hostSettings = isSharedHost ? LoadHostSettings() : null;
        if (isSharedHost)
        {
            taggedDefinitions.AddRange(BuildSharedHostDefinitions(hostSettings, definitions).Select(d => ((string?)d.Realm, d.Definition)));
        }

        foreach (var (realm, connectServerDefinition) in taggedDefinitions)
        {
            var isSynthesizedPort = isSharedHost && !existingSet.Contains(connectServerDefinition);
            var clientKey = ConnectServerClientKeys.For(connectServerDefinition.Client);
            if (isSharedHost && !IsSharedHostListenerWanted(hostSettings, realm, clientKey))
            {
                lock (this._syncRoot)
                {
                    this._closedListeners[(ConnectServerClientKeys.Normalize(realm), clientKey)] = new ClosedListener(connectServerDefinition, isSynthesizedPort);
                }

                continue;
            }

            this.InitializeConnectServer(connectServerDefinition, realm, isSynthesizedPort);
        }

        this.StartReaperLoop();
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        LicensedPlayerLimit.MaximumChanged -= this.OnLicensedMaximumChanged;
        await this.StopReaperLoopAsync().ConfigureAwait(false);
        List<IConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.ToList();
        }

        foreach (var connectServer in snapshot)
        {
            await connectServer.StopAsync(cancellationToken).ConfigureAwait(false);
            lock (this._syncRoot)
            {
                this._servers.Remove(connectServer);
                foreach (var observer in this._observers.Values)
                {
                    observer.RemoveObserver(connectServer);
                }
            }
        }

        lock (this._syncRoot)
        {
            this._connectServers.Clear();
            this._routes.Clear();
            this._closedListeners.Clear();
        }
    }

    internal static int ResolveEffectivePortOffset(HostSettings? hostSettings = null)
    {
        if (Program.RuntimePortsShiftedInMemory)
        {
            return 0;
        }

        var offset = DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
        if (offset == 0)
        {
            var settings = hostSettings ?? LoadHostSettings();
            if (settings?.PortOffset > 0)
            {
                offset = settings.PortOffset;
            }
        }

        return offset;
    }

    private static HostSettings? LoadHostSettings() => HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));

    private void Detach(IConnectServer connectServer)
    {
        lock (this._syncRoot)
        {
            this._connectServers.Remove(connectServer);
            this._routes.Remove(connectServer);
            this._servers.Remove(connectServer);
            foreach (var observer in this._observers.Values)
            {
                observer.RemoveObserver(connectServer);
            }
        }
    }

    private IConnectServer InitializeConnectServer(ConnectServerDefinition connectServerDefinition, string? realm = null, bool isSynthesizedPort = false)
    {
        var hostSettings = LoadHostSettings();
        if (!isSynthesizedPort)
        {
            var runtimePortOffset = ResolveEffectivePortOffset(hostSettings);
            connectServerDefinition.ClientListenerPort = ResolveClientListenerPort(
                connectServerDefinition.ClientListenerPort,
                hostSettings?.ConnectServerPort,
                HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Current),
                runtimePortOffset);
        }

        var idleSeconds = hostSettings is { ConnectionIdleTimeoutSeconds: >= 5 }
            ? hostSettings.ConnectionIdleTimeoutSeconds
            : 120;
        if (connectServerDefinition.Timeout == TimeSpan.Zero || connectServerDefinition.Timeout > TimeSpan.FromSeconds(idleSeconds))
        {
            connectServerDefinition.Timeout = TimeSpan.FromSeconds(idleSeconds);
        }

        var connectServer = this._connectServerFactory.CreateConnectServer(connectServerDefinition);
        if (connectServer is HNMO.ConnectServer.ConnectServer concreteConnectServer)
        {
            concreteConnectServer.EffectiveMaximumConnectionsProvider = () => LicensedPlayerLimit.Maximum;
            concreteConnectServer.Realm = string.IsNullOrWhiteSpace(realm) ? null : realm.Trim().ToLowerInvariant();
        }

        var normalizedRealm = ConnectServerClientKeys.Normalize(realm);
        var clientKey = ConnectServerClientKeys.For(connectServerDefinition.Client);
        lock (this._syncRoot)
        {
            this._servers.Add(connectServer);
            this._connectServers.Add(connectServer);
            this._routes[connectServer] = new ConnectServerRoute(normalizedRealm, clientKey, connectServer, connectServerDefinition, isSynthesizedPort);
            var client = connectServerDefinition.Client!;
            if (!this._observers.TryGetValue(client, out var observer))
            {
                // we're now always creating a multicast observer, because we want to support
                // creation of connect servers during runtime.
                observer = new MulticastConnectionServerStateObserver();
                this._observers[client] = observer;
            }

            observer.AddObserver(connectServer);
        }

        return connectServer;
    }

    private sealed record ConnectServerRoute(string Realm, string ClientKey, IConnectServer Server, ConnectServerDefinition? Definition = null, bool IsSynthesizedPort = false);

    private sealed record ClosedListener(ConnectServerDefinition Definition, bool IsSynthesizedPort);

    private void StartReaperLoop()
    {
        lock (this._syncRoot)
        {
            if (this._disposed != 0 || this._reaperTask is { IsCompleted: false })
            {
                return;
            }

            this._reaperCts?.Dispose();
            var cts = new CancellationTokenSource();
            this._reaperCts = cts;
            this._reaperTask = this.RunReaperLoopAsync(cts.Token);
        }
    }

    private async Task StopReaperLoopAsync()
    {
        CancellationTokenSource? cts;
        Task? loopTask;
        lock (this._syncRoot)
        {
            cts = this._reaperCts;
            loopTask = this._reaperTask;
            this._reaperCts = null;
            this._reaperTask = null;
        }

        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (loopTask is not null)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        cts?.Dispose();
    }

    private async Task RunReaperLoopAsync(CancellationToken cancellationToken)
    {
        var interval = this.ReaperInterval > TimeSpan.Zero ? this.ReaperInterval : DefaultReaperInterval;
        using var timer = new PeriodicTimer(interval);
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                this.ExpireStaleGameServersOnce();
                if (Program.HostMode == HnmoHostMode.Shared)
                {
                    await this.CloseSwitchedOffListenersAsync(LoadHostSettings(), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error while expiring stale remote game server registrations from ConnectServer.");
            }
        }
    }

    private void OnLicensedMaximumChanged(int maxPlayers)
    {
        List<HNMO.ConnectServer.ConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.OfType<HNMO.ConnectServer.ConnectServer>().ToList();
        }

        foreach (var connectServer in snapshot)
        {
            connectServer.RefreshServerLoads();
        }
    }
}