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
        endpoints.MapPost("/auth/complete", (Delegate)CompleteHttpAsync).AllowAnonymous().DisableAntiforgery();
        endpoints.MapPost("/auth/logout", (Delegate)LogoutAsync).AllowAnonymous().DisableAntiforgery();
        return endpoints;
    }

    /// <summary>Handles HTTP <c>POST /auth/complete</c> accepting both form posts (from <c>Login.razor</c>) and JSON payloads.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <param name="tickets">The ticket store.</param>
    /// <returns>The HTTP result.</returns>
    internal static async Task<IResult> CompleteHttpAsync(HttpContext httpContext, SignInTicketService tickets)
    {
        string? ticketValue;
        bool isFormSubmission;
        if (httpContext.Request.HasFormContentType)
        {
            isFormSubmission = true;
            var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
            ticketValue = form["ticket"].ToString();
        }
        else if (httpContext.Request.HasJsonContentType())
        {
            isFormSubmission = false;
            var payload = await httpContext.Request.ReadFromJsonAsync<CompleteRequest>(httpContext.RequestAborted).ConfigureAwait(false);
            ticketValue = payload?.Ticket;
        }
        else
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (string.IsNullOrWhiteSpace(ticketValue))
        {
            return Results.Unauthorized();
        }

        var result = await CompleteAsync(new CompleteRequest(ticketValue), httpContext, tickets).ConfigureAwait(false);
        if (isFormSubmission && result is Microsoft.AspNetCore.Http.HttpResults.NoContent)
        {
            var redirectTarget = httpContext.Request.PathBase.HasValue
                ? $"{httpContext.Request.PathBase.Value!.TrimEnd('/')}/"
                : "/";
            return Results.Redirect(redirectTarget);
        }

        return result;
    }

    /// <summary>Handles <c>POST /auth/complete</c> by redeeming a single-use ticket and signing in.</summary>
    /// <param name="request">The complete-sign-in request.</param>
    /// <param name="httpContext">The HTTP context.</param>
    /// <param name="tickets">The ticket store.</param>
    /// <returns>The HTTP result.</returns>
    internal static async Task<IResult> CompleteAsync(CompleteRequest request, HttpContext httpContext, SignInTicketService tickets)
    {
        if (!tickets.TryRedeem(request.Ticket, out var ticket) || ticket is null)
        {
            return Results.Unauthorized();
        }

        if (IsRemoteRequest(httpContext)
            && !ticket.Claims.Any(c => c.Type == AdminLoginService.AmrClaimType && string.Equals(c.Value, "mfa", StringComparison.Ordinal)))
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
    }

    /// <summary>Handles <c>POST /auth/logout</c> by signing out the Admin Panel cookie.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns>The HTTP result.</returns>
    internal static async Task<IResult> LogoutAsync(HttpContext httpContext)
    {
        await httpContext.SignOutAsync(AdminAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>Determines whether <paramref name="httpContext"/> originated from a non-host-computer (remote) request.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <returns><c>true</c> if the request came through forwarding/website prefix or a non-loopback address.</returns>
    internal static bool IsRemoteRequest(HttpContext httpContext)
    {
        if (httpContext.Items.ContainsKey("WebsitePrefix")
            || httpContext.Request.Headers.ContainsKey("X-Forwarded-For")
            || httpContext.Request.Headers.ContainsKey("X-Forwarded-Host"))
        {
            return true;
        }

        var remoteIp = httpContext.Connection.RemoteIpAddress;
        return remoteIp is not null && !System.Net.IPAddress.IsLoopback(remoteIp);
    }

    /// <summary>Request payload for <c>POST /auth/complete</c>.</summary>
    /// <param name="Ticket">The single-use sign-in ticket.</param>
    public sealed record CompleteRequest(string Ticket);
}
