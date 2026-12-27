// <copyright file="ThemeController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>Sets the admin UI theme cookie and redirects to a local URI.</summary>
[Route("[controller]/[action]")]
[AllowAnonymous]
public sealed class ThemeController : Controller
{
    /// <summary>Cookie name storing the selected theme.</summary>
    public const string CookieName = "hnmo-theme";

    /// <summary>Sets the theme cookie to <c>dark</c> or <c>light</c>.</summary>
    /// <param name="theme">The requested theme.</param>
    /// <param name="redirectUri">The local redirect URI.</param>
    /// <returns>A local redirect result.</returns>
    [HttpGet]
    public IActionResult Set(string? theme, string? redirectUri)
    {
        var normalized = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        this.Response.Cookies.Append(
            CookieName,
            normalized,
            new CookieOptions
            {
                MaxAge = TimeSpan.FromDays(365),
                SameSite = SameSiteMode.Lax,
                HttpOnly = false,
                IsEssential = true,
            });

        return this.LocalRedirect(!string.IsNullOrEmpty(redirectUri) && this.Url.IsLocalUrl(redirectUri) ? redirectUri : "/");
    }
}
