// <copyright file="DiscordIntegration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

/// <summary>
/// Packaged-host lifecycle coordinator wrapping <see cref="DiscordBot"/>, <see cref="DiscordNotifier"/>,
/// live configuration reload, and secret-redacted error reporting (OQ-3, OQ-9, OQ-14).
/// </summary>
public sealed class DiscordIntegration : IManageableServer, IGameEventListener, IAsyncDisposable
{
    private readonly IConfigurationSection _section;
    private readonly DiscordRealmProfile _realm;
    private readonly Func<IPlayerContext>? _createContext;
    private readonly Func<IReadOnlyList<GameServerSnapshot>>? _getGameServers;
    private readonly IDiscordGameDataSource? _gameDataSource;
    private readonly Func<IReadOnlyList<IGameServer>>? _getRawGameServers;
    private readonly IGuildServer? _guildServer;
    private readonly Func<IGuildServerContext>? _createGuildContext;
    private readonly IEventPublisher? _eventPublisher;
    private readonly Func<byte, string?>? _getServerName;
    private readonly Func<Guid, CancellationToken, ValueTask<string?>>? _getGuildNameAsync;
    private readonly ILoggerFactory? _loggerFactory;
    private readonly ILogger? _logger;
    private readonly DiscordPendingRoleRevocations _pendingRevocations;
    private readonly DiscordWebhookClient _testWebhookClient;
    private readonly SemaphoreSlim _applyLock = new(1, 1);

