// <copyright file="DiscordSecretRedactor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Text.RegularExpressions;

/// <summary>
/// Redacts Discord webhook URLs, webhook tokens, and bot tokens from diagnostics, errors, and logs (OQ-9).
/// </summary>
public static partial class DiscordSecretRedactor
{
    /// <summary>Replacement placeholder inserted where a secret was removed.</summary>
    public const string Placeholder = "[REDACTED]";

    /// <summary>Replacement placeholder inserted where a webhook URL was removed.</summary>
    public const string WebhookPlaceholder = "https://discord.com/api/webhooks/[REDACTED]";

    /// <summary>
    /// Redacts webhook URLs, bot token patterns, and any explicitly supplied secret values from <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The source message or exception text.</param>
    /// <param name="secrets">Optional exact secret strings (such as active webhook URLs or bot tokens).</param>
    /// <returns>The sanitized text.</returns>
    public static string Redact(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        foreach (var secret in secrets)
        {
            if (string.IsNullOrWhiteSpace(secret))
            {
                continue;
            }

            result = result.Replace(secret, Placeholder, StringComparison.Ordinal);
            var trimmed = secret.Trim();
            if (!string.Equals(trimmed, secret, StringComparison.Ordinal))
            {
                result = result.Replace(trimmed, Placeholder, StringComparison.Ordinal);
            }

            if (TryExtractWebhookToken(trimmed, out var webhookToken) && webhookToken.Length >= 4)
            {
                result = result.Replace(webhookToken, Placeholder, StringComparison.Ordinal);
            }
        }

        result = WebhookUrlRegex().Replace(result, WebhookPlaceholder);
        result = BotAuthHeaderRegex().Replace(result, "$1[REDACTED]");
        result = BotTokenShapeRegex().Replace(result, Placeholder);
        return result;
    }

    /// <summary>
    /// Formats an exception message safely with webhook URLs and bot tokens stripped.
    /// </summary>
    /// <param name="exception">The exception to format.</param>
    /// <param name="secrets">Optional exact secret strings.</param>
    /// <returns>A redacted single-line message.</returns>
    public static string Redact(Exception exception, params string?[] secrets)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Redact(exception.Message, secrets);
    }

    private static bool TryExtractWebhookToken(string value, out string token)
    {
        token = string.Empty;
        const string marker = "/api/webhooks/";
        var idx = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        var tail = value[(idx + marker.Length)..];
        var slashIdx = tail.IndexOf('/');
        if (slashIdx < 0 || slashIdx + 1 >= tail.Length)
        {
            return false;
        }

        var rest = tail[(slashIdx + 1)..];
        var end = rest.IndexOfAny(['/', '?', '#', ' ', '\t', '\r', '\n']);
        token = end < 0 ? rest : rest[..end];
        return token.Length > 0;
    }

    [GeneratedRegex(@"https?://[^\s/""'<>]+/api/webhooks/[^\s?&#""'<>]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebhookUrlRegex();

    [GeneratedRegex(@"(Bot\s+)[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BotAuthHeaderRegex();

    [GeneratedRegex(@"[A-Za-z0-9_-]{18,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex BotTokenShapeRegex();
}
