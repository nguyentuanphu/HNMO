// <copyright file="LiveEventViewEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Claims;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps the read-only live event snapshot endpoint with sliding viewer leases and probe support.</summary>
public static class LiveEventViewEndpoint
{
    /// <summary>Header carrying a forwarded viewer identity, trusted only from an authenticated website-bridge client.</summary>
    public const string ForwardedViewerHeader = "X-HNMO-Viewer-Id";

    /// <summary>Maps <see cref="HnmoWebRoutes.LiveEventView"/>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapLiveEventViewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(HnmoWebRoutes.LiveEventView, HandleGet).AllowAnonymous();
        return endpoints;
    }

    private static IResult HandleGet(HttpContext httpContext, string? type, int? level, int? probe)
    {
        var viewerId = ResolveAuthenticatedViewerId(httpContext);
        var service = httpContext.RequestServices.GetService<LiveEventViewService>() ?? new LiveEventViewService();
        var gameContext = httpContext.RequestServices.GetService<GameContext>();
        var isProbe = probe == 1;
        var result = service.Query(gameContext, viewerId, DateTime.UtcNow, isProbe, type, level);
        return Results.Json(result, statusCode: result.Status);
    }

    private static string? ResolveAuthenticatedViewerId(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        // Only trust forwarded viewer identity from an authenticated website-bridge (API-key) client.
        var isBridgeClient = string.Equals(user.Identity.AuthenticationType, ApiKeyAuthenticationDefaults.AuthenticationScheme, StringComparison.OrdinalIgnoreCase);
        if (isBridgeClient && httpContext.Request.Headers.TryGetValue(ForwardedViewerHeader, out var forwarded))
        {
            var value = forwarded.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.Identity.Name;
    }
}
