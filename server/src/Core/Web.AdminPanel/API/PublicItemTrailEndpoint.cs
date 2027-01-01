// <copyright file="PublicItemTrailEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using HNMO.GameLogic.ActivityLog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps the optional anonymous read-only public item trail endpoint.</summary>
public static class PublicItemTrailEndpoint
{
    /// <summary>Maps the public item trail GET endpoint at <see cref="HnmoWebRoutes.PublicItemTrail"/>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapPublicItemTrailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(HnmoWebRoutes.PublicItemTrail, (Delegate)HandleAsync).AllowAnonymous();
        return endpoints;
    }

    /// <summary>Executes a public item trail HTTP lookup using the registered <see cref="PublicItemTrailService"/> (fail-closed 403 when unregistered).</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns>The HTTP result.</returns>
    internal static async Task<IResult> HandleAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var service = httpContext.RequestServices.GetService<PublicItemTrailService>();
        if (service is null)
        {
            return Results.Json(new { error = "Public item trail is disabled." }, statusCode: StatusCodes.Status403Forbidden);
        }

        var query = httpContext.Request.Query;
        var page = TryParseInt(query["page"], 1);
        var limit = TryParseInt(query["limit"], PublicItemTrailService.DefaultPageSize);

        var request = new PublicItemTrailRequest
        {
            Realm = query["realm"].FirstOrDefault(),
            StartDate = query["startDate"].FirstOrDefault(),
            EndDate = query["endDate"].FirstOrDefault(),
            EventCategory = query["eventCategory"].FirstOrDefault() ?? query["category"].FirstOrDefault(),
            Character = query["character"].FirstOrDefault(),
            ItemSearch = query["itemSearch"].FirstOrDefault() ?? query["q"].FirstOrDefault(),
            Page = page,
            Limit = limit,
            ClientAddress = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        };

        var result = await service.SearchAsync(request, httpContext.RequestAborted).ConfigureAwait(false);
        return ToHttpResult(httpContext, result);
    }

    private static int TryParseInt(Microsoft.Extensions.Primitives.StringValues values, int fallback)
    {
        var raw = values.FirstOrDefault();
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    }

    private static IResult ToHttpResult(HttpContext httpContext, PublicItemTrailResponse response)
    {
        return response.Status switch
        {
            PublicItemTrailStatus.Ok => Results.Json(
                new
                {
                    schemaVersion = response.SchemaVersion,
                    realm = response.Realm,
                    namesMasked = response.NamesMasked,
                    page = response.Page,
                    limit = response.Limit,
                    total = response.Total,
                    entries = response.Entries,
                },
                statusCode: StatusCodes.Status200OK),
            PublicItemTrailStatus.BadRequest => Results.Json(
                new { error = response.Error ?? "Bad request." },
                statusCode: StatusCodes.Status400BadRequest),
            PublicItemTrailStatus.Forbidden => Results.Json(
                new { error = response.Error ?? "Public item trail is disabled." },
                statusCode: StatusCodes.Status403Forbidden),
            PublicItemTrailStatus.RateLimited => CreateRateLimitedResult(httpContext, response),
            _ => Results.Json(new { error = "Unexpected error." }, statusCode: StatusCodes.Status500InternalServerError),
        };
    }

    private static IResult CreateRateLimitedResult(HttpContext httpContext, PublicItemTrailResponse response)
    {
        var retryAfterMs = response.RetryAfterMs ?? 1_000L;
        var retryAfterSeconds = Math.Max(1L, (long)Math.Ceiling(retryAfterMs / 1000.0));
        httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return Results.Json(
            new { error = response.Error ?? "Rate limit exceeded.", retryAfterMs },
            statusCode: StatusCodes.Status429TooManyRequests);
    }
}
