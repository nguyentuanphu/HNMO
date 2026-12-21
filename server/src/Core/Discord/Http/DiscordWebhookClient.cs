// <copyright file="DiscordWebhookClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends JSON embed payloads to Discord webhook URLs with SSRF validation (OQ-1),
/// redirect disabled, rate-limit handling, retry math (OQ-15, OQ-16), and token redaction (OQ-9).
/// </summary>
public sealed class DiscordWebhookClient : IDisposable
{
    /// <summary>HTTP request timeout per attempt (10 seconds).</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Maximum number of attempts for a queued webhook batch (429 counts toward this limit).</summary>
    public const int MaximumAttempts = 5;

    private static readonly JsonSerializerOptions PayloadSerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly ILogger? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWebhookClient"/> class with redirects disabled.
    /// </summary>
    /// <param name="logger">Optional logger.</param>
    public DiscordWebhookClient(ILogger? logger = null)
        : this(CreateDefaultHttpClient(), ownsHttpClient: true, delayAsync: null, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWebhookClient"/> class with a supplied <see cref="HttpClient"/>.
    /// </summary>
    /// <param name="httpClient">The HTTP client (callers should configure <see cref="HttpClientHandler.AllowAutoRedirect"/> = false).</param>
    /// <param name="delayAsync">Optional delay delegate for deterministic testing.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordWebhookClient(
        HttpClient httpClient,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        ILogger? logger = null)
        : this(httpClient, ownsHttpClient: false, delayAsync, logger)
    {
    }

    private DiscordWebhookClient(
        HttpClient httpClient,
        bool ownsHttpClient,
        Func<TimeSpan, CancellationToken, Task>? delayAsync,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        this._httpClient = httpClient;
        this._ownsHttpClient = ownsHttpClient;
        this._delayAsync = delayAsync ?? Task.Delay;
        this._logger = logger;
    }

