// <copyright file="LanguageCookie.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;

/// <summary>
/// The cookie which remembers the language of the admin panel in the browser.
/// </summary>
public static class LanguageCookie
{
    /// <summary>
    /// How long the browser remembers the language, also after it was closed.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);

    /// <summary>
    /// Adds the cookie to the response. It's valid for the whole address (path "/"), so also below the website's admin path.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="cultureName">The name of the supported culture.</param>
    public static void Append(HttpContext context, string cultureName)
    {
        context.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(cultureName, cultureName)),
            new CookieOptions
            {
                MaxAge = Lifetime,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                HttpOnly = true,

                // Only over HTTPS: on a home network with plain HTTP, the browser would refuse a secure cookie.
                Secure = IsEffectiveHttps(context),
            });
    }

    /// <summary>
    /// Determines whether the request arrived over HTTPS directly or via a trusted loopback gateway with <c>X-Forwarded-Proto: https</c>.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns><see langword="true"/> when transport is effectively HTTPS.</returns>
    public static bool IsEffectiveHttps(HttpContext context)
    {
        return context.Request.IsHttps
            || (context.Connection.RemoteIpAddress is { } remote
                && IPAddress.IsLoopback(remote)
                && string.Equals(context.Request.Headers["X-Forwarded-Proto"].FirstOrDefault()?.Trim(), Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }
}
