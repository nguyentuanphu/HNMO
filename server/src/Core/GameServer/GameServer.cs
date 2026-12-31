// <copyright file="GameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Analyzer.Archive;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>A server: its game, and the listeners through which players come in.</summary>
/// <remarks>
/// Missing: the live administration, the accounts of the website, and the observation of the network; they come with their own parts.
/// The archive of the network then becomes a parameter between the one for changes of the configuration and the one for maps of other servers.
/// </remarks>
public sealed partial class GameServer : IGameServer, IGameServerContextProvider, IConnectionSource, IOfflineSessionHost, IDisposable, IAsyncDisposable
{
    private const int MaximumItemsInWarning = 10;

    private readonly GameServerDefinition _definition;
    private readonly GameServerContext _context;
    private readonly ILogger<GameServer> _logger;
    private readonly NetworkObservationHandler _observation;
    private readonly List<IGameServerListener> _listeners = [];
    private readonly ConcurrentQueue<string> _failedDisconnectSaves = new();
    private readonly ConcurrentBag<Task> _pendingDisconnectTasks = [];
    private readonly SemaphoreSlim _turn = new(1, 1);
    private volatile ServerState _state;
    private int _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="GameServer"/> class.</summary>
    /// <param name="definition">The stored settings of the server.</param>
    /// <param name="guildServer">Knows the guilds.</param>
    /// <param name="eventPublisher">Tells the other servers about events.</param>
    /// <param name="loginServer">Knows who is connected.</param>
    /// <param name="persistenceContextProvider">The access to the stored data.</param>
    /// <param name="friendServer">Knows the friends.</param>
    /// <param name="loggerFactory">The factory of the loggers.</param>
    /// <param name="plugInManager">The plug-ins.</param>
    /// <param name="changeMediator">What tells about changes of the configuration.</param>
    /// <param name="mapHostLocator">Finds maps on other servers.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    /// <param name="packetArchive">Keeps the packets of the players, if it is there.</param>
    /// <param name="restrictions">What players may not do; <c>null</c> for the usual rules, without any test accounts.</param>
    /// <param name="loginRules">The login lockout rules; <c>null</c> for the default instance.</param>
    /// <param name="accountBlocks">The account/character/address/device block list; <c>null</c> for the default instance.</param>
    public GameServer(
        GameServerDefinition definition,
        IGuildServer guildServer,
        IEventPublisher eventPublisher,
        ILoginServer loginServer,
        IPersistenceContextProvider persistenceContextProvider,
        IFriendServer friendServer,
        ILoggerFactory loggerFactory,
        PlugInManager plugInManager,
        IConfigurationChangeMediator? changeMediator = null,
        IMapHostLocator? mapHostLocator = null,
        RealmKind realm = RealmKind.SeasonSix,
        IClock? clock = null,
        IPacketArchive? packetArchive = null,
        IPlayerRestrictions? restrictions = null,
        ILoginRules? loginRules = null,
        IAccountBlocks? accountBlocks = null)
    {
        this._definition = definition;
        this._logger = loggerFactory.CreateLogger<GameServer>();
        this._context = new(definition, guildServer, eventPublisher, loginServer, friendServer, persistenceContextProvider, null, loggerFactory, plugInManager, changeMediator, mapHostLocator, realm, clock, restrictions, loginRules, accountBlocks);
        this._administration = new(this._context);
        this._observation = new(definition.ServerID, packetArchive, this._logger);
        this._context.LoggedInPlayerCountChanged += (_, _) => this.PropertyChanged?.Invoke(this, new(nameof(this.CurrentConnections)));
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the number of the server.</summary>
    public byte Id => this._definition.ServerID;

    /// <inheritdoc />
    int IManageableServer.Id => this.Id;

    /// <inheritdoc />
    public Guid ConfigurationId => this._definition.GetId();

    /// <inheritdoc />
    public string Description => this._definition.Description;

    /// <inheritdoc />
    public ServerType Type => ServerType.GameServer;

    /// <inheritdoc />
    public IGameServerContext Context => this._context;

    /// <inheritdoc />
    public int MaximumConnections => this._context.ServerConfiguration.MaximumPlayers;

    /// <inheritdoc />
    public int CurrentConnections => this._context.LoadIndicatorPlayerCount;

    /// <summary>Gets the character/account names of players whose last save failed during the most recent shutdown.</summary>
    public IReadOnlyList<string> FailedShutdownSaves { get; private set; } = [];

    /// <inheritdoc />
    public ServerState ServerState
    {
        get => this._state;
        private set
        {
            if (this._state != value)
            {
                this._state = value;
                this._logger.LogInformation("Server {Id} is now {State}.", this.Id, value);
                this.PropertyChanged?.Invoke(this, new(nameof(this.ServerState)));
            }
        }
    }

    /// <summary>Adds a listener. It's started and stopped together with the server.</summary>
    /// <param name="listener">The listener.</param>
    public void AddListener(IGameServerListener listener)
    {
        listener.PlayerConnected += this.OnPlayerConnectedAsync;
        this._listeners.Add(listener);
    }

    /// <summary>Gets what the server list shows of this server.</summary>
    /// <returns>The number, the name and the players.</returns>
    public ServerInfo CreateServerInfo() => new(this.Id, this.Description, this.CurrentConnections, this.MaximumConnections);

    /// <inheritdoc />
    public ValueTask<bool> StopOfflineSessionAsync(string loginName) => this._context.OfflinePlayerManager.StopForLoginOnOtherServerAsync(loginName);

    /// <inheritdoc />
    public IEnumerable<ICapturedConnectionInfo> GetConnections() => this._observation.GetConnections();

    /// <inheritdoc />
    public bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink) => this._observation.AttachCaptureSink(connectionId, sink);

