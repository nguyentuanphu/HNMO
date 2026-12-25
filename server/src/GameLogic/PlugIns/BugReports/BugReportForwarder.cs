// <copyright file="BugReportForwarder.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BugReports;

using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

/// <summary>
/// Sends a bug report to the HNMO developer's Discord channel (the webhook link the developer gives each server's owner).
/// Only the report and its technical details go: no login, e-mail, IP or password; the character only when the owner
/// allows it. The server is named by its license.
/// </summary>
public static partial class BugReportForwarder
{
    private const string WebhookPathPrefix = "/api/webhooks/";
    private const string RedactedPlaceholder = "<redacted>";
    private const int MinimumExactSecretLength = 8;
    private const int RedactTimeoutMilliseconds = 250;

    private static readonly HashSet<string> AllowedWebhookHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com",
        "discordapp.com",
        "ptb.discord.com",
        "canary.discord.com",
    };

    private static readonly HttpClient DefaultClient = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Builds the Discord message of a report.</summary>
    /// <param name="report">The report.</param>
    /// <param name="licensee">Whom the server's license is for.</param>
    /// <param name="shareCharacter">Whether to name the character.</param>
    /// <returns>The message (Discord webhook JSON).</returns>
    public static JsonObject BuildMessage(BugReport report, string? licensee, bool shareCharacter)
    {
        ArgumentNullException.ThrowIfNull(report);
        var fields = new JsonArray
        {
            Field("Server", string.IsNullOrWhiteSpace(licensee) ? "unlicensed" : licensee),
            Field("Game server", report.Server),
            Field("Place", report.Place),
            Field("Status", report.Status.ToString()),
        };
        if (shareCharacter && report.Character.Length > 0)
        {
            fields.Add(Field("Character", report.Character));
        }

        if (report.Info.Length > 0)
        {
            fields.Add(Field("Details", Cut(report.Info, 1000), inline: false));
        }

        if (!string.IsNullOrWhiteSpace(report.Reply))
        {
            fields.Add(Field("Owner's answer", Cut(report.Reply, 1000), inline: false));
        }

        return new JsonObject
        {
            ["username"] = "HNMO bug reports",
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
            ["embeds"] = new JsonArray
            {
                new JsonObject
                {
                    ["title"] = Cut($"[{report.Category}] {report.Id} · {licensee ?? "unlicensed"}", 250),
                    ["description"] = Cut(report.Text, 3500),
                    ["timestamp"] = report.CreatedUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                    ["fields"] = fields,
                },
            },
        };
    }

    /// <summary>Checks that a link is a Discord webhook (nothing else is posted to).</summary>
    /// <param name="url">The link.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsDiscordWebhook(string? url) => TryValidateDiscordWebhook(url, out _);

    /// <summary>Validates a Discord webhook URL strictly against the allowed hosts, scheme, port, and path rules.</summary>
    /// <param name="url">The link to validate.</param>
    /// <param name="webhookUri">The validated absolute HTTPS URI when this method returns <c>true</c>.</param>
    /// <returns><c>true</c> if <paramref name="url"/> is a valid Discord webhook URL; otherwise <c>false</c>.</returns>
    public static bool TryValidateDiscordWebhook(string? url, out Uri? webhookUri)
    {
        webhookUri = null;
        if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl))
        {
            return false;
        }

        var trimmed = url.Trim();
        if (trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort
            || uri.HostNameType != UriHostNameType.Dns
            || !AllowedWebhookHosts.Contains(uri.Host)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var schemeEnd = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return false;
        }

        var authorityStart = schemeEnd + 3;
        var pathStart = trimmed.IndexOf('/', authorityStart);
        if (pathStart < 0)
        {
            return false;
        }

        var authority = trimmed[authorityStart..pathStart];
        if (authority.Contains('@', StringComparison.Ordinal)
            || authority.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var queryStart = trimmed.IndexOf('?', pathStart);
        var rawInputPath = queryStart >= 0 ? trimmed[pathStart..queryStart] : trimmed[pathStart..];
        if (!rawInputPath.StartsWith(WebhookPathPrefix, StringComparison.Ordinal)
            || !string.Equals(uri.AbsolutePath, rawInputPath, StringComparison.Ordinal)
            || rawInputPath.Contains("..", StringComparison.Ordinal)
            || rawInputPath.Contains("%2e", StringComparison.OrdinalIgnoreCase)
            || rawInputPath.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || rawInputPath.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = rawInputPath[WebhookPathPrefix.Length..].Split('/');
        if (segments.Length != 2
            || !IsSafeWebhookSegment(segments[0])
            || !IsSafeWebhookSegment(segments[1]))
        {
            return false;
        }

        webhookUri = uri;
        return true;
    }

    /// <summary>Posts a report to the developer's Discord.</summary>
    /// <param name="webhookUrl">The webhook link.</param>
    /// <param name="report">The report.</param>
    /// <param name="licensee">Whom the server's license is for.</param>
    /// <param name="shareCharacter">Whether to name the character.</param>
    /// <param name="client">The HTTP client (tests); a shared one by default.</param>
    /// <returns>Whether Discord took it, and an error.</returns>
    public static async Task<(bool Ok, string? Error)> SendAsync(string webhookUrl, BugReport report, string? licensee, bool shareCharacter, HttpClient? client = null)
    {
        if (!TryValidateDiscordWebhook(webhookUrl, out var webhookUri) || webhookUri is null)
        {
            return (false, "The developer's link isn't a Discord webhook link.");
        }

        try
        {
            using var response = await (client ?? DefaultClient).PostAsJsonAsync(webhookUri, BuildMessage(report, licensee, shareCharacter)).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? (true, null) : (false, $"Discord answered {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, RedactError(ex.Message, webhookUrl, webhookUri));
        }
    }

    private static string RedactError(string? message, string rawWebhookUrl, Uri validatedUri)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var secrets = new List<string>();
        AddSecret(secrets, rawWebhookUrl.Trim());
        AddSecret(secrets, validatedUri.OriginalString.Trim());
        if (validatedUri.AbsolutePath.StartsWith(WebhookPathPrefix, StringComparison.Ordinal))
        {
            foreach (var segment in validatedUri.AbsolutePath[WebhookPathPrefix.Length..].Split('/'))
            {
                AddSecret(secrets, segment);
            }
        }

        secrets.Sort(static (a, b) => b.Length.CompareTo(a.Length));
        var result = message;
        foreach (var secret in secrets)
        {
            result = result.Replace(secret, RedactedPlaceholder, StringComparison.Ordinal);
        }

        try
        {
            return WebhookRedactionPattern().Replace(result, RedactedPlaceholder);
        }
        catch (RegexMatchTimeoutException)
        {
            return RedactedPlaceholder;
        }
    }

    private static void AddSecret(List<string> secrets, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && value.Length >= MinimumExactSecretLength
            && !secrets.Contains(value, StringComparer.Ordinal))
        {
            secrets.Add(value);
        }
    }

    [GeneratedRegex(@"(?:https?(?::|%3a)(?:/|\\/|%2f){2}(?:[A-Za-z0-9._-]+(?::[A-Za-z0-9._-]*)?@)?[A-Za-z0-9.-]+(?::\d{1,5})?)?(?:/|\\/|%2f)api(?:/|\\/|%2f)(?:v\d+(?:/|\\/|%2f))?webhooks(?:/|\\/|%2f)(?:\\/|[^\s""'<>)\]}\\.,;])+(?:[.,;]+(?:\\/|[^\s""'<>)\]}\\.,;])+)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RedactTimeoutMilliseconds)]
    private static partial Regex WebhookRedactionPattern();

    private static bool IsSafeWebhookSegment(string segment) =>
        segment.Length > 0
        && segment is not "." and not ".."
        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static JsonObject Field(string name, string value, bool inline = true) =>
        new() { ["name"] = name, ["value"] = string.IsNullOrWhiteSpace(value) ? "-" : Cut(value, 1000), ["inline"] = inline };

    private static string Cut(string? text, int max) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= max ? text : text[..(max - 1)] + "…";
}
