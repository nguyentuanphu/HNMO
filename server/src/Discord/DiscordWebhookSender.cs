// <copyright file="DiscordWebhookSender.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.GameLogic.PlugIns.BugReports;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends <see cref="DiscordEmbed"/>s to one Discord webhook, in the background.
/// </summary>
/// <remarks>
/// The rate limit is respected by evaluating the rate limit headers of the responses and,
/// when it was hit anyway, the delay which Discord returns.
/// </remarks>
public sealed class DiscordWebhookSender : DiscordMessageQueue
{
    /// <summary>
    /// The maximum number of attempts to send a message, when Discord isn't available or returns an error.
    /// </summary>
    private const int MaximumAttempts = 5;

    private const int MaxErrorBodyBytes = 16 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Uri _webhookUrl;
    private readonly string[] _webhookSecrets;
    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordWebhookSender"/> class.
    /// </summary>
    /// <param name="webhookUrl">The URL of the webhook.</param>
    /// <param name="httpClient">The HTTP client.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="capacity">The maximum number of queued embeds.</param>
    /// <param name="timeProvider">The time provider, which is used to wait for the rate limits.</param>
    public DiscordWebhookSender(Uri webhookUrl, HttpClient httpClient, ILogger logger, int capacity, TimeProvider? timeProvider = null)
        : base(logger, capacity)
    {
        ArgumentNullException.ThrowIfNull(webhookUrl);
        if (!BugReportForwarder.TryValidateDiscordWebhook(webhookUrl.OriginalString, out var validatedUri) || validatedUri is null)
        {
            throw new ArgumentException("The Discord webhook URL is invalid.", nameof(webhookUrl));
        }

        this._webhookUrl = validatedUri;
        this._webhookSecrets = DiscordSecretRedactor.ExpandWebhookSecrets([validatedUri.OriginalString]).OfType<string>().ToArray();
        this._httpClient = httpClient;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Posts the embeds once by a webhook, without retries, e.g. to test it.
    /// </summary>
    /// <param name="webhookUrl">The URL of the webhook.</param>
    /// <param name="httpClient">The HTTP client.</param>
    /// <param name="embeds">The embeds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status code of the answer of Discord.</returns>
    public static async Task<HttpStatusCode> PostOnceAsync(Uri webhookUrl, HttpClient httpClient, IReadOnlyList<DiscordEmbed> embeds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhookUrl);
        if (!BugReportForwarder.TryValidateDiscordWebhook(webhookUrl.OriginalString, out var validatedUri) || validatedUri is null)
        {
            throw new ArgumentException("The Discord webhook URL is invalid.", nameof(webhookUrl));
        }

        using var response = await httpClient.PostAsJsonAsync(validatedUri, CreateMessage(embeds), SerializerOptions, cancellationToken).ConfigureAwait(false);
        return response.StatusCode;
    }

