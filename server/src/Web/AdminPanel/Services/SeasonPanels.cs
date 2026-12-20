// <copyright file="SeasonPanels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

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
    /// <summary>Both seasons' panels, Season 6.3 first.</summary>
    /// <param name="current">The season of this panel.</param>
    /// <param name="settings">The host settings (admin port, Season 9 switch).</param>
    /// <param name="scheme">The scheme of this request.</param>
    /// <param name="host">The host name of this request (the same computer serves both panels).</param>
    /// <returns>The two panels.</returns>
    public static IReadOnlyList<SeasonPanel> For(string current, HostSettings settings, string scheme, string host)
    {
        string Url(int port) => $"{scheme}://{host}:{port}/";
        var seasonSixOn = settings.SeasonSixEnabled || current == HnmoSeasonInstance.SeasonSix;
        var seasonNineOn = settings.SeasonNineEnabled || current == HnmoSeasonInstance.SeasonNine;
        var arenaOn = settings.ArenaEnabled || current == HnmoSeasonInstance.Arena;
        var classicOn = settings.ClassicEnabled || current == HnmoSeasonInstance.Classic;
        if (settings.StandaloneSharedHostMode)
        {
            var sharedList = new List<SeasonPanel>
            {
                new SeasonPanel("shared", Url(settings.GetPrimaryAdminPort()), string.Equals(current, "shared", StringComparison.OrdinalIgnoreCase)),
                new SeasonPanel(HnmoSeasonInstance.SeasonSix, seasonSixOn ? Url(settings.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true)) : null, current == HnmoSeasonInstance.SeasonSix),
                new SeasonPanel(HnmoSeasonInstance.SeasonNine, seasonNineOn ? Url(settings.AdminPort + 1) : null, current == HnmoSeasonInstance.SeasonNine),
                new SeasonPanel(HnmoSeasonInstance.Arena, arenaOn ? Url(settings.AdminPort + 2) : null, current == HnmoSeasonInstance.Arena),
            };
            if (classicOn)
            {
                sharedList.Add(new SeasonPanel(HnmoSeasonInstance.Classic, Url(settings.AdminPort + 3), current == HnmoSeasonInstance.Classic));
            }

            return sharedList;
        }

        var list = new List<SeasonPanel>
        {
            new SeasonPanel(HnmoSeasonInstance.SeasonSix, seasonSixOn ? Url(settings.AdminPort) : null, current == HnmoSeasonInstance.SeasonSix),
            new SeasonPanel(HnmoSeasonInstance.SeasonNine, seasonNineOn ? Url(settings.AdminPort + 1) : null, current == HnmoSeasonInstance.SeasonNine),
            new SeasonPanel(HnmoSeasonInstance.Arena, arenaOn ? Url(settings.AdminPort + 2) : null, current == HnmoSeasonInstance.Arena),
        };
        if (classicOn)
        {
            list.Add(new SeasonPanel(HnmoSeasonInstance.Classic, Url(settings.AdminPort + 3), current == HnmoSeasonInstance.Classic));
        }

        return list;
    }

    /// <summary>
    /// The panels through the website's admin path (owner, 2026-11-21): one path for all of them, Season 6.3's at the
    /// path itself, Season 9's under "s9/", the Arena's under "arena/", Classic under "classic/".
    /// </summary>
    /// <param name="current">The season of this panel.</param>
    /// <param name="settings">The host settings (Season 9, Arena, and Classic switches).</param>
    /// <param name="baseUri">This panel's base address (e.g. "https://site/admin-x/s9/").</param>
    /// <returns>The active panels.</returns>
    public static IReadOnlyList<SeasonPanel> ForWebsite(string current, HostSettings settings, string baseUri)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(baseUri);
        var root = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        foreach (var own in new[] { "s6/", "s9/", "arena/", "classic/" })
        {
            var allowStrip = settings.StandaloneSharedHostMode
                ? !string.Equals(current, "shared", StringComparison.OrdinalIgnoreCase)
                : current != HnmoSeasonInstance.SeasonSix && !string.Equals(own, "s6/", StringComparison.OrdinalIgnoreCase);
            if (allowStrip && root.EndsWith("/" + own, StringComparison.OrdinalIgnoreCase))
            {
                root = root[..^own.Length];
                break;
            }
        }

        var seasonSixOn = settings.SeasonSixEnabled || current == HnmoSeasonInstance.SeasonSix;
        var seasonNineOn = settings.SeasonNineEnabled || current == HnmoSeasonInstance.SeasonNine;
        var arenaOn = settings.ArenaEnabled || current == HnmoSeasonInstance.Arena;
        var classicOn = settings.ClassicEnabled || current == HnmoSeasonInstance.Classic;
        if (settings.StandaloneSharedHostMode)
        {
            var sharedList = new List<SeasonPanel>
            {
                new SeasonPanel("shared", root, string.Equals(current, "shared", StringComparison.OrdinalIgnoreCase)),
                new SeasonPanel(HnmoSeasonInstance.SeasonSix, seasonSixOn ? root + "s6/" : null, current == HnmoSeasonInstance.SeasonSix),
                new SeasonPanel(HnmoSeasonInstance.SeasonNine, seasonNineOn ? root + "s9/" : null, current == HnmoSeasonInstance.SeasonNine),
                new SeasonPanel(HnmoSeasonInstance.Arena, arenaOn ? root + "arena/" : null, current == HnmoSeasonInstance.Arena),
            };
            if (classicOn)
            {
                sharedList.Add(new SeasonPanel(HnmoSeasonInstance.Classic, root + "classic/", current == HnmoSeasonInstance.Classic));
            }

            return sharedList;
        }

        var list = new List<SeasonPanel>
        {
            new SeasonPanel(HnmoSeasonInstance.SeasonSix, seasonSixOn ? root : null, current == HnmoSeasonInstance.SeasonSix),
            new SeasonPanel(HnmoSeasonInstance.SeasonNine, seasonNineOn ? root + "s9/" : null, current == HnmoSeasonInstance.SeasonNine),
            new SeasonPanel(HnmoSeasonInstance.Arena, arenaOn ? root + "arena/" : null, current == HnmoSeasonInstance.Arena),
        };
        if (classicOn)
        {
            list.Add(new SeasonPanel(HnmoSeasonInstance.Classic, root + "classic/", current == HnmoSeasonInstance.Classic));
        }

        return list;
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
        var isDirectAdminPort = reqParsed.Port == settings.AdminPort
            || reqParsed.Port == settings.AdminPort + 1
            || reqParsed.Port == settings.AdminPort + 2
            || reqParsed.Port == settings.AdminPort + 3
            || (settings.StandaloneSharedHostMode && reqParsed.Port == settings.AdminPort + HnmoSeasonInstance.SplitSeasonSixAdminPortOffset);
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
        var shared = panels.FirstOrDefault(p => string.Equals(p.Season, "shared", StringComparison.OrdinalIgnoreCase) && p.Url is not null);
        if (shared is not null)
        {
            return shared.IsCurrent ? "accounts" : shared.Url + "accounts";
        }

        var primary = panels.FirstOrDefault(p => p.Season == HnmoSeasonInstance.SeasonSix && p.Url is not null)
            ?? panels.FirstOrDefault(p => p.IsCurrent)
            ?? panels.FirstOrDefault(p => p.Url is not null);
        return primary is null || primary.IsCurrent ? "accounts" : primary.Url + "accounts";
    }

    private static readonly HashSet<string> SharedHostSettingRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "accounts",
        "host",
        "host-overview",
        "host-settings",
        "website",
        "news",
        "bank-top-up",
        "top-up-milestones",
        "vip",
        "activity-log",
        "community",
        "account-safety",
        "gift-codes",
        "event-alerts",
        "plugins/shared",
        "admin-users",
        "roles",
        "audit",
    };

    /// <summary>
    /// Returns the pinned Shared Host AdminPanel base URL (always <see cref="HostSettings.AdminPort"/> in
    /// <see cref="HostSettings.StandaloneSharedHostMode"/>; never promotes Season 9 or Classic).
    /// </summary>
    /// <param name="settings">The host settings.</param>
    /// <param name="scheme">The request scheme.</param>
    /// <param name="host">The request host name.</param>
    /// <returns>The Shared Host base URL ending with <c>/</c>.</returns>
    public static string SharedHostUrl(HostSettings settings, string scheme, string host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return $"{scheme}://{host}:{settings.GetPrimaryAdminPort()}/";
    }

    /// <summary>
    /// Returns the explicit AdminPanel URL for a specific realm (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>)
    /// without assuming Season 6.3 is the primary host.
    /// </summary>
    /// <param name="realmSeason">The target canonical season key.</param>
    /// <param name="settings">The host settings.</param>
    /// <param name="scheme">The request scheme.</param>
    /// <param name="host">The request host name.</param>
    /// <returns>The realm AdminPanel base URL ending with <c>/</c>.</returns>
    public static string RealmAdminUrl(string realmSeason, HostSettings settings, string scheme, string host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var offset = HnmoSeasonInstance.AdminPortOffsetFor(realmSeason, settings.StandaloneSharedHostMode);
        return $"{scheme}://{host}:{settings.AdminPort + offset}/";
    }

    /// <summary>
    /// Resolves where shared host/website settings should be edited. In standalone Shared Host mode,
    /// always routes to the pinned Shared Host panel unless already on the Shared Host panel itself.
    /// </summary>
    /// <param name="current">Current panel identifier (<c>shared</c>, <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="settings">The host settings.</param>
    /// <param name="scheme">The request scheme.</param>
    /// <param name="host">The request host name.</param>
    /// <param name="relativeRoute">Target shared settings route (default <c>accounts</c>).</param>
    /// <returns>A relative route when already on the owner panel, or a full URL targeting the pinned Shared Host.</returns>
    public static string SharedHostSettingsUrl(string current, HostSettings settings, string scheme, string host, string relativeRoute = "accounts")
    {
        ArgumentNullException.ThrowIfNull(settings);
        var cleanRoute = (relativeRoute ?? "accounts").Trim().TrimStart('/');
        if (settings.StandaloneSharedHostMode)
        {
            return string.Equals(current, "shared", StringComparison.OrdinalIgnoreCase)
                ? cleanRoute
                : SharedHostUrl(settings, scheme, host) + cleanRoute;
        }

        var legacy = SharedSettingsUrl(For(current, settings, scheme, host));
        return cleanRoute == "accounts"
            ? legacy
            : legacy.EndsWith("accounts", StringComparison.OrdinalIgnoreCase)
                ? legacy[..^"accounts".Length] + cleanRoute
                : legacy;
    }

    /// <summary>
    /// Returns whether <paramref name="route"/> belongs to the pinned Shared Host settings surface
    /// rather than a per-realm gameplay editor.
    /// </summary>
    /// <param name="route">Relative AdminPanel route or path.</param>
    /// <returns><see langword="true"/> for shared host/account/website plug-in routes; otherwise <see langword="false"/>.</returns>
    public static bool IsSharedHostSettingsRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return false;
        }

        var normalized = route.Trim();
        var queryIndex = normalized.IndexOfAny(['?', '#']);
        if (queryIndex >= 0)
        {
            normalized = normalized[..queryIndex];
        }

        normalized = normalized.Trim('/');
        if (SharedHostSettingRoutes.Contains(normalized))
        {
            return true;
        }

        foreach (var prefix in SharedHostSettingRoutes)
        {
            if (normalized.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
