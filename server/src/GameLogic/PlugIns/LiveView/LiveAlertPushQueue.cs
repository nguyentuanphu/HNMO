// <copyright file="LiveAlertPushQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveView;

using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends the live view's alerts to the browsers, one after the other, so that the game never waits for a push service.
/// </summary>
internal sealed class LiveAlertPushQueue
{
    /// <summary>The most alerts which one browser gets in an hour.</summary>
    public const int MaxPerHour = 30;

    private const int Capacity = 500;

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly Channel<Job> _jobs = Channel.CreateBounded<Job>(new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Dictionary<string, Queue<DateTimeOffset>> _sent = new(StringComparer.Ordinal);
    private readonly HttpClient _http;
    private int _isStarted;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveAlertPushQueue"/> class.
    /// </summary>
    /// <param name="http">The client which sends the messages.</param>
    public LiveAlertPushQueue(HttpClient? http = null)
    {
        this._http = http ?? SharedHttp;
    }

    /// <summary>Gets the queue of this program.</summary>
    public static LiveAlertPushQueue Shared { get; } = new();

    /// <summary>
    /// Adds an alert for one browser.
    /// </summary>
    /// <param name="store">The store of the subscriptions.</param>
    /// <param name="subscription">The subscription.</param>
    /// <param name="alert">The alert.</param>
    /// <param name="settings">The settings with the server's push keys.</param>
    /// <param name="logger">The logger.</param>
    public void Add(LiveAlertSubscriptionStore store, LiveAlertSubscription subscription, LiveAlertEntry alert, EventAlertsConfiguration settings, ILogger logger)
    {
        this._jobs.Writer.TryWrite(new Job(store, subscription, alert, settings, logger));
        if (Interlocked.Exchange(ref this._isStarted, 1) == 0)
        {
            _ = Task.Run(this.RunAsync);
        }
    }

    /// <summary>
    /// Builds the message for the browser.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="alert">The alert.</param>
    /// <returns>The JSON text.</returns>
    internal static string BuildPayload(LiveAlertSubscription subscription, LiveAlertEntry alert)
    {
        var isVietnamese = string.Equals(subscription.Language, "vi", StringComparison.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(new
        {
            title = isVietnamese ? alert.TitleVi : alert.TitleEn,
            body = isVietnamese ? alert.BodyVi : alert.BodyEn,
            tag = $"live-{subscription.Realm}-{subscription.CharacterName}-{alert.Type}",
            url = "/home.html#live",
            realm = subscription.Realm,
            character = subscription.CharacterName,
            type = alert.Type,
        });
    }

    /// <summary>
    /// Sends one alert.
    /// </summary>
    /// <param name="store">The store of the subscriptions.</param>
    /// <param name="subscription">The subscription.</param>
    /// <param name="alert">The alert.</param>
    /// <param name="settings">The settings with the server's push keys.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns><c>true</c>, if the push service took the message.</returns>
    internal async Task<bool> SendAsync(LiveAlertSubscriptionStore store, LiveAlertSubscription subscription, LiveAlertEntry alert, EventAlertsConfiguration settings, ILogger logger, DateTimeOffset nowUtc)
    {
        if (!this.IsWithinLimit(subscription.Endpoint, nowUtc))
        {
            return false;
        }

        try
        {
            var (publicKey, privateKey) = EventAlertStore.Open(settings.FileName).EnsureVapidKeys(settings.VapidPublicKey, settings.VapidPrivateKey);
            var target = new EventAlertSubscription { Endpoint = subscription.Endpoint, P256dh = subscription.P256dh, Auth = subscription.Auth, Language = subscription.Language };
            var (isSent, isGone) = await WebPushCrypto.SendAsync(this._http, target, BuildPayload(subscription, alert), settings.VapidSubject, publicKey, privateKey, CancellationToken.None).ConfigureAwait(false);
            if (isGone)
            {
                store.RemoveEndpoint(subscription.Endpoint);
            }

            return isSent;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or CryptographicException or IOException or UnauthorizedAccessException or HnmoStateOwnershipException)
        {
            // The address of the browser isn't logged: whoever knows it can write to that browser.
            logger.LogDebug("A live view alert could not be sent ({Reason}).", ex.GetType().Name);
            return false;
        }
    }

    private bool IsWithinLimit(string endpoint, DateTimeOffset nowUtc)
    {
        lock (this._sent)
        {
            foreach (var old in this._sent.Where(pair => pair.Value.All(time => nowUtc - time >= TimeSpan.FromHours(1))).Select(pair => pair.Key).ToList())
            {
                this._sent.Remove(old);
            }

            if (!this._sent.TryGetValue(endpoint, out var times))
            {
                this._sent[endpoint] = times = new Queue<DateTimeOffset>();
            }

            while (times.TryPeek(out var first) && nowUtc - first >= TimeSpan.FromHours(1))
            {
                times.Dequeue();
            }

            if (times.Count >= MaxPerHour)
            {
                return false;
            }

            times.Enqueue(nowUtc);
            return true;
        }
    }

    private async Task RunAsync()
    {
        await foreach (var job in this._jobs.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await this.SendAsync(job.Store, job.Subscription, job.Alert, job.Settings, job.Logger, DateTimeOffset.UtcNow).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                job.Logger.LogWarning(ex, "Unexpected error when sending a live view alert.");
            }
        }
    }

    private sealed record Job(LiveAlertSubscriptionStore Store, LiveAlertSubscription Subscription, LiveAlertEntry Alert, EventAlertsConfiguration Settings, ILogger Logger);
}
