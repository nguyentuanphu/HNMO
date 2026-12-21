// <copyright file="DiscordBot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Threading;
using global::Discord;
using global::Discord.Net;
using global::Discord.WebSocket;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages the Discord.Net Gateway client, routing, status loop, slash commands, DMs, scheduled events, and chat bridge queues.
/// </summary>
public sealed class DiscordBot : IManageableServer, IGameEventListener, IAsyncDisposable
{
    private const int StatusScanLimit = 50;
    private const int MaintenanceTickModulo = 10;

    private readonly DiscordSettings _settings;
    private readonly DiscordRealmProfile _realm;
    private readonly DiscordServerLayout _layout;
    private readonly CultureInfo _culture;
    private readonly DiscordStatusFormatter _statusFormatter;
    private readonly DiscordPendingRoleRevocations _pendingRevocations;
    private readonly Func<IPlayerContext> _createContext;
    private readonly Func<IReadOnlyList<GameServerSnapshot>>? _getGameServers;
    private readonly Func<IGuildServerContext>? _createGuildContext;
    private readonly IGuildServer? _guildServer;
    private readonly IEventPublisher? _eventPublisher;
    private readonly IDiscordGameDataSource? _gameDataSource;
    private readonly Func<IReadOnlyList<IGameServer>>? _getRawGameServers;
    private readonly Func<byte, string?>? _getServerName;
    private readonly Func<string, CancellationToken, ValueTask<byte?>>? _getFriendOnlineServerIdAsync;
    private readonly Func<Guid, CancellationToken, ValueTask<IReadOnlyList<Guid>>>? _getFriendAccountIdsAsync;
    private readonly IReadOnlyList<IExternalChatMessageReceivedPlugIn> _chatFilters;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _chatQueueLock = new();
    private readonly Dictionary<ulong, DiscordChatQueue> _chatQueues = [];
    private readonly GuildChatBindingStore _bindingStore;
    private readonly DiscordChatBridge _chatBridge;
    private readonly AccountLinkManager _linkManager;
    private readonly DiscordAccountCommands _accountCommands;
    private readonly DiscordDirectMessages _directMessages;

    private DiscordSocketClient? _client;
    private DiscordBackgroundQueue? _backgroundQueue;
    private CancellationTokenSource? _statusLoopCts;
    private Task? _statusLoopTask;
    private DiscordChannelRouting _routing = DiscordChannelRouting.Empty;
    private ServerState _serverState = ServerState.Stopped;
    private DiscordBotProblem _problem = DiscordBotProblem.None;
    private ulong? _statusMessageId;
    private int _fatalShutdownTriggered;
    private int _commandsRegistered;
    private int _statusLoopStarted;
    private bool _stopping;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordBot"/> class.
    /// </summary>
    /// <param name="settings">Effective Discord settings.</param>
    /// <param name="realm">Realm profile.</param>
    /// <param name="layout">Loaded server layout.</param>
    /// <param name="pendingRevocations">Shared pending role revocation tracker preserved across reloads.</param>
    /// <param name="createContext">Player persistence context factory.</param>
    /// <param name="getGameServers">Optional game server snapshot delegate.</param>
    /// <param name="gameDataSource">Optional informational slash command data source.</param>
    /// <param name="getRawGameServers">Optional raw game servers delegate for GM commands.</param>
    /// <param name="guildServer">Optional runtime guild server.</param>
    /// <param name="createGuildContext">Optional guild persistence context factory.</param>
    /// <param name="eventPublisher">Optional game event publisher.</param>
    /// <param name="getServerName">Optional server display name resolver.</param>
    /// <param name="getFriendOnlineServerIdAsync">Optional friend visibility lookup.</param>
    /// <param name="getFriendAccountIdsAsync">Optional friend account ID lookup.</param>
    /// <param name="chatFilters">Optional external chat filter plug-ins.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordBot(
        DiscordSettings settings,
        DiscordRealmProfile realm,
        DiscordServerLayout layout,
        DiscordPendingRoleRevocations pendingRevocations,
        Func<IPlayerContext> createContext,
        Func<IReadOnlyList<GameServerSnapshot>>? getGameServers = null,
        IDiscordGameDataSource? gameDataSource = null,
        Func<IReadOnlyList<IGameServer>>? getRawGameServers = null,
        IGuildServer? guildServer = null,
        Func<IGuildServerContext>? createGuildContext = null,
        IEventPublisher? eventPublisher = null,
        Func<byte, string?>? getServerName = null,
        Func<string, CancellationToken, ValueTask<byte?>>? getFriendOnlineServerIdAsync = null,
        Func<Guid, CancellationToken, ValueTask<IReadOnlyList<Guid>>>? getFriendAccountIdsAsync = null,
        IReadOnlyList<IExternalChatMessageReceivedPlugIn>? chatFilters = null,
        TimeProvider? timeProvider = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(realm);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(pendingRevocations);
        ArgumentNullException.ThrowIfNull(createContext);

        this._settings = settings;
        this._realm = realm;
        this._layout = layout;
        this._pendingRevocations = pendingRevocations;
        this._createContext = createContext;
        this._getGameServers = getGameServers;
        this._gameDataSource = gameDataSource;
        this._getRawGameServers = getRawGameServers;
        this._guildServer = guildServer;
        this._createGuildContext = createGuildContext;
        this._eventPublisher = eventPublisher;
        this._getServerName = getServerName;
        this._getFriendOnlineServerIdAsync = getFriendOnlineServerIdAsync;
        this._getFriendAccountIdsAsync = getFriendAccountIdsAsync;
        this._chatFilters = chatFilters ?? [];
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger;

        this._culture = DiscordLocalization.ResolveCulture(settings.Language);
        this._statusFormatter = new DiscordStatusFormatter(this._culture, realm);
        this._bindingStore = new GuildChatBindingStore(createContext, realm, this._timeProvider);
        this._linkManager = new AccountLinkManager(createContext, this._timeProvider);
        this._accountCommands = new DiscordAccountCommands(this._linkManager, this._culture, this._timeProvider);
        this._directMessages = new DiscordDirectMessages(createContext, this._culture, getServerName, getFriendOnlineServerIdAsync, getFriendAccountIdsAsync);
        this._chatBridge = new DiscordChatBridge(
            settings.Bot.ChatBridge,
            this._bindingStore,
            createContext,
            () => Volatile.Read(ref this._routing).WorldChatChannelId,
            eventPublisher,
            guildServer,
            createGuildContext,
            this._chatFilters,
            this._timeProvider);
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => 0;

    /// <inheritdoc />
    public Guid ConfigurationId => Guid.Empty;

