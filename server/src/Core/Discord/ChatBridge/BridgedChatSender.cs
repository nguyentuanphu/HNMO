// <copyright file="BridgedChatSender.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Helpers for the <c>@</c>-prefixed sender name convention used by bridged Discord-to-game chat messages.
/// </summary>
public static class BridgedChatSender
{
    /// <summary>Prefix prepended to every Discord-originated sender name inside the game.</summary>
    public const char Prefix = '@';

    /// <summary>Maximum UTF-16 length of a formatted in-game sender name including the prefix.</summary>
    public const int MaxSenderLength = 10;

    /// <summary>
    /// Formats a character name as a bridged sender name (<c>@&lt;name&gt;</c>, truncated to 10 UTF-16 chars).
    /// </summary>
    /// <param name="characterName">The character name.</param>
    /// <returns>The prefixed sender name.</returns>
    public static string Format(string characterName)
    {
        ArgumentNullException.ThrowIfNull(characterName);
        var full = $"{Prefix}{characterName}";
        return full.Length <= MaxSenderLength ? full : full[..MaxSenderLength];
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="senderName"/> represents a bridged sender
    /// (starts with <c>@</c> and has at least one additional character).
    /// </summary>
    /// <param name="senderName">Candidate sender name.</param>
    /// <returns>Whether the sender name is a valid bridged sender.</returns>
    public static bool IsBridged(string? senderName) =>
        !string.IsNullOrEmpty(senderName)
        && senderName.Length > 1
        && senderName[0] == Prefix;

    /// <summary>
    /// Strips the leading <c>@</c> prefix when <see cref="IsBridged"/> is true; otherwise returns input unchanged.
    /// </summary>
    /// <param name="senderName">Sender name.</param>
    /// <returns>Unprefixed name or original value.</returns>
    public static string StripPrefix(string senderName) =>
        IsBridged(senderName) ? senderName[1..] : senderName;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> does not contain the reserved <c>@</c> prefix character.
    /// </summary>
    /// <param name="name">Candidate character name.</param>
    /// <returns>Whether <c>@</c> is absent.</returns>
    public static bool IsAllowedInCharacterName(string? name) =>
        !string.IsNullOrEmpty(name) && !name.Contains(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Validates a character name against the reserved <c>@</c> rule and optional regex pattern.
    /// </summary>
    /// <param name="name">Candidate character name.</param>
    /// <param name="regexPattern">Optional validation regex pattern.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool IsValidCharacterName(string? name, string? regexPattern = null)
    {
        if (!IsAllowedInCharacterName(name))
        {
            return false;
        }

        return string.IsNullOrEmpty(regexPattern)
            || System.Text.RegularExpressions.Regex.IsMatch(name!, regexPattern);
    }
}
