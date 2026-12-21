// <copyright file="DiscordMarkdown.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Shared embed color constants, Discord markdown escaping, and Discord timestamp helpers.
/// </summary>
public static class DiscordMarkdown
{
    /// <summary>Blue color used for events, command answers, tests, and DMs (0x3498DB).</summary>
    public const int EventColor = 0x3498DB;

    /// <summary>Orange color used for Castle Siege and GM staff alerts (0xE67E22).</summary>
    public const int CastleSiegeColor = 0xE67E22;

    /// <summary>Green color used for rare drops and online server status (0x2ECC71).</summary>
    public const int RareDropColor = 0x2ECC71;

    /// <summary>Red color used for boss kills and offline server status (0xE74C3C).</summary>
    public const int BossKillColor = 0xE74C3C;

    /// <summary>Yellow color used for milestones and default community highlights (0xF1C40F).</summary>
    public const int MilestoneColor = 0xF1C40F;

    /// <summary>Purple color used for global notices and GM announcements (0x9B59B6).</summary>
    public const int NoticeColor = 0x9B59B6;

    /// <summary>
    /// Escapes the 12 Discord markdown characters (<c>\*_~`|&gt;[]()#</c>) by prefixing each with a backslash.
    /// </summary>
    /// <param name="text">Input text.</param>
    /// <returns>The escaped text.</returns>
    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (IsEscapable(ch))
            {
                builder.Append('\\');
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Formats a UTC timestamp as a Discord relative timestamp (<c>&lt;t:unix:R&gt;</c>).
    /// </summary>
    /// <param name="timestampUtc">Timestamp (kind forced to UTC before conversion).</param>
    /// <returns>Discord timestamp markup.</returns>
    public static string RelativeTimestamp(DateTime timestampUtc) =>
        $"<t:{ToUnixSeconds(timestampUtc)}:R>";

    /// <summary>
    /// Formats a UTC timestamp as a Discord full date/time timestamp (<c>&lt;t:unix:f&gt;</c>).
    /// </summary>
    /// <param name="timestampUtc">Timestamp (kind forced to UTC before conversion).</param>
    /// <returns>Discord timestamp markup.</returns>
    public static string FullTimestamp(DateTime timestampUtc) =>
        $"<t:{ToUnixSeconds(timestampUtc)}:f>";

    /// <summary>
    /// Converts a timestamp to floored Unix seconds with kind normalized to UTC.
    /// </summary>
    /// <param name="timestampUtc">Input timestamp.</param>
    /// <returns>Unix epoch seconds.</returns>
    public static long ToUnixSeconds(DateTime timestampUtc)
    {
        var utc = DateTime.SpecifyKind(timestampUtc, DateTimeKind.Utc);
        return new DateTimeOffset(utc).ToUnixTimeSeconds();
    }

    private static bool IsEscapable(char ch) => ch is '\\' or '*' or '_' or '~' or '`' or '|' or '>' or '[' or ']' or '(' or ')' or '#';
}
