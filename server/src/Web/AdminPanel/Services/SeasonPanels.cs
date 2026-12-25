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
    /// <summary>The key of the Shared Host's panel, which belongs to no season.</summary>
    public const string SharedHost = "shared";

    /// <summary>
    /// The Shared Host's panel as seen from a season's own panel next to it, for links to the shared settings.
    /// </summary>
    /// <param name="panels">The panels from <see cref="ForRequest"/>.</param>
    /// <returns>The panel; <see langword="null"/> on the Shared Host itself and on a host without one.</returns>
    public static SeasonPanel? SharedHostOfSeason(IReadOnlyList<SeasonPanel> panels)
        => panels.FirstOrDefault(p => p is { Season: SharedHost, IsCurrent: false, Url: not null });

    /// <summary>
    /// The panels for a page or component, with the host's saved settings (the defaults where they can't be read,
    /// e.g. a panel without the host's settings service).
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="baseUri">The panel base URI.</param>
    /// <param name="requestUri">The current request URI.</param>
    /// <returns>The panels.</returns>
    public static IReadOnlyList<SeasonPanel> ForServices(IServiceProvider services, string baseUri, string requestUri)
    {
        ArgumentNullException.ThrowIfNull(services);
        HostSettings settings;
        try
        {
            settings = (services.GetService(typeof(IHostSettingsService)) as IHostSettingsService)?.Load() ?? new HostSettings();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            settings = new HostSettings();
        }

        return ForRequest(AdminPanelSeason.PanelOf(services), settings, baseUri, requestUri);
    }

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
        if (settings.StandaloneSharedHostMode)
        {
            var seasonSixOn = settings.SeasonSixEnabled || current == HnmoSeasonInstance.SeasonSix;
            var seasonNineOn = settings.SeasonNineEnabled || current == HnmoSeasonInstance.SeasonNine;
            var arenaOn = settings.ArenaEnabled || current == HnmoSeasonInstance.Arena;
            var classicOn = settings.ClassicEnabled || current == HnmoSeasonInstance.Classic;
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

        var panels = new List<SeasonPanel>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var realm in HnmoSeasonInstance.AllSeasons)
        {
            var isCurrent = current == realm.Key;
            var on = HnmoSeasonInstance.IsEnabled(settings, realm.Key) || isCurrent;
            panels.Add(new SeasonPanel(realm.Key, on ? Url(settings.AdminPort + realm.AdminPortOffset) : null, isCurrent));
        }

        var result = panels.AsReadOnly();
        PrimarySeasonByPanels.AddOrUpdate(result, HnmoSeasonInstance.GetPrimarySeason(settings));
        return result;
    }

    /// <summary>
    /// The panels through the website's admin path (owner, 2026-11-21): one path for all of them, Season 6.3's at the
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
        foreach (var realm in HnmoSeasonInstance.AllSeasons)
        {
            var own = realm.Key + "/";
            var allowStrip = settings.StandaloneSharedHostMode
                ? !string.Equals(current, "shared", StringComparison.OrdinalIgnoreCase)
                : current != HnmoSeasonInstance.SeasonSix && realm.IsSecondary;
            if (allowStrip && root.EndsWith("/" + own, StringComparison.OrdinalIgnoreCase))
            {
                root = root[..^own.Length];
                break;
            }
        }

        if (settings.StandaloneSharedHostMode)
        {
            var seasonSixOn = settings.SeasonSixEnabled || current == HnmoSeasonInstance.SeasonSix;
            var seasonNineOn = settings.SeasonNineEnabled || current == HnmoSeasonInstance.SeasonNine;
            var arenaOn = settings.ArenaEnabled || current == HnmoSeasonInstance.Arena;
            var classicOn = settings.ClassicEnabled || current == HnmoSeasonInstance.Classic;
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

        var panels = new List<SeasonPanel>(HnmoSeasonInstance.AllSeasons.Count);
        foreach (var realm in HnmoSeasonInstance.AllSeasons)
        {
            var isCurrent = current == realm.Key;
            var on = HnmoSeasonInstance.IsEnabled(settings, realm.Key) || isCurrent;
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
        var isDirectAdminPort = HnmoSeasonInstance.AllSeasons.Any(s => reqParsed.Port == settings.AdminPort + s.AdminPortOffset)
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

        var primary = (PrimarySeasonByPanels.TryGetValue(panels, out var primaryKey)
                ? panels.FirstOrDefault(p => p.Season == primaryKey && p.Url is not null)
                : null)
            ?? panels.FirstOrDefault(p => p.Season == HnmoSeasonInstance.SeasonSix && p.Url is not null)
            ?? panels.FirstOrDefault(p => p.IsCurrent)
            ?? panels.FirstOrDefault(p => p.Url is not null);
        return primary is null || primary.IsCurrent ? "accounts" : primary.Url + "accounts";
    }

    /// <summary>The name of a panel as the season switcher shows it.</summary>
    /// <param name="season">The season key or <see cref="SharedHost"/>.</param>
    /// <returns>The name in the current language.</returns>
    public static string NameOf(string season) => season switch
    {
        HnmoSeasonInstance.SeasonNine => Properties.Resources.SeasonNineButton,
        HnmoSeasonInstance.Arena => Properties.Resources.ArenaButton,
        HnmoSeasonInstance.Classic => Properties.Resources.ClassicButton,
        SharedHost => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? "Máy chủ dùng chung" : "Shared Host",
        _ => Properties.Resources.SeasonSixButton,
    };

    /// <summary>
    /// Builds a target panel URL that preserves <paramref name="relativeRoute"/> when switching seasons,
    /// stripping query parameters and item/account/character ID segments to go to the list or start page,
    /// and falling back to the panel root when the route belongs only to the Shared Host.
    /// </summary>
    /// <param name="panel">The target season panel.</param>
    /// <param name="relativeRoute">The current base-relative route.</param>
    /// <returns>The target URL.</returns>
    public static string PanelUrlForRoute(SeasonPanel panel, string? relativeRoute)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (string.IsNullOrEmpty(panel.Url))
        {
            return string.Empty;
        }

        var clean = (relativeRoute ?? string.Empty).Trim().TrimStart('/');
        var queryIndex = clean.IndexOfAny(['?', '#']);
        var pathOnly = (queryIndex >= 0 ? clean[..queryIndex] : clean).TrimEnd('/');
        var normalized = NormalizeRouteForSeasonSwitch(pathOnly);
        if (string.IsNullOrEmpty(normalized))
        {
            return panel.Url;
        }

        if (!string.Equals(panel.Season, SharedHost, StringComparison.OrdinalIgnoreCase)
            && SharedHostSettingRoutes.Contains(normalized))
        {
            return panel.Url;
        }

        return panel.Url.TrimEnd('/') + "/" + normalized;
    }

    private static string NormalizeRouteForSeasonSwitch(string pathOnly)
    {
        if (string.IsNullOrEmpty(pathOnly))
        {
            return string.Empty;
        }

        if (!pathOnly.Contains('/', StringComparison.Ordinal))
        {
            return pathOnly;
        }

        if (string.Equals(pathOnly, "plugins/shared", StringComparison.OrdinalIgnoreCase))
        {
            return "plugins/shared";
        }

        var slashIndex = pathOnly.IndexOf('/', StringComparison.Ordinal);
        var firstSegment = pathOnly[..slashIndex].ToLowerInvariant();
        return firstSegment switch
        {
            "accounts" => "accounts",
            "guild" or "alliance" => "guilds",
            "network-analyzer" => "network-analyzer",
            "world-editor" => "world-editor",
            _ => string.Empty,
        };
    }

    private static readonly HashSet<string> SharedHostSettingRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "accounts",
        "host",
        "host-overview",
        "host-profile",
        "host-settings",
        "website",
        "website-appearance",
        "news",
        "bank-topups",
        "topup-milestones",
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
