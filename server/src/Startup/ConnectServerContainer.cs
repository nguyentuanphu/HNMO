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
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// A container which keeps all <see cref="Interfaces.IConnectServer"/>s in one <see cref="IHostedService"/>.
/// </summary>
public class ConnectServerContainer : ServerContainerBase, IEnumerable<IConnectServer>, IConnectServerInstanceManager
{
    private const int DefaultWebConnectServerPort = 44406;

    private readonly IList<IManageableServer> _servers;
    private readonly IPersistenceContextProvider _persistenceContextProvider;
    private readonly ConnectServerFactory _connectServerFactory;
    private readonly IList<IConnectServer> _connectServers = new List<IConnectServer>();
    private readonly Dictionary<GameClientDefinition, MulticastConnectionServerStateObserver> _observers = new();
    private readonly ILogger<ConnectServerContainer> _logger;
    private readonly Lock _syncRoot = new();
    private CancellationTokenSource? _reaperCts;
    private Task? _reaperTask;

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

        var newConnectServer = this.InitializeConnectServer(definition ?? throw new InvalidOperationException($"ConnectServerDefinition with id {connectServerDefinitionId} was not found."));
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
        lock (this._syncRoot)
        {
            this._connectServers.Remove(connectServer);
            this._servers.Remove(connectServer);
            foreach (var observer in this._observers.Values)
            {
                observer.RemoveObserver(connectServer);
            }
        }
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
    /// <returns>The port to listen on.</returns>
    internal static int ResolveClientListenerPort(int storedPort, int? hostConnectServerPort, int seasonOffset)
    {
        if (hostConnectServerPort is > 0 and not DefaultWebConnectServerPort
            && storedPort == DefaultWebConnectServerPort + seasonOffset)
        {
            return hostConnectServerPort.Value + seasonOffset;
        }

        return storedPort;
    }

    /// <summary>
    /// Expires stale remote game server registrations across the given ConnectServer instances.
    /// </summary>
    /// <param name="connectServers">ConnectServer instances to sweep.</param>
    /// <param name="ttl">Maximum silence duration before expiry.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Total stale registrations removed.</returns>
    internal static int ReapStaleGameServers(IEnumerable<IConnectServer> connectServers, TimeSpan ttl, DateTime nowUtc)
    {
        var totalRemoved = 0;
        foreach (var server in connectServers)
        {
            if (server is HNMO.ConnectServer.ConnectServer concrete)
            {
                totalRemoved += concrete.ExpireStaleGameServers(ttl, nowUtc);
            }
        }

        return totalRemoved;
    }

    /// <summary>Gets or sets a test override for whether ConnectServer listeners may open for the current node role.</summary>
    internal Func<bool>? CanStartListenersOverride { get; set; }

    /// <inheritdoc />
    protected override async Task StartListenersAsync(CancellationToken cancellationToken)
    {
        if (!this.IsConnectServerStartAllowed())
        {
            this._logger.LogInformation("Node role does not allow starting ConnectServer listeners (standby/draining); keeping ConnectServer closed.");
            return;
        }

        List<IConnectServer> snapshot;
        lock (this._syncRoot)
        {
            snapshot = this._connectServers.ToList();
        }

        await Task.WhenAll(snapshot.Select(server => server.StartAsync(cancellationToken))).ConfigureAwait(false);
        this.StartStaleRegistrationReaper();
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        LicensedPlayerLimit.MaximumChanged -= this.OnLicensedMaximumChanged;
        LicensedPlayerLimit.MaximumChanged += this.OnLicensedMaximumChanged;
        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        var definitions = (await persistenceContext.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false)).ToList();
        if (definitions.Count == 0 && Program.HostMode == HnmoHostMode.Shared)
        {
            // Synthesize a default ConnectServer in standalone Shared Host mode when no world DB definition is seeded.
            var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
            var defaultDef = new ConnectServerDefinition
            {
                ServerId = 0,
                Description = "Shared Host ConnectServer",
                ClientListenerPort = hostSettings is { ConnectServerPort: > 0 } ? hostSettings.ConnectServerPort : DefaultWebConnectServerPort,
                Client = new GameClientDefinition { Season = 6, Episode = 3 },
                Timeout = TimeSpan.FromSeconds(hostSettings is { ConnectionIdleTimeoutSeconds: >= 5 } ? hostSettings.ConnectionIdleTimeoutSeconds : 120),
            };
            definitions.Add(defaultDef);
        }

        foreach (var connectServerDefinition in definitions)
        {
            this.InitializeConnectServer(connectServerDefinition);
        }

        this.StartStaleRegistrationReaper();
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        LicensedPlayerLimit.MaximumChanged -= this.OnLicensedMaximumChanged;
        await this.StopStaleRegistrationReaperAsync().ConfigureAwait(false);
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
        }
    }

    private IConnectServer InitializeConnectServer(ConnectServerDefinition connectServerDefinition)
    {
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        connectServerDefinition.ClientListenerPort = ResolveClientListenerPort(
            connectServerDefinition.ClientListenerPort,
            hostSettings?.ConnectServerPort,
            HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Current));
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
        }

        this._servers.Add(connectServer);
        this._connectServers.Add(connectServer);
        var client = connectServerDefinition.Client!;
        if (!this._observers.TryGetValue(client, out var observer))
        {
            // we're now always creating a multicast observer, because we want to support
            // creation of connect servers during runtime.
            observer = new MulticastConnectionServerStateObserver();
            this._observers[client] = observer;
        }

        observer.AddObserver(connectServer);
        return connectServer;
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

    private bool IsConnectServerStartAllowed() =>
        this.CanStartListenersOverride?.Invoke() ?? Program.CanStartGameListenersForCurrentRole();

    private void StartStaleRegistrationReaper()
    {
        lock (this._syncRoot)
        {
            if (this._reaperTask is not null)
            {
                return;
            }

            var leaseTtl = HNMO.Web.AdminPanel.API.InternalConnectServerController.DefaultLeaseTtl;
            var interval = TimeSpan.FromSeconds(Math.Max(5, leaseTtl.TotalSeconds / 3));
            var cts = new CancellationTokenSource();
            this._reaperCts = cts;
            this._reaperTask = Task.Run(() => this.RunStaleRegistrationReaperAsync(interval, leaseTtl, cts.Token), CancellationToken.None);
        }
    }

    private async Task RunStaleRegistrationReaperAsync(TimeSpan interval, TimeSpan leaseTtl, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    List<IConnectServer> snapshot;
                    lock (this._syncRoot)
                    {
                        snapshot = this._connectServers.ToList();
                    }

                    var removed = ReapStaleGameServers(snapshot, leaseTtl, DateTime.UtcNow);
                    if (removed > 0)
                    {
                        this._logger.LogInformation("Expired {Count} stale game server registration(s) from ConnectServer.", removed);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this._logger.LogError(ex, "Error while expiring stale game server registrations from ConnectServer.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task StopStaleRegistrationReaperAsync()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (this._syncRoot)
        {
            cts = this._reaperCts;
            task = this._reaperTask;
            this._reaperCts = null;
            this._reaperTask = null;
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        finally
        {
            cts.Dispose();
        }
    }
}