    /// <inheritdoc />
    public string Description => this._realm.BotDescription;

    /// <inheritdoc />
    public ServerType Type => ServerType.Discord;

    /// <inheritdoc />
    public ServerState ServerState
    {
        get => this._serverState;
        private set
        {
            if (this._serverState != value)
            {
                this._serverState = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.ServerState)));
            }
        }
    }

    /// <inheritdoc />
    public int MaximumConnections => int.MaxValue;

    /// <inheritdoc />
    public int CurrentConnections => this._client?.Guilds.Count ?? 0;

    /// <summary>Gets the fatal problem state, if any.</summary>
    public DiscordBotProblem Problem
    {
        get => this._problem;
        private set
        {
            if (this._problem != value)
            {
                this._problem = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.Problem)));
            }
        }
    }

    /// <summary>Gets the connected bot username, if available.</summary>
    public string? UserName => this._client?.CurrentUser?.Username;

    /// <summary>Gets the active routing guild ID (configured <c>Bot:GuildId</c> or sole guild when bot is in exactly 1 guild).</summary>
    public ulong? RoutingServerId
    {
        get
        {
            if (this._settings.Bot.GuildId is { } configured)
            {
                return configured;
            }

            var guilds = this._client?.Guilds;
            return guilds is { Count: 1 } ? guilds.First().Id : null;
        }
    }

    /// <summary>Gets the configured disabled notification categories.</summary>
    public IReadOnlyList<DiscordChannelCategory> DisabledNotifications => this._settings.DisabledNotifications;

    /// <summary>Resolves the active bot channel ID for <paramref name="category"/>.</summary>
    /// <param name="category">Notification category.</param>
    /// <returns>The channel snowflake ID, or <see langword="null"/>.</returns>
    public ulong? GetChannelId(DiscordChannelCategory category) =>
        Volatile.Read(ref this._routing).GetChannelId(category);

    /// <summary>Lists connected Discord servers.</summary>
    /// <returns>Server options.</returns>
    public IReadOnlyList<DiscordChannelOption> GetDiscordServers() =>
        this._client?.Guilds.Select(static g => new DiscordChannelOption(g.Id, g.Name)).ToList() ?? [];

    /// <summary>Lists text channels on <paramref name="guildId"/>.</summary>
    /// <param name="guildId">Discord guild snowflake ID.</param>
    /// <returns>Channel options.</returns>
    public IReadOnlyList<DiscordChannelOption> GetTextChannels(ulong guildId)
    {
        var guild = this._client?.GetGuild(guildId);
        return guild?.TextChannels.Select(static c => new DiscordChannelOption(c.Id, c.Name)).ToList() ?? [];
    }

    /// <summary>Returns cached guild/alliance chat bindings for this realm.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Binding summaries.</returns>
    public async ValueTask<IReadOnlyList<DiscordChatBindingInfo>> GetChatBindingsAsync(CancellationToken cancellationToken = default)
    {
        await this._bindingStore.ReloadAsync(cancellationToken).ConfigureAwait(false);
        var rows = this._bindingStore.GetAllCached();
        Dictionary<Guid, string> guildNames = [];
        if (this._createGuildContext is not null && rows.Count > 0)
        {
            using var guildCtx = this._createGuildContext();
            var ids = rows.Select(static r => r.GuildId).Distinct().ToList();
            var resolved = await guildCtx.GetPersistentGuildNamesAsync(ids).ConfigureAwait(false);
            guildNames = resolved.ToDictionary(static kv => kv.Key, static kv => kv.Value);
        }

        return rows.Select(r => new DiscordChatBindingInfo(
            r.Id,
            r.GuildId,
            guildNames.GetValueOrDefault(r.GuildId),
            r.Scope,
            ulong.TryParse(r.ExternalServerId, NumberStyles.None, CultureInfo.InvariantCulture, out var sid) ? sid : 0UL,
            ulong.TryParse(r.ExternalChannelId, NumberStyles.None, CultureInfo.InvariantCulture, out var cid) ? cid : 0UL,
            r.IsHosted,
            r.BoundBy,
            r.BoundAt)).ToList();
    }

    /// <summary>Removes a chat binding by ID.</summary>
    /// <param name="bindingId">Binding identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when removed.</returns>
    public ValueTask<bool> RemoveChatBindingAsync(Guid bindingId, CancellationToken cancellationToken = default) =>
        this._bindingStore.RemoveByIdAsync(bindingId, cancellationToken);

    /// <summary>Checks bot permissions and role assignability on <paramref name="guildId"/>.</summary>
    /// <param name="guildId">Discord guild snowflake ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Diagnostic check summary, or <see langword="null"/> if guild unavailable.</returns>
    public async ValueTask<DiscordServerCheck?> CheckDiscordServerAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        var guild = this._client?.GetGuild(guildId);
        if (guild is null || this._client?.CurrentUser is null)
        {
            return null;
        }

        var botUser = await this._client.Rest.GetGuildUserAsync(guild.Id, this._client.CurrentUser.Id).ConfigureAwait(false);
        var missing = new List<string>();
        if (botUser is not null)
        {
            var perms = botUser.GuildPermissions;
            CheckPerm(perms.ViewChannel, "ViewChannel", missing);
            CheckPerm(perms.SendMessages, "SendMessages", missing);
            CheckPerm(perms.EmbedLinks, "EmbedLinks", missing);
            CheckPerm(perms.ReadMessageHistory, "ReadMessageHistory", missing);
            CheckPerm(perms.AddReactions, "AddReactions", missing);
            CheckPerm(perms.ManageChannels, "ManageChannels", missing);
            CheckPerm(perms.ManageRoles, "ManageRoles", missing);
            CheckPerm(perms.ManageMessages, "ManageMessages", missing);
            if (this._settings.Bot.CreateScheduledEvents)
            {
                CheckPerm(perms.ManageEvents, "ManageEvents", missing);
            }
        }

        var restGuild = await this._client.Rest.GetGuildAsync(guild.Id).ConfigureAwait(false);
        var descriptors = restGuild.Roles.Select(static r => new DiscordRoleDescriptor(r.Id, r.Name, r.Position)).ToList();
        var botRoleIds = botUser?.RoleIds.ToHashSet() ?? [];
        var roleStates = new Dictionary<string, DiscordRoleState>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in this._layout.Roles)
        {
            roleStates[role.Key] = DiscordRoleHierarchy.Check(descriptors, botRoleIds, role.Name);
        }

        return new DiscordServerCheck(missing, roleStates);
    }

    /// <summary>Runs idempotent provisioning on <paramref name="guildId"/>.</summary>
    /// <param name="guildId">Discord guild snowflake ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Provisioning summary.</returns>
    public async ValueTask<DiscordProvisioningResult> SetUpDiscordServerAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        var guild = this._client?.GetGuild(guildId)
            ?? throw new InvalidOperationException("The specified Discord server is not available.");
        var target = new SocketGuildProvisioningTarget(guild, this._client!.CurrentUser.Id);
        var result = await DiscordServerProvisioner.ProvisionAsync(
            this._layout,
            target,
            DiscordLocalization.Get("Setup_PrivateRolesMissing", this._culture),
            cancellationToken).ConfigureAwait(false);

        if (this.RoutingServerId == guildId)
        {
            this.RefreshRouting();
        }

        return result;
    }

    /// <summary>Sends a test embed to the bot channel mapped for <paramref name="category"/>.</summary>
    /// <param name="category">Notification category.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Classified delivery result.</returns>
    public async ValueTask<DiscordTestResult> SendTestMessageAsync(DiscordChannelCategory category, CancellationToken cancellationToken = default)
    {
        var channelId = this.GetChannelId(category);
        if (channelId is not { } id)
        {
            return new DiscordTestResult(DiscordTestOutcome.NoChannel);
        }

        if (this._client?.GetChannel(id) is not IMessageChannel channel)
        {
            return new DiscordTestResult(DiscordTestOutcome.ChannelUnavailable);
        }

        var embed = new DiscordEmbed(
            DiscordLocalization.Get("Test_Title", this._culture),
            DiscordLocalization.Format("Test_Description", this._culture, category.ToString()),
            DiscordMarkdown.EventColor,
            this._timeProvider.GetUtcNow().UtcDateTime);

        try
        {
            await channel.SendMessageAsync(embed: BuildEmbed(embed), allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            return new DiscordTestResult(DiscordTestOutcome.SentByBot);
        }
        catch (HttpException ex) when (ex.HttpCode == HttpStatusCode.Forbidden)
        {
            return new DiscordTestResult(DiscordTestOutcome.MissingPermissions, DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
        }
        catch (Exception ex)
        {
            return new DiscordTestResult(DiscordTestOutcome.Failed, DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
        }
    }

    /// <summary>Sends a batch of embeds to a Discord channel via REST.</summary>
    /// <param name="channelId">Target channel snowflake ID.</param>
    /// <param name="embeds">Embeds (1–10 items).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async ValueTask SendEmbedBatchAsync(ulong channelId, IReadOnlyList<DiscordEmbed> embeds, CancellationToken cancellationToken = default)
    {
        if (embeds.Count == 0 || this._client?.GetChannel(channelId) is not IMessageChannel channel)
        {
            return;
        }

        var built = embeds.Select(BuildEmbed).ToArray();
        await channel.SendMessageAsync(embeds: built, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => this.StartAsync().AsTask();

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._client is not null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(this._settings.Bot.Token))
            {
                return;
            }

            this.Problem = DiscordBotProblem.None;
            this._stopping = false;
            Interlocked.Exchange(ref this._fatalShutdownTriggered, 0);
            Interlocked.Exchange(ref this._commandsRegistered, 0);
            Interlocked.Exchange(ref this._statusLoopStarted, 0);

            if (this._settings.Bot.StatusChannelId is { } statusId && this._settings.Bot.Channels.Values.Contains(statusId))
            {
                this._logger?.LogWarning("Discord Bot:StatusChannelId ({StatusChannelId}) also appears in Bot:Channels.", statusId);
            }

            this.ServerState = ServerState.Starting;
            this._backgroundQueue = new DiscordBackgroundQueue(this._logger);

            var intents = GatewayIntents.Guilds;
            if (this._settings.Bot.ChatBridge.ReadMessages)
            {
                intents |= GatewayIntents.GuildMessages | GatewayIntents.MessageContent;
            }

            var socketConfig = new DiscordSocketConfig
            {
                GatewayIntents = intents,
                AlwaysDownloadUsers = false,
                LogLevel = LogSeverity.Info,
            };

            var client = new DiscordSocketClient(socketConfig);
            client.Log += this.OnClientLogAsync;
            client.Ready += this.OnClientReadyAsync;
            client.SlashCommandExecuted += this.OnSlashCommandAsync;
            client.MessageReceived += this.OnMessageReceivedAsync;
            client.ChannelDestroyed += this.OnChannelDestroyedAsync;
            client.LeftGuild += this.OnLeftGuildAsync;

            this._client = client;
            await client.LoginAsync(TokenType.Bot, this._settings.Bot.Token).ConfigureAwait(false);
            await client.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Problem = IsTokenRejected(ex) ? DiscordBotProblem.TokenRejected : DiscordBotProblem.StartFailed;
            this._logger?.LogError("Discord bot failed to start: {Message}", DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
            await this.TearDownClientAsync().ConfigureAwait(false);
            this.ServerState = ServerState.Stopped;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask ShutdownAsync()
    {
        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            this._stopping = true;
            if (this._statusLoopCts is not null)
            {
                await this._statusLoopCts.CancelAsync().ConfigureAwait(false);
                if (this._statusLoopTask is not null)
                {
                    try
                    {
                        await this._statusLoopTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected.
                    }
                }

                this._statusLoopCts.Dispose();
                this._statusLoopCts = null;
                this._statusLoopTask = null;
            }

            if (this._backgroundQueue is not null)
            {
                await this._backgroundQueue.DisposeAsync().ConfigureAwait(false);
                this._backgroundQueue = null;
            }

            await this.TearDownClientAsync().ConfigureAwait(false);
            await this.ClearChatQueuesAsync().ConfigureAwait(false);
            this._statusMessageId = null;
            this.ServerState = ServerState.Stopped;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask OnGameEventAsync(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        if (this.ServerState != ServerState.Started)
        {
            return;
        }

        switch (gameEvent)
        {
            case AccountUnlinkedEvent unlinked
                when string.Equals(unlinked.Provider, DiscordRealmProfile.AccountLinkProvider, StringComparison.Ordinal)
                && ulong.TryParse(unlinked.ExternalUserId, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
                && this.RoutingServerId is { } guildId
                && this._layout.GetRoleName("linked") is { } roleName:
            {
                this._pendingRevocations.Add(new DiscordPendingRoleRevocation(userId, guildId, roleName));
                this._backgroundQueue?.TryEnqueue(ct => this.ProcessPendingRevocationsAsync(ct));
                break;
            }

            case ChatMessageEvent chat:
                this.EnqueueOutboundChat(chat);
                break;

            case CastleSiegeStateChangedEvent siege when this._settings.Bot.CreateScheduledEvents:
                this._backgroundQueue?.TryEnqueue(ct => this.SyncCastleSiegeEventAsync(siege, ct));
                break;

            case AccountLoginBlockedEvent or LetterReceivedEvent or PlayerEnteredGameEvent:
                this._backgroundQueue?.TryEnqueue(ct => this.SendDirectMessagesAsync(gameEvent, ct));
                break;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.ShutdownAsync().ConfigureAwait(false);
        this._lifecycleLock.Dispose();
    }

    private static Embed BuildEmbed(DiscordEmbed embed)
    {
        var bounded = embed.Limit();
        var builder = new EmbedBuilder()
            .WithTitle(bounded.Title)
            .WithDescription(bounded.Description)
            .WithColor(new Color((uint)bounded.Color))
            .WithTimestamp(new DateTimeOffset(DateTime.SpecifyKind(bounded.TimestampUtc, DateTimeKind.Utc)));

        if (bounded.Footer is not null)
        {
            builder.WithFooter(bounded.Footer);
        }

        return builder.Build();
    }

    private static void CheckPerm(bool hasPermission, string name, List<string> missing)
    {
        if (!hasPermission)
        {
            missing.Add(name);
        }
    }

    private static bool IsTokenRejected(Exception ex) => ex switch
    {
        ArgumentException => true,
        HttpException { HttpCode: HttpStatusCode.Unauthorized } => true,
        WebSocketClosedException { CloseCode: 4004 } => true,
        _ => ex.InnerException is not null && IsTokenRejected(ex.InnerException),
    };

    private static bool IsIntentNotEnabled(Exception ex) =>
        ex is WebSocketClosedException { CloseCode: 4014 }
        || (ex.InnerException is not null && IsIntentNotEnabled(ex.InnerException));

    private void RefreshRouting()
    {
        if (this.RoutingServerId is not { } guildId || this._client?.GetGuild(guildId) is not { } guild)
        {
            Volatile.Write(ref this._routing, DiscordChannelRouting.Empty);
            return;
        }

        var categories = guild.CategoryChannels
            .Select(static c => new DiscordExistingChannel(c.Id, c.Name, null, IsPrivate: false))
            .ToList();
        var channels = guild.TextChannels
            .Select(c => new DiscordExistingChannel(
                c.Id,
                c.Name,
                c.CategoryId,
                IsPrivate: c.GetPermissionOverwrite(guild.EveryoneRole)?.ViewChannel == PermValue.Deny))
            .ToList();

        var discovered = DiscordServerProvisioner.FindChannels(this._layout, categories, channels);
        Volatile.Write(ref this._routing, DiscordChannelRouting.Build(this._layout, discovered, this._settings.Bot));
    }

    private Task OnClientLogAsync(LogMessage message)
    {
        if (message.Exception is { } ex && !this._stopping)
        {
            if (IsTokenRejected(ex))
            {
                this.TriggerFatalShutdown(DiscordBotProblem.TokenRejected);
            }
            else if (IsIntentNotEnabled(ex))
            {
                this.TriggerFatalShutdown(DiscordBotProblem.IntentNotEnabled);
            }
        }

        var safeText = DiscordSecretRedactor.Redact(message.Message, this._settings.Bot.Token);
        this._logger?.LogDebug("Discord.Net [{Severity}]: {Message}", message.Severity, safeText);
        return Task.CompletedTask;
    }

    private void TriggerFatalShutdown(DiscordBotProblem problem)
    {
        if (Interlocked.CompareExchange(ref this._fatalShutdownTriggered, 1, 0) != 0)
        {
            return;
        }

        this.Problem = problem;
        _ = Task.Run(() => this.ShutdownAsync().AsTask(), CancellationToken.None);
    }

    private async Task OnClientReadyAsync()
    {
        try
        {
            if (Interlocked.CompareExchange(ref this._commandsRegistered, 1, 0) == 0)
            {
                await this.RegisterSlashCommandsAsync().ConfigureAwait(false);
            }

            this.RefreshRouting();
            await this._bindingStore.ReloadAsync().ConfigureAwait(false);
            this.ServerState = ServerState.Started;

            this._backgroundQueue?.TryEnqueue(ct => this.ProcessPendingRevocationsAsync(ct));

            if (Interlocked.CompareExchange(ref this._statusLoopStarted, 1, 0) == 0)
            {
                this._statusLoopCts = new CancellationTokenSource();
                this._statusLoopTask = Task.Run(() => this.RunStatusLoopAsync(this._statusLoopCts.Token), CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            this._logger?.LogError("Discord bot Ready handler failed: {Message}", DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
        }
    }

    private async Task RegisterSlashCommandsAsync()
    {
        if (this._client is null)
        {
            return;
        }

        try
        {
            var commands = DiscordCommands.BuildSlashCommandProperties(this._culture)
                .Cast<ApplicationCommandProperties>()
                .ToArray();

            await this._client.BulkOverwriteGlobalApplicationCommandsAsync(commands).ConfigureAwait(false);
            if (this._settings.Bot.GuildId is { } guildId && this._client.GetGuild(guildId) is { } guild)
            {
                await guild.BulkOverwriteApplicationCommandAsync(commands).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger?.LogWarning("Discord slash command registration failed: {Message}", DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
        }
    }

    private async Task RunStatusLoopAsync(CancellationToken cancellationToken)
    {
        var interval = this._settings.Bot.GetEffectiveStatusUpdateInterval();
        var tick = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                this.RefreshRouting();
                await this.UpdatePresenceAndStatusAsync(cancellationToken).ConfigureAwait(false);

                tick++;
                if (tick % MaintenanceTickModulo == 0)
                {
                    await this._bindingStore.ReloadAsync(cancellationToken).ConfigureAwait(false);
                }

                await this.ProcessPendingRevocationsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                this._logger?.LogWarning("Discord status loop tick failed: {Message}", DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
            }

            try
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task UpdatePresenceAndStatusAsync(CancellationToken cancellationToken)
    {
        if (this._client is null || this._getGameServers is null)
        {
            return;
        }

        var servers = this._getGameServers();
        var presenceText = this._statusFormatter.FormatPresence(servers);
        await this._client.SetCustomStatusAsync(presenceText).ConfigureAwait(false);

        if (Volatile.Read(ref this._routing).StatusChannelId is not { } statusChannelId
            || this._client.GetChannel(statusChannelId) is not IMessageChannel channel)
        {
            return;
        }

        var embed = BuildEmbed(this._statusFormatter.FormatStatusEmbed(servers, this._timeProvider.GetUtcNow().UtcDateTime));
        if (this._statusMessageId is { } existingId && await channel.GetMessageAsync(existingId).ConfigureAwait(false) is IUserMessage existingMsg)
        {
            await existingMsg.ModifyAsync(m =>
            {
                m.Embed = embed;
                m.AllowedMentions = AllowedMentions.None;
            }).ConfigureAwait(false);
            return;
        }

        var recent = await channel.GetMessagesAsync(StatusScanLimit).FlattenAsync().ConfigureAwait(false);
        var match = recent.OfType<IUserMessage>().FirstOrDefault(m =>
            m.Author.Id == this._client.CurrentUser.Id
            && m.Embeds.Any(e => string.Equals(e.Title, this._statusFormatter.StatusTitle, StringComparison.Ordinal)));

        if (match is not null)
        {
            this._statusMessageId = match.Id;
            await match.ModifyAsync(m =>
            {
                m.Embed = embed;
                m.AllowedMentions = AllowedMentions.None;
            }).ConfigureAwait(false);
            return;
        }

        var sent = await channel.SendMessageAsync(embed: embed, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
        this._statusMessageId = sent.Id;
    }

    private async ValueTask ProcessPendingRevocationsAsync(CancellationToken cancellationToken)
    {
        await this._pendingRevocations.ProcessAsync(
            async (userId, ct) =>
            {
                try
                {
                    var link = await this._linkManager.GetLinkByUserAsync(userId.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
                    return link is not null;
                }
                catch
                {
                    return null;
                }
            },
            guildId => this._client?.GetGuild(guildId) is not null,
            async (entry, _) =>
            {
                var guild = this._client?.GetGuild(entry.GuildId);
                if (guild is null)
                {
                    return false;
                }

                var role = guild.Roles.FirstOrDefault(r => string.Equals(r.Name, entry.RoleName, StringComparison.OrdinalIgnoreCase));
                if (role is null)
                {
                    return true;
                }

                var user = this._client is null ? null : await this._client.Rest.GetGuildUserAsync(entry.GuildId, entry.UserId).ConfigureAwait(false);
                if (user is null)
                {
                    return true;
                }

                await user.RemoveRoleAsync(role).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SendDirectMessagesAsync(GameEvent gameEvent, CancellationToken cancellationToken)
    {
        if (this._client is null)
        {
            return;
        }

        var dms = await this._directMessages.BuildAsync(gameEvent, cancellationToken).ConfigureAwait(false);
        foreach (var dm in dms)
        {
            var user = await this._client.GetUserAsync(dm.UserId).ConfigureAwait(false);
            if (user is null)
            {
                continue;
            }

            var channel = await user.CreateDMChannelAsync().ConfigureAwait(false);
            await channel.SendMessageAsync(embed: BuildEmbed(dm.Embed), allowedMentions: AllowedMentions.None).ConfigureAwait(false);
        }
    }

    private async ValueTask SyncCastleSiegeEventAsync(CastleSiegeStateChangedEvent siege, CancellationToken cancellationToken)
    {
        if (this._client is null || this.RoutingServerId is not { } guildId || this._client.GetGuild(guildId) is not { } guild)
        {
            return;
        }

        if (siege.NextBattleStartUtc is not { } startUtc || startUtc <= this._timeProvider.GetUtcNow().UtcDateTime.AddMinutes(1))
        {
            return;
        }

        var endUtc = siege.NextBattleEndUtc is { } end && end > startUtc ? end : startUtc.AddHours(2);
        var eventName = DiscordLocalization.Get("Event_CastleSiege_Name", this._culture);
        var existing = (await guild.GetEventsAsync().ConfigureAwait(false))
            .FirstOrDefault(e => string.Equals(e.Name, eventName, StringComparison.Ordinal));

        if (existing is not null)
        {
            if (existing.StartTime.UtcDateTime != startUtc || existing.EndTime?.UtcDateTime != endUtc)
            {
                await existing.ModifyAsync(props =>
                {
                    props.StartTime = new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc));
                    props.EndTime = new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc));
                }).ConfigureAwait(false);
            }

            return;
        }

        await guild.CreateEventAsync(
            eventName,
            new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc)),
            GuildScheduledEventType.External,
            GuildScheduledEventPrivacyLevel.Private,
            description: DiscordLocalization.Get("Event_CastleSiege_Description", this._culture),
            endTime: new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc)),
            location: DiscordLocalization.Get("Event_Location", this._culture)).ConfigureAwait(false);
    }

    private async Task OnSlashCommandAsync(SocketSlashCommand command)
    {
        var isEphemeral = command.CommandName is "link" or "unlink" or "character" or "notify" or "say" or "guildchat" or "hnmo" or "announce" or "kick" or "ban";
        await command.DeferAsync(ephemeral: isEphemeral).ConfigureAwait(false);

        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        DiscordEmbed reply;
        try
        {
            reply = command.CommandName switch
            {
                "online" or "who" or "guild" or "events" or "rank" when this._gameDataSource is not null =>
                    await new DiscordCommands(this._gameDataSource, this._culture, this._timeProvider, this._logger)
                        .ExecuteAsync(command.CommandName, command.Data.Options.FirstOrDefault()?.Value?.ToString())
                        .ConfigureAwait(false),
                "link" => (await this.HandleLinkCommandAsync(command).ConfigureAwait(false)).Embed,
                "unlink" => (await this.HandleUnlinkCommandAsync(command).ConfigureAwait(false)).Embed,
                "character" => (await this._accountCommands.SelectCharacterAsync(
                    command.User.Id,
                    command.Data.Options.FirstOrDefault(static o => o.Name == "name")?.Value?.ToString() ?? string.Empty).ConfigureAwait(false)).Embed,
                "notify" => (await this._accountCommands.SetNotificationAsync(
                    command.User.Id,
                    command.Data.Options.FirstOrDefault(static o => o.Name == "type")?.Value?.ToString() ?? string.Empty,
                    command.Data.Options.FirstOrDefault(static o => o.Name == "enabled")?.Value is true).ConfigureAwait(false)).Embed,
                "say" => await this.HandleSayAsync(command).ConfigureAwait(false),
                "guildchat" => await this.HandleGuildChatCommandAsync(command).ConfigureAwait(false),
                "hnmo" => await this.HandleHnmoCommandAsync(command, now).ConfigureAwait(false),
                "announce" or "kick" or "ban" => await this.HandleGmCommandAsync(command, now).ConfigureAwait(false),
                _ => new DiscordEmbed(command.CommandName, DiscordLocalization.Get("Command_Failed", this._culture), DiscordMarkdown.EventColor, now),
            };
        }
        catch (Exception ex)
        {
            this._logger?.LogWarning("Slash command '/{Command}' error: {Message}", command.CommandName, DiscordSecretRedactor.Redact(ex, this._settings.Bot.Token));
            reply = new DiscordEmbed(command.CommandName, DiscordLocalization.Get("Command_Failed", this._culture), DiscordMarkdown.EventColor, now);
        }

        await command.FollowupAsync(embed: BuildEmbed(reply), allowedMentions: AllowedMentions.None).ConfigureAwait(false);
    }

    private async ValueTask<DiscordCommandAnswer> HandleLinkCommandAsync(SocketSlashCommand command)
    {
        var code = command.Data.Options.FirstOrDefault(static o => o.Name == "code")?.Value?.ToString() ?? string.Empty;
        var answer = await this._accountCommands.LinkAsync(command.User.Id, command.User.Username, code).ConfigureAwait(false);
        await this.ApplyRoleChangesAsync(answer.RoleChanges).ConfigureAwait(false);
        return answer;
    }

    private async ValueTask<DiscordCommandAnswer> HandleUnlinkCommandAsync(SocketSlashCommand command)
    {
        var answer = await this._accountCommands.UnlinkAsync(command.User.Id).ConfigureAwait(false);
        await this.ApplyRoleChangesAsync(answer.RoleChanges).ConfigureAwait(false);
        return answer;
    }

    private async ValueTask ApplyRoleChangesAsync(IReadOnlyList<DiscordRoleChange>? changes)
    {
        if (changes is null || changes.Count == 0 || this.RoutingServerId is not { } guildId || this._client?.GetGuild(guildId) is not { } guild)
        {
            return;
        }

        var roleName = this._layout.GetRoleName("linked");
        if (roleName is null)
        {
            return;
        }

        var role = guild.Roles.FirstOrDefault(r => string.Equals(r.Name, roleName, StringComparison.OrdinalIgnoreCase));
        if (role is null)
        {
            return;
        }

        foreach (var change in changes)
        {
            if (change.IsLinked)
            {
                await this._pendingRevocations.ExecuteLinkAsync(change.UserId, async _ =>
                {
                    var user = await this._client!.Rest.GetGuildUserAsync(guildId, change.UserId).ConfigureAwait(false);
                    if (user is not null)
                    {
                        await user.AddRoleAsync(role).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
            }
            else
            {
                var user = await this._client!.Rest.GetGuildUserAsync(guildId, change.UserId).ConfigureAwait(false);
                if (user is not null)
                {
                    await user.RemoveRoleAsync(role).ConfigureAwait(false);
                }
            }
        }
    }

    private ValueTask<DiscordEmbed> HandleSayAsync(SocketSlashCommand command)
    {
        var message = command.Data.Options.FirstOrDefault(static o => o.Name == "message")?.Value?.ToString() ?? string.Empty;
        var isGuildText = command.GuildId is not null && command.Channel is ITextChannel;
        return this._chatBridge.ExecuteSaySlashAsync(
            command.User.Id,
            command.Channel?.Id,
            isGuildText,
            message,
            this._culture,
            async (echoLine, _) =>
            {
                if (command.Channel is IMessageChannel msgChannel)
                {
                    await msgChannel.SendMessageAsync(echoLine, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
                }
            });
    }

    private ValueTask<DiscordEmbed> HandleGuildChatCommandAsync(SocketSlashCommand command)
    {
        var subOption = command.Data.Options.FirstOrDefault();
        var scopeArg = subOption?.Options.FirstOrDefault(static o => o.Name == "scope")?.Value?.ToString();
        var isTextChannel = command.Channel is ITextChannel;
        var managesChannel = command.User is SocketGuildUser guildUser
            && command.Channel is IGuildChannel guildChannel
            && guildUser.GetPermissions(guildChannel).ManageChannel;

        SocketHostedGuildAdapter? hostedAdapter = null;
        if (this.RoutingServerId is { } routingId
            && this._client?.GetGuild(routingId) is { } routingGuild
            && this._client.CurrentUser is { } botUser)
        {
            hostedAdapter = new SocketHostedGuildAdapter(
                this._client,
                routingGuild,
                botUser.Id,
                this._layout,
                this._createContext,
                this._createGuildContext);
        }

        return this._chatBridge.ExecuteGuildChatSlashAsync(
            subOption?.Name,
            scopeArg,
            command.User.Id,
            command.GuildId,
            command.Channel?.Id,
            isTextChannel,
            managesChannel,
            this.RoutingServerId,
            hostedAdapter,
            this._culture);
    }

    private ValueTask<DiscordEmbed> HandleHnmoCommandAsync(SocketSlashCommand command, DateTime now)
    {
        var subOption = command.Data.Options.FirstOrDefault();
        var isGuild = command.GuildId is not null;
        var isAdmin = command.User is SocketGuildUser guildUser && guildUser.GuildPermissions.Administrator;

        return DiscordCommands.ExecuteHnmoSlashAsync(
            subOption?.Name,
            isGuild,
            isAdmin,
            ct => this.SetUpDiscordServerAsync(command.GuildId!.Value, ct),
            this._culture,
            now);
    }

    private async ValueTask<DiscordEmbed> HandleGmCommandAsync(SocketSlashCommand command, DateTime now)
    {
        var gmRoleName = this._layout.GetRoleName("gm");
        var hasRole = command.GuildId == this.RoutingServerId
            && gmRoleName is not null
            && command.User is SocketGuildUser guildUser
            && guildUser.Roles.Any(r => string.Equals(r.Name, gmRoleName, StringComparison.OrdinalIgnoreCase));

        var handler = new DiscordGameMasterCommands(
            this._createContext,
            this._getRawGameServers ?? (() => []),
            this._culture,
            this._timeProvider,
            this._logger);
        var arg = command.Data.Options.FirstOrDefault()?.Value?.ToString() ?? string.Empty;

        var answer = command.CommandName switch
        {
            "announce" => await handler.AnnounceAsync(command.User.Id, command.User.Username, hasRole, arg).ConfigureAwait(false),
            "kick" => await handler.KickAsync(command.User.Id, command.User.Username, hasRole, arg).ConfigureAwait(false),
            _ => await handler.BanAsync(command.User.Id, command.User.Username, hasRole, arg).ConfigureAwait(false),
        };

        if (answer.StaffAlert is { } alert && this.GetChannelId(DiscordChannelCategory.StaffAlerts) is { } alertChannelId)
        {
            await this.SendEmbedBatchAsync(alertChannelId, [alert]).ConfigureAwait(false);
        }

        if (answer.Announcement is { } notice && this.GetChannelId(DiscordChannelCategory.Notices) is { } noticeChannelId)
        {
            await this.SendEmbedBatchAsync(noticeChannelId, [notice]).ConfigureAwait(false);
        }

        return answer.Reply;
    }

    private async Task OnMessageReceivedAsync(SocketMessage message)
    {
        if (message.Author.IsBot || message.Author.IsWebhook || message.Channel is not SocketTextChannel textChannel)
        {
            return;
        }

        var (result, _, _) = await this._chatBridge.PostToGameAsync(message.Author.Id, textChannel.Id, message.Content).ConfigureAwait(false);
        if (result != DiscordChatPostResult.Sent)
        {
            await message.AddReactionAsync(new Emoji("❌")).ConfigureAwait(false);
        }
    }

    private async Task OnChannelDestroyedAsync(SocketChannel channel)
    {
        await this._bindingStore.RemoveAsync(guildId: null, channel.Id).ConfigureAwait(false);
    }

    private async Task OnLeftGuildAsync(SocketGuild guild)
    {
        await this._bindingStore.RemoveAsync(guild.Id, channelId: null).ConfigureAwait(false);
    }

    private void EnqueueOutboundChat(ChatMessageEvent chat)
    {
        ulong? targetChannelId = null;
        if (chat.Channel == GameChatChannel.World)
        {
            targetChannelId = Volatile.Read(ref this._routing).WorldChatChannelId;
        }
        else if (this._guildServer is not null)
        {
            var binding = this._bindingStore.GetAllCached().FirstOrDefault(b =>
                b.Scope == (chat.Channel == GameChatChannel.Alliance ? GuildChatScope.Alliance : GuildChatScope.Guild));
            if (binding is not null && ulong.TryParse(binding.ExternalChannelId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                targetChannelId = parsed;
            }
        }

        if (targetChannelId is not { } channelId)
        {
            return;
        }

        var message = chat.Channel == GameChatChannel.World ? chat.Message : chat.Message.TrimStart('@');
        DiscordChatQueue? queue;
        lock (this._chatQueueLock)
        {
            if (!this._chatQueues.TryGetValue(channelId, out queue))
            {
                queue = new DiscordChatQueue(
                    async (text, _) =>
                    {
                        if (this._client?.GetChannel(channelId) is IMessageChannel ch)
                        {
                            await ch.SendMessageAsync(text, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
                        }
                    },
                    this._logger);
                this._chatQueues[channelId] = queue;
            }
        }

        queue.Enqueue(DiscordChatText.ToDiscord(chat.Sender, message));
    }

    private async ValueTask TearDownClientAsync()
    {
        var client = this._client;
        this._client = null;
        if (client is null)
        {
            return;
        }

        client.Log -= this.OnClientLogAsync;
        client.Ready -= this.OnClientReadyAsync;
        client.SlashCommandExecuted -= this.OnSlashCommandAsync;
        client.MessageReceived -= this.OnMessageReceivedAsync;
        client.ChannelDestroyed -= this.OnChannelDestroyedAsync;
        client.LeftGuild -= this.OnLeftGuildAsync;

        try
        {
            await client.StopAsync().ConfigureAwait(false);
            await client.LogoutAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore shutdown transport errors.
        }

        await client.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask ClearChatQueuesAsync()
    {
        List<DiscordChatQueue> queues;
        lock (this._chatQueueLock)
        {
            queues = [.. this._chatQueues.Values];
            this._chatQueues.Clear();
        }

        foreach (var queue in queues)
        {
            await queue.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class SocketGuildProvisioningTarget : IDiscordProvisioningTarget
    {
        private readonly SocketGuild _guild;

        public SocketGuildProvisioningTarget(SocketGuild guild, ulong botUserId)
        {
            this._guild = guild;
            this.BotUserId = botUserId;
        }

        public ulong BotUserId { get; }

        public ulong EveryoneRoleId => this._guild.EveryoneRole.Id;

        public ValueTask<IReadOnlyList<DiscordRoleDescriptor>> GetRolesAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordRoleDescriptor>>(
                this._guild.Roles.Select(static r => new DiscordRoleDescriptor(r.Id, r.Name, r.Position)).ToList());

        public async ValueTask<ulong> CreateRoleAsync(HnmoDiscordRoleBlueprint role, CancellationToken cancellationToken)
        {
            Color? color = null;
            if (!string.IsNullOrWhiteSpace(role.Color)
                && uint.TryParse(role.Color.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            {
                color = new Color(rgb);
            }

            var created = await this._guild.CreateRoleAsync(role.Name, color: color, isHoisted: role.IsHoisted).ConfigureAwait(false);
            return created.Id;
        }

        public ValueTask<IReadOnlyList<DiscordExistingChannel>> GetCategoriesAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordExistingChannel>>(
                this._guild.CategoryChannels.Select(static c => new DiscordExistingChannel(c.Id, c.Name, null, false)).ToList());

        public ValueTask<IReadOnlyList<DiscordExistingChannel>> GetChannelsAsync() =>
            ValueTask.FromResult<IReadOnlyList<DiscordExistingChannel>>(
                this._guild.TextChannels.Select(c => new DiscordExistingChannel(
                    c.Id,
                    c.Name,
                    c.CategoryId,
                    c.GetPermissionOverwrite(this._guild.EveryoneRole)?.ViewChannel == PermValue.Deny)).ToList());

        public async ValueTask<ulong> CreateCategoryAsync(HnmoDiscordCategoryBlueprint category, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken)
        {
            var created = await this._guild.CreateCategoryChannelAsync(category.Name, props =>
            {
                props.PermissionOverwrites = ConvertOverwrites(overwrites);
            }).ConfigureAwait(false);
            return created.Id;
        }

        public async ValueTask<ulong> CreateChannelAsync(HnmoDiscordChannelBlueprint channel, ulong? categoryId, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken)
        {
            if (channel.IsAnnouncement)
            {
                var news = await this._guild.CreateNewsChannelAsync(channel.Name, props =>
                {
                    props.CategoryId = categoryId;
                    props.Topic = channel.Topic;
                    props.PermissionOverwrites = ConvertOverwrites(overwrites);
                }).ConfigureAwait(false);
                return news.Id;
            }

            var created = await this._guild.CreateTextChannelAsync(channel.Name, props =>
            {
                props.CategoryId = categoryId;
                props.Topic = channel.Topic;
                props.PermissionOverwrites = ConvertOverwrites(overwrites);
            }).ConfigureAwait(false);
            return created.Id;
        }

        private static Overwrite[] ConvertOverwrites(IReadOnlyList<DiscordChannelOverwriteSpec> specs) =>
            specs.Select(static s => new Overwrite(
                s.TargetId,
                s.IsUser ? PermissionTarget.User : PermissionTarget.Role,
                new OverwritePermissions(
                    viewChannel: ResolvePerm(DiscordChannelAccess.View, s.Allow, s.Deny),
                    sendMessages: ResolvePerm(DiscordChannelAccess.Send, s.Allow, s.Deny)))).ToArray();

        private static PermValue ResolvePerm(DiscordChannelAccess flag, DiscordChannelAccess allow, DiscordChannelAccess deny)
        {
            if (allow.HasFlag(flag))
            {
                return PermValue.Allow;
            }

            if (deny.HasFlag(flag))
            {
                return PermValue.Deny;
            }

            return PermValue.Inherit;
        }
    }

    private sealed class SocketHostedGuildAdapter(
        DiscordSocketClient client,
        SocketGuild routingGuild,
        ulong botUserId,
        DiscordServerLayout layout,
        Func<IPlayerContext> createContext,
        Func<IGuildServerContext>? createGuildContext) : IHnmoHostedGuildAdapter
    {
        public ulong GuildId => routingGuild.Id;

        public ValueTask<bool> ChannelExistsAsync(ulong channelId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(routingGuild.GetTextChannel(channelId) is not null);

        public async ValueTask<ulong> CreateHostedChannelAsync(string channelName, CancellationToken cancellationToken = default)
        {
            var guildsBlueprint = layout.Categories.FirstOrDefault(static c =>
                string.Equals(c.Key, "guilds", StringComparison.OrdinalIgnoreCase));
            var categoryId = guildsBlueprint is null
                ? null
                : routingGuild.CategoryChannels
                    .FirstOrDefault(c => string.Equals(c.Name, guildsBlueprint.Name, StringComparison.OrdinalIgnoreCase))?.Id;

            Overwrite[] initialOverwrites =
            [
                new(botUserId, PermissionTarget.User, new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow)),
                new(routingGuild.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: PermValue.Deny)),
            ];

            var created = await routingGuild.CreateTextChannelAsync(channelName, props =>
            {
                props.CategoryId = categoryId;
                props.PermissionOverwrites = initialOverwrites;
            }).ConfigureAwait(false);
            return created.Id;
        }

        public async ValueTask DeleteChannelAsync(ulong channelId, CancellationToken cancellationToken = default)
        {
            if (routingGuild.GetTextChannel(channelId) is { } channel)
            {
                try
                {
                    await channel.DeleteAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore cleanup transport errors.
                }
            }
        }

        public async ValueTask<int> SyncHostedChannelMembersAsync(
            ulong channelId,
            Guid persistentGuildId,
            GuildChatScope scope,
            ulong? moderatorUserId,
            CancellationToken cancellationToken = default)
        {
            if (routingGuild.GetTextChannel(channelId) is not { } channel)
            {
                return 0;
            }

            var retainedOverwrites = new List<Overwrite>();
            var currentUsers = new Dictionary<ulong, ulong>();
            foreach (var ow in channel.PermissionOverwrites)
            {
                if (ow.TargetType == PermissionTarget.User && ow.TargetId != botUserId)
                {
                    currentUsers[ow.TargetId] = ow.Permissions.AllowValue;
                }
                else
                {
                    retainedOverwrites.Add(ow);
                }
            }

            var desiredMembers = new HashSet<ulong>();
            if (createGuildContext is not null)
            {
                using var guildCtx = createGuildContext();
                var memberNames = new HashSet<string>(
                    (await guildCtx.GetMemberNamesAsync(persistentGuildId).ConfigureAwait(false)).Values,
                    StringComparer.OrdinalIgnoreCase);

                if (scope == GuildChatScope.Alliance)
                {
                    var alliedGuilds = await guildCtx.GetAlliancesAsync(persistentGuildId).ConfigureAwait(false);
                    foreach (var allied in alliedGuilds)
                    {
                        foreach (var allyMember in (await guildCtx.GetMemberNamesAsync(allied.Id).ConfigureAwait(false)).Values)
                        {
                            memberNames.Add(allyMember);
                        }
                    }
                }

                if (memberNames.Count > 0)
                {
                    using var playerCtx = createContext();
                    var accountsByChar = await playerCtx.GetAccountIdsByCharacterNamesAsync(memberNames, cancellationToken).ConfigureAwait(false);
                    if (accountsByChar.Count > 0)
                    {
                        var links = await playerCtx.GetAccountExternalLinksAsync(
                            DiscordRealmProfile.AccountLinkProvider,
                            accountsByChar.Values.Distinct().ToList(),
                            cancellationToken).ConfigureAwait(false);
                        foreach (var link in links)
                        {
                            if (ulong.TryParse(link.ExternalUserId, NumberStyles.None, CultureInfo.InvariantCulture, out var linkedUid)
                                && await client.Rest.GetGuildUserAsync(routingGuild.Id, linkedUid).ConfigureAwait(false) is not null)
                            {
                                desiredMembers.Add(linkedUid);
                            }
                        }
                    }
                }
            }

            ulong? confirmedModerator = null;
            if (moderatorUserId is { } modId
                && await client.Rest.GetGuildUserAsync(routingGuild.Id, modId).ConfigureAwait(false) is not null)
            {
                desiredMembers.Add(modId);
                confirmedModerator = modId;
            }

            var plan = DiscordHostedChannelPermissions.Plan(
                retainedOverwrites.Count,
                currentUsers,
                desiredMembers,
                confirmedModerator);

            if (plan.Removals.Count > 0 || plan.Changes.Count > 0)
            {
                var updatedUsers = new Dictionary<ulong, Overwrite>();
                foreach (var ow in channel.PermissionOverwrites)
                {
                    if (ow.TargetType == PermissionTarget.User && ow.TargetId != botUserId && !plan.Removals.Contains(ow.TargetId))
                    {
                        updatedUsers[ow.TargetId] = ow;
                    }
                }

                foreach (var change in plan.Changes)
                {
                    updatedUsers[change.UserId] = new Overwrite(
                        change.UserId,
                        PermissionTarget.User,
                        new OverwritePermissions(change.Allow, change.Deny));
                }

                var atomicOverwrites = retainedOverwrites.Concat(updatedUsers.Values).ToArray();
                await channel.ModifyAsync(props => props.PermissionOverwrites = atomicOverwrites).ConfigureAwait(false);
            }

            return plan.NotFitting.Count;
        }
    }
}
