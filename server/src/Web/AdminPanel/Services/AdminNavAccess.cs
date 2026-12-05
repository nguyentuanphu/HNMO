// <copyright file="AdminNavAccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Reflection;
using System.Security.Claims;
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

    /// <summary>
    /// The pages which only exist when the admin panel runs inside the HNMO host (all-in-one deployment).
    /// </summary>
    private static readonly HashSet<string> EmbeddedOnlyRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord",
        "logfiles",
        "host-settings",
        "licence",
        "logging-configuration",
    };

    /// <summary>Whether a page exists in this deployment (some only inside the HNMO host or with the packet analyzer).</summary>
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

    /// <summary>Whether a page may be shown to a person who passes <paramref name="allowedPolicies"/>.</summary>
    /// <param name="route">The page route.</param>
    /// <param name="allowedPolicies">The policies the person passes (from <see cref="AllowedPoliciesAsync"/>).</param>
    /// <returns><c>true</c> when the page can be opened.</returns>
    public static bool CanOpen(string? route, IReadOnlySet<string> allowedPolicies) =>
        PolicyFor(route) is not { } policy || allowedPolicies.Contains(policy);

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
