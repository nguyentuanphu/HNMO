// <copyright file="DiscordFormatting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Markdown escaping, timestamps, footers, embed truncation, and chat conversion (§5.3, §5.8).</summary>
public static partial class DiscordFormatting
{
    /// <summary>Prefix prepended to Discord-to-game bridged sender names (§5.8).</summary>
    public const char BridgedSenderPrefix = '@';

    /// <summary>Maximum embed title length (§5.3).</summary>
    public const int MaxTitleLength = 256;

    /// <summary>Maximum embed description length (§5.3).</summary>
    public const int MaxDescriptionLength = 4096;

    /// <summary>Maximum embed footer length (§5.3).</summary>
    public const int MaxFooterLength = 2048;

    private static readonly char[] MarkdownEscapeChars = ['\\', '*', '_', '~', '`', '|', '>', '[', ']', '(', ')', '#'];
    private static readonly char[] InboundStripChars = ['*', '_', '~', '`', '|', '\\'];

    /// <summary>Escapes the 12 Discord markdown characters in <paramref name="text"/> (§5.3).</summary>
    /// <param name="text">The input text.</param>
    /// <returns>The escaped text.</returns>
    public static string EscapeMarkdown(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        if (text.IndexOfAny(MarkdownEscapeChars) < 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (Array.IndexOf(MarkdownEscapeChars, ch) >= 0)
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>Formats a Discord relative timestamp <c>&lt;t:unix:R&gt;</c> (§5.3).</summary>
    /// <param name="utc">The UTC timestamp.</param>
    /// <returns>The Discord timestamp token.</returns>
    public static string RelativeTimestamp(DateTime utc)
        => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:R>";

    /// <summary>Formats a Discord full timestamp <c>&lt;t:unix:f&gt;</c> (§5.3).</summary>
    /// <param name="utc">The UTC timestamp.</param>
    /// <returns>The Discord timestamp token.</returns>
    public static string FullTimestamp(DateTime utc)
        => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:f>";

    /// <summary>Truncates <paramref name="text"/> to <paramref name="maxLength"/> with trailing <c>…</c> (§5.3).</summary>
    /// <param name="text">The text.</param>
    /// <param name="maxLength">The maximum UTF-16 length.</param>
    /// <returns>The truncated text.</returns>
    public static string TruncateWithEllipsis(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= maxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, maxLength - 1), "…");
    }

    /// <summary>Builds the realm-aware embed footer (§5.3, §5.12).</summary>
    /// <param name="seasonLabel">The season label (<c>""</c>, <c>"S9"</c>, <c>"Arena"</c>, <c>"Classic"</c>).</param>
    /// <param name="serverName">The optional server name.</param>
    /// <param name="serverFooterFormat">Localized <c>ServerFooter</c> format (e.g. <c>"Server: {0}"</c>).</param>
    /// <returns>The footer text, or <c>null</c> when both are absent.</returns>
    public static string? BuildFooter(string seasonLabel, string? serverName, string serverFooterFormat = "Server: {0}")
    {
        var serverText = serverName is null
            ? null
            : string.Format(CultureInfo.InvariantCulture, serverFooterFormat, serverName);

        if (string.IsNullOrEmpty(seasonLabel))
        {
            return serverText;
        }

        if (serverText is null)
        {
            return seasonLabel;
        }

        return $"[{seasonLabel}] {serverText}";
    }

    /// <summary>Builds the <c>@</c>-prefixed bridged sender name capped at 10 UTF-16 chars (§5.8).</summary>
    /// <param name="characterName">The character name.</param>
    /// <returns>The bridged sender name.</returns>
    public static string FormatBridgedSender(string characterName)
    {
        var combined = BridgedSenderPrefix + (characterName ?? string.Empty);
        return combined.Length <= 10 ? combined : combined[..10];
    }

    /// <summary>Formats an outbound game-to-Discord chat line (§5.8).</summary>
    /// <param name="sender">The sender name.</param>
    /// <param name="message">The message text.</param>
    /// <returns>The formatted markdown line.</returns>
    public static string ToDiscordChatLine(string sender, string message)
        => $"**{EscapeMarkdown(sender)}**: {EscapeMarkdown(message)}";

    /// <summary>Converts inbound Discord text to sanitized in-game chat text (§5.8).</summary>
    /// <param name="raw">The raw Discord message.</param>
    /// <param name="maximumLength">Maximum output length (clamped >= 1).</param>
    /// <returns>The sanitized game chat text.</returns>
    public static string ToGameChatText(string? raw, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var max = Math.Max(maximumLength, 1);
        var text = CustomEmojiRegex().Replace(raw, ":$1:");
        text = MentionRegex().Replace(text, string.Empty);
        text = text.Replace("@everyone", string.Empty, StringComparison.Ordinal)
                   .Replace("@here", string.Empty, StringComparison.Ordinal);

        var sb = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text)
        {
            if (Array.IndexOf(InboundStripChars, ch) >= 0)
            {
                continue;
            }

            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned.Length > max)
        {
            cleaned = cleaned[..max].TrimEnd();
        }

        return cleaned;
    }

    [GeneratedRegex(@"<a?:(\w+):\d+>")]
    private static partial Regex CustomEmojiRegex();

    [GeneratedRegex(@"<(@[!&]?|#)\d+>")]
    private static partial Regex MentionRegex();
}
