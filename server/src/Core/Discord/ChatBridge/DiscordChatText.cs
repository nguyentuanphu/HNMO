// <copyright file="DiscordChatText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Text.RegularExpressions;

/// <summary>
/// Converts chat text bidirectionally between Discord and the game according to spec §5.8.
/// </summary>
public static partial class DiscordChatText
{
    /// <summary>
    /// Formats a game chat message for display on Discord (<c>**&lt;EscapedSender&gt;**: &lt;EscapedMessage&gt;</c>).
    /// </summary>
    /// <param name="sender">In-game character name.</param>
    /// <param name="message">Raw message text.</param>
    /// <returns>Formatted Discord message line.</returns>
    public static string ToDiscord(string sender, string message) =>
        $"**{DiscordMarkdown.Escape(sender)}**: {DiscordMarkdown.Escape(message)}";

    /// <summary>
    /// Sanitizes and bounds a Discord message for injection into the game chat (spec §5.8 6-step pipeline).
    /// </summary>
    /// <param name="text">Raw Discord message text.</param>
    /// <param name="maxLength">Maximum output length (clamped to at least 0; values &lt;= 0 return empty string).</param>
    /// <returns>Sanitized game chat text.</returns>
    public static string ToGame(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        // 1. Replace custom emojis <a?:name:id> with :name:.
        var step = CustomEmojiRegex().Replace(text, ":$1:");

        // 2. Strip user/role/channel mentions and literal @everyone / @here (case-sensitive).
        step = MentionRegex().Replace(step, string.Empty);
        step = step.Replace("@everyone", string.Empty, StringComparison.Ordinal)
                   .Replace("@here", string.Empty, StringComparison.Ordinal);

        // 3. Collapse control chars and whitespace into single ASCII space (no leading space),
        // 4. stripping markdown/escape characters (* _ ~ ` | \).
        var builder = new StringBuilder(step.Length);
        var pendingSpace = false;
        foreach (var ch in step)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (builder.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (ch is '*' or '_' or '~' or '`' or '|' or '\\')
            {
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        // 5. Trim leading/trailing whitespace.
        var cleaned = builder.ToString().Trim();

        // 6. Truncate to maxLength and trim trailing whitespace.
        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd();
        }

        return cleaned;
    }

    [GeneratedRegex(@"<a?:(\w+):\d+>", RegexOptions.CultureInvariant)]
    private static partial Regex CustomEmojiRegex();

    [GeneratedRegex(@"<(@[!&]?|#)\d+>", RegexOptions.CultureInvariant)]
    private static partial Regex MentionRegex();
}