    /// <inheritdoc />
    public void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink) => this._observation.DetachCaptureSink(connectionId, sink);

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StartAsync(CancellationToken cancellationToken) => this.StartAsync().AsTask();

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StopAsync(CancellationToken cancellationToken) => this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    /// <remarks>Without prices or without the default profile of the items, wrong values would be stored. So the server doesn't start then.</remarks>
    public async ValueTask StartAsync()
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState != ServerState.Stopped || !this.IsConfigurationUsable())
            {
                return;
            }

            this.ServerState = ServerState.Starting;
            try
            {
                this._observation.EndInterruptedSessions();
                if (HNMO.GameLogic.PlugIns.ItemMarket.MarketPlugIn.Find(this._context) is { } market)
                {
                    await market.RunMaintenanceAsync(this._context, this._context.Clock.UtcNow, this._logger).ConfigureAwait(false);
                }

                HNMO.GameLogic.PlugIns.JewelBank.JewelBankPlugIn.Find(this._context)?.RetryPendingFreezes(this._logger);
                foreach (var listener in this._listeners)
                {
                    await listener.StartAsync().ConfigureAwait(false);
                }

                _ = await GuildWarPendingVictoryStore.FlushPendingAsync(this._context.GuildServer, this._logger).ConfigureAwait(false);
                this._context.ResumePeriodicTasks();
                this.ServerState = ServerState.Started;
            }
