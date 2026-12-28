// <copyright file="DiscordWebhookClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>Discord webhook HTTP client with SSRF validation, rate-limit handling, and 5-attempt retry (§2.6, §5.4).</summary>
public sealed class DiscordWebhookClient
{
    /// <summary>Maximum retryable send attempts (§5.4).</summary>
    public const int MaximumAttempts = 5;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _httpClient;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly ILogger? _logger;

    /// <summary>Initializes a new instance of the <see cref="DiscordWebhookClient"/> class.</summary>
    /// <param name="httpClient">The HTTP client (10s timeout).</param>
    /// <param name="delayAsync">Optional delay delegate for testing.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordWebhookClient(
        HttpClient httpClient,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        ILogger? logger = null)
    {
        this._httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this._delayAsync = delayAsync ?? Task.Delay;
        this._logger = logger;
    }

    /// <summary>Serializes <paramref name="embeds"/> to Discord webhook JSON with <c>allowed_mentions: { parse: [] }</c> (§2.6).</summary>
    /// <param name="embeds">The embeds (1-10).</param>
    /// <returns>The JSON string.</returns>
    public static string SerializePayload(IEnumerable<DiscordEmbedPayload> embeds)
    {
        var dto = new WebhookBody(
            embeds.Select(static e =>
            {
                var limited = e.Limit();
                return new WebhookEmbed(
                    limited.Title,
                    limited.Description,
                    limited.Color,
                    limited.TimestampUtc.ToString("O", CultureInfo.InvariantCulture),
                    limited.Footer is null ? null : new WebhookFooter(limited.Footer));
            }).ToList(),
            new AllowedMentions([]));

        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    /// <summary>Sends a single non-retried admin test message to <paramref name="webhookUrl"/> (§2.6).</summary>
    /// <param name="webhookUrl">The target webhook URL.</param>
    /// <param name="embeds">The embeds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mapped <see cref="DiscordTestOutcome"/>.</returns>
    public async Task<DiscordTestOutcome> PostOnceAsync(
        string webhookUrl,
        IReadOnlyList<DiscordEmbedPayload> embeds,
        CancellationToken cancellationToken = default)
    {
        if (!DiscordWebhookValidator.IsValidWebhookUrl(webhookUrl))
        {
            return DiscordTestOutcome.WebhookInvalid;
        }

        try
        {
            using var content = new StringContent(SerializePayload(embeds), Encoding.UTF8, "application/json");
            using var response = await this._httpClient.PostAsync(webhookUrl, content, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return DiscordTestOutcome.SentByWebhook;
            }

            return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                ? DiscordTestOutcome.WebhookInvalid
                : DiscordTestOutcome.Failed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._logger?.LogWarning("Webhook test send failed: {Message}", DiscordWebhookValidator.RedactSecrets(ex.Message, [webhookUrl]));
            return DiscordTestOutcome.Failed;
        }
    }

    /// <summary>Sends <paramref name="embeds"/> with Discord rate-limit waits and up to 5 retry attempts (§5.4, <c>OQ-15</c>).</summary>
    /// <param name="webhookUrl">The webhook URL.</param>
    /// <param name="embeds">The embeds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if delivered.</returns>
    public async Task<bool> SendWithRetryAsync(
        string webhookUrl,
        IReadOnlyList<DiscordEmbedPayload> embeds,
        CancellationToken cancellationToken = default)
    {
        if (!DiscordWebhookValidator.IsValidWebhookUrl(webhookUrl))
        {
            this._logger?.LogWarning("Skipped invalid or disallowed Discord webhook URL.");
            return false;
        }

        var json = SerializePayload(embeds);
        for (var attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await this._httpClient.PostAsync(webhookUrl, content, cancellationToken).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    await this.WaitForRateLimitHeaderAsync(response, cancellationToken).ConfigureAwait(false);
                    return true;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    if (attempt == MaximumAttempts)
                    {
                        break;
                    }

                    var retryDelay = await ParseTooManyRequestsDelayAsync(response, cancellationToken).ConfigureAwait(false);
                    await this._delayAsync(retryDelay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if ((int)response.StatusCode >= 500)
                {
                    if (attempt == MaximumAttempts)
                    {
                        break;
                    }

                    await this._delayAsync(TimeSpan.FromSeconds(1 << attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.BadRequest)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    this._logger?.LogWarning("Discord webhook rejected payload (400): {Body}", DiscordWebhookValidator.RedactSecrets(body, [webhookUrl]));
                    return false;
                }

                this._logger?.LogWarning("Discord webhook returned non-retryable status {StatusCode}.", (int)response.StatusCode);
                return false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                this._logger?.LogWarning("Discord webhook attempt {Attempt} failed: {Message}", attempt, DiscordWebhookValidator.RedactSecrets(ex.Message, [webhookUrl]));
                if (attempt == MaximumAttempts)
                {
                    break;
                }

                await this._delayAsync(TimeSpan.FromSeconds(1 << attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        this._logger?.LogError("Dropped Discord webhook batch after {Attempts} attempts.", MaximumAttempts);
        return false;
    }

    private static async Task<TimeSpan> ParseTooManyRequestsDelayAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("retry_after", out var prop) && prop.TryGetDouble(out var seconds))
                {
                    return TimeSpan.FromSeconds(Math.Max(seconds, 0));
                }
            }
        }
        catch (JsonException)
        {
        }

        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        return TimeSpan.FromSeconds(1);
    }

    private async Task WaitForRateLimitHeaderAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remainingValues)
            && string.Equals(remainingValues.FirstOrDefault(), "0", StringComparison.Ordinal)
            && response.Headers.TryGetValues("X-RateLimit-Reset-After", out var resetValues)
            && double.TryParse(resetValues.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds > 0)
        {
            await this._delayAsync(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record WebhookBody(
        [property: JsonPropertyName("embeds")] List<WebhookEmbed> Embeds,
        [property: JsonPropertyName("allowed_mentions")] AllowedMentions AllowedMentions);

    private sealed record WebhookEmbed(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("color")] int Color,
        [property: JsonPropertyName("timestamp")] string Timestamp,
        [property: JsonPropertyName("footer")] WebhookFooter? Footer);

    private sealed record WebhookFooter(
        [property: JsonPropertyName("text")] string Text);

    private sealed record AllowedMentions(
        [property: JsonPropertyName("parse")] string[] Parse);
}
