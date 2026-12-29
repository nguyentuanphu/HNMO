// <copyright file="DiscordWebhookValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Webhook SSRF allowlist validation (<c>OQ-1</c>) and secret redaction (<c>OQ-9</c>).</summary>
public static class DiscordWebhookValidator
{
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com",
        "discordapp.com",
        "ptb.discord.com",
        "canary.discord.com",
    };

    /// <summary>Returns <c>true</c> iff <paramref name="url"/> is an HTTPS Discord webhook URL.</summary>
    /// <param name="url">The candidate URL.</param>
    /// <returns><c>true</c> when allowed.</returns>
    public static bool IsValidWebhookUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !AllowedHosts.Contains(uri.Host))
        {
            return false;
        }

        const string Prefix = "/api/webhooks/";
        if (!uri.AbsolutePath.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var segments = uri.AbsolutePath[Prefix.Length..].Split('/');
        return segments.Length == 2
            && segments[0].Length > 0
            && segments[0].All(char.IsAsciiDigit)
            && segments[1].Length > 0;
    }

    /// <summary>Redacts known secrets (bot token and webhook URLs/tokens) from <paramref name="text"/> (§8.2).</summary>
    /// <param name="text">The text to sanitize.</param>
    /// <param name="secrets">Secret values to replace with <c>[REDACTED]</c>.</param>
    /// <returns>The sanitized text.</returns>
    public static string RedactSecrets(string? text, IEnumerable<string?>? secrets = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        if (secrets is not null)
        {
            foreach (var secret in secrets)
            {
                if (!string.IsNullOrWhiteSpace(secret))
                {
                    result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
                }
            }
        }

        return result;
    }
}
