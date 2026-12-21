// <copyright file="DiscordNotifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Filters, deduplicates, formats, and routes <see cref="GameEvent"/> notifications to bot channels or webhooks.
/// </summary>
public sealed class DiscordNotifier : IAsyncDisposable
{
    private const long TicksPerMinute = TimeSpan.TicksPerMinute;
    private static readonly TimeSpan DeduplicationRetention = TimeSpan.FromHours(1);

    private readonly DiscordSettings _settings;
    private readonly DiscordMessageFormatter _formatter;
    private readonly object? _bot;
    private readonly Func<DiscordChannelCategory, ulong?> _resolveBotChannelId;
    private readonly Func<ulong, IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> _sendBotBatchAsync;
    private readonly DiscordWebhookClient _webhookClient;
    private readonly Func<byte, string?>? _getServerName;
    private readonly Func<Guid, CancellationToken, ValueTask<string?>>? _getGuildNameAsync;

    private readonly object _dedupLock = new();
    private readonly Dictionary<(byte ServerId, string MiniGameType, long MinuteBucketTicks), DateTime> _announcedOpenings = [];
    private readonly object _queueLock = new();
    private readonly Dictionary<string, DiscordMessageQueue> _queues = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordNotifier"/> class.
    /// </summary>
    /// <param name="settings">Discord settings snapshot.</param>
    /// <param name="formatter">Message formatter.</param>
    /// <param name="bot">Optional bot instance.</param>
    /// <param name="resolveBotChannelId">Bot channel resolver.</param>
    /// <param name="sendBotBatchAsync">Bot embed sender.</param>
    /// <param name="webhookClient">Webhook HTTP client.</param>
    /// <param name="getServerName">Optional lookup for game server display names.</param>
    /// <param name="getGuildNameAsync">Optional lookup for persistent guild names (Castle Siege end).</param>
    public DiscordNotifier(
        DiscordSettings settings,
        DiscordMessageFormatter formatter,
        object? bot,
        Func<DiscordChannelCategory, ulong?> resolveBotChannelId,
        Func<ulong, IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> sendBotBatchAsync,
        DiscordWebhookClient webhookClient,
        Func<byte, string?>? getServerName = null,
        Func<Guid, CancellationToken, ValueTask<string?>>? getGuildNameAsync = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(formatter);
        ArgumentNullException.ThrowIfNull(resolveBotChannelId);
        ArgumentNullException.ThrowIfNull(sendBotBatchAsync);
        ArgumentNullException.ThrowIfNull(webhookClient);

        this._settings = settings;
        this._formatter = formatter;
        this._bot = bot;
        this._resolveBotChannelId = resolveBotChannelId;
        this._sendBotBatchAsync = sendBotBatchAsync;
        this._webhookClient = webhookClient;
        this._getServerName = getServerName;
        this._getGuildNameAsync = getGuildNameAsync;
    }

    /// <summary>
    /// Evaluates whether <paramref name="gameEvent"/> passes the <c>EventAnnouncingServerIds</c> filter (OQ-11).
    /// </summary>
    /// <param name="settings">Active settings.</param>
    /// <param name="gameEvent">The event to evaluate.</param>
    /// <returns><see langword="true"/> if allowed; otherwise <see langword="false"/>.</returns>
    public static bool PassesServerFilter(DiscordSettings settings, GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(gameEvent);

        if (settings.EventAnnouncingServerIds.Count == 0)
        {
            return true;
        }

        return gameEvent switch
        {
            MiniGameEntranceOpenedEvent or MiniGameStartedEvent or MiniGameEndedEvent or InvasionStartedEvent or InvasionEndedEvent =>
                settings.EventAnnouncingServerIds.Contains(gameEvent.ServerId),
            _ => true,
        };
    }

    /// <summary>
    /// Processes a game event and enqueues any resulting notification embed on the resolved delivery route.
    /// </summary>
    /// <param name="gameEvent">The game event.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> if an embed was enqueued; otherwise <see langword="false"/>.</returns>
    public async ValueTask<bool> NotifyAsync(GameEvent gameEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);

        if (!PassesServerFilter(this._settings, gameEvent))
        {
            return false;
        }

        if (gameEvent is MiniGameEntranceOpenedEvent opened && !this.TryRecordOpening(opened))
        {
            return false;
        }

        string? castleOwner = null;
        if (gameEvent is CastleSiegeStateChangedEvent { State: "End", OwnerGuildId: { } ownerGuildId }
            && this._getGuildNameAsync is not null)
        {
            castleOwner = await this._getGuildNameAsync(ownerGuildId, cancellationToken).ConfigureAwait(false);
        }

        var serverName = this._getServerName?.Invoke(gameEvent.ServerId);
        var formatted = this._formatter.Format(gameEvent, serverName, castleOwner);
        if (formatted is null)
        {
            return false;
        }

        var route = DiscordDeliveryRoute.Resolve(this._settings, formatted.Category, this._bot, this._resolveBotChannelId);
        if (route.ChannelId is { } channelId)
        {
            var queue = this.GetOrCreateQueue($"bot:{channelId}", (batch, ct) => this._sendBotBatchAsync(channelId, batch, ct));
            return queue?.Enqueue(formatted.Embed) ?? false;
        }

        if (route.WebhookUrl is { } webhookUrl)
        {
            if (!DiscordWebhookValidator.IsValid(webhookUrl))
            {
                return false;
            }

            var queue = this.GetOrCreateQueue($"wh:{webhookUrl}", async (batch, ct) =>
            {
                _ = await this._webhookClient.SendBatchAsync(webhookUrl, batch, ct).ConfigureAwait(false);
            });

            return queue?.Enqueue(formatted.Embed) ?? false;
        }

        return false;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        List<DiscordMessageQueue> queues;
        lock (this._queueLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            queues = [.. this._queues.Values];
            this._queues.Clear();
        }

        foreach (var queue in queues)
        {
            await queue.DisposeAsync().ConfigureAwait(false);
        }
    }

    private bool TryRecordOpening(MiniGameEntranceOpenedEvent opened)
    {
        var bucket = opened.EnterEndsAtUtc.Ticks - (opened.EnterEndsAtUtc.Ticks % TicksPerMinute);
        var key = (opened.ServerId, opened.MiniGameType, bucket);

        lock (this._dedupLock)
        {
            var expired = this._announcedOpenings
                .Where(pair => opened.TimestampUtc - pair.Value > DeduplicationRetention)
                .Select(pair => pair.Key)
                .ToList();

            foreach (var oldKey in expired)
            {
                this._announcedOpenings.Remove(oldKey);
            }

            if (this._announcedOpenings.ContainsKey(key))
            {
                return false;
            }

            this._announcedOpenings[key] = opened.TimestampUtc;
            return true;
        }
    }

    private DiscordMessageQueue? GetOrCreateQueue(
        string routeKey,
        Func<IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> sendBatchAsync)
    {
        lock (this._queueLock)
        {
            if (this._disposed)
            {
                return null;
            }

            if (!this._queues.TryGetValue(routeKey, out var queue))
            {
                queue = new DiscordMessageQueue(this._settings.GetEffectiveMaximumQueuedMessages(), sendBatchAsync);
                this._queues[routeKey] = queue;
            }

            return queue;
        }
    }
}
