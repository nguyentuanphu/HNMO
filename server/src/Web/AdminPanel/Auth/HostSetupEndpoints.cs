// <copyright file="HostSetupEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Cryptography;
using System.Text;
using HNMO.Web.AdminPanel.Services;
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
                async (HttpContext context, FirstAccountRequest request, FirstHostAccountService service) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var created = await service.CreateFirstWithWebsiteKeyAsync(request.Name, request.Email, request.Password, request.Confirmation, context.RequestAborted).ConfigureAwait(false);
                    context.Response.Headers.CacheControl = "no-store";
                    return ToResult(created.Status, created.WebsiteKey);
                })
            .AllowAnonymous()
            .DisableAntiforgery();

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

    private static IResult ToResult(HostAccountStatus status, string? websiteKey = null)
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
        return websiteKey is null
            ? Results.Json(new { status = status.ToString() }, statusCode: code)
            : Results.Json(new { status = status.ToString(), websiteKey }, statusCode: code);
    }

    /// <summary>The body of the account creation.</summary>
    /// <param name="Name">The login name.</param>
    /// <param name="Email">The private e-mail address.</param>
    /// <param name="Password">The password.</param>
    /// <param name="Confirmation">The password again.</param>
    public sealed record FirstAccountRequest(string? Name, string? Email, string? Password, string? Confirmation);

    /// <summary>The body of the password reset.</summary>
    /// <param name="Name">The login name; empty for the only Administrator.</param>
    /// <param name="Password">The new password.</param>
    /// <param name="Confirmation">The password again.</param>
    public sealed record ResetPasswordRequest(string? Name, string? Password, string? Confirmation);
}
