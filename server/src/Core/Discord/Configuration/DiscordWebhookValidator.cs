// <copyright file="DiscordWebhookValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Validates Discord webhook URLs against strict HTTPS, host, and path allowlists (OQ-1).
/// </summary>
public static class DiscordWebhookValidator
{
    private const string RequiredPathPrefix = "/api/webhooks/";

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com",
        "discordapp.com",
        "ptb.discord.com",
        "canary.discord.com",
    };

    /// <summary>
    /// Determines whether <paramref name="url"/> is an allowed Discord HTTPS webhook endpoint.
    /// </summary>
    /// <param name="url">The candidate webhook URL.</param>
    /// <param name="uri">When returning <see langword="true"/>, the validated absolute URI.</param>
    /// <returns><see langword="true"/> when safe to save and invoke; otherwise <see langword="false"/>.</returns>
    public static bool TryValidate(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo) || !parsed.IsDefaultPort)
        {
            return false;
        }

        if (!AllowedHosts.Contains(parsed.DnsSafeHost))
        {
            return false;
        }

        if (!parsed.AbsolutePath.StartsWith(RequiredPathPrefix, StringComparison.OrdinalIgnoreCase)
            || parsed.AbsolutePath.Length <= RequiredPathPrefix.Length)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>
    /// Determines whether <paramref name="url"/> is an allowed Discord HTTPS webhook endpoint.
    /// </summary>
    /// <param name="url">The candidate webhook URL.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? url) => TryValidate(url, out _);
}
