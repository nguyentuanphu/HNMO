// <copyright file="AuthEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>Minimal HTTP endpoints for <c>POST /auth/complete</c> and <c>POST /auth/logout</c> (§2.2).</summary>
public static class AuthEndpoints
{
    /// <summary>Maps Admin Panel authentication endpoints.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAdminAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/auth/complete", async (CompleteRequest request, HttpContext httpContext, SignInTicketService tickets) =>
        {
            if (!tickets.TryRedeem(request.Ticket, out var ticket) || ticket is null)
            {
                return Results.Unauthorized();
            }

            var identity = new ClaimsIdentity(ticket.Claims, AdminAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            await httpContext.SignInAsync(
                AdminAuthenticationDefaults.AuthenticationScheme,
                principal,
                new AuthenticationProperties { IsPersistent = ticket.IsPersistent }).ConfigureAwait(false);

            httpContext.Response.Cookies.Delete(AdminAuthenticationDefaults.ExternalTwoFactorCookieName);
            return Results.NoContent();
        }).AllowAnonymous();

        endpoints.MapPost("/auth/logout", async (HttpContext httpContext) =>
        {
            await httpContext.SignOutAsync(AdminAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            return Results.NoContent();
        }).AllowAnonymous();

        return endpoints;
    }

    /// <summary>Request payload for <c>POST /auth/complete</c>.</summary>
    /// <param name="Ticket">The single-use sign-in ticket.</param>
    public sealed record CompleteRequest(string Ticket);
}