    private IDisposable? _reloadSubscription;
    private string? _lastAppliedJson;
    private DiscordNotifier? _notifier;
    private DiscordWebhookClient? _notifierWebhookClient;
    private DiscordBot? _bot;
    private DiscordSettings _settings = new();
    private string? _settingsError;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordIntegration"/> class.
    /// </summary>
    /// <param name="section">The <c>Discord</c> configuration section.</param>
    /// <param name="realm">Optional realm profile (defaults to <c>HNMO_SEASON</c>).</param>
    /// <param name="createContext">Optional player persistence context factory.</param>
    /// <param name="getGameServers">Optional game server snapshots provider.</param>
    /// <param name="gameDataSource">Optional slash command game data source.</param>
    /// <param name="getRawGameServers">Optional raw game server list for GM commands.</param>
    /// <param name="guildServer">Optional runtime guild server.</param>
    /// <param name="createGuildContext">Optional guild persistence context factory.</param>
    /// <param name="eventPublisher">Optional game event publisher.</param>
    /// <param name="getServerName">Optional server display name resolver.</param>
    /// <param name="getGuildNameAsync">Optional persistent guild name resolver.</param>
    /// <param name="testHttpClient">Optional HTTP client for admin webhook tests (redirects disabled by default).</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public DiscordIntegration(
        IConfigurationSection section,
        DiscordRealmProfile? realm = null,
        Func<IPlayerContext>? createContext = null,
        Func<IReadOnlyList<GameServerSnapshot>>? getGameServers = null,
        IDiscordGameDataSource? gameDataSource = null,
        Func<IReadOnlyList<IGameServer>>? getRawGameServers = null,
        IGuildServer? guildServer = null,
        Func<IGuildServerContext>? createGuildContext = null,
        IEventPublisher? eventPublisher = null,
        Func<byte, string?>? getServerName = null,
        Func<Guid, CancellationToken, ValueTask<string?>>? getGuildNameAsync = null,
        HttpClient? testHttpClient = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        this._section = section;
        this._realm = realm ?? DiscordRealmProfile.ForSeason(Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName));
        this._createContext = createContext;
        this._getGameServers = getGameServers;
        this._gameDataSource = gameDataSource;
        this._getRawGameServers = getRawGameServers;
        this._guildServer = guildServer;
        this._createGuildContext = createGuildContext;
        this._eventPublisher = eventPublisher;
        this._getServerName = getServerName;
        this._getGuildNameAsync = getGuildNameAsync;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory?.CreateLogger<DiscordIntegration>();
        this._pendingRevocations = new DiscordPendingRoleRevocations(this._logger);
        this._testWebhookClient = testHttpClient is null
            ? new DiscordWebhookClient(this._logger)
            : new DiscordWebhookClient(testHttpClient, logger: this._logger);
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => 0;

    /// <inheritdoc />
    public Guid ConfigurationId => Guid.Empty;

    /// <inheritdoc />
    /// <remarks>Parity with spec OQ-3: always <c>"Discord Bot"</c> on DiscordIntegration.</remarks>
    public string Description => "Discord Bot";

    /// <inheritdoc />
    public ServerType Type => ServerType.Discord;

    /// <inheritdoc />
    public ServerState ServerState => this._bot?.ServerState ?? ServerState.Stopped;

    /// <inheritdoc />
    public int MaximumConnections => int.MaxValue;

    /// <inheritdoc />
    public int CurrentConnections => this._bot?.CurrentConnections ?? 0;

    /// <summary>Gets the active Discord settings snapshot.</summary>
    public DiscordSettings Settings => this._settings;

    /// <summary>Gets the active Discord bot instance, if enabled and started.</summary>
    public DiscordBot? Bot => this._bot;

    /// <summary>Gets the last configuration load error with secrets redacted (OQ-9).</summary>
    public string? SettingsError
    {
        get => this._settingsError;
        private set
        {
            if (this._settingsError != value)
            {
                this._settingsError = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.SettingsError)));
            }
        }
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        this._reloadSubscription ??= ChangeToken.OnChange(
            this._section.GetReloadToken,
            () => _ = Task.Run(() => this.ApplySettingsAsync().AsTask(), CancellationToken.None));

        await this.ApplySettingsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        if (this._bot is { } bot)
        {
            await bot.StartAsync().ConfigureAwait(false);
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.ServerState)));
        }
    }

    /// <inheritdoc />
    public async ValueTask ShutdownAsync()
    {
        if (this._bot is { } bot)
        {
            await bot.ShutdownAsync().ConfigureAwait(false);
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.ServerState)));
        }
    }

    /// <summary>
    /// Reloads settings from the bound configuration section, restarting bot/notifier only if JSON snapshot changed.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async ValueTask ApplySettingsAsync(CancellationToken cancellationToken = default)
    {
        await this._applyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nextSettings = new DiscordSettings();
            this._section.Bind(nextSettings);
            var snapshot = JsonSerializer.Serialize(nextSettings);
            if (string.Equals(snapshot, this._lastAppliedJson, StringComparison.Ordinal))
            {
                return;
            }

            await this.TearDownActiveInstanceAsync().ConfigureAwait(false);
            this._lastAppliedJson = snapshot;
            this._settings = nextSettings;
            this.SettingsError = null;

            try
            {
                var layout = string.IsNullOrWhiteSpace(nextSettings.Bot.LayoutFile)
                    ? DiscordServerLayout.LoadDefault()
                    : DiscordServerLayout.LoadFromFile(nextSettings.Bot.LayoutFile, this._realm);

                var culture = DiscordLocalization.ResolveCulture(nextSettings.Language);
                var formatter = new DiscordMessageFormatter(culture, this._realm);
                var webhookClient = new DiscordWebhookClient(this._loggerFactory?.CreateLogger<DiscordWebhookClient>());
                this._notifierWebhookClient = webhookClient;

                DiscordBot? bot = null;
                if (nextSettings.UseBot != false && nextSettings.Bot.IsEnabled && this._createContext is not null)
                {
                    bot = new DiscordBot(
                        nextSettings,
                        this._realm,
                        layout,
                        this._pendingRevocations,
                        this._createContext,
                        this._getGameServers,
                        this._gameDataSource,
                        this._getRawGameServers,
                        this._guildServer,
                        this._createGuildContext,
                        this._eventPublisher,
                        this._getServerName,
                        chatFilters: [],
                        logger: this._loggerFactory?.CreateLogger<DiscordBot>());
                }

                this._bot = bot;
                this._notifier = new DiscordNotifier(
                    nextSettings,
                    formatter,
                    bot,
                    category => bot?.GetChannelId(category),
                    async (channelId, batch, ct) =>
                    {
                        if (bot is not null)
                        {
                            await bot.SendEmbedBatchAsync(channelId, batch, ct).ConfigureAwait(false);
                        }
                    },
                    webhookClient,
                    this._getServerName,
                    this._getGuildNameAsync);

                if (bot is not null)
                {
                    await bot.StartAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                var secrets = CollectSecrets(nextSettings);
                var safeMessage = DiscordSecretRedactor.Redact(ex, secrets);
                this._logger?.LogError("Failed to apply Discord settings: {Message}", safeMessage);
                this.SettingsError = safeMessage;
                await this.TearDownActiveInstanceAsync().ConfigureAwait(false);
            }

            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.ServerState)));
        }
        finally
        {
            this._applyLock.Release();
        }
    }

    /// <summary>
    /// Sends a test notification for <paramref name="category"/> via the active bot channel or validated webhook.
    /// </summary>
    /// <param name="category">Notification category.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The test result.</returns>
    public async ValueTask<DiscordTestResult> SendTestMessageAsync(DiscordChannelCategory category, CancellationToken cancellationToken = default)
    {
        var route = DiscordDeliveryRoute.Resolve(
            this._settings,
            category,
            this._bot,
            cat => this._bot?.GetChannelId(cat));

        if (route.ChannelId is not null && this._bot is not null)
        {
            return await this._bot.SendTestMessageAsync(category, cancellationToken).ConfigureAwait(false);
        }

        if (route.WebhookUrl is { } webhookUrl)
        {
            var culture = DiscordLocalization.ResolveCulture(this._settings.Language);
            var embed = new DiscordEmbed(
                DiscordLocalization.Get("Test_Title", culture),
                DiscordLocalization.Format("Test_Description", culture, category.ToString()),
                DiscordMarkdown.EventColor,
                DateTime.UtcNow);
            return await this._testWebhookClient.PostOnceAsync(webhookUrl, embed, cancellationToken).ConfigureAwait(false);
        }

        return new DiscordTestResult(DiscordTestOutcome.NoChannel);
    }

    /// <inheritdoc />
    public async ValueTask OnGameEventAsync(GameEvent gameEvent)
    {
        if (this._notifier is { } notifier)
        {
            _ = await notifier.NotifyAsync(gameEvent).ConfigureAwait(false);
        }

        if (this._bot is { } bot)
        {
            await bot.OnGameEventAsync(gameEvent).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this._reloadSubscription?.Dispose();
        this._reloadSubscription = null;
        await this.TearDownActiveInstanceAsync().ConfigureAwait(false);
        this._testWebhookClient.Dispose();
        this._lastAppliedJson = null;
        this._applyLock.Dispose();
    }

    private static string?[] CollectSecrets(DiscordSettings settings)
    {
        var secrets = new List<string?>(settings.Webhooks.Count + 1) { settings.Bot.Token };
        secrets.AddRange(settings.Webhooks.Values);
        return [.. secrets];
    }

    private async ValueTask TearDownActiveInstanceAsync()
    {
        var bot = this._bot;
        var notifier = this._notifier;
        var webhookClient = this._notifierWebhookClient;
        this._bot = null;
        this._notifier = null;
        this._notifierWebhookClient = null;

        if (bot is not null)
        {
            await bot.DisposeAsync().ConfigureAwait(false);
        }

        if (notifier is not null)
        {
            await notifier.DisposeAsync().ConfigureAwait(false);
        }

        webhookClient?.Dispose();
    }
}
