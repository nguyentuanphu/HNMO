// <copyright file="DiscordBotToken.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Globalization;
using System.Text;

/// <summary>Bot token parser and OAuth2 invite URL builder (§5.5).</summary>
public static class DiscordBotToken
{
    /// <summary>Required bot permissions bitmask (<c>8858463312</c>).</summary>
    public const long InvitePermissionsBitmask = 8858463312L;

    /// <summary>Extracts the Discord application ID from the first segment of <paramref name="token"/>.</summary>
    /// <param name="token">The Discord bot token.</param>
    /// <returns>The application ID, or <c>null</c> if invalid.</returns>
    public static ulong? GetApplicationId(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Trim().Split('.');
        if (parts.Length != 3 || string.IsNullOrEmpty(parts[0]))
        {
            return null;
        }

        try
        {
            var base64 = parts[0].Replace('-', '+').Replace('_', '/');
            var pad = (4 - (base64.Length % 4)) % 4;
            if (pad > 0)
            {
                base64 = base64.PadRight(base64.Length + pad, '=');
            }

            var bytes = Convert.FromBase64String(base64);
            var ascii = Encoding.ASCII.GetString(bytes);
            return ulong.TryParse(ascii, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? id
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Builds the OAuth2 bot invite URL for <paramref name="applicationId"/> (§5.5).</summary>
    /// <param name="applicationId">The Discord application ID.</param>
    /// <returns>The invite URL.</returns>
    public static string CreateInviteUrl(ulong applicationId)
        => $"https://discord.com/oauth2/authorize?client_id={applicationId}&scope=bot+applications.commands&permissions={InvitePermissionsBitmask}";
}