    /// <summary>
    /// Creates an <see cref="HttpClient"/> configured with <c>AllowAutoRedirect = false</c> and a 10-second timeout.
    /// </summary>
    /// <returns>The configured client.</returns>
    public static HttpClient CreateDefaultHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = RequestTimeout,
        };
    }

    /// <summary>
    /// Serializes a batch of embeds into the exact Discord webhook JSON wire format with empty <c>allowed_mentions.parse</c>.
    /// </summary>
    /// <param name="embeds">The embeds to serialize (1–10 items).</param>
    /// <returns>The UTF-8 JSON payload string.</returns>
    public static string SerializePayload(IReadOnlyList<DiscordEmbed> embeds)
    {
        ArgumentNullException.ThrowIfNull(embeds);
        var payload = new WebhookPayload(
            embeds.Select(static e => new WebhookEmbedPayload(
                e.Title,
                e.Description,
                e.Color,
                e.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                e.Footer is null ? null : new WebhookFooterPayload(e.Footer))).ToArray(),
            new WebhookAllowedMentionsPayload([]));
        return JsonSerializer.Serialize(payload, PayloadSerializerOptions);
    }

    /// <summary>
    /// Posts a batch once without retry, mapping the response to <see cref="DiscordTestResult"/>.
    /// </summary>
    /// <param name="webhookUrl">Target Discord webhook URL (validated before sending).</param>
    /// <param name="embed">The test embed payload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The classified test outcome with redacted detail on failure.</returns>
    public async ValueTask<DiscordTestResult> PostOnceAsync(
        string? webhookUrl,
        DiscordEmbed embed,
        CancellationToken cancellationToken = default)
    {
        if (!DiscordWebhookValidator.TryValidate(webhookUrl, out var uri) || uri is null)
        {
            return new DiscordTestResult(DiscordTestOutcome.WebhookInvalid, "Webhook URL must be HTTPS on a Discord host under /api/webhooks/.");
        }

        var json = SerializePayload([embed.Limit()]);
        try
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await this._httpClient.PostAsync(uri, content, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new DiscordTestResult(DiscordTestOutcome.SentByWebhook);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                return new DiscordTestResult(DiscordTestOutcome.WebhookInvalid, $"HTTP {(int)response.StatusCode}");
            }

            return new DiscordTestResult(DiscordTestOutcome.Failed, $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            var detail = DiscordSecretRedactor.Redact(ex, webhookUrl);
            this._logger?.LogWarning("Discord webhook test call failed: {Detail}", detail);
            return new DiscordTestResult(DiscordTestOutcome.Failed, detail);
        }
    }

    /// <summary>
    /// Posts a batch of embeds with up to <see cref="MaximumAttempts"/> attempts.
    /// Counts HTTP 429 toward the 5-attempt limit (OQ-16) and returns immediately after the 5th failed attempt without a trailing 32-second sleep (OQ-15).
    /// </summary>
    /// <param name="webhookUrl">Target Discord webhook URL (validated before sending).</param>
    /// <param name="embeds">The embeds to post.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of HTTP attempts executed.</returns>
    public async ValueTask<int> SendBatchAsync(
        string? webhookUrl,
        IReadOnlyList<DiscordEmbed> embeds,
        CancellationToken cancellationToken = default)
    {
        if (embeds.Count == 0)
        {
            return 0;
        }

        if (!DiscordWebhookValidator.TryValidate(webhookUrl, out var uri) || uri is null)
        {
            this._logger?.LogWarning("Skipping Discord webhook send because URL failed HTTPS/host/path validation.");
            return 0;
        }

        var json = SerializePayload(embeds);
        var attempts = 0;

        for (var attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            attempts = attempt;
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await this._httpClient.PostAsync(uri, content, cancellationToken).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    await this.DelayForRemainingRateLimitAsync(response, cancellationToken).ConfigureAwait(false);
                    return attempts;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retryAfter = await ReadRetryAfterAsync(response, cancellationToken).ConfigureAwait(false);
                    if (attempt < MaximumAttempts)
                    {
                        await this._delayAsync(retryAfter, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    this._logger?.LogError("Discord webhook dropped batch after {Attempts} attempts (HTTP 429).", attempts);
                    return attempts;
                }

                if (response.StatusCode == HttpStatusCode.BadRequest)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    this._logger?.LogError("Discord webhook rejected batch (HTTP 400): {Body}", DiscordSecretRedactor.Redact(body, webhookUrl));
                    return attempts;
                }

                if ((int)response.StatusCode >= 500)
                {
                    if (attempt < MaximumAttempts)
                    {
                        await this._delayAsync(TimeSpan.FromSeconds(Math.Pow(2, attempt)), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    this._logger?.LogError("Discord webhook dropped batch after {Attempts} attempts (HTTP {Status}).", attempts, (int)response.StatusCode);
                    return attempts;
                }

                this._logger?.LogError("Discord webhook dropped batch without retry (HTTP {Status}).", (int)response.StatusCode);
                return attempts;
            }
            catch (TaskCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                var safeMessage = DiscordSecretRedactor.Redact(ex, webhookUrl);
                if (attempt < MaximumAttempts)
                {
                    this._logger?.LogWarning("Discord webhook attempt {Attempt}/{Max} failed: {Message}", attempt, MaximumAttempts, safeMessage);
                    await this._delayAsync(TimeSpan.FromSeconds(Math.Pow(2, attempt)), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                this._logger?.LogError("Discord webhook dropped batch after {Attempts} attempts: {Message}", attempts, safeMessage);
                return attempts;
            }
        }

        return attempts;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    private static async ValueTask<TimeSpan> ReadRetryAfterAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("retry_after", out var retryElement)
                    && retryElement.TryGetDouble(out var seconds))
                {
                    return TimeSpan.FromSeconds(Math.Max(seconds, 0d));
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to header / default.
        }

        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        return TimeSpan.FromSeconds(1);
    }

    private async Task DelayForRemainingRateLimitAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remainingValues)
            && string.Equals(remainingValues.FirstOrDefault(), "0", StringComparison.Ordinal)
            && response.Headers.TryGetValues("X-RateLimit-Reset-After", out var resetValues)
            && double.TryParse(resetValues.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            var wait = TimeSpan.FromSeconds(Math.Max(seconds, 0d));
            if (wait > TimeSpan.Zero)
            {
                await this._delayAsync(wait, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private sealed record WebhookPayload(
        [property: JsonPropertyName("embeds")] WebhookEmbedPayload[] Embeds,
        [property: JsonPropertyName("allowed_mentions")] WebhookAllowedMentionsPayload AllowedMentions);

    private sealed record WebhookEmbedPayload(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("color")] int Color,
        [property: JsonPropertyName("timestamp")] string Timestamp,
        [property: JsonPropertyName("footer")] WebhookFooterPayload? Footer);

    private sealed record WebhookFooterPayload(
        [property: JsonPropertyName("text")] string Text);

    private sealed record WebhookAllowedMentionsPayload(
        [property: JsonPropertyName("parse")] string[] Parse);
}
