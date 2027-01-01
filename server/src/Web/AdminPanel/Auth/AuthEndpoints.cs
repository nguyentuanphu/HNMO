// <copyright file="AuthEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// The http endpoints which set, remove and check the authentication cookie.
/// </summary>
/// <remarks>
/// A cookie can only be set on a http response, which an interactive blazor component doesn't have.
/// These endpoints are therefore called by the browser in the background, with a single use ticket
/// the circuit issued after it validated the credentials.
/// The check is called by a reverse proxy, see <see cref="ReverseProxyAuthenticationService"/>.
/// </remarks>
public static class AuthEndpoints
{
    /// <summary>
    /// Maps the endpoints which set, remove and check the authentication cookie.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder, to allow chaining of further calls.</returns>
    public static IEndpointRouteBuilder MapAdminPanelAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(
                AdminAuthenticationDefaults.SignInEndpointPath,
                async (SignInRequest request, HttpContext httpContext, SignInTicketService ticketService) =>
                {
                    if (!ticketService.TryRedeem(request.Ticket, out var ticket) || ticket is null)
                    {
                        return Results.Unauthorized();
                    }

                    // From afar (through the website) only with the 6-digit code (owner, 2026-11-21).
                    if (!Services.HostComputerRequest.IsFromHostComputer(httpContext)
                        && !ticket.Claims.Any(c => c.Type == AdminAuthenticationDefaults.AuthenticationMethodClaimType && c.Value == AdminAuthenticationDefaults.MultiFactorAuthenticationMethod))
                    {
                        return Results.Unauthorized();
                    }

                    var identity = new ClaimsIdentity(
                        ticket.Claims,
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        ClaimTypes.Name,
                        ClaimTypes.Role);
                    var properties = new AuthenticationProperties
                    {
                        IsPersistent = ticket.IsPersistent,
                    };

                    await httpContext.SignInAsync(
                            CookieAuthenticationDefaults.AuthenticationScheme,
                            new ClaimsPrincipal(identity),
                            properties)
                        .ConfigureAwait(false);
                    if (ticket.TrustToken is { } trust)
                    {
                        // The code was right: this browser is trusted for 30 days (owner, 2026-11-21).
                        TrustedBrowserService.SetCookie(httpContext, trust);
                    }

                    var pathBase = AdminRequestOrigin.EffectivePathBase(httpContext);
                    var trustedProxies = Services.AdminPanelEdgeProtection.ResolveTrustedControlProxies(httpContext.RequestServices);
                    var deleteCookieOptions = new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = AdminRequestOrigin.IsEffectiveHttps(httpContext, trustedProxies),
                        SameSite = SameSiteMode.Lax,
                        IsEssential = true,
                        Path = string.IsNullOrEmpty(pathBase) ? "/" : pathBase,
                    };
                    httpContext.Response.Cookies.Delete(
                        AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName,
                        deleteCookieOptions);
                    httpContext.Response.Cookies.Delete(
                        AdminAuthenticationDefaults.PendingGoogleLinkCookieName,
                        deleteCookieOptions);

                    return Results.NoContent();
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                AdminAuthenticationDefaults.GoogleStartEndpointPath,
                (HttpContext httpContext, AdminGoogleAuthService googleAuth) =>
                    googleAuth.StartAsync(httpContext, httpContext.RequestAborted))
            .AllowAnonymous();

        endpoints.MapPost(
                AdminAuthenticationDefaults.GoogleFirstHostStartEndpointPath,
                (HttpContext httpContext, AdminGoogleAuthService googleAuth) =>
                    googleAuth.StartFirstHostAsync(httpContext, httpContext.RequestAborted))
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                AdminAuthenticationDefaults.GoogleCallbackEndpointPath,
                (HttpContext httpContext, AdminGoogleAuthService googleAuth) =>
                    googleAuth.HandleCallbackAsync(httpContext, httpContext.RequestAborted))
            .AllowAnonymous();

        endpoints.MapPost(
                AdminAuthenticationDefaults.SignOutEndpointPath,
                async (HttpContext httpContext) =>
                {
                    await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                    return Results.NoContent();
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                AdminAuthenticationDefaults.ReverseProxyAuthenticationEndpointPath,
                async (HttpContext httpContext, ReverseProxyAuthenticationService authenticationService) =>
                {
                    // The proxy can require a minimum role for a location, e.g. "?role=Operator".
                    var requiredRole = httpContext.Request.Query["role"].FirstOrDefault();
                    var result = await authenticationService.AuthenticateAsync(httpContext.User, requiredRole, httpContext.RequestAborted).ConfigureAwait(false);
                    if (result is { UserName: { } userName, Role: { } role })
                    {
                        httpContext.Response.Headers[ReverseProxyAuthenticationService.UserHeaderName] = userName;
                        httpContext.Response.Headers[ReverseProxyAuthenticationService.RoleHeaderName] = role;
                        httpContext.Response.Headers[ReverseProxyAuthenticationService.GrafanaRoleHeaderName] = ReverseProxyAuthenticationService.GetGrafanaRole(role);
                    }

                    // A proxy which passes the answer to the browser, e.g. Traefik, can ask for a redirect to the login page.
                    if (result.StatusCode == StatusCodes.Status401Unauthorized
                        && httpContext.Request.Query.ContainsKey("loginRedirect"))
                    {
                        var headers = httpContext.Request.Headers;
                        var loginUrl = ReverseProxyAuthenticationService.GetLoginUrl(httpContext.Request.PathBase, headers["X-Forwarded-Uri"].FirstOrDefault());

                        // The proxy would resolve a relative url against its address of the admin panel, which isn't reachable for the browser.
                        if (headers["X-Forwarded-Proto"].FirstOrDefault() is { Length: > 0 } scheme
                            && headers["X-Forwarded-Host"].FirstOrDefault() is { Length: > 0 } host)
                        {
                            loginUrl = $"{scheme}://{host}{loginUrl}";
                        }

                        return Results.Redirect(loginUrl);
                    }

                    return Results.StatusCode(result.StatusCode);
                })
            .AllowAnonymous();

        endpoints.MapHostSetupEndpoints();

        return endpoints;
    }

    /// <summary>
    /// The request body of the sign in endpoint.
    /// </summary>
    /// <param name="Ticket">The single use ticket which was issued by the circuit.</param>
    public record SignInRequest(string Ticket);
}
