// <copyright file="GameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Discord;
using HNMO.GameLogic.ItemFormulas;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Analyzer.Archive;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// The game server to which game clients can connect.
/// </summary>
public sealed partial class GameServer : IGameServer, IDisposable, IAsyncDisposable, IGameServerContextProvider, IConnectionSource
{
    private const string DefaultHostKickReasonEn = "You were disconnected by the host.";

    private const string DefaultHostKickReasonVi = "Bạn đã bị chủ server ngắt kết nối.";

    private readonly ILogger<GameServer> _logger;

    private readonly IGameServerContext _gameContext;

    private readonly ICollection<IGameServerListener> _listeners = new List<IGameServerListener>();

    private readonly NetworkObservationHandler? _observationHandler;

    private readonly LaterStart _laterStart = new();

    private ServerState _serverState;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameServer" /> class.
    /// </summary>
    /// <param name="gameServerDefinition">The game server definition.</param>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="eventPublisher">The message publisher.</param>
    /// <param name="loginServer">The login server.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="friendServer">The friend server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    /// <param name="changeMediator"> The change mediatior.</param>
    /// <param name="packetArchive">The archive for the traffic of observed accounts. It's only
    /// available when the network observation is configured.</param>
    /// <param name="mapHostLocator">The locator for the maps which are hosted by other game servers.
    /// It's only available when the maps can be shared between game servers.</param>
    public GameServer(
        GameServerDefinition gameServerDefinition,
        IGuildServer guildServer,
        IEventPublisher eventPublisher,
        ILoginServer loginServer,
        IPersistenceContextProvider persistenceContextProvider,
        IFriendServer friendServer,
        ILoggerFactory loggerFactory,
        PlugInManager plugInManager,
        IConfigurationChangeMediator changeMediator,
        IPacketArchive? packetArchive = null,
        IMapHostLocator? mapHostLocator = null)
    {
        this.Id = gameServerDefinition.ServerID;
        this.ConfigurationId = gameServerDefinition.GetId();
        this._logger = loggerFactory.CreateLogger<GameServer>();
        this._observationHandler = packetArchive is null
            ? null
            : new NetworkObservationHandler(packetArchive, this.Id, gameServerDefinition.Description, loggerFactory.CreateLogger<NetworkObservationHandler>());
        try
        {
            var gameConfiguration = gameServerDefinition.GameConfiguration ?? throw Error.NotInitializedProperty(gameServerDefinition, nameof(gameServerDefinition.GameConfiguration));
            var dropGenerator = new DefaultDropGenerator(gameConfiguration, Rand.GetRandomizer());
            var mapInitializer = new GameServerMapInitializer(gameServerDefinition, loggerFactory.CreateLogger<GameServerMapInitializer>(), dropGenerator, changeMediator);
            this._gameContext = new GameServerContext(gameServerDefinition, guildServer, eventPublisher, loginServer, friendServer, persistenceContextProvider, mapInitializer, loggerFactory, plugInManager, dropGenerator, changeMediator, mapHostLocator);
            HNMO.GameLogic.PlugIns.MapStudio.MapStudioTileSyncPlugIn.ConfigureDefaultServer(this._gameContext);
            SharedEventRoomLifecycle.EnsureRegistered(this._gameContext);
            dropGenerator.GameContext = this._gameContext;
            this._gameContext.GameMapCreated += (_, _) => this.OnPropertyChanged(nameof(this.Context));
            this._gameContext.GameMapRemoved += (_, _) => this.OnPropertyChanged(nameof(this.Context));
            this._gameContext.LoggedInPlayerCountChanged += (_, _) => this.OnPropertyChanged(nameof(this.CurrentConnections));
        }
        catch (Exception ex)
        {
            this._logger.LogCritical(ex, "Error during map initialization");
            throw;
        }
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets the identifier of the server.
    /// </summary>
    public byte Id { get; }

    /// <inheritdoc />
    public Guid ConfigurationId { get; }

    /// <inheritdoc/>
    public string Description => this._gameContext.Description;

    /// <summary>
    /// Gets the server context.
    /// </summary>
    public IGameServerContext Context => this._gameContext;

    /// <inheritdoc/>
    public ServerState ServerState
    {
        get => this._serverState;
        set
        {
            if (this._serverState != value)
            {
                this._serverState = value;
                this.OnPropertyChanged();
            }
        }
    }

    /// <inheritdoc />
    public bool WaitsForPort => this._laterStart.IsPlanned;

    /// <summary>Gets or sets after how long a start is tried again whose port was still taken.</summary>
    internal TimeSpan StartAgainDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public ServerType Type => ServerType.GameServer;

    /// <inheritdoc/>
    public int MaximumConnections => this.Context.ServerConfiguration.MaximumPlayers;

    /// <inheritdoc/>
    /// <remarks>
    /// Reflects the logged-in player connections reported to ConnectServer load indicators
    /// (<see cref="IGameContext.LoadIndicatorPlayerCount"/>), honoring <c>IncludeBotsInLoadIndicators</c>.
    /// </remarks>
    public int CurrentConnections => this.Context.LoadIndicatorPlayerCount;

    /// <inheritdoc/>
    int IManageableServer.Id => this.Id;

    /// <summary>
    /// Adds the listener.
    /// </summary>
    /// <param name="listener">The listener.</param>
    public void AddListener(IGameServerListener listener)
    {
        this._listeners.Add(listener);
        listener.PlayerConnected += this.OnPlayerConnectedAsync;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (this.ServerState == ServerState.Stopped)
        {
            await this.StartAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public ValueTask StartAsync() => this.StartCoreAsync(null);

    private async ValueTask StartCoreAsync(CancellationToken? planned)
    {
        using var logScope = this._logger.BeginScope(("GameServer", this.Id));
        if (this._gameContext.Configuration.ItemPriceDefinitions.Count == 0)
        {
            // Since the item prices are configured by item price definitions, a configuration without any is missing the
            // mandatory update which adds them. The server would sell special items, e.g. jewels, at the price of equipment.
            this._logger.LogError("The game server is not started, because the game configuration has no item price definitions. Apply the pending configuration updates on the update page of the admin panel, and start the server again after reloading the configuration.");
            this.ServerState = ServerState.Stopped;
            return;
        }

        if (!ResolvedItemStatProfile.HasDefaultProfile(this._gameContext.Configuration))
        {
            // The item formulas read the item stat profiles, so a configuration without the profile "default" is missing
            // the mandatory update which adds them. The item formulas would throw for every requirement and every
            // excellent or ancient item.
            this._logger.LogError("The game server is not started, because the game configuration has no item stat profile '{profileName}'. Apply the pending configuration updates on the update page of the admin panel, and start the server again after reloading the configuration.", ItemStatProfile.DefaultName);
            this.ServerState = ServerState.Stopped;
            return;
        }

        if (HNMO.GameLogic.PlugIns.ClassicRules.Active)
        {
            try
            {
                await HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.TryMigrateClassicAutoPlayAtStartAsync(
                    this._gameContext.Configuration,
                    persistRowAsync: async updatedRow =>
                    {
                        using var context = this._gameContext.PersistenceContextProvider.CreateNewConfigurationContext();
                        var dbConfig = (await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).FirstOrDefault();
                        var dbRow = dbConfig?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == updatedRow.TypeId);
                        if (dbRow is null)
                        {
                            return false;
                        }

                        dbRow.IsActive = updatedRow.IsActive;
                        dbRow.CustomConfiguration = updatedRow.CustomConfiguration;
                        return await context.SaveChangesAsync().ConfigureAwait(false);
                    }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Classic Auto Play one-time migration did not finish at start and will retry on next start.");
            }
        }

        if (ResolvedItemStatProfile.GetWearableItemsWithoutProfile(this._gameContext.Configuration) is { Count: > 0 } itemsWithoutProfile)
        {
            const int maximumListedItems = 10;
            var listedItems = string.Join(", ", itemsWithoutProfile.Take(maximumListedItems).Select(item => $"{item.Name} ({item.Group}, {item.Number})"));
            if (itemsWithoutProfile.Count > maximumListedItems)
            {
                listedItems += ", ...";
            }

            this._logger.LogWarning("{count} items which can be worn have no item stat profile, so they have the formulas of the profile '{profileName}' and not the ones of their kind: {items}. Give them the profile of their kind on the admin panel, e.g. 'armor', 'shield' or 'book'.", itemsWithoutProfile.Count, ItemStatProfile.DefaultName, listedItems);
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

        this.ServerState = ServerState.Starting;

        // Every listener has its own port (one per kind of client) and waits for it alone: the server runs as soon as one
        // is open, and a port which another program holds doesn't keep out the players of the others.
        var starts = this._listeners.Select(listener => (Listener: listener, Start: listener.StartAsync().AsTask())).ToList();
        try
        {
            var pending = starts.Select(s => s.Start).ToList();
            while (pending.Count > 0)
            {
                var first = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(first);
                if (first.IsCompletedSuccessfully)
                {
                    break;
                }
            }

            stopped.ThrowIfCancellationRequested();
            if (starts.Count > 0 && starts.All(s => s.Start.IsCompleted && !s.Start.IsCompletedSuccessfully))
            {
                await starts[0].Start.ConfigureAwait(false); // throws
            }

            (this._gameContext as GameContext)?.ResumePeriodicTasks();
            this.ServerState = ServerState.Started;
            foreach (var (listener, start) in starts.Where(s => !s.Start.IsCompletedSuccessfully))
            {
                _ = this.KeepOpeningAsync(listener, start, stopped);
            }
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            this._logger.LogInformation("The server was stopped while it waited for its port.");
            if (!this._laterStart.HasNewerStart(stopped))
            {
                this.StopListeners();
                if (this.ServerState == ServerState.Starting)
                {
                    this.ServerState = ServerState.Stopped;
                }
            }
        }
        catch (Exception e)
        {
            this._logger.LogError(e, $"Could not start the server listeners: {e.Message}");
            var taken = starts.Where(s => s.Start.Exception?.InnerException is { } error && LaterStart.IsPortTaken(error)).Select(s => s.Listener).ToList();
            foreach (var listener in this._listeners.Except(taken))
            {
                listener.Stop();
            }

            this.ServerState = ServerState.Stopped;
            if (taken.Count > 0)
            {
                // Their ports stay reported as closed until the next try, without a gap.
                this._logger.LogInformation("The server goes on trying to open its port. Another program uses it; players can't enter this server until it is free.");
                foreach (var listener in taken)
                {
                    (listener as DefaultTcpGameServerListener)?.ReportClosedPort();
                }

                this._laterStart.Schedule(this.StartAgainDelay, () => this.StartAgainAsync(stopped), stopped);
                this.OnPropertyChanged(nameof(this.WaitsForPort));
            }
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
        using var logScope = this._logger.BeginScope(("GameServer", this.Id));
        this.ServerState = ServerState.Stopping;
        this._logger.LogInformation("Server is shutting down. Stopping listener...");
        this._laterStart.Cancel();
        this.StopListeners();

        // Stop the periodic tasks (bot maintenance, invasions, castle siege, ...) BEFORE
        // disconnecting the players: otherwise a timer tick starting a maintenance pass races the
        // disconnect loop below on the same player instances (save vs. dispose), which surfaces as
        // Npgsql "Can't close, connection is in state Connecting" or ObjectDisposedException errors.
        this._gameContext.StopPeriodicTasks();
        await Task.Run(() => LiveViewPlugIn.Get(this._gameContext)?.SaveHistoryNow(this._gameContext)).ConfigureAwait(false);

        if (this._gameContext is GameContext gc && gc.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>() is { } botPlugIn)
        {
            await botPlugIn.StopForServerShutdownAsync(gc).ConfigureAwait(false);
        }

        this._logger.LogInformation("Saving all open sessions...");

        // Because disconnecting might directly change the internal player list, we first collect all players.
        var playerList = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
        await playerList.Select(player => player.DisconnectAsync().AsTask()).WhenAll().ConfigureAwait(false);

        await this.MoveGuestPlayersOffMapsAsync().ConfigureAwait(false);

        this.ServerState = ServerState.Stopped;
        this._logger.LogInformation("Server shutted down.");
    }

    /// <inheritdoc/>
    public async ValueTask GuildChatMessageAsync(uint guildId, string sender, string message)
    {
        string messageSend = message;

        if (!messageSend.StartsWith("@", StringComparison.InvariantCulture))
        {
            messageSend = "@" + message;
        }

        await this._gameContext.ForEachGuildPlayerAsync(guildId, player => player.InvokeViewPlugInAsync<IChatViewPlugIn>(p => p.ChatMessageAsync(messageSend, sender, ChatMessageType.Guild)).AsTask()).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message)
    {
        string messageSend = message;

        if (!messageSend.StartsWith("@@", StringComparison.InvariantCulture))
        {
            messageSend = "@@" + message;
        }

        await this._gameContext.ForEachAlliancePlayerAsync(guildId, player => player.InvokeViewPlugInAsync<IChatViewPlugIn>(p => p.ChatMessageAsync(messageSend, sender, ChatMessageType.Alliance)).AsTask()).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask WorldChatMessageAsync(string sender, string message)
    {
        await this._gameContext.ForEachPlayerAsync(player => ShowWorldChatMessageAsync(player, sender, message).AsTask()).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask LetterReceivedAsync(LetterHeader letter)
    {
        if (letter.ReceiverName is null)
        {
            throw new InvalidOperationException("Letter ReceiverName must be provided.");
        }

        if (this._gameContext.GetPlayerByCharacterName(letter.ReceiverName) is not { } player)
        {
            return;
        }

        if (player.SelectedCharacter?.Letters.Contains(letter) ?? true)
        {
            // We already know this letter, so we do nothing.
            // This usually never happens, but who knows...
            return;
        }

        // The letter we get here might not be of the right type to be attached
        // to the players context and letter collection.
        // So, we simply load it from the database.
        var loadedLetter = await player.PersistenceContext.GetByIdAsync<LetterHeader>(letter.Id).ConfigureAwait(false);
        if (loadedLetter is null)
        {
            // something went wrong here, this should never happen.
            this._logger.LogError("Couldn't find letter with id {0} on the database: {1}", letter.Id, letter);
            return;
        }

        var letterIndex = player.SelectedCharacter.Letters.IndexOf(loadedLetter);
        if (letterIndex < 0)
        {
            letterIndex = player.SelectedCharacter!.Letters.Count;
            player.SelectedCharacter.Letters.Add(loadedLetter);
        }

        await player.InvokeViewPlugInAsync<IAddToLetterListPlugIn>(p => p.AddToLetterListAsync(letter, (ushort)letterIndex, true)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> DisconnectPlayerAsync(string playerName)
    {
        var player = this._gameContext.GetPlayerByCharacterName(playerName)
            ?? this._gameContext.OfflinePlayerManager.OfflinePlayers.FirstOrDefault(
                p => string.Equals(p.SelectedCharacter?.Name, playerName, StringComparison.OrdinalIgnoreCase));
        if (player is null)
        {
            return false;
        }

        if (player is OfflinePlayer { AccountLoginName: { } offlineLogin }
            && this._gameContext.OfflinePlayerManager.IsActive(offlineLogin))
        {
            await this._gameContext.OfflinePlayerManager.StopAsync(offlineLogin).ConfigureAwait(false);
            return true;
        }

        await SendKickNoticeAsync(player, DefaultHostKickReasonEn, DefaultHostKickReasonVi, blockMinutes: 0).ConfigureAwait(false);
        await TryBestEffortNotifyAsync(player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.DisconnectedByGameMaster))).ConfigureAwait(false);
        await SendBackToServerSelectionAsync(player).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> DisconnectAccountAsync(string accountName) =>
        this.DisconnectAccountAsync(accountName, null, 0);

    /// <inheritdoc />
    public async ValueTask<bool> DisconnectAccountAsync(string accountName, string? reason, int blockMinutes = 0)
    {
        var (reasonEn, reasonVi) = FormatHostKickReason(reason);

        if (this._gameContext.OfflinePlayerManager.IsActive(accountName))
        {
            if (blockMinutes > 0 && BanManagerService.SharedDefault.FindActiveLoginBlock(accountName, null, null, DateTime.UtcNow) is null)
            {
                BanManagerService.SharedDefault.Issue(BanTargetKind.AccountBan, accountName, reasonEn, reasonVi, "Host", DateTime.UtcNow, DateTime.UtcNow.AddMinutes(blockMinutes));
            }

            await this._gameContext.OfflinePlayerManager.StopAsync(accountName).ConfigureAwait(false);
            return true;
        }

        var players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
        var player = players.FirstOrDefault(p => string.Equals(p.Account?.LoginName, accountName, StringComparison.OrdinalIgnoreCase));
        if (player != null)
        {
            if (blockMinutes > 0 && BanManagerService.SharedDefault.FindActiveLoginBlock(accountName, null, null, DateTime.UtcNow) is null)
            {
                BanManagerService.SharedDefault.Issue(BanTargetKind.AccountBan, accountName, reasonEn, reasonVi, "Host", DateTime.UtcNow, DateTime.UtcNow.AddMinutes(blockMinutes));
            }

            await SendKickNoticeAsync(player, reasonEn, reasonVi, blockMinutes).ConfigureAwait(false);
            await TryBestEffortNotifyAsync(player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.DisconnectedByAdmin))).ConfigureAwait(false);
            await SendBackToServerSelectionAsync(player).ConfigureAwait(false);
            await player.DisconnectAsync().ConfigureAwait(false);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public async ValueTask<bool> BanPlayerAsync(string playerName)
    {
        var player = this._gameContext.GetPlayerByCharacterName(playerName);
        if (player?.Account is not null)
        {
            if (!await SeasonSharedAccounts.TryChangeSharedAccountAsync(player, static account => account.State = AccountState.TemporarilyBanned).ConfigureAwait(false))
            {
                // The next login would undo it, so it isn't reported as done.
                return false;
            }

            player.Account.State = AccountState.TemporarilyBanned;
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TemporaryBanByGameMaster)).ConfigureAwait(false);
            await player.DisconnectAsync().ConfigureAwait(false);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public async ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus)
    {
        var player = this._gameContext.GetPlayerByCharacterName(characterName);
        if (player is null)
        {
            return;
        }

        player.GuildStatus = guildStatus;
        await player.ForEachWorldObserverAsync<IAssignPlayersToGuildPlugIn>(p => p.AssignPlayerToGuildAsync(player, true), true).ConfigureAwait(false);
        await this.Context.RegisterGuildMemberAsync(player).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName)
    {
        var players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
        var affectedPlayer = players.FirstOrDefault(p => string.Equals(p.Account?.LoginName, loginName, StringComparison.OrdinalIgnoreCase));

        if (affectedPlayer is not null)
        {
            await affectedPlayer.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LoginAttemptWarning)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public ValueTask SendGlobalMessageAsync(string message, MessageType messageType)
    {
        return this._gameContext.SendGlobalMessageAsync(message, messageType);
    }

    /// <inheritdoc/>
    public async ValueTask<int> SendHostUpdateNoticeAsync(int minutesLeft)
    {
        var told = 0;
        await this._gameContext.ForEachPlayerAsync(async player =>
        {
            try
            {
                if (minutesLeft > 0)
                {
                    await player.ShowLocalizedGoldenMessageAsync(nameof(PlayerMessage.HostUpdateRestartInMinutes), minutesLeft).ConfigureAwait(false);
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.HostUpdateRestartInMinutes), minutesLeft).ConfigureAwait(false);
                }
                else
                {
                    await player.ShowLocalizedGoldenMessageAsync(nameof(PlayerMessage.HostUpdateRestartNow)).ConfigureAwait(false);
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.HostUpdateRestartNow)).ConfigureAwait(false);
                }

                Interlocked.Increment(ref told);
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Could not tell {Player} about the update restart.", player.Name);
            }
        }).ConfigureAwait(false);
        return told;
    }

    /// <inheritdoc/>
    public async ValueTask<int> SaveAllPlayersAsync()
    {
        var saved = 0;
        await this._gameContext.ForEachPlayerAsync(async player =>
        {
            try
            {
                if (await player.SaveProgressBeforeRestartAsync().ConfigureAwait(false))
                {
                    Interlocked.Increment(ref saved);
                }
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Could not save {Player} before the update.", player.Name);
            }
        }).ConfigureAwait(false);
        return saved;
    }

    /// <inheritdoc/>
    public async ValueTask FriendRequestAsync(string requester, string receiver)
    {
        if (this._gameContext.GetPlayerByCharacterName(receiver) is { } player)
        {
            await player.InvokeViewPlugInAsync<IShowFriendRequestPlugIn>(p => p.ShowFriendRequestAsync(requester)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId)
    {
        if (this._gameContext.GetPlayerByCharacterName(player) is { } observerPlayer)
        {
            await observerPlayer.InvokeViewPlugInAsync<IFriendStateUpdatePlugIn>(p => p.FriendStateUpdateAsync(friend, serverId)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData)
    {
        if (this._gameContext.GetPlayerByCharacterName(initializationData.PlayerName) is { } player)
        {
            await player.InvokeViewPlugInAsync<IInitializeMessengerPlugIn>(p => p.InitializeMessengerAsync(initializationData, this.Context.Configuration.MaximumLetters)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string creatorName)
    {
        if (this._gameContext.GetPlayerByCharacterName(authenticationInfo.ClientName) is { } player)
        {
            var success = authenticationInfo.RoomId != ushort.MaxValue && !string.IsNullOrWhiteSpace(authenticationInfo.HostAddress);
            await player.InvokeViewPlugInAsync<IChatRoomCreatedPlugIn>(p => p.ChatRoomCreatedAsync(authenticationInfo, creatorName, success)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask GuildDeletedAsync(uint guildId)
    {
        // The members first: removing the guild drops its member list, and then no member would be told.
        await this._gameContext.ForEachGuildPlayerAsync(guildId, p => this.RemovePlayerFromGuildAsync(p, false).AsTask()).ConfigureAwait(false);
        await this._gameContext.RemoveGuildAsync(guildId).ConfigureAwait(false);

        //// todo: alliance things?
    }

    /// <inheritdoc/>
    public async ValueTask GuildPlayerKickedAsync(string playerName)
    {
        var player = this._gameContext.GetPlayerByCharacterName(playerName);
        if (player is null)
        {
            return;
        }

        await this.RemovePlayerFromGuildAsync(player).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId)
    {
        await this._gameContext.RefreshGuildInfoAsync(memberGuildId).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId)
    {
        await this._gameContext.RefreshGuildInfoAsync(memberGuildId).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created)
    {
        this._gameContext.UpdateGuildHostility(guildIdA, allianceGuildIdsA, guildIdB, allianceGuildIdsB, created);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ICapturedConnectionInfo>> GetConnectionsAsync()
    {
        var players = await this._gameContext.GetPlayersAsync().ConfigureAwait(false);
        return players
            .OfType<RemotePlayer>()
            .Select(player => player.Connection is { } connection
                ? new RemotePlayerConnectionInfo(player, connection, this.Id, this.Description, this._observationHandler)
                : null)
            .Where(info => info is not null)
            .Select(info => (ICapturedConnectionInfo)info!)
            .ToList();
    }

    /// <summary>
    /// Creates an instance of <see cref="ServerInfo"/> with the data of this instance.
    /// </summary>
    /// <returns>The created <see cref="ServerInfo"/>.</returns>
    public ServerInfo CreateServerInfo() => new(this.Id, this.Description, this.CurrentConnections, this.MaximumConnections, this._gameContext.HumanLoggedInPlayerCount);

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"{this.Id} - [{this.Description}]";
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Usage", "CA2213:DisposableFieldsShouldBeDisposed", MessageId = "gameContext", Justification = "Null-conditional confuses the code analysis.")]
    public void Dispose()
    {
        this._laterStart.Cancel();
        (this._gameContext as IDisposable)?.Dispose();
    }

    /// <inheritdoc />
    /// <remarks>
    /// In contrast to <see cref="Dispose"/>, this also stops the periodic tasks of the game context.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        this._laterStart.Cancel();
        if (this._gameContext is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            this.Dispose();
        }
    }

    private void StopListeners()
    {
        foreach (var listener in this._listeners)
        {
            listener.Stop();
        }
    }

    private async ValueTask StartAgainAsync(CancellationToken planned)
    {
        if (this.ServerState == ServerState.Stopped)
        {
            await this.StartCoreAsync(planned).ConfigureAwait(false);
        }
    }

    /// <summary>The server runs, but one of its ports is still taken: goes on trying to open it until the server is stopped.</summary>
    private async Task KeepOpeningAsync(IGameServerListener listener, Task start, CancellationToken stopped)
    {
        while (true)
        {
            try
            {
                await start.ConfigureAwait(false);
                if (stopped.IsCancellationRequested && this.ServerState is ServerState.Stopping or ServerState.Stopped)
                {
                    listener.Stop(); // it opened in the moment of the stop
                }

                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (LaterStart.IsPortTaken(ex))
            {
                this._logger.LogInformation("The server runs and goes on trying to open its other port, which another program uses.");
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "The server runs, but one of its listeners could not be started: {Message}", ex.Message);
                return;
            }

            try
            {
                await Task.Delay(this.StartAgainDelay, stopped).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (stopped.IsCancellationRequested)
            {
                return;
            }

            start = listener.StartAsync().AsTask();
        }
    }

    private static (string ReasonEn, string ReasonVi) FormatHostKickReason(string? reason)
    {
        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return trimmedReason is null
            ? (DefaultHostKickReasonEn, DefaultHostKickReasonVi)
            : ($"You were disconnected by the host: {trimmedReason}", $"Bạn đã bị chủ server ngắt kết nối: {trimmedReason}");
    }

    /// <summary>
    /// Waits a short moment for a notice before a disconnect. A notice which fails or hangs must never prevent blocking or
    /// disconnecting the session.
    /// </summary>
    /// <param name="notifyTask">The task which sends the notice.</param>
    private static async ValueTask TryBestEffortNotifyAsync(ValueTask notifyTask)
    {
        try
        {
            var task = notifyTask.AsTask();
            var completed = await Task.WhenAny(task, Task.Delay(400)).ConfigureAwait(false);
            if (completed == task)
            {
                await task.ConfigureAwait(false);
            }
            else
            {
                _ = task.ContinueWith(
                    static t => _ = t.Exception,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            }
        }
        catch
        {
            // Best-effort kick notice must never prevent blocking or disconnecting the session.
        }
    }

    private static async ValueTask SendKickNoticeAsync(Player player, string reasonEn, string reasonVi, int blockMinutes)
    {
        if (player is RemotePlayer { Connection: { Connected: true } connection })
        {
            var payload = JsonSerializer.Serialize(new { reasonEn, reasonVi, blockMinutes });
            await TryBestEffortNotifyAsync(connection.SendHnmoKickNoticeAsync(payload)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends the client back to the server selection before a disconnect on purpose: a client which only loses its
    /// connection in the game reconnects and logs in again by itself.
    /// </summary>
    private static ValueTask SendBackToServerSelectionAsync(Player player)
        => TryBestEffortNotifyAsync(player.InvokeViewPlugInAsync<ILogoutPlugIn>(p => p.LogoutAsync(LogoutType.BackToServerSelection)));

    /// <summary>
    /// Shows a message of the world chat. A message which was written in Discord is sent as external chat message
    /// to the clients which support it.
    /// </summary>
    private static async ValueTask ShowWorldChatMessageAsync(Player player, string sender, string message)
    {
        if (BridgedChatSender.IsBridged(sender)
            && player.ViewPlugIns.GetPlugIn<IDiscordIntegrationViewPlugIn>() is { } discordView
            && await discordView.TryShowExternalChatMessageAsync(ExternalChatScope.World, BridgedChatSender.GetName(sender), message).ConfigureAwait(false))
        {
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.WorldChatMessage), sender, message).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves the players of other game servers off the maps of this game server, which they entered
    /// because their own game server doesn't host these maps (see <see cref="IMapHostLocator"/>).
    /// They stay connected to their own game server, so they're just warped to their safezone.
    /// Since this game server is not available anymore, they end up on a map of another one.
    /// </summary>
    private async ValueTask MoveGuestPlayersOffMapsAsync()
    {
        var maps = await this._gameContext.GetMapsAsync().ConfigureAwait(false);
        var guestPlayers = maps
            .SelectMany(map => map.GetPlayers())
            .Where(player => player.GameContext != this._gameContext)
            .ToList();
        foreach (var guestPlayer in guestPlayers)
        {
            try
            {
                await guestPlayer.WarpToSafezoneAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error while moving player {0} of another game server off the maps of this game server.", guestPlayer);
            }
        }
    }

    private async ValueTask RemovePlayerFromGuildAsync(Player player, bool unregisterFromContext = true)
    {
        if (unregisterFromContext && player.GuildStatus?.GuildId is not null)
        {
            await this._gameContext.UnregisterGuildMemberAsync(player).ConfigureAwait(false);
        }

        await player.ForEachWorldObserverAsync<IPlayerLeftGuildPlugIn>(p => p.PlayerLeftGuildAsync(player), true).ConfigureAwait(false);
        player.GuildStatus = null;
        await player.InvokeViewPlugInAsync<IGuildKickResultPlugIn>(p => p.GuildKickResultAsync(GuildKickSuccess.KickSucceeded)).ConfigureAwait(false);
    }

    private async ValueTask OnPlayerConnectedAsync(PlayerConnectedEventArgs e)
    {
        var player = e.ConntectedPlayer;
        player.PlayerDisconnected += this.OnPlayerDisconnectedAsync;
        this._observationHandler?.Watch(player);
        await this._gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowLoginWindowPlugIn>(p => p.ShowLoginWindowAsync()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
    }

    private async ValueTask OnPlayerDisconnectedAsync(Player remotePlayer)
    {
        // ReleaseLoginServerRegistration() is atomic and returns null when no registration is held,
        // so always calling it ensures even edge cases (e.g. an offline-template handover) are freed.
        await this.SetOfflineAtLoginServerAsync(remotePlayer).ConfigureAwait(false);
        await remotePlayer.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask SetOfflineAtLoginServerAsync(Player player)
    {
        try
        {
            // The registration is used instead of the account, because the player may be disconnected
            // after the login server accepted its login, but before the account was assigned.
            if (player.ReleaseLoginServerRegistration() is { } loginName)
            {
                await this.Context.LoginServer.LogOffAsync(loginName, this.Id).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError($"Couldn't set offline state at login server. Player: {this}", ex);
        }
        finally
        {
            SeasonLoginTracker.Current.Release(player.ReleaseSharedSeasonClaim(), this._logger);
        }
    }

    private async ValueTask SaveSessionOfPlayerAsync(Player player)
    {
        try
        {
            if (!await player.SaveProgressAsync().ConfigureAwait(false))
            {
                this._logger.LogWarning($"Could not save session of player {player}");
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Couldn't Save at Disconnect. Player: {player}", this);

            // TODO: Log Character/Account values, to be able to restore players data if necessary.
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}