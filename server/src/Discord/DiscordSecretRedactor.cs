// <copyright file="DiscordSecretRedactor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Text.RegularExpressions;

/// <summary>
/// Redacts Discord webhook URLs/paths and bot tokens from log and UI error messages.
/// </summary>
public static partial class DiscordSecretRedactor
{
    /// <summary>
    /// The placeholder replacing redacted Discord secrets.
    /// </summary>
    public const string Placeholder = "<redacted>";

    /// <summary>
    /// Minimum length for exact configured secret replacement so short words in tests or messages are not mangled.
    /// </summary>
    private const int MinimumExactSecretLength = 8;

    /// <summary>
    /// Redacts Discord webhook URLs/paths and bot tokens from <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text to sanitize.</param>
    /// <param name="configuredBotToken">The configured bot token, if any.</param>
    /// <param name="additionalSecrets">Optional additional secrets such as configured webhook URLs.</param>
    /// <returns>The sanitized text.</returns>
    public static string Redact(string? text, string? configuredBotToken = null, IEnumerable<string?>? additionalSecrets = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = text;
        if (!string.IsNullOrWhiteSpace(configuredBotToken))
        {
            var trimmed = configuredBotToken.Trim();
            if (trimmed.Length >= MinimumExactSecretLength)
            {
                result = result.Replace(trimmed, Placeholder, StringComparison.Ordinal);
            }
        }

        if (additionalSecrets is not null)
        {
            foreach (var secret in additionalSecrets)
            {
                if (string.IsNullOrWhiteSpace(secret))
                {
                    continue;
                }

                var trimmed = secret.Trim();
                if (trimmed.Length >= MinimumExactSecretLength)
                {
                    result = result.Replace(trimmed, Placeholder, StringComparison.Ordinal);
                }
            }
        }

        result = WebhookPattern().Replace(result, Placeholder);
        result = BotAuthorizationHeaderPattern().Replace(result, "$1" + Placeholder);
        result = MfaTokenPattern().Replace(result, Placeholder);
        result = BotTokenPattern().Replace(result, static match =>
        {
            var part2 = match.Groups[2].Value;
            var part3 = match.Groups[3].Value;
            if ((part2.Length >= 5 && part3.Length >= 25) || DiscordBotToken.GetApplicationId(match.Value) is not null)
            {
                return Placeholder;
            }

            return match.Value;
        });

        return result;
    }

    /// <summary>
    /// Formats an exception type and message chain with Discord secrets redacted.
    /// </summary>
    /// <param name="exception">The exception to format.</param>
    /// <param name="configuredBotToken">The configured bot token, if any.</param>
    /// <param name="additionalSecrets">Optional additional secrets such as configured webhook URLs.</param>
    /// <returns>The redacted diagnostic string.</returns>
    public static string FormatException(Exception exception, string? configuredBotToken = null, IEnumerable<string?>? additionalSecrets = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var parts = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            parts.Add($"{current.GetType().Name}: {current.Message}");
        }

        return Redact(string.Join(" --> ", parts), configuredBotToken, additionalSecrets);
    }

    [GeneratedRegex(@"(?:https?://[^\s""'<>)\]}]+)?/api/webhooks/(?:[^\s""'<>)\]}]*[^\s""'<>)\]}.,;]|[^\s""'<>)\]}]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebhookPattern();

    [GeneratedRegex(@"(Authorization\s*[:=]\s*Bot\s+)[^\s""'<>)\]}]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BotAuthorizationHeaderPattern();

    [GeneratedRegex(@"\bmfa\.[A-Za-z0-9_-]{20,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex MfaTokenPattern();

    [GeneratedRegex(@"\b([A-Za-z0-9_-]{16,})\.([A-Za-z0-9_-]{3,})\.([A-Za-z0-9_-]{3,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex BotTokenPattern();
}
