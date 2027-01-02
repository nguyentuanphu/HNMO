// <copyright file="AdminNavAccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Reflection;
using System.Security.Claims;
using HNMO.GameLogic;
using HNMO.Integrity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Which menu pages a signed-in person may open (i128: the menu hides what a person can't use).
/// Each page's own <see cref="AuthorizeAttribute"/> policy decides, so the menu never shows a page
/// that would answer "access denied", and it follows the same rules as the page itself.
/// </summary>
public static class AdminNavAccess
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> PolicyByRoute = new(BuildPolicyMap);

    private static readonly Lazy<IReadOnlyList<(string[] Segments, string? Policy)>> RouteTemplates = new(BuildRouteTemplates);

    /// <summary>
    /// The pages which only exist when the admin panel runs inside the HNMO host (all-in-one deployment).
    /// </summary>
    private static readonly HashSet<string> EmbeddedOnlyRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord",
        "host-settings",
        "server-plan",
        "logging-configuration",
    };

    /// <summary>
    /// The pages of the test tools (i048): Stripe takes test cards only, so these pages are only shown and openable in
    /// the test mode (<see cref="AdminPanelEnvironment.AreTestToolsAvailable"/>).
    /// </summary>
    private static readonly HashSet<string> TestToolRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "stripe",
        "test-tools",
    };

    /// <summary>Pages which aren't marked as shared but work on the Shared Host, which has no world.</summary>
    private static readonly HashSet<string> SharedHostExtraRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        string.Empty,
        "admin-guide",
        "db-log-retention",
        "setup",
        "updates",
    };

    /// <summary>
    /// The pages without a menu entry which work on the Shared Host: sign-in and error pages, old addresses which lead
    /// to another page, and the parts of an account which every season shares.
    /// </summary>
    private static readonly HashSet<string> SharedHostPagesWithoutMenu = new(StringComparer.OrdinalIgnoreCase)
    {
        "access-denied",
        "accounts/{LoginName}/cash-shop",
        "config-updates",
        "create-host-account",
        "custom-branding", // the old address of Brand & Identity, opens /brand
        "error",
        "hnmo-update",
        "host",
        "licence",
        "logfiles",
        "login",
        "not-found",
        "server-log",
    };

    /// <summary>
    /// Whether a page works on the Shared Host's panel: host, accounts and shared settings do; the pages of a world
    /// (items, maps, events, rates, ...) are in the panel of each season.
    /// </summary>
    /// <param name="entry">The menu page.</param>
    /// <returns><c>true</c> when the page works without a world.</returns>
    public static bool WorksOnSharedHost(AdminNavEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Scope == AdminNavScope.Shared
            || SharedHostExtraRoutes.Contains(entry.Route)
            || SeasonPanels.IsSharedHostSettingsRoute(entry.Route);
    }

    /// <summary>
    /// Whether an address of this panel is a page of a season, on the Shared Host's panel which has no world. Such a
    /// page isn't opened there: it would fail, or show the old copy of a world which has moved to its own database.
    /// </summary>
    /// <param name="url">The base-relative address.</param>
    /// <returns><c>true</c> on the Shared Host for a page which only works in a season's panel.</returns>
    public static bool NeedsSeasonPanel(string? url)
        => HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled()
            && FindTemplate(url) is { } template
            && !WorksOnSharedHost(template);

    private static bool WorksOnSharedHost(string template)
        => AdminNavCatalog.FindByRoute(template) is { } entry
            ? WorksOnSharedHost(entry)
            : SharedHostPagesWithoutMenu.Contains(template);

    private static string? FindTemplate(string? url)
    {
        var path = url ?? string.Empty;
        var cut = path.IndexOfAny(['?', '#']);
        var segments = (cut >= 0 ? path[..cut] : path).Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (template, _) in RouteTemplates.Value)
        {
            if (Matches(template, segments))
            {
                return string.Join('/', template);
            }
        }

        return null;
    }

    private static bool HasRight(string? route, IReadOnlySet<string> allowedPolicies)
        => IsTestToolRouteAvailable(route)
           && (PolicyFor(route) is not { } policy || allowedPolicies.Contains(policy));

    /// <summary>
    /// Whether a route is available in the current test-tool environment (non-test-tool routes are always available;
    /// test-tool routes require <see cref="AdminPanelEnvironment.AreTestToolsAvailable"/>).
    /// </summary>
    /// <param name="route">The page route.</param>
    /// <returns><c>true</c> when the route is available.</returns>
    public static bool IsTestToolRouteAvailable(string? route)
        => !TestToolRoutes.Contains(AdminNavigationPreferences.NormalizeRoute(route))
           || AdminPanelEnvironment.AreTestToolsAvailable;

    /// <summary>Whether a page exists in this deployment (some only inside the HNMO host, with the packet analyzer, or in the test mode).</summary>
    /// <param name="route">The page route.</param>
    /// <param name="networkAnalyzerAvailable">Whether the packet analyzer service is registered.</param>
    /// <returns><c>true</c> when the page can work here.</returns>
    public static bool ExistsHere(string? route, bool networkAnalyzerAvailable)
    {
        var key = AdminNavigationPreferences.NormalizeRoute(route);
        if (EmbeddedOnlyRoutes.Contains(key) && !AdminPanelEnvironment.IsHostingEmbedded)
        {
            return false;
        }

        if (!IsTestToolRouteAvailable(key))
        {
            return false;
        }

        return key != "network-analyzer" || networkAnalyzerAvailable;
    }

    /// <summary>Gets the policy a page needs, or <c>null</c> when any signed-in person may open it.</summary>
    /// <param name="route">The route (e.g. <c>servers</c> or <c>/servers</c>).</param>
    /// <returns>The policy name or <c>null</c>.</returns>
    public static string? PolicyFor(string? route) =>
        PolicyByRoute.Value.TryGetValue(AdminNavigationPreferences.NormalizeRoute(route), out var policy) ? policy : null;

    /// <summary>Works out which of the pages' policies <paramref name="user"/> passes.</summary>
    /// <param name="authorization">The authorization service.</param>
    /// <param name="user">The signed-in person.</param>
    /// <returns>The passed policy names.</returns>
    public static async Task<IReadOnlySet<string>> AllowedPoliciesAsync(IAuthorizationService authorization, ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(user);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var policy in PolicyByRoute.Value.Values.Distinct(StringComparer.Ordinal))
        {
            try
            {
                if ((await authorization.AuthorizeAsync(user, null, policy).ConfigureAwait(true)).Succeeded)
                {
                    allowed.Add(policy);
                }
            }
            catch (InvalidOperationException)
            {
                // The policy is not registered in this host: the page could not be opened either.
            }
        }

        return allowed;
    }

    /// <summary>Whether a page may be shown to a person who passes <paramref name="allowedPolicies"/> and active Hub feature policy.</summary>
    /// <param name="route">The page route.</param>
    /// <param name="allowedPolicies">The policies the person passes (from <see cref="AllowedPoliciesAsync"/>).</param>
    /// <returns><c>true</c> when the page can be opened.</returns>
    public static bool CanOpen(string? route, IReadOnlySet<string> allowedPolicies)
        => CanOpen(route, allowedPolicies, null);

    /// <summary>Whether a page may be shown to a person who passes <paramref name="allowedPolicies"/> and active Hub feature policy.</summary>
    /// <param name="route">The page route.</param>
    /// <param name="allowedPolicies">The policies the person passes (from <see cref="AllowedPoliciesAsync"/>).</param>
    /// <param name="featureGate">Optional Hub runtime feature gate override.</param>
    /// <returns><c>true</c> when the page can be opened.</returns>
    public static bool CanOpen(string? route, IReadOnlySet<string> allowedPolicies, IHubFeatureGate? featureGate)
        => HasRight(route, allowedPolicies)
           && (featureGate ?? HubFeatureGate.Default).IsRouteAllowed(route);

    /// <summary>
    /// Whether a page is closed only because this server has no Google account. The menu still shows it, with a lock:
    /// the host sees what there is, and the page says how to open it. The test bots of the developer aren't named to anybody.
    /// </summary>
    /// <param name="route">The page route.</param>
    /// <param name="featureGate">Optional runtime feature gate override.</param>
    /// <returns><c>true</c> when signing in with Google opens it.</returns>
    public static bool NeedsGoogleAccount(string? route, IHubFeatureGate? featureGate)
        => (featureGate ?? HubFeatureGate.Default) is var gate
           && !gate.IsRouteAllowed(route)
           && gate.ResolveRouteFeatureId(route) is { } feature
           && feature.StartsWith(HostFeatureSource.IdPrefix, StringComparison.Ordinal)
           && feature != HostFeatureSource.IdPrefix + HostFeatureKeys.TestBots;

    /// <summary>
    /// Whether a menu page is shown to a person: they may open it (<see cref="CanOpen"/>), it exists in this deployment
    /// (<see cref="ExistsHere"/>) and it is for the season of this panel (<see cref="AdminNavEntry.IsShownIn"/>).
    /// The menu and the header search use this one check, so the search never offers a page the menu hides.
    /// </summary>
    /// <param name="entry">The menu page.</param>
    /// <param name="allowedPolicies">The policies the person passes.</param>
    /// <param name="networkAnalyzerAvailable">Whether the packet analyzer service is registered.</param>
    /// <param name="season">The season of this panel.</param>
    /// <returns><c>true</c> when the page is shown.</returns>
    public static bool IsVisible(AdminNavEntry entry, IReadOnlySet<string> allowedPolicies, bool networkAnalyzerAvailable, string season)
        => IsVisible(entry, allowedPolicies, networkAnalyzerAvailable, season, featureGate: null);

    /// <summary>
    /// Whether a menu page is shown to a person after checking authorization policy, deployment availability, season,
    /// and runtime Hub/host feature gates (<paramref name="featureGate"/> or <see cref="HubFeatureGate.Default"/>).
    /// </summary>
    /// <param name="entry">The menu page.</param>
    /// <param name="allowedPolicies">The policies the person passes.</param>
    /// <param name="networkAnalyzerAvailable">Whether the packet analyzer service is registered.</param>
    /// <param name="season">The season of this panel.</param>
    /// <param name="featureGate">Optional runtime feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns><c>true</c> when the page is shown.</returns>
    public static bool IsVisible(AdminNavEntry entry, IReadOnlySet<string> allowedPolicies, bool networkAnalyzerAvailable, string season, IHubFeatureGate? featureGate)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return HasRight(entry.Route, allowedPolicies)
            && ((featureGate ?? HubFeatureGate.Default).IsRouteAllowed(entry.Route) || NeedsGoogleAccount(entry.Route, featureGate))
            && ExistsHere(entry.Route, networkAnalyzerAvailable)
            && entry.IsShownIn(season)
            && (!HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled() || WorksOnSharedHost(entry));
    }

    /// <summary>
    /// Whether a link inside the panel (a search result such as <c>/edit-config/Type/id?search=x</c> or
    /// <c>plugins?id=..</c>) leads to a page <paramref name="allowedPolicies"/> may open. The address is matched
    /// against the pages' route templates; one that no page answers is not offered.
    /// </summary>
    /// <param name="url">The base-relative link.</param>
    /// <param name="allowedPolicies">The policies the person passes.</param>
    /// <returns><c>true</c> when the page behind the link can be opened.</returns>
    public static bool CanOpenUrl(string? url, IReadOnlySet<string> allowedPolicies)
        => CanOpenUrl(url, allowedPolicies, featureGate: null);

    /// <summary>
    /// Whether a link inside the panel leads to a page <paramref name="allowedPolicies"/> may open and is allowed
    /// by the runtime Hub/host feature gate (<paramref name="featureGate"/> or <see cref="HubFeatureGate.Default"/>).
    /// </summary>
    /// <param name="url">The base-relative link.</param>
    /// <param name="allowedPolicies">The policies the person passes.</param>
    /// <param name="featureGate">Optional runtime feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns><c>true</c> when the page behind the link can be opened.</returns>
    public static bool CanOpenUrl(string? url, IReadOnlySet<string> allowedPolicies, IHubFeatureGate? featureGate)
    {
        ArgumentNullException.ThrowIfNull(allowedPolicies);
        var effectiveGate = featureGate ?? HubFeatureGate.Default;
        if (!effectiveGate.IsRouteAllowed(url))
        {
            return false;
        }

        var path = url ?? string.Empty;
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            path = path[..cut];
        }

        if (!IsTestToolRouteAvailable(path))
        {
            return false;
        }

        if (!effectiveGate.IsRouteAllowed(path))
        {
            return false;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (template, policy) in RouteTemplates.Value)
        {
            if (Matches(template, segments))
            {
                return policy is null || allowedPolicies.Contains(policy);
            }
        }

        return false;
    }

    private static bool Matches(string[] template, string[] segments)
    {
        if (template is [.., var last] && last.StartsWith("{*", StringComparison.Ordinal))
        {
            template = template[..^1];
            segments = segments[..Math.Min(segments.Length, template.Length)];
        }

        if (template.Length != segments.Length)
        {
            return false;
        }

        for (var i = 0; i < template.Length; i++)
        {
            var part = template[i];
            if (!(part.StartsWith('{') && part.EndsWith('}')) && !string.Equals(part, segments[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<(string[] Segments, string? Policy)> BuildRouteTemplates()
    {
        var list = new List<(string[] Segments, string? Policy)>();
        foreach (var type in typeof(AdminNavAccess).Assembly.GetTypes())
        {
            if (!typeof(IComponent).IsAssignableFrom(type))
            {
                continue;
            }

            var policy = type.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                .Select(a => a.Policy)
                .LastOrDefault(p => !string.IsNullOrEmpty(p));
            foreach (var route in type.GetCustomAttributes<RouteAttribute>(inherit: false))
            {
                list.Add((route.Template.Split('/', StringSplitOptions.RemoveEmptyEntries), policy));
            }
        }

        // Fixed segments first, so that "merchants" is not taken for a template such as "{x}".
        return list.OrderBy(t => t.Segments.Count(s => s.StartsWith('{'))).ToList();
    }

    private static IReadOnlyDictionary<string, string> BuildPolicyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in typeof(AdminNavAccess).Assembly.GetTypes())
        {
            if (!typeof(IComponent).IsAssignableFrom(type))
            {
                continue;
            }

            var policy = type.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                .Select(a => a.Policy)
                .LastOrDefault(p => !string.IsNullOrEmpty(p));
            if (policy is null)
            {
                continue;
            }

            foreach (var route in type.GetCustomAttributes<RouteAttribute>(inherit: false))
            {
                map[AdminNavigationPreferences.NormalizeRoute(route.Template)] = policy;
            }
        }

        return map;
    }
}
