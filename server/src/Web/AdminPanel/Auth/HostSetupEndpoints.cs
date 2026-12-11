// <copyright file="HostSetupEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// The endpoints the host's launcher uses to make the first host account and to reset a lost password. Not for
/// browsers: they answer only to a program on this computer (no forwarding headers, not through the website, no
/// browser origin), and the launcher's secret (<see cref="TokenVariableName"/>) must match when one is configured.
/// </summary>
public static class HostSetupEndpoints
{
    /// <summary>The environment variable which carries the launcher's secret to the admin panel.</summary>
    public const string TokenVariableName = "HNMO_HOST_SETUP_TOKEN";

    /// <summary>The header which carries the secret.</summary>
    public const string TokenHeaderName = "X-HNMO-Host-Token";

    /// <summary>The path of the state and of the account creation.</summary>
    public const string FirstAccountPath = "/api/host-setup/first-account";

    /// <summary>The path of the password reset.</summary>
    public const string ResetPasswordPath = "/api/host-setup/reset-password";

    /// <summary>The path of this program's endpoint snapshot (the web bridge on this computer only).</summary>
    public const string EndpointsPath = "/api/internal/endpoints";

    /// <summary>
    /// Maps the endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same builder.</returns>
    public static IEndpointRouteBuilder MapHostSetupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                FirstAccountPath,
                async (HttpContext context, FirstHostAccountService service) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var state = await service.GetStateAsync(context.RequestAborted).ConfigureAwait(false);
                    return Results.Json(new { databaseReady = state.DatabaseReady, needsFirstAccount = state.NeedsFirstAccount });
                })
            .AllowAnonymous();

        endpoints.MapPost(
                FirstAccountPath,
                async (HttpContext context, FirstAccountRequest request, FirstHostAccountService service)
                    => await HandleFirstAccountAsync(context, request, service).ConfigureAwait(false))
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                "/api/host-setup/auto-signin",
                async (HttpContext context, string? token, FirstHostAccountService service, IAdminUserRepository users) =>
                {
                    if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (!service.TryConsumeOneTimeSignInToken(token, out var loginName))
                    {
                        return Results.Redirect("/login");
                    }

                    var user = await users.GetByNormalizedLoginNameAsync(loginName.Trim().ToUpperInvariant(), context.RequestAborted).ConfigureAwait(false);
                    if (user is null)
                    {
                        return Results.Redirect("/login");
                    }

                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        CreateAutoSignInPrincipal(user),
                        new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);
                    return Results.Redirect("/");
                })
            .AllowAnonymous();

        endpoints.MapPost(
                ResetPasswordPath,
                async (HttpContext context, ResetPasswordRequest request, FirstHostAccountService service) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var status = await service.ResetPasswordAsync(request.Name, request.Password, request.Confirmation, context.RequestAborted).ConfigureAwait(false);
                    return ToResult(status);
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                "/api/internal/shutdown",
                (HttpContext context, Microsoft.Extensions.Hosting.IHostApplicationLifetime lifetime) =>
                {
                    if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var expected = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN");
                    var provided = context.Request.Headers["X-HNMO-Shutdown-Token"].ToString();
                    if (string.IsNullOrEmpty(expected)
                        || string.IsNullOrEmpty(provided)
                        || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                            System.Text.Encoding.UTF8.GetBytes(expected),
                            System.Text.Encoding.UTF8.GetBytes(provided)))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    lifetime.StopApplication();
                    return Results.Ok(new { ok = true });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        // The endpoints of this program (this Realm) as they really are: role, ports, advertised port, bridge listener and
        // the state of each bind (finding 3 of the bridge readiness audit). For the web bridge on this computer only:
        // never through the website, never from a browser, with the launcher's secret when it set one.
        endpoints.MapGet(
                EndpointsPath,
                (HttpContext context) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Json(new
                    {
                        realm = HNMO.Interfaces.HnmoSeasonInstance.Current,
                        processId = Environment.ProcessId,
                        processStartedUtc = HNMO.Network.EndpointRegistry.ProcessStartedUtc,
                        bridgePortOffset = HNMO.Network.ProxyHeader.BridgePortOffset,
                        bridgePortOffsetError = HNMO.Network.ProxyHeader.BridgePortOffsetError,
                        endpoints = HNMO.Network.EndpointRegistry.Snapshot().Select(e => new
                        {
                            role = e.Role,
                            serverId = e.ServerId,
                            clientVariant = e.ClientVariant,
                            primaryBindAddress = e.PrimaryBindAddress,
                            primaryPort = e.PrimaryPort,
                            primaryState = e.PrimaryState.ToString(),
                            advertisedHost = e.AdvertisedHost,
                            advertisedPort = e.AdvertisedPort,
                            bridgeBindAddress = e.BridgeBindAddress,
                            bridgePort = e.BridgePort,
                            bridgeState = e.BridgeState.ToString(),
                            bridgeError = e.BridgeError,
                            bridgeAttempts = e.BridgeAttempts,
                            bridgeBoundUtc = e.BridgeBoundUtc,
                        }),
                    });
                })
            .AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Decides whether the caller is the launcher on this computer.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="tokenRequired">Whether the launcher's secret must be configured (then it must match).</param>
    /// <returns>Whether the request may go on.</returns>
    public static bool IsAllowedCaller(HttpContext context, bool tokenRequired)
    {
        if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
        {
            return false;
        }

        // A browser always adds these; the launcher (a program) never does. A web page can't use these endpoints.
        if (context.Request.Headers.ContainsKey("Origin") || context.Request.Headers.ContainsKey("Sec-Fetch-Site"))
        {
            return false;
        }

        var expected = Environment.GetEnvironmentVariable(TokenVariableName);
        if (string.IsNullOrEmpty(expected))
        {
            return !tokenRequired;
        }

        var given = context.Request.Headers[TokenHeaderName].ToString();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>
    /// The cookie principal of the one-time sign-in after the first host account: the same claims as a password login
    /// (security stamp included), so the cookie's revalidation (<see cref="AdminPrincipalValidator"/>) keeps it.
    /// </summary>
    /// <param name="user">The new host account.</param>
    /// <returns>The principal.</returns>
    internal static ClaimsPrincipal CreateAutoSignInPrincipal(AdminUser user)
        => new(new ClaimsIdentity(
            AdminLoginService.CreateClaims(user, usedSecondFactor: false),
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimTypes.Name,
            ClaimTypes.Role));

    internal static async Task<IResult> HandleFirstAccountAsync(HttpContext context, FirstAccountRequest request, FirstHostAccountService service)
    {
        if (!IsAllowedCaller(context, tokenRequired: false))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!request.DisclaimerAccepted)
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { status = "DisclaimerRequired" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var created = await service.CreateFirstWithWebsiteKeyAsync(request.Name, request.Email, request.Password, request.Confirmation, context.RequestAborted).ConfigureAwait(false);
        context.Response.Headers.CacheControl = "no-store";
        if (created.Status == HostAccountStatus.Done)
        {
            var settingsPath = HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
            var settings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath) ?? new HNMO.Interfaces.HostSettings();
            settings.HostDisclaimerAcceptedAtUtc = DateTimeOffset.UtcNow;
            settings.HostLoginName = request.Name?.Trim() ?? string.Empty;
            settings.HostDisclaimerVersion = string.IsNullOrWhiteSpace(request.DisclaimerVersion)
                ? HNMO.Interfaces.HostSettings.CurrentHostDisclaimerVersion
                : request.DisclaimerVersion.Trim();
            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);

            var hostName = request.HostName?.Trim() ?? string.Empty;
            var hostContact = request.HostContact?.Trim() ?? string.Empty;
            if (hostName.Length > 0 || hostContact.Length > 0)
            {
                HNMO.GameLogic.DeveloperHub.ChangeState(s =>
                {
                    if (hostName.Length > 0)
                    {
                        s.HostName = hostName;
                    }

                    if (hostContact.Length > 0)
                    {
                        s.HostContact = hostContact;
                    }
                });
            }
        }

        var signInToken = created.Status == HostAccountStatus.Done && !string.IsNullOrWhiteSpace(request.Name)
            ? service.CreateOneTimeSignInToken(request.Name.Trim())
            : null;
        return ToResult(created.Status, created.WebsiteKey, signInToken);
    }

    private static IResult ToResult(HostAccountStatus status, string? websiteKey = null, string? signInToken = null)
    {
        var code = status switch
        {
            HostAccountStatus.Done => StatusCodes.Status200OK,
            HostAccountStatus.NotAllowed => StatusCodes.Status409Conflict,
            HostAccountStatus.DatabaseNotReady => StatusCodes.Status503ServiceUnavailable,
            HostAccountStatus.RateLimited => StatusCodes.Status429TooManyRequests,
            HostAccountStatus.Failed => StatusCodes.Status500InternalServerError,
            _ => StatusCodes.Status400BadRequest,
        };
        if (websiteKey is not null || signInToken is not null)
        {
            return Results.Json(new { status = status.ToString(), websiteKey, signInToken }, statusCode: code);
        }

        return Results.Json(new { status = status.ToString() }, statusCode: code);
    }

    /// <summary>The body of the account creation.</summary>
    /// <param name="Name">The login name.</param>
    /// <param name="Email">The private e-mail address.</param>
    /// <param name="Password">The password.</param>
    /// <param name="Confirmation">The password again.</param>
    /// <param name="DisclaimerAccepted">Whether the host read and accepted the developer disclaimer.</param>
    /// <param name="DisclaimerVersion">The version of the disclaimer text accepted.</param>
    /// <param name="HostName">Optional host name saved for developer hub reports.</param>
    /// <param name="HostContact">Optional host contact saved for developer hub reports.</param>
    public sealed record FirstAccountRequest(
        string? Name,
        string? Email,
        string? Password,
        string? Confirmation,
        bool DisclaimerAccepted = false,
        string? DisclaimerVersion = null,
        string? HostName = null,
        string? HostContact = null);

    /// <summary>The body of the password reset.</summary>
    /// <param name="Name">The login name; empty for the only Administrator.</param>
    /// <param name="Password">The new password.</param>
    /// <param name="Confirmation">The password again.</param>
    public sealed record ResetPasswordRequest(string? Name, string? Password, string? Confirmation);
}
