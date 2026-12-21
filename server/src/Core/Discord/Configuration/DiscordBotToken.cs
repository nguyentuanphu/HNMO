// <copyright file="DiscordBotToken.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;

/// <summary>
/// Helpers for parsing Discord bot tokens and building OAuth2 bot invite URLs.
/// </summary>
public static class DiscordBotToken
{
    /// <summary>
    /// Required Discord permissions bitmask:
    /// ViewChannel | SendMessages | EmbedLinks | ReadMessageHistory | AddReactions |
    /// ManageChannels | ManageRoles | ManageEvents | ManageMessages = 8858463312.
    /// </summary>
    public const ulong RequiredPermissions =
        (1UL << 10)
        | (1UL << 11)
        | (1UL << 14)
        | (1UL << 16)
        | (1UL << 6)
        | (1UL << 4)
        | (1UL << 28)
        | (1UL << 33)
        | (1UL << 13);

    /// <summary>
    /// Extracts the application snowflake ID from the first base64url segment of a Discord bot token.
    /// </summary>
    /// <param name="token">The raw bot token.</param>
    /// <returns>The parsed application ID, or <see langword="null"/> if malformed.</returns>
    public static ulong? GetApplicationId(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length != 3 || string.IsNullOrEmpty(parts[0]))
        {
            return null;
        }

        var base64 = parts[0].Replace('-', '+').Replace('_', '/');
        var padding = (4 - (base64.Length % 4)) % 4;
        if (padding > 0)
        {
            base64 = base64.PadRight(base64.Length + padding, '=');
        }

        try
        {
            var decoded = Convert.FromBase64String(base64);
            var text = Encoding.ASCII.GetString(decoded);
            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var applicationId)
                ? applicationId
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Builds the OAuth2 invite URL for the specified Discord application ID.
    /// </summary>
    /// <param name="applicationId">The Discord application snowflake ID.</param>
    /// <returns>The invite URL with <c>bot+applications.commands</c> scopes and <see cref="RequiredPermissions"/>.</returns>
    public static string CreateInviteUrl(ulong applicationId) =>
        $"https://discord.com/oauth2/authorize?client_id={applicationId}&scope=bot+applications.commands&permissions={RequiredPermissions}";
}
