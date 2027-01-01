// <copyright file="EscrowEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Claims;
using HNMO.GameLogic.PlugIns.Escrow;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Read-only HTTP endpoints for Escrow public browse and authenticated account view.
/// Always emits <c>Cache-Control: no-store</c>. Provisional route constants are grouped here
/// so they can be folded directly into <c>HnmoWebRoutes.cs</c> when branches are joined.
/// </summary>
public static class EscrowEndpoints
{
    /// <summary>Provisional anonymous read-only public escrow browse route sourced from <see cref="HnmoWebRoutes"/>.</summary>
    public const string PublicBrowseRoute = HnmoWebRoutes.PublicEscrowBrowse;

    /// <summary>Provisional authenticated read-only account escrow view route sourced from <see cref="HnmoWebRoutes"/>.</summary>
    public const string AccountViewRoute = HnmoWebRoutes.EscrowAccountView;

    /// <summary>Maps read-only escrow endpoints.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapEscrowEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(PublicBrowseRoute, (Delegate)HandlePublicBrowseAsync).AllowAnonymous();
        endpoints.MapGet(AccountViewRoute, (Delegate)HandleAccountViewAsync).AllowAnonymous();
        return endpoints;
    }

    /// <summary>Handles anonymous read-only public escrow browse with <c>Cache-Control: no-store</c>.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns>The HTTP result.</returns>
    internal static Task<IResult> HandlePublicBrowseAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        httpContext.Response.Headers.CacheControl = "no-store";

        var escrow = httpContext.RequestServices.GetService<EscrowContractsPlugIn>();
        if (escrow is null || escrow.Configuration?.Enabled is not true)
        {
            return Task.FromResult(Results.Json(new { error = "Escrow contracts are disabled." }, statusCode: StatusCodes.Status403Forbidden));
        }

        var realm = httpContext.Request.Query["realm"].FirstOrDefault();
        var view = escrow.BuildPublicBrowseView(realm);
        return Task.FromResult(Results.Json(view, statusCode: StatusCodes.Status200OK));
    }

    /// <summary>Handles authenticated read-only account escrow view with <c>Cache-Control: no-store</c>.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns>The HTTP result.</returns>
    internal static Task<IResult> HandleAccountViewAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        httpContext.Response.Headers.CacheControl = "no-store";

        if (httpContext.User.Identity?.IsAuthenticated is not true)
        {
            return Task.FromResult(Results.Json(new { error = "Authentication required." }, statusCode: StatusCodes.Status401Unauthorized));
        }

        var viewerLogin = httpContext.User.FindFirstValue(ClaimTypes.Name) ?? httpContext.User.Identity.Name;
        if (string.IsNullOrWhiteSpace(viewerLogin))
        {
            return Task.FromResult(Results.Json(new { error = "Authentication required." }, statusCode: StatusCodes.Status401Unauthorized));
        }

        var escrow = httpContext.RequestServices.GetService<EscrowContractsPlugIn>();
        if (escrow is null || escrow.Configuration?.Enabled is not true)
        {
            return Task.FromResult(Results.Json(new { error = "Escrow contracts are disabled." }, statusCode: StatusCodes.Status403Forbidden));
        }

        var view = escrow.BuildAccountView(viewerLogin);
        return Task.FromResult(Results.Json(view, statusCode: StatusCodes.Status200OK));
    }
}
