// <copyright file="SeasonPanels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Runtime.CompilerServices;
using HNMO.Interfaces;

/// <summary>One season's admin panel, as the home page's big buttons show it.</summary>
/// <param name="Season">The season key (<c>s6</c> or <c>s9</c>).</param>
/// <param name="Url">The panel's address, or <c>null</c> when the season is switched off.</param>
/// <param name="IsCurrent">Whether this panel is that season's.</param>
public sealed record SeasonPanel(string Season, string? Url, bool IsCurrent);

/// <summary>
/// Where each season's admin panel is (seasons plan, step 2). Each season runs as its own program with its own admin
/// panel: Season 6.3's on the configured port, Season 9's on the next one. Shared settings (accounts, coins,
/// website, bans, admin users, host settings) are edited in Season 6.3's.
/// </summary>
public static class SeasonPanels
{
    private static readonly ConditionalWeakTable<IReadOnlyList<SeasonPanel>, string> PrimarySeasonByPanels = new();

    /// <summary>All realm panels in display order, Season 6.3 first.</summary>
    /// <param name="current">The season of this panel.</param>
    /// <param name="settings">The host settings (admin port and secondary realm switches).</param>
    /// <param name="scheme">The scheme of this request.</param>
    /// <param name="host">The host name of this request (the same computer serves all panels).</param>
    /// <returns>The realm panels.</returns>
    public static IReadOnlyList<SeasonPanel> For(string current, HostSettings settings, string scheme, string host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string Url(int port) => $"{scheme}://{host}:{port}/";
        var panels = new List<SeasonPanel>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var realm in HnmoSeasonInstance.AllSeasons)
        {
            var isCurrent = current == realm.Key;
            var on = (realm.Key == HnmoSeasonInstance.SeasonSix ? settings.SeasonSixEnabled : HnmoSeasonInstance.IsEnabled(settings, realm.Key)) || isCurrent;
            panels.Add(new SeasonPanel(realm.Key, on ? Url(settings.AdminPort + realm.AdminPortOffset) : null, isCurrent));
        }

        var result = panels.AsReadOnly();
        PrimarySeasonByPanels.AddOrUpdate(result, HnmoSeasonInstance.GetPrimarySeason(settings));
        return result;
    }

    /// <summary>
    /// The panels through the website's admin path (owner, 2026-11-21): one path for all of them, Season 6.3's at the
    /// path itself, and secondary realms under <c>&lt;key&gt;/</c> (<c>s9/</c>, <c>arena/</c>, <c>classic/</c>).
    /// </summary>
    /// <param name="current">The season of this panel.</param>
    /// <param name="settings">The host settings (secondary realm switches).</param>
    /// <param name="baseUri">This panel's base address (e.g. "https://site/admin-x/s9/").</param>
    /// <returns>The realm panels.</returns>
    public static IReadOnlyList<SeasonPanel> ForWebsite(string current, HostSettings settings, string baseUri)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(baseUri);
        var root = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        foreach (var secondary in HnmoSeasonInstance.SecondarySeasons)
        {
            var own = secondary.Key + "/";
            if (current != HnmoSeasonInstance.SeasonSix && root.EndsWith("/" + own, StringComparison.OrdinalIgnoreCase))
            {
                root = root[..^own.Length];
                break;
            }
        }

        var panels = new List<SeasonPanel>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var realm in HnmoSeasonInstance.AllSeasons)
        {
            var isCurrent = current == realm.Key;
            var on = (realm.Key == HnmoSeasonInstance.SeasonSix ? settings.SeasonSixEnabled : HnmoSeasonInstance.IsEnabled(settings, realm.Key)) || isCurrent;
            var url = !on ? null : realm.IsSecondary ? root + realm.Key + "/" : root;
            panels.Add(new SeasonPanel(realm.Key, url, isCurrent));
        }

        var result = panels.AsReadOnly();
        PrimarySeasonByPanels.AddOrUpdate(result, HnmoSeasonInstance.GetPrimarySeason(settings));
        return result;
    }

    /// <summary>
    /// Picks website-prefixed URLs when behind a domain/reverse proxy, or direct admin ports on the host computer.
    /// </summary>
    /// <param name="current">The season of this panel.</param>
    /// <param name="settings">The host settings.</param>
    /// <param name="baseUri">The panel base URI.</param>
    /// <param name="requestUri">The current request URI.</param>
    /// <returns>The season panels.</returns>
    public static IReadOnlyList<SeasonPanel> ForRequest(string current, HostSettings settings, string baseUri, string requestUri)
    {
        var baseParsed = new Uri(baseUri);
        var reqParsed = new Uri(requestUri);
        var isDirectAdminPort = HnmoSeasonInstance.AllSeasons.Any(s => reqParsed.Port == settings.AdminPort + s.AdminPortOffset);
        if (baseParsed.AbsolutePath.Length > 1 || (!reqParsed.IsLoopback && !isDirectAdminPort))
        {
            return ForWebsite(current, settings, baseUri);
        }

        return For(current, settings, reqParsed.Scheme, reqParsed.Host);
    }

    /// <summary>The address of the shared settings: Season 6.3's panel when active, or the active regular panel.</summary>
    /// <param name="panels">The panels from <see cref="For"/>.</param>
    /// <returns>The address.</returns>
    public static string SharedSettingsUrl(IReadOnlyList<SeasonPanel> panels)
    {
        var primary = (PrimarySeasonByPanels.TryGetValue(panels, out var primaryKey)
                ? panels.FirstOrDefault(p => p.Season == primaryKey && p.Url is not null)
                : null)
            ?? panels.FirstOrDefault(p => p.Season == HnmoSeasonInstance.SeasonSix && p.Url is not null)
            ?? panels.FirstOrDefault(p => p.IsCurrent)
            ?? panels.FirstOrDefault(p => p.Url is not null);
        return primary is null || primary.IsCurrent ? "accounts" : primary.Url + "accounts";
    }
}
