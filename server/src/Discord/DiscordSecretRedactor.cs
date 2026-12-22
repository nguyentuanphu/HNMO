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

    private const int RegexTimeoutMilliseconds = 250;

    /// <summary>
    /// Redacts Discord webhook URLs/paths and bot tokens from <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text to sanitize.</param>
    /// <param name="configuredBotToken">The configured bot token, if any.</param>
    /// <param name="additionalSecrets">Optional additional secrets such as configured webhook URLs and token segments.</param>
    /// <returns>The sanitized text.</returns>
    public static string Redact(string? text, string? configuredBotToken = null, IEnumerable<string?>? additionalSecrets = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = text;
        var exactSecrets = CollectExactSecrets(configuredBotToken, additionalSecrets);
        foreach (var secret in exactSecrets)
        {
            result = result.Replace(secret, Placeholder, StringComparison.Ordinal);
        }

        return ApplyPatternsFailClosed(result);
    }

    /// <summary>
    /// Expands webhook URLs to include both the full URL and any extracted webhook ID/token segments.
    /// </summary>
    /// <param name="webhookUrls">The configured webhook URLs.</param>
    /// <returns>The expanded secret values suitable for passing to <see cref="Redact"/>.</returns>
    public static IEnumerable<string?> ExpandWebhookSecrets(IEnumerable<string?>? webhookUrls)
    {
        if (webhookUrls is null)
        {
            yield break;
        }

        foreach (var raw in webhookUrls)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            yield return trimmed;
            if (TryExtractWebhookSegments(trimmed, out var id, out var token))
            {
                if (id.Length >= MinimumExactSecretLength)
                {
                    yield return id;
                }

                if (token.Length >= MinimumExactSecretLength)
                {
                    yield return token;
                }
            }
        }
    }

    /// <summary>
    /// Formats an exception type and message chain (including <see cref="AggregateException.InnerExceptions"/>) with Discord secrets redacted.
    /// </summary>
    /// <param name="exception">The exception to format.</param>
    /// <param name="configuredBotToken">The configured bot token, if any.</param>
    /// <param name="additionalSecrets">Optional additional secrets such as configured webhook URLs and token segments.</param>
    /// <returns>The redacted diagnostic string.</returns>
    public static string FormatException(Exception exception, string? configuredBotToken = null, IEnumerable<string?>? additionalSecrets = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var parts = new List<string>();
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        CollectExceptionParts(exception, parts, visited);
        return Redact(string.Join(" --> ", parts), configuredBotToken, additionalSecrets);
    }

    /// <summary>
    /// Applies redaction regex patterns using a fail-closed fallback if matching times out.
    /// </summary>
    /// <param name="input">The input string after exact secret replacement.</param>
    /// <param name="applyRegex">Optional regex callback override used by unit tests to simulate timeout.</param>
    /// <returns>The sanitized text, or <see cref="Placeholder"/> on timeout.</returns>
    internal static string ApplyPatternsFailClosed(string input, Func<string, string>? applyRegex = null)
    {
        try
        {
            return applyRegex is not null ? applyRegex(input) : ApplyAllPatterns(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return Placeholder;
        }
    }

    private static string ApplyAllPatterns(string input)
    {
        var result = WebhookPattern().Replace(input, Placeholder);
        result = AuthorizationHeaderPattern().Replace(result, "$1" + Placeholder);
        result = BareBotTokenPattern().Replace(result, "$1" + Placeholder);
        result = MfaTokenPattern().Replace(result, Placeholder);
        result = BotTokenPattern().Replace(result, static match =>
            DiscordBotToken.GetApplicationId(match.Value) is not null
                ? Placeholder
                : match.Value);
        return result;
    }

    private static List<string> CollectExactSecrets(string? configuredBotToken, IEnumerable<string?>? additionalSecrets)
    {
        var list = new List<string>();
        AddSecret(list, configuredBotToken);
        if (additionalSecrets is not null)
        {
            foreach (var secret in additionalSecrets)
            {
                AddSecret(list, secret);
            }
        }

        if (list.Count > 1)
        {
            // Replace full URLs before extracted token segments so partial placeholders do not break URL matching.
            list.Sort(static (a, b) => b.Length.CompareTo(a.Length));
        }

        return list;
    }

    private static void AddSecret(List<string> list, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length >= MinimumExactSecretLength && !list.Contains(trimmed, StringComparer.Ordinal))
        {
            list.Add(trimmed);
        }
    }

    private static bool TryExtractWebhookSegments(string text, out string id, out string token)
    {
        id = string.Empty;
        token = string.Empty;
        try
        {
            var match = WebhookSecretExtractPattern().Match(text);
            if (!match.Success)
            {
                return false;
            }

            id = match.Groups[1].Value;
            token = match.Groups[2].Value;
            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static void CollectExceptionParts(Exception exception, List<string> parts, HashSet<Exception> visited)
    {
        if (!visited.Add(exception))
        {
            return;
        }

        parts.Add($"{exception.GetType().Name}: {exception.Message}");
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                if (inner is not null)
                {
                    CollectExceptionParts(inner, parts, visited);
                }
            }
        }
        else if (exception.InnerException is { } inner)
        {
            CollectExceptionParts(inner, parts, visited);
        }
    }

    [GeneratedRegex(@"(?:https?(?::|%3a)(?:/|\\/|%2f){2}(?:[A-Za-z0-9._-]+(?::[A-Za-z0-9._-]*)?@)?[A-Za-z0-9.-]+(?::\d{1,5})?)?(?:/|\\/|%2f)api(?:/|\\/|%2f)(?:v\d+(?:/|\\/|%2f))?webhooks(?:/|\\/|%2f)(?:\\/|[^\s""'<>)\]}\\.,;])+(?:[.,;]+(?:\\/|[^\s""'<>)\]}\\.,;])+)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex WebhookPattern();

    [GeneratedRegex(@"(?:/|\\/|%2f)api(?:/|\\/|%2f)(?:v\d+(?:/|\\/|%2f))?webhooks(?:/|\\/|%2f)([^/\s""'<>)\]}\\?#&%]+)(?:/|\\/|%2f)([^/\s""'<>)\]}\\?#&%]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex WebhookSecretExtractPattern();

    [GeneratedRegex(@"((?:\\?[""'])?(?:Proxy-)?Authorization(?:\\?[""'])?\s*[:=]\s*(?:\\?[""'])?(?:Bot|Bearer|Basic)\s+)(?:(?!\\[""'])[^\s""'<>)\]},;])+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex AuthorizationHeaderPattern();

    [GeneratedRegex(@"(\bBot\s+)(?=[A-Za-z0-9._-]{16,}\b)(?:(?=[A-Za-z0-9._-]*[0-9._-])|(?=[A-Za-z0-9._-]{24,}))[A-Za-z0-9._-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex BareBotTokenPattern();

    [GeneratedRegex(@"\bmfa\.[A-Za-z0-9_-]{20,}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex MfaTokenPattern();

    [GeneratedRegex(@"\b([A-Za-z0-9_-]{16,})\.([A-Za-z0-9_-]{3,})\.([A-Za-z0-9_-]{3,})\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: RegexTimeoutMilliseconds)]
    private static partial Regex BotTokenPattern();
}