#pragma warning disable CA1031 // Another server of the process must be able to start.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                this._logger.LogError(exception, "Server {Id} couldn't start.", this.Id);
                this.StopListeners();
                this.ServerState = ServerState.Stopped;
            }
        }
        finally
        {
            this._turn.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Nothing may happen in the game any more while the players are saved, so the order matters: nobody new, no periodic tasks, the own
    /// players, and then the players of other servers who are on a map of this one.
    /// </remarks>
    public async ValueTask ShutdownAsync() => _ = await this.ShutdownWithReportAsync().ConfigureAwait(false);

    /// <summary>Shuts down the server and returns the names of any players whose final save failed.</summary>
    /// <returns>The names of players whose final disconnect save failed.</returns>
    public async ValueTask<IReadOnlyList<string>> ShutdownWithReportAsync()
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState == ServerState.Stopped)
            {
                return this.FailedShutdownSaves;
            }

            this.ServerState = ServerState.Stopping;
            this.StopListeners();
            this._context.StopPeriodicTasks();
            var players = await this._context.GetPlayersAsync().ConfigureAwait(false);
            var snapshot = players
                .Select(p => (Player: p, Name: FormatPlayerName(p)))
                .ToList();
            var threwDuringDisconnect = new ConcurrentDictionary<Player, byte>();
            await Task.WhenAll(snapshot.Select(async x =>
            {
                try
                {
                    await x.Player.DisconnectAsync().ConfigureAwait(false);
                }
#pragma warning disable CA1031 // One failing disconnect must not stop saving the remaining players.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    threwDuringDisconnect.TryAdd(x.Player, 0);
                    this._logger.LogError(exception, "Disconnecting player {PlayerName} threw during shutdown.", x.Name);
                }

                await this.RunLoggedAsync(() => new ValueTask(x.Player.PendingConflictDisconnectTask)).ConfigureAwait(false);
            })).ConfigureAwait(false);

            var trackedTasks = this._pendingDisconnectTasks.ToArray();
            if (trackedTasks.Length > 0)
            {
                await Task.WhenAll(trackedTasks.Select(t => this.RunLoggedAsync(() => new ValueTask(t)))).ConfigureAwait(false);
            }

            var failedSet = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in snapshot)
            {
                if ((entry.Player.LastSaveFailed
                    || entry.Player.DisconnectedWithoutSave
                    || threwDuringDisconnect.ContainsKey(entry.Player))
                    && seen.Add(entry.Name))
                {
                    failedSet.Add(entry.Name);
                }
            }

            while (this._failedDisconnectSaves.TryDequeue(out var earlierName))
            {
                if (seen.Add(earlierName))
                {
                    failedSet.Add(earlierName);
                }
            }

            this.FailedShutdownSaves = failedSet;
            SharedCoinRecoveryStatus.RecordShutdownFailures(this.Description, failedSet);
            if (failedSet.Count > 0)
            {
                var namesText = string.Join(", ", failedSet);
                this._logger.LogError(
                    "Server shutdown completed with {FailedCount} player save failure(s): {PlayerNames}",
                    failedSet.Count,
                    namesText);
                await Console.Error.WriteLineAsync(
                    $"[SHUTDOWN ERROR / LỖI TẮT MÁY CHỦ] Server {this.Description}: {failedSet.Count} player save failure(s) / {failedSet.Count} lỗi lưu dữ liệu người chơi: {namesText}")
                    .ConfigureAwait(false);
            }

            await this.MoveGuestsAwayAsync().ConfigureAwait(false);
            await this._observation.CompleteAsync().ConfigureAwait(false);
            this.ServerState = ServerState.Stopped;
            return failedSet;
        }
        finally
        {
            this._turn.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>The game itself ends in the background.</remarks>
    public void Dispose() => _ = this.RunLoggedAsync(this.DisposeAsync);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._isDisposed, 1) != 0)
        {
            return;
        }

        await this.ShutdownAsync().ConfigureAwait(false);
        foreach (var listener in this._listeners)
        {
            listener.PlayerConnected -= this.OnPlayerConnectedAsync;
            (listener as IDisposable)?.Dispose();
        }

        await this._context.DisposeAsync().ConfigureAwait(false);
    }

    private static string FormatPlayerName(Player player)
        => !string.IsNullOrWhiteSpace(player.Name) ? player.Name : player.Account?.LoginName ?? "(unknown)";

    private bool IsConfigurationUsable()
    {
        var configuration = this._context.Configuration;
        if (configuration.ItemPriceDefinitions.Count == 0)
        {
            this._logger.LogError("Server {Id} doesn't start: the configuration has no prices of items.", this.Id);
            return false;
        }

        if (!ResolvedItemStatProfile.HasDefaultProfile(configuration))
        {
            this._logger.LogError("Server {Id} doesn't start: the configuration has no default profile for the values of items.", this.Id);
            return false;
        }

        var items = ResolvedItemStatProfile.GetWearableItemsWithoutProfile(configuration);
        if (items.Count > 0)
        {
            this._logger.LogWarning(
                "{Count} items which can be worn have no own profile, for example: {Items}",
                items.Count,
                string.Join(", ", items.Take(MaximumItemsInWarning).Select(x => $"{x.Name} ({x.Group}/{x.Number})")));
        }

        return true;
    }

    private void StopListeners()
    {
        foreach (var listener in this._listeners)
        {
            try
            {
                listener.Stop();
            }
#pragma warning disable CA1031 // The others must stop anyway.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                this._logger.LogError(exception, "A listener of server {Id} couldn't stop.", this.Id);
            }
        }
    }

    private Task MoveGuestsAwayAsync()
        => Task.WhenAll(this._context.Maps
            .SelectMany(x => x.GetObjects())
            .OfType<Player>()
            .Where(x => x.GameContext != this._context)
            .Select(x => this.RunLoggedAsync(async () =>
            {
                if (!await x.WarpToSafezoneAsync().ConfigureAwait(false))
                {
                    this._logger.LogWarning("Player {Player} of another server stays on a map of server {Id}, which stops.", x.Name, this.Id);
                }
            })));

    private async ValueTask OnPlayerConnectedAsync(PlayerConnectedEventArgs args)
    {
        var player = args.ConntectedPlayer;
        player.PlayerDisconnected += this.OnPlayerDisconnectedAsync;
        if (player is RemotePlayer remote)
        {
            this._observation.Watch(remote);
        }

        if (this.ServerState is not (ServerState.Started or ServerState.Starting) || !this._context.TryAddPlayer(player))
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<IShowLoginWindowPlugIn>(x => x.ShowLoginWindowAsync()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
    }

    private ValueTask OnPlayerDisconnectedAsync(Player player)
    {
        player.PlayerDisconnected -= this.OnPlayerDisconnectedAsync;
        if (player.DisconnectedWithoutSave || player.LastSaveFailed)
        {
            this._failedDisconnectSaves.Enqueue(FormatPlayerName(player));
        }

        if (player.PendingConflictDisconnectTask is { IsCompleted: false } pending)
        {
            this._pendingDisconnectTasks.Add(pending);
        }

        // The player waits for this call, so its end can't be awaited here.
        _ = Task.Run(() => this.RunLoggedAsync(player.DisposeAsync));
        return default;
    }

    private async Task RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // It must not stop what happens to the others.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "Something failed on server {Id}.", this.Id);
        }
    }
}
