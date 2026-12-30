// <copyright file="SetupCookiePreflightController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Same-origin cookie preflight probe used by the Unified Setup Wizard (<c>SO-AS-02</c>) before attempting
/// external OAuth redirects, enabling immediate same-card local admin fallback when cookies are blocked.
/// </summary>
[ApiController]
[Route("api/setup/cookie-preflight")]
[AllowAnonymous]
public sealed class SetupCookiePreflightController : ControllerBase
{
    /// <summary>Cookie name used for the short-lived same-origin preflight probe.</summary>
    public const string PreflightCookieName = "hnmo_setup_preflight";

    /// <summary>Issues a short-lived <c>HttpOnly; SameSite=Lax</c> nonce cookie for same-origin preflight.</summary>
    /// <returns>The issued nonce and whether the current request is over HTTPS.</returns>
    [HttpPost]
    public IActionResult IssueNonce()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToHexStringLower(bytes);
        var isHttps = this.Request.IsHttps;

        this.Response.Cookies.Append(
            PreflightCookieName,
            nonce,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = isHttps,
                Path = "/",
                MaxAge = TimeSpan.FromMinutes(5),
            });

        return this.Ok(new
        {
            nonce,
            isSecureContext = isHttps || IsLoopbackRequest(this.HttpContext),
        });
    }

    /// <summary>Verifies whether the browser echoed back the issued preflight cookie.</summary>
    /// <param name="nonce">The nonce returned by <see cref="IssueNonce"/>.</param>
    /// <returns>Preflight evaluation result (<c>cookiesOk</c> and <c>reasonCode</c>).</returns>
    [HttpGet]
    public IActionResult VerifyNonce([FromQuery] string? nonce)
    {
        var isSecureOrigin = this.Request.IsHttps || IsLoopbackRequest(this.HttpContext);
        var cookieValue = this.Request.Cookies[PreflightCookieName];
        var cookieMatches = !string.IsNullOrWhiteSpace(nonce)
            && !string.IsNullOrWhiteSpace(cookieValue)
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(nonce.Trim()),
                Encoding.UTF8.GetBytes(cookieValue.Trim()));

        var reason = EvaluateReason(cookieMatches, isSecureOrigin, isOffline: false);
        return this.Ok(new
        {
            cookiesOk = string.Equals(reason, "ok", StringComparison.Ordinal),
            reasonCode = reason,
        });
    }

    /// <summary>Evaluates the deterministic preflight reason code.</summary>
    /// <param name="cookieMatched">Whether the same-origin nonce cookie was echoed back.</param>
    /// <param name="isSecureOrigin">Whether the origin is HTTPS or loopback.</param>
    /// <param name="isOffline">Whether the host is offline.</param>
    /// <returns><c>ok</c>, <c>offline</c>, <c>insecure_origin</c>, or <c>cookies_blocked</c>.</returns>
    public static string EvaluateReason(bool cookieMatched, bool isSecureOrigin, bool isOffline)
    {
        if (isOffline)
        {
            return "offline";
        }

        if (!isSecureOrigin)
        {
            return "insecure_origin";
        }

        return cookieMatched ? "ok" : "cookies_blocked";
    }

    private static bool IsLoopbackRequest(HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        return remoteIp is not null && IPAddress.IsLoopback(remoteIp);
    }
}
