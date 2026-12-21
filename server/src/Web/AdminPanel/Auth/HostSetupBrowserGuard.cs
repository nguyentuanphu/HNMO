// <copyright file="HostSetupBrowserGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Browser-facing loopback and host-cookie guard for AdminPanel's first-run host account setup endpoints.
/// Kept separate from <see cref="HostSetupEndpoints.IsAllowedCaller"/>, which remains strict for non-browser
/// bridge-to-admin calls.
/// </summary>
public static class HostSetupBrowserGuard
{
    /// <summary>Cookie name holding the claimed launcher secret on the AdminPanel loopback origin.</summary>
    public const string HostCookieName = "hnmo_admin_host_token";

    /// <summary>Custom header required on state-changing browser setup requests as CSRF defense-in-depth.</summary>
    public const string BrowserRequestHeaderName = "X-HNMO-Host-Request";

    /// <summary>
    /// Validates that <paramref name="context"/> is a direct loopback request (not proxied, not through the
    /// website prefix) with safe same-origin <c>Sec-Fetch-Site</c> and <c>Origin</c> headers.
    /// </summary>
    /// <param name="context">The HTTP request context.</param>
    /// <returns><see langword="true"/> when the request is from the host computer's same origin.</returns>
    public static bool IsHostBrowserRequest(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
        {
            return false;
        }

        if (context.Request.Headers.TryGetValue("Sec-Fetch-Site", out var siteValues))
        {
            var site = siteValues.ToString();
            if (string.Equals(site, "cross-site", StringComparison.OrdinalIgnoreCase)
                || string.Equals(site, "same-site", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (context.Request.Headers.TryGetValue("Origin", out var originValues)
            && originValues.ToString() is { Length: > 0 } originText)
        {
            var requestPort = context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80);
            if (!Uri.TryCreate(originText, UriKind.Absolute, out var originUri)
                || !string.Equals(originUri.Scheme, context.Request.Scheme, StringComparison.OrdinalIgnoreCase)
                || !IsLocalHostName(originUri.Host)
                || !string.Equals(originUri.Host.Trim('[', ']'), context.Request.Host.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase)
                || originUri.Port != requestPort)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validates the launcher host token from <c>X-HNMO-Host-Token</c> (and optionally the <see cref="HostCookieName"/>
    /// cookie). Fails closed when <see cref="HostSetupEndpoints.TokenVariableName"/> is unset or empty.
    /// </summary>
    /// <param name="context">The HTTP request context.</param>
    /// <param name="allowCookie">Whether the HttpOnly host cookie is accepted in addition to the header.</param>
    /// <returns><see langword="true"/> when both host-origin checks and secret comparison succeed.</returns>
    public static bool HasValidHostToken(HttpContext context, bool allowCookie)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsHostBrowserRequest(context))
        {
            return false;
        }

        var expected = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var header = context.Request.Headers[HostSetupEndpoints.TokenHeaderName].ToString();
        if (MatchesSecret(header, expected))
        {
            return true;
        }

        if (allowCookie && context.Request.Cookies.TryGetValue(HostCookieName, out var cookie))
        {
            return MatchesSecret(cookie, expected);
        }

        return false;
    }

    /// <summary>
    /// Issues the <c>HttpOnly; SameSite=Strict</c> host cookie on the loopback AdminPanel origin.
    /// </summary>
    /// <param name="context">The HTTP request context.</param>
    /// <param name="token">The verified launcher secret.</param>
    public static void IssueHostCookie(HttpContext context, string token)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(token) || !IsHostBrowserRequest(context))
        {
            return;
        }

        context.Response.Cookies.Append(
            HostCookieName,
            token,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = AdminRequestOrigin.IsEffectiveHttps(context),
                Path = "/",
                IsEssential = true,
            });
    }

    private static bool MatchesSecret(string? given, string expected)
        => !string.IsNullOrEmpty(given)
           && CryptographicOperations.FixedTimeEquals(
               Encoding.UTF8.GetBytes(given),
               Encoding.UTF8.GetBytes(expected));

    private static bool IsLocalHostName(string host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
           || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
}
