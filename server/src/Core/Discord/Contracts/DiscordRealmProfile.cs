// <copyright file="DiscordRealmProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using HNMO.Interfaces;

/// <summary>
/// Encapsulates multi-realm identifiers, labels, providers, and layout paths for <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c>.
/// </summary>
public sealed record DiscordRealmProfile(
    string SeasonKey,
    string SeasonLabel,
    string GuildChatProvider,
    string BotDescription)
{
    /// <summary>Account external link provider key shared across all realm databases (OQ-2).</summary>
    public const string AccountLinkProvider = "discord";

    /// <summary>
    /// Resolves the realm profile for <paramref name="seasonKey"/>.
    /// Null or whitespace defaults to <c>s6</c>; unknown non-empty keys throw <see cref="ArgumentException"/>.
    /// </summary>
    /// <param name="seasonKey">Raw season key from <c>HNMO_SEASON</c>.</param>
    /// <returns>The resolved <see cref="DiscordRealmProfile"/>.</returns>
    public static DiscordRealmProfile ForSeason(string? seasonKey)
    {
        var canonical = HnmoSeasonInstance.Parse(seasonKey);
        return canonical switch
        {
            HnmoSeasonInstance.SeasonSix => new(canonical, string.Empty, "discord", "Discord Bot"),
            HnmoSeasonInstance.SeasonNine => new(canonical, "S9", "discord:s9", "Discord Bot [S9]"),
            HnmoSeasonInstance.Arena => new(canonical, "Arena", "discord:arena", "Discord Bot [Arena]"),
            HnmoSeasonInstance.Classic => new(canonical, "Classic", "discord:classic", "Discord Bot [Classic]"),
            _ => throw new ArgumentException($"Unsupported season '{canonical}'.", nameof(seasonKey)),
        };
    }

    /// <summary>
    /// Resolves the realm-specific save path for a layout file using <see cref="HnmoSeasonInstance.SaveFileFor"/>.
    /// </summary>
    /// <param name="baseLayoutPath">Base layout file path.</param>
    /// <returns>The realm-scoped path.</returns>
    public string GetLayoutSavePath(string baseLayoutPath) => HnmoSeasonInstance.SaveFileFor(this.SeasonKey, baseLayoutPath);

    /// <summary>
    /// Resolves an existing layout file path on disk, preferring the realm-specific file when it exists for secondary realms.
    /// </summary>
    /// <param name="configuredPath">Configured <c>Bot:LayoutFile</c> path.</param>
    /// <param name="fileExists">Optional file existence predicate for unit testing.</param>
    /// <returns>The chosen path to read.</returns>
    public string ResolveLayoutPath(string configuredPath, Func<string, bool>? fileExists = null)
    {
        if (this.SeasonKey == HnmoSeasonInstance.SeasonSix)
        {
            return configuredPath;
        }

        var exists = fileExists ?? System.IO.File.Exists;
        var realmPath = this.GetLayoutSavePath(configuredPath);
        return exists(realmPath) ? realmPath : configuredPath;
    }

    /// <summary>
    /// Formats an embed footer according to spec §5.3 (and OQ-4 parity: no brackets when <paramref name="serverName"/> is null).
    /// </summary>
    /// <param name="serverName">Optional game server name.</param>
    /// <param name="localizedServerFooter">The localized <c>ServerFooter</c> template (e.g. <c>Server: {0}</c>).</param>
    /// <returns>The formatted footer, or <see langword="null"/>.</returns>
    public string? FormatFooter(string? serverName, string localizedServerFooter)
    {
        var serverText = serverName is null ? null : string.Format(System.Globalization.CultureInfo.InvariantCulture, localizedServerFooter, serverName);
        if (this.SeasonLabel.Length == 0)
        {
            return serverText;
        }

        return serverText is null ? this.SeasonLabel : $"[{this.SeasonLabel}] {serverText}";
    }

    /// <summary>
    /// Appends <c> [Label]</c> to status titles and presence text on secondary realms.
    /// </summary>
    /// <param name="text">The base localized text.</param>
    /// <returns>The realm-tagged text.</returns>
    public string AppendLabel(string text) =>
        this.SeasonLabel.Length == 0 ? text : $"{text} [{this.SeasonLabel}]";
}
