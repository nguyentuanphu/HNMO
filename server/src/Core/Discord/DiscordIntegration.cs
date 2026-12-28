// <copyright file="DiscordIntegration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

/// <summary>Top-level Discord integration lifecycle manager (§2.2, §4.1).</summary>
public sealed class DiscordIntegration : IManageableServer, IGameEventListener, IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly DiscordRealmContext _realm;
    private readonly ILoggerFactory? _loggerFactory;
    private readonly PendingRoleRevocationQueue _revocations = new();
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly HttpClient _testHttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly Dictionary<DiscordChannelCategory, DiscordMessageQueue> _webhookQueues = new();

    private DiscordSettings _settings = new();
    private DiscordBot? _bot;
    private DiscordGameEventFormatter? _formatter;
    private DiscordWebhookClient? _webhookClient;
    private string? _lastAppliedJson;
    private string? _settingsError;
    private ServerState _serverState = ServerState.Stopped;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="DiscordIntegration"/> class.</summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="season">Optional realm key (<c>HNMO_SEASON</c>).</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public DiscordIntegration(
        IConfiguration configuration,
        string? season = null,
        ILoggerFactory? loggerFactory = null)
    {
        this._configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        this._realm = new DiscordRealmContext(season ?? Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariable));
        this._loggerFactory = loggerFactory;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => 0;

    /// <inheritdoc />
    public Guid ConfigurationId => Guid.Empty;

    /// <inheritdoc />
    public string Description => this._realm.IntegrationDescription;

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
    public int CurrentConnections => this.Bot?.CurrentConnections ?? 0;

    /// <summary>Gets the active <see cref="DiscordSettings"/>.</summary>
    public DiscordSettings Settings => this._settings;

    /// <summary>Gets the active <see cref="DiscordBot"/>, if configured.</summary>
    public DiscordBot? Bot => this._bot;

    /// <summary>Gets the redacted settings/apply error, if any.</summary>
    public string? SettingsError
    {
        get => this._settingsError;
        private set
        {
            if (!string.Equals(this._settingsError, value, StringComparison.Ordinal))
            {
                this._settingsError = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.SettingsError)));
            }
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => this.StartAsync().AsTask();

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        await this.ApplySettingsAsync().ConfigureAwait(false);
        this.ServerState = ServerState.Started;
    }

    /// <inheritdoc />
    public async ValueTask ShutdownAsync()
    {
        if (this._bot is not null)
        {
            await this._bot.ShutdownAsync().ConfigureAwait(false);
        }

        this.ServerState = ServerState.Stopped;
    }

    /// <summary>Reloads section <c>Discord</c> and restarts the bot/queues only if settings changed (§4.1).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task ApplySettingsAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        await this._applyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = new DiscordSettings();
            this._configuration.GetSection("Discord").Bind(next);
            var snapshot = JsonSerializer.Serialize(next);
            if (string.Equals(snapshot, this._lastAppliedJson, StringComparison.Ordinal))
            {
                return;
            }

            await this.TearDownActiveAsync().ConfigureAwait(false);
            this.SettingsError = null;
            this._settings = next;
            this._lastAppliedJson = snapshot;
            this._formatter = new DiscordGameEventFormatter(next, this._realm, new DiscordEventDeduplicator());
            this._webhookClient = new DiscordWebhookClient(this._testHttpClient, logger: this._loggerFactory?.CreateLogger<DiscordWebhookClient>());

            if (next.UseBot != false && next.Bot.IsEnabled)
            {
                var bot = new DiscordBot(next, this._realm, this._formatter, this._revocations, this._loggerFactory?.CreateLogger<DiscordBot>());
                this._bot = bot;
                await bot.StartAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this.SettingsError = DiscordWebhookValidator.RedactSecrets(
                ex.Message,
                [this._settings.Bot.Token, .. this._settings.Webhooks.Values]);
            this._loggerFactory?.CreateLogger<DiscordIntegration>().LogError("Failed to apply Discord settings: {Error}", this.SettingsError);
        }
        finally
        {
            this._applyLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask OnGameEventAsync(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        if (this._formatter is null)
        {
            return;
        }

        if (this._bot is not null)
        {
            await this._bot.OnGameEventAsync(gameEvent).ConfigureAwait(false);
        }

        var isBotReady = this._bot is { ServerState: ServerState.Started };
        if (this._formatter.TryFormat(gameEvent) is { } formatted)
        {
            var (_, webhookUrl) = DiscordChannelRouting.ResolveDeliveryRoute(this._settings, this._bot?.Routing, isBotReady, formatted.Category);
            if (webhookUrl is not null)
            {
                this.EnqueueWebhook(formatted.Category, webhookUrl, formatted.Embed);
            }
        }
    }

    /// <summary>Sends a non-retried admin test message for <paramref name="category"/> (§2.2, §2.6).</summary>
    /// <param name="category">The notification category.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The test result.</returns>
    public async Task<DiscordTestResult> SendTestMessageAsync(DiscordChannelCategory category, CancellationToken cancellationToken = default)
    {
        var isBotReady = this._bot is { ServerState: ServerState.Started };
        var (channelId, webhookUrl) = DiscordChannelRouting.ResolveDeliveryRoute(this._settings, this._bot?.Routing, isBotReady, category);

        if (channelId is not null && this._bot is not null)
        {
            return await this._bot.SendTestMessageAsync(category, cancellationToken).ConfigureAwait(false);
        }

        if (webhookUrl is not null)
        {
            var client = this._webhookClient ?? new DiscordWebhookClient(this._testHttpClient);
            var embed = new DiscordEmbedPayload(
                DiscordTextCatalog.Get("Test_Title", this._settings.Language),
                DiscordTextCatalog.Format("Test_Description", this._settings.Language, category),
                DiscordColors.Event,
                DateTime.UtcNow);
            var outcome = await client.PostOnceAsync(webhookUrl, [embed], cancellationToken).ConfigureAwait(false);
            return new DiscordTestResult(outcome);
        }

        return new DiscordTestResult(DiscordTestOutcome.NoChannel);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.TearDownActiveAsync().ConfigureAwait(false);
        this._lastAppliedJson = null;
        this._testHttpClient.Dispose();
        this._applyLock.Dispose();
    }

    private void EnqueueWebhook(DiscordChannelCategory category, string webhookUrl, DiscordEmbedPayload embed)
    {
        DiscordMessageQueue queue;
        lock (this._webhookQueues)
        {
            if (!this._webhookQueues.TryGetValue(category, out queue!))
            {
                var client = this._webhookClient ?? new DiscordWebhookClient(this._testHttpClient);
                queue = new DiscordMessageQueue(
                    this._settings.MaximumQueuedMessages,
                    (batch, ct) => client.SendWithRetryAsync(webhookUrl, batch, ct));
                this._webhookQueues[category] = queue;
            }
        }

        queue.Enqueue(embed);
    }

    private async Task TearDownActiveAsync()
    {
        if (this._bot is not null)
        {
            await this._bot.DisposeAsync().ConfigureAwait(false);
            this._bot = null;
        }

        List<DiscordMessageQueue> queues;
        lock (this._webhookQueues)
        {
            queues = this._webhookQueues.Values.ToList();
            this._webhookQueues.Clear();
        }

        foreach (var q in queues)
        {
            await q.DisposeAsync().ConfigureAwait(false);
        }
    }
}
