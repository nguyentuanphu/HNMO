// <copyright file="LiveEventStreamEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Read-only live event map stream endpoint for signed-in viewers (Row 81).
/// Route: <c>GET /api/events/live</c> (optional query params: <c>type=BloodCastle|DevilSquare</c>, <c>level=&lt;n&gt;</c>).
/// Off by default; enforces concurrent viewer limit; no chat; no hidden GM names.
/// </summary>
public static class LiveEventStreamEndpoints
{
    /// <summary>Endpoint route path.</summary>
    public const string RoutePath = "/api/events/live";

    /// <summary>Maps <c>GET /api/events/live</c>.</summary>
    public static IEndpointRouteBuilder MapLiveEventStreamEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(RoutePath, HandleGetLiveEventsAsync);
        return endpoints;
    }

    private static async Task<IResult> HandleGetLiveEventsAsync(
        HttpContext httpContext,
        IGameContext? gameContext,
        string? type,
        int? level)
    {
        var viewerId = ResolveSignedInViewerId(httpContext);
        if (string.IsNullOrWhiteSpace(viewerId))
        {
            return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (gameContext is null)
        {
            return Results.Json(new { error = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<LiveEventStreamPlugIn>();
        var config = plugIn?.Configuration ?? new LiveEventStreamConfiguration();
        if (!config.Enabled)
        {
            return Results.Json(new { error = "disabled" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var streamService = plugIn?.StreamService ?? new LiveEventStreamService();
        var now = DateTimeOffset.UtcNow;
        if (!streamService.TryAcquireViewerSlot(viewerId, config.MaxViewers, now))
        {
            return Results.Json(new { error = "viewer_limit_reached", maxViewers = config.MaxViewers }, statusCode: StatusCodes.Status429TooManyRequests);
        }

        var events = await streamService.BuildSnapshotsAsync(gameContext, config, type, level).ConfigureAwait(false);
        return Results.Json(new LiveEventStreamResponse(
            Enabled: true,
            ActiveViewers: streamService.GetActiveViewerCount(now),
            MaxViewers: config.MaxViewers,
            Events: events));
    }

    /// <summary>
    /// Resolves a signed-in viewer ID matching the website-bridge auth contract:
    /// trusts <c>X-HNMO-Player-Login</c> only when authenticated via <c>HNMO.ApiKey</c> / <c>hnmo:api-client-id</c>,
    /// otherwise requires a normal authenticated principal name.
    /// </summary>
    internal static string? ResolveSignedInViewerId(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var isWebsiteApiKey = string.Equals(user.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.Ordinal)
            || user.HasClaim(c => string.Equals(c.Type, "hnmo:api-client-id", StringComparison.Ordinal));
        if (isWebsiteApiKey)
        {
            var login = httpContext.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault()?.Trim();
            return string.IsNullOrWhiteSpace(login) ? null : $"player:{login.ToLowerInvariant()}";
        }

        var name = user.Identity.Name?.Trim();
        return string.IsNullOrWhiteSpace(name) ? null : $"user:{name.ToLowerInvariant()}";
    }
}
