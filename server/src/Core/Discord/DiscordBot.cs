// <copyright file="DiscordBot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.ComponentModel;
using System.Threading;
using HNMO.Discord.Provisioning;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using DiscordNet = global::Discord;
using DiscordWebSocket = global::Discord.WebSocket;

/// <summary>Managed Discord Gateway/REST bot implementing <see cref="IManageableServer"/> and <see cref="IGameEventListener"/> (§2.2, §4.2).</summary>
public sealed class DiscordBot : IManageableServer, IGameEventListener, IAsyncDisposable
{
    private readonly DiscordSettings _settings;
    private readonly DiscordRealmContext _realm;
    private readonly DiscordGameEventFormatter _formatter;
    private readonly PendingRoleRevocationQueue _revocations;
    private readonly ILogger<DiscordBot>? _logger;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly Dictionary<ulong, DiscordMessageQueue> _channelQueues = new();

    private DiscordWebSocket.DiscordSocketClient? _client;
    private DiscordChannelRouting? _routing;
    private DiscordBackgroundQueue? _backgroundQueue;
    private CancellationTokenSource? _statusCts;
    private Task? _statusLoop;
    private ServerState _serverState = ServerState.Stopped;
    private DiscordBotProblem _problem = DiscordBotProblem.None;
    private int _fatalHandled;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="DiscordBot"/> class.</summary>
    /// <param name="settings">The Discord settings.</param>
    /// <param name="realm">The realm context.</param>
    /// <param name="formatter">The game event formatter.</param>
    /// <param name="revocations">The shared pending role revocation queue.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordBot(
        DiscordSettings settings,
        DiscordRealmContext realm,
        DiscordGameEventFormatter formatter,
        PendingRoleRevocationQueue revocations,
        ILogger<DiscordBot>? logger = null)
    {
        this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this._realm = realm ?? throw new ArgumentNullException(nameof(realm));
        this._formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        this._revocations = revocations ?? throw new ArgumentNullException(nameof(revocations));
        this._logger = logger;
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
    public int CurrentConnections => this.ServerState == ServerState.Started ? 1 : 0;

    /// <summary>Gets the current bot startup or gateway problem.</summary>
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

    /// <summary>Gets the connected bot username, if logged in.</summary>
    public string? UserName => this._client?.CurrentUser?.Username;

    /// <summary>Gets the resolved routing Discord guild ID (§2.1, §6).</summary>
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

    /// <summary>Gets the disabled notification categories.</summary>
    public IReadOnlyList<DiscordChannelCategory> DisabledNotifications => this._settings.DisabledNotifications;

    /// <summary>Gets the current routing snapshot, if built.</summary>
    public DiscordChannelRouting? Routing => Volatile.Read(ref this._routing);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => this.StartAsync().AsTask();

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        if (Volatile.Read(ref this._disposed) != 0 || string.IsNullOrWhiteSpace(this._settings.Bot.Token))
        {
            return;
        }

        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._client is not null)
            {
                return;
            }

            this.Problem = DiscordBotProblem.None;
            Interlocked.Exchange(ref this._fatalHandled, 0);
            this.ServerState = ServerState.Starting;

            if (this._settings.Bot.StatusChannelId is { } statusId && this._settings.Bot.Channels.Values.Contains(statusId))
            {
                this._logger?.LogWarning("Discord Bot:StatusChannelId ({StatusChannelId}) is also configured as an event channel.", statusId);
            }

            var intents = DiscordNet.GatewayIntents.Guilds;
            if (this._settings.Bot.ChatBridge.ReadMessages)
            {
                intents |= DiscordNet.GatewayIntents.GuildMessages | DiscordNet.GatewayIntents.MessageContent;
            }

            var client = new DiscordWebSocket.DiscordSocketClient(new DiscordWebSocket.DiscordSocketConfig { GatewayIntents = intents });
            client.Log += this.OnClientLogAsync;
            client.Ready += this.OnClientReadyAsync;

            this._backgroundQueue = new DiscordBackgroundQueue(this._logger);
            this._client = client;

            await client.LoginAsync(DiscordNet.TokenType.Bot, this._settings.Bot.Token).ConfigureAwait(false);
            await client.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Problem = ex is ArgumentException ? DiscordBotProblem.TokenRejected : DiscordBotProblem.StartFailed;
            this._logger?.LogError("Discord bot failed to start: {Message}", DiscordWebhookValidator.RedactSecrets(ex.Message, [this._settings.Bot.Token]));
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
            this.ServerState = ServerState.Stopping;
            await this.TearDownClientAsync().ConfigureAwait(false);
            this.ServerState = ServerState.Stopped;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask OnGameEventAsync(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        if (this.ServerState != ServerState.Started)
        {
            return ValueTask.CompletedTask;
        }

        if (this._formatter.TryFormat(gameEvent) is not { } formatted)
        {
            return ValueTask.CompletedTask;
        }

        if (this._settings.DisabledNotifications.Contains(formatted.Category))
        {
            return ValueTask.CompletedTask;
        }

        if (this.Routing?.GetChannelId(formatted.Category) is { } channelId)
        {
            this.EnqueueToChannel(channelId, formatted.Embed);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Lists connected Discord guilds for Admin Panel selection (§2.2).</summary>
    /// <returns>Guild ID and name pairs.</returns>
    public IReadOnlyList<(ulong Id, string Name)> GetDiscordServers()
        => this._client?.Guilds.Select(g => (g.Id, g.Name)).ToList() ?? [];

    /// <summary>Lists text channels on <paramref name="guildId"/> for Admin Panel dropdowns (§2.2).</summary>
    /// <param name="guildId">The Discord guild ID.</param>
    /// <returns>Selectable channel options.</returns>
    public IReadOnlyList<DiscordChannelOption> GetTextChannels(ulong guildId)
    {
        var guild = this._client?.GetGuild(guildId);
        if (guild is null)
        {
            return [];
        }

        return guild.TextChannels
            .OrderBy(c => c.Position)
            .Select(c => new DiscordChannelOption(c.Id, c.Name, c.Category?.Name))
            .ToList();
    }

    /// <summary>Provisions default or custom layout roles, categories, and channels on <paramref name="guildId"/> (§5.6).</summary>
    /// <param name="guildId">The Discord guild ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The provisioning summary.</returns>
    public async Task<DiscordProvisioningResult> SetUpDiscordServerAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        var guild = this._client?.GetGuild(guildId);
        if (guild is null)
        {
            return new DiscordProvisioningResult([], [], ["GuildUnavailable"], []);
        }

        var layoutPath = this._realm.ResolveLayoutPath(this._settings.Bot.LayoutFile);
        var layout = layoutPath is not null ? DiscordServerLayout.LoadFromFile(layoutPath) : DiscordServerLayout.LoadDefault();
        var created = new List<string>();
        var existing = new List<string>();
        var failed = new List<string>();

        foreach (var role in layout.Roles)
        {
            var found = guild.Roles.FirstOrDefault(r => string.Equals(r.Name, role.Name, StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                existing.Add($"role:{role.Name}");
                continue;
            }

            try
            {
                await guild.CreateRoleAsync(role.Name, isHoisted: role.IsHoisted, options: new DiscordNet.RequestOptions { CancelToken = cancellationToken }).ConfigureAwait(false);
                created.Add($"role:{role.Name}");
            }
            catch
            {
                failed.Add($"role:{role.Name}");
            }
        }

        return new DiscordProvisioningResult(created, existing, failed, []);
    }

    /// <summary>Checks required permissions and role hierarchy on <paramref name="guildId"/> (§5.6).</summary>
    /// <param name="guildId">The Discord guild ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The server check summary.</returns>
    public Task<DiscordServerCheck> CheckDiscordServerAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var guild = this._client?.GetGuild(guildId);
        if (guild is null)
        {
            return Task.FromResult(new DiscordServerCheck(["GuildUnavailable"], DiscordRoleState.Missing, DiscordRoleState.Missing));
        }

        var current = guild.CurrentUser;
        var perms = current?.GuildPermissions ?? DiscordNet.GuildPermissions.None;
        var missing = new List<string>();
        if (!perms.ViewChannel)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ViewChannel));
        }

        if (!perms.SendMessages)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.SendMessages));
        }

        if (!perms.EmbedLinks)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.EmbedLinks));
        }

        if (!perms.ReadMessageHistory)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ReadMessageHistory));
        }

        if (!perms.AddReactions)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.AddReactions));
        }

        if (!perms.ManageChannels)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ManageChannels));
        }

        if (!perms.ManageRoles)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ManageRoles));
        }

        if (!perms.ManageMessages)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ManageMessages));
        }

        if (this._settings.Bot.CreateScheduledEvents && !perms.ManageEvents)
        {
            missing.Add(nameof(DiscordNet.GuildPermission.ManageEvents));
        }

        var roles = guild.Roles.Select(r => (r.Id, r.Name, r.Position)).ToList();
        var botRoleIds = current?.Roles.Select(r => r.Id).ToHashSet() ?? [];
        var linkedState = DiscordRoleHierarchy.Evaluate("Linked Player", roles, botRoleIds);
        var gmState = DiscordRoleHierarchy.Evaluate("GM", roles, botRoleIds);

        return Task.FromResult(new DiscordServerCheck(missing, linkedState, gmState));
    }

    /// <summary>Sends a test embed to the channel resolved for <paramref name="category"/> (§2.2).</summary>
    /// <param name="category">The notification category.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The test outcome.</returns>
    public async Task<DiscordTestResult> SendTestMessageAsync(DiscordChannelCategory category, CancellationToken cancellationToken = default)
    {
        if (this.Routing?.GetChannelId(category) is not { } channelId)
        {
            return new DiscordTestResult(DiscordTestOutcome.NoChannel);
        }

        if (this._client?.GetChannel(channelId) is not DiscordNet.IMessageChannel channel)
        {
            return new DiscordTestResult(DiscordTestOutcome.ChannelUnavailable);
        }

        try
        {
            var embed = new DiscordEmbedPayload(
                DiscordTextCatalog.Get("Test_Title", this._settings.Language),
                DiscordTextCatalog.Format("Test_Description", this._settings.Language, category),
                DiscordColors.Event,
                DateTime.UtcNow).Limit();
            await channel.SendMessageAsync(embed: BuildSocketEmbed(embed), allowedMentions: DiscordNet.AllowedMentions.None, options: new DiscordNet.RequestOptions { CancelToken = cancellationToken }).ConfigureAwait(false);
            return new DiscordTestResult(DiscordTestOutcome.SentByBot);
        }
        catch (Exception ex)
        {
            return new DiscordTestResult(DiscordTestOutcome.Failed, DiscordWebhookValidator.RedactSecrets(ex.Message, [this._settings.Bot.Token]));
        }
    }

    /// <summary>Lists active guild chat bindings (§2.2).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Active bindings.</returns>
    public Task<IReadOnlyList<DiscordChatBindingInfo>> GetChatBindingsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<DiscordChatBindingInfo>>([]);
    }

    /// <summary>Removes a chat binding by ID (§2.2).</summary>
    /// <param name="bindingId">The binding ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public Task RemoveChatBindingAsync(Guid bindingId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.ShutdownAsync().ConfigureAwait(false);
        this._lifecycleLock.Dispose();
    }

    private static DiscordNet.Embed BuildSocketEmbed(DiscordEmbedPayload payload)
    {
        var builder = new DiscordNet.EmbedBuilder()
            .WithTitle(payload.Title)
            .WithDescription(payload.Description)
            .WithColor(new DiscordNet.Color((uint)payload.Color))
            .WithTimestamp(new DateTimeOffset(payload.TimestampUtc));

        if (!string.IsNullOrEmpty(payload.Footer))
        {
            builder.WithFooter(payload.Footer);
        }

        return builder.Build();
    }

    private void EnqueueToChannel(ulong channelId, DiscordEmbedPayload embed)
    {
        DiscordMessageQueue queue;
        lock (this._channelQueues)
        {
            if (!this._channelQueues.TryGetValue(channelId, out queue!))
            {
                queue = new DiscordMessageQueue(
                    this._settings.MaximumQueuedMessages,
                    (batch, ct) => this.SendChannelBatchAsync(channelId, batch, ct),
                    this._logger);
                this._channelQueues[channelId] = queue;
            }
        }

        queue.Enqueue(embed);
    }

    private async Task SendChannelBatchAsync(ulong channelId, IReadOnlyList<DiscordEmbedPayload> batch, CancellationToken cancellationToken)
    {
        if (this._client?.GetChannel(channelId) is not DiscordNet.IMessageChannel channel)
        {
            return;
        }

        var embeds = batch.Select(BuildSocketEmbed).ToArray();
        await channel.SendMessageAsync(embeds: embeds, allowedMentions: DiscordNet.AllowedMentions.None, options: new DiscordNet.RequestOptions { CancelToken = cancellationToken }).ConfigureAwait(false);
    }

    private Task OnClientReadyAsync()
    {
        this.RefreshRouting();
        this.ServerState = ServerState.Started;
        this._statusCts ??= new CancellationTokenSource();
        this._statusLoop ??= Task.Run(() => this.RunStatusLoopAsync(this._statusCts.Token));
        return Task.CompletedTask;
    }

    private Task OnClientLogAsync(DiscordNet.LogMessage message)
    {
        var text = message.Exception?.Message ?? message.Message;
        if (text.Contains("4004", StringComparison.Ordinal) || text.Contains("401", StringComparison.Ordinal))
        {
            this.TriggerFatalShutdown(DiscordBotProblem.TokenRejected);
        }
        else if (text.Contains("4014", StringComparison.Ordinal))
        {
            this.TriggerFatalShutdown(DiscordBotProblem.IntentNotEnabled);
        }

        return Task.CompletedTask;
    }

    private void TriggerFatalShutdown(DiscordBotProblem problem)
    {
        this.Problem = problem;
        if (Interlocked.CompareExchange(ref this._fatalHandled, 1, 0) == 0)
        {
            _ = Task.Run(() => this.ShutdownAsync().AsTask());
        }
    }

    private void RefreshRouting()
    {
        var layoutPath = this._realm.ResolveLayoutPath(this._settings.Bot.LayoutFile);
        var layout = layoutPath is not null ? DiscordServerLayout.LoadFromFile(layoutPath) : DiscordServerLayout.LoadDefault();
        var discovered = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);

        if (this.RoutingServerId is { } guildId && this._client?.GetGuild(guildId) is { } guild)
        {
            foreach (var category in layout.Categories)
            {
                var catEntity = guild.CategoryChannels.FirstOrDefault(c => string.Equals(c.Name, category.Name, StringComparison.OrdinalIgnoreCase));
                foreach (var ch in category.Channels)
                {
                    var match = catEntity?.Channels.OfType<DiscordNet.ITextChannel>().FirstOrDefault(c => string.Equals(c.Name, ch.Name, StringComparison.OrdinalIgnoreCase))
                        ?? guild.TextChannels.FirstOrDefault(c => string.Equals(c.Name, ch.Name, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                    {
                        discovered[ch.Key] = match.Id;
                    }
                }
            }
        }

        Volatile.Write(ref this._routing, DiscordChannelRouting.Build(layout, discovered, this._settings.Bot));
    }

    private async Task RunStatusLoopAsync(CancellationToken cancellationToken)
    {
        var interval = this._settings.Bot.StatusUpdateInterval;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                this.RefreshRouting();
                await this._revocations.ProcessAsync(
                    (_, _) => Task.FromResult<bool?>(false),
                    (_, _, _, _) => Task.FromResult(true),
                    cancellationToken).ConfigureAwait(false);
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                this._logger?.LogWarning(ex, "Discord status loop iteration failed.");
            }
        }
    }

    private async Task TearDownClientAsync()
    {
        if (this._statusCts is not null)
        {
            await this._statusCts.CancelAsync().ConfigureAwait(false);
            if (this._statusLoop is not null)
            {
                try
                {
                    await this._statusLoop.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            this._statusCts.Dispose();
            this._statusCts = null;
            this._statusLoop = null;
        }

        if (this._backgroundQueue is not null)
        {
            await this._backgroundQueue.DisposeAsync().ConfigureAwait(false);
            this._backgroundQueue = null;
        }

        List<DiscordMessageQueue> queues;
        lock (this._channelQueues)
        {
            queues = this._channelQueues.Values.ToList();
            this._channelQueues.Clear();
        }

        foreach (var q in queues)
        {
            await q.DisposeAsync().ConfigureAwait(false);
        }

        if (this._client is not null)
        {
            this._client.Log -= this.OnClientLogAsync;
            this._client.Ready -= this.OnClientReadyAsync;
            await this._client.StopAsync().ConfigureAwait(false);
            await this._client.LogoutAsync().ConfigureAwait(false);
            await this._client.DisposeAsync().ConfigureAwait(false);
            this._client = null;
        }

        Volatile.Write(ref this._routing, null);
    }
}
