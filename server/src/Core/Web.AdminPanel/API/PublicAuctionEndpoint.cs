// <copyright file="PublicAuctionEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.ItemAuction;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Maps the anonymous, non-cached, read-only public auction listing endpoint.</summary>
public static class PublicAuctionEndpoint
{
    /// <summary>Provisional route path constant sourced from <see cref="HnmoWebRoutes"/>.</summary>
    public const string RoutePath = HnmoWebRoutes.PublicAuction;

    /// <summary>Maps <c>GET /api/public/auctions</c> with anonymous read-only access and <c>Cache-Control: no-store</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapPublicAuctionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(RoutePath, HandleGet).AllowAnonymous();
        return endpoints;
    }

    /// <summary>Builds a redacted public auction response for <paramref name="service"/> at <paramref name="utcNow"/>.</summary>
    /// <param name="service">Optional <see cref="ItemAuctionService"/> instance.</param>
    /// <param name="itemDefinitions">Optional item definition catalog for localized names and icon links.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The redacted response (with <c>Shown == false</c> when unconfigured or community pages are off).</returns>
    public static ItemAuctionPublicResponse BuildResponse(
        ItemAuctionService? service,
        IReadOnlyCollection<ItemDefinition>? itemDefinitions,
        DateTime utcNow)
    {
        if (service is null)
        {
            var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
            return new ItemAuctionPublicResponse(1, false, false, new DateTimeOffset(utc).ToUnixTimeMilliseconds(), false, []);
        }

        return service.GetPublicListingResponse(itemDefinitions, utcNow);
    }

    private static IResult HandleGet(HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var service = httpContext.RequestServices.GetService<ItemAuctionService>();
        var definitions = httpContext.RequestServices.GetService<IReadOnlyCollection<ItemDefinition>>();
        var response = BuildResponse(service, definitions, DateTime.UtcNow);
        return response.Shown ? Results.Ok(response) : Results.NotFound(response);
    }
}
