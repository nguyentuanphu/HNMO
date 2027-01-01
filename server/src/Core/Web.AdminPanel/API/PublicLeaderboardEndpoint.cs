// <copyright file="PublicLeaderboardEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps the anonymous, read-only public leaderboard endpoint backed by <see cref="EngagementPlugIn"/>.</summary>
public static class PublicLeaderboardEndpoint
{
    /// <summary>Provisional route path constant sourced from <see cref="HnmoWebRoutes"/>.</summary>
    public const string RoutePath = HnmoWebRoutes.PublicLeaderboard;

    /// <summary>Maps <c>GET /api/public/leaderboards</c> with anonymous read-only access.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapPublicLeaderboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(RoutePath, HandleGet).AllowAnonymous();
        return endpoints;
    }

    /// <summary>Builds a redacted, read-only <see cref="PublicLeaderboardResponse"/> without exposing logins, emails, or IP addresses.</summary>
    /// <param name="engagement">Optional configured <see cref="EngagementPlugIn"/> instance.</param>
    /// <param name="realm">The requested realm.</param>
    /// <param name="category">The requested ranking category.</param>
    /// <param name="weekKey">The validated ISO-8601 week key (<c>yyyy-Www</c>).</param>
    /// <returns>The redacted public response.</returns>
    public static PublicLeaderboardResponse BuildResponse(
        EngagementPlugIn? engagement,
        RealmKind realm,
        EngagementRankingCategory category,
        string weekKey)
    {
        var canonicalRealm = SeasonRegistry.ToFeatureSeasonKey(realm);
        if (engagement is null)
        {
            return new PublicLeaderboardResponse(canonicalRealm, category.ToString(), weekKey, false, true, null, []);
        }

        var (exists, skipped, integrityHash) = engagement.GetPublicSnapshotMetadata(realm, category, weekKey);
        var rows = skipped
            ? []
            : engagement.GetPublicLeaderboard(realm, category, weekKey);
        return new PublicLeaderboardResponse(canonicalRealm, category.ToString(), weekKey, exists, skipped, integrityHash, rows);
    }

    private static IResult HandleGet(HttpContext httpContext, string? realm = null, string? category = null, string? week = null)
    {
        var engagement = httpContext.RequestServices.GetService<EngagementPlugIn>();
        var realmContext = httpContext.RequestServices.GetService<AdminPanelRealmContext>();

        var rawRealm = !string.IsNullOrWhiteSpace(realm)
            ? realm
            : !string.IsNullOrWhiteSpace(realmContext?.SeasonKey)
                ? realmContext.SeasonKey
                : "s6";
        if (!SeasonRegistry.TryGet(rawRealm, out var seasonCaps) || seasonCaps is null)
        {
            return Results.BadRequest(new { error = "invalid_realm" });
        }

        var parsedCategory = EngagementRankingCategory.Resets;
        if (!string.IsNullOrWhiteSpace(category)
            && (!Enum.TryParse(category.Trim(), ignoreCase: true, out parsedCategory) || !Enum.IsDefined(parsedCategory)))
        {
            return Results.BadRequest(new { error = "invalid_category" });
        }

        var timeZoneId = engagement?.Configuration?.TimeZone;
        var resolvedWeek = string.IsNullOrWhiteSpace(week)
            ? EngagementTime.GetLastCompletedIsoWeekKey(DateTime.UtcNow, timeZoneId)
            : week.Trim();
        if (!EngagementTime.TryParseIsoWeekKey(resolvedWeek, out _, out _))
        {
            return Results.BadRequest(new { error = "invalid_week" });
        }

        httpContext.Response.Headers.CacheControl = "public, max-age=60";
        return Results.Ok(BuildResponse(engagement, seasonCaps.RealmKind, parsedCategory, resolvedWeek));
    }
}