    /// <inheritdoc />
    protected override async Task SendAsync(IReadOnlyList<DiscordEmbed> embeds, CancellationToken cancellationToken)
    {
        if (!BugReportForwarder.TryValidateDiscordWebhook(this._webhookUrl.OriginalString, out var validatedUri) || validatedUri is null)
        {
            this.Logger.LogError("Skipped sending {count} message(s) because the Discord webhook URL is invalid.", embeds.Count);
            return;
        }

        var message = CreateMessage(embeds);

        for (var attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            TimeSpan delay;
            try
            {
                using var response = await this._httpClient.PostAsJsonAsync(validatedUri, message, SerializerOptions, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    // When the rate limit is exhausted, we wait until it resets, before sending the next message.
                    if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0"
                        && GetDelay(response, "X-RateLimit-Reset-After") is { } resetAfter)
                    {
                        await Task.Delay(resetAfter, this._timeProvider, cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    delay = await GetRetryDelayAsync(response, cancellationToken).ConfigureAwait(false);
                    this.Logger.LogDebug("Discord rate limit hit, retrying after {delay}.", delay);
                }
                else if ((int)response.StatusCode >= 500)
                {
                    delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                    this.Logger.LogWarning("Discord returned {statusCode}, retrying after {delay}.", response.StatusCode, delay);
                }
                else if (response.StatusCode == HttpStatusCode.BadRequest)
                {
                    // The URL is fine, but Discord didn't accept the content. Retrying wouldn't help.
                    var body = await ReadCappedBodyAsync(response.Content, MaxErrorBodyBytes, cancellationToken).ConfigureAwait(false);
                    var redactedBody = DiscordSecretRedactor.Redact(body, additionalSecrets: this._webhookSecrets);
                    this.Logger.LogError("Discord rejected the content of {count} message(s): {response}", embeds.Count, redactedBody);
                    return;
                }
                else
                {
                    // E.g. the webhook was deleted. Retrying wouldn't help.
                    this.Logger.LogError("Discord rejected the message with {statusCode}. Is the webhook URL valid?", response.StatusCode);
                    return;
                }
            }
            catch (HttpRequestException ex)
            {
                delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                var error = DiscordSecretRedactor.FormatException(ex, additionalSecrets: this._webhookSecrets);
                this.Logger.LogWarning("Discord isn't reachable, retrying after {delay}: {error}", delay, error);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // The request timed out, see DiscordHttpClient.Timeout.
                delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                var error = DiscordSecretRedactor.FormatException(ex, additionalSecrets: this._webhookSecrets);
                this.Logger.LogWarning("Discord didn't answer in time, retrying after {delay}: {error}", delay, error);
            }

            await Task.Delay(delay, this._timeProvider, cancellationToken).ConfigureAwait(false);
        }

        this.Logger.LogError("Couldn't send {count} message(s) to Discord after {attempts} attempts; they are dropped.", embeds.Count, MaximumAttempts);
    }

    /// <inheritdoc />
    protected override string FormatException(Exception exception)
        => DiscordSecretRedactor.FormatException(exception, additionalSecrets: this._webhookSecrets);

    private static async Task<string> ReadCappedBodyAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[maxBytes + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        var truncated = total > maxBytes;
        var length = truncated ? maxBytes : total;
        var text = Encoding.UTF8.GetString(buffer, 0, length);
        return truncated ? text + "... (truncated)" : text;
    }

    private static WebhookMessage CreateMessage(IReadOnlyList<DiscordEmbed> embeds)
    {
        return new WebhookMessage(
            embeds.Select(embed => new WebhookEmbed(
                embed.Title,
                embed.Description,
                embed.Color,
                embed.TimestampUtc.ToString("O", CultureInfo.InvariantCulture),
                embed.Footer is { } footer ? new WebhookFooter(footer) : null)).ToList(),
            new WebhookAllowedMentions([]));
    }

    private static TimeSpan? GetDelay(HttpResponseMessage response, string headerName)
    {
        if (response.Headers.TryGetValues(headerName, out var values)
            && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(Math.Max(seconds, 0));
        }

        return null;
    }

    /// <summary>
    /// Gets the delay after which a rate limited request can be retried.
    /// Discord sends it in seconds, as decimal number in the body and rounded up in the <c>Retry-After</c> header.
    /// </summary>
    private static async Task<TimeSpan> GetRetryDelayAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<RateLimitResponse>(SerializerOptions, cancellationToken).ConfigureAwait(false);
            if (body?.RetryAfter is { } seconds)
            {
                return TimeSpan.FromSeconds(Math.Max(seconds, 0));
            }
        }
        catch (JsonException)
        {
            // fall back to the header
        }

        return response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
    }

    private sealed record RateLimitResponse(double? RetryAfter);

    private sealed record WebhookMessage(IReadOnlyList<WebhookEmbed> Embeds, WebhookAllowedMentions AllowedMentions);

    private sealed record WebhookEmbed(string Title, string Description, int Color, string Timestamp, WebhookFooter? Footer);

    private sealed record WebhookFooter(string Text);

    /// <summary>
    /// Defines which mentions are allowed. An empty list prevents that texts of players can ping anybody, e.g. with <c>@everyone</c>.
    /// </summary>
    private sealed record WebhookAllowedMentions(IReadOnlyList<string> Parse);
}
