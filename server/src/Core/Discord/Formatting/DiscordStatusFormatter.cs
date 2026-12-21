// <copyright file="DiscordStatusFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;

/// <summary>
/// Formats the live server-status embed and bot presence text for any realm.
/// </summary>
public sealed class DiscordStatusFormatter
{
    private readonly CultureInfo _culture;
    private readonly DiscordRealmProfile _realm;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordStatusFormatter"/> class.
    /// </summary>
    /// <param name="culture">Target language culture.</param>
    /// <param name="realm">Target realm profile.</param>
    public DiscordStatusFormatter(CultureInfo culture, DiscordRealmProfile? realm = null)
    {
        this._culture = culture;
        this._realm = realm ?? DiscordRealmProfile.ForSeason(HNMO.Interfaces.HnmoSeasonInstance.SeasonSix);
    }

    /// <summary>Gets the localized status embed title (tagged with <c> [Label]</c> on secondary realms).</summary>
    public string StatusTitle => this._realm.AppendLabel(DiscordLocalization.Get("Status_Title", this._culture));

    /// <summary>
    /// Formats the bot custom presence string for the given servers.
    /// </summary>
    /// <param name="servers">Game server snapshots.</param>
    /// <returns>The localized presence text.</returns>
    public string FormatPresence(IReadOnlyList<GameServerSnapshot> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var totalOnline = servers.Where(static s => s.IsOnline).Sum(static s => s.PlayerCount);
        var text = DiscordLocalization.Format("Presence", this._culture, totalOnline);
        return this._realm.AppendLabel(text);
    }

    /// <summary>
    /// Formats the server-status embed (green when any server is online, red otherwise).
    /// </summary>
    /// <param name="servers">Game server snapshots.</param>
    /// <param name="timestampUtc">Embed timestamp in UTC.</param>
    /// <returns>The status embed.</returns>
    public DiscordEmbed FormatStatusEmbed(IReadOnlyList<GameServerSnapshot> servers, DateTime timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(servers);
        if (servers.Count == 0)
        {
            return new DiscordEmbed(
                this.StatusTitle,
                DiscordLocalization.Get("Status_NoServers", this._culture),
                DiscordMarkdown.BossKillColor,
                timestampUtc);
        }

        var lines = new List<string>(servers.Count);
        var anyOnline = false;
        foreach (var server in servers.OrderBy(static s => s.Id))
        {
            var escapedName = DiscordMarkdown.Escape(server.Name);
            if (server.IsOnline)
            {
                anyOnline = true;
                lines.Add(DiscordLocalization.Format("Status_Online", this._culture, escapedName, server.PlayerCount, server.MaximumConnections));
            }
            else
            {
                lines.Add(DiscordLocalization.Format("Status_Offline", this._culture, escapedName));
            }
        }

        return new DiscordEmbed(
            this.StatusTitle,
            string.Join('\n', lines),
            anyOnline ? DiscordMarkdown.RareDropColor : DiscordMarkdown.BossKillColor,
            timestampUtc);
    }
}
