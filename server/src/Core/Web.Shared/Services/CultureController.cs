// <copyright file="CultureController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

/// <summary>Sets the UI culture cookie and redirects to a local URI.</summary>
[Route("[controller]/[action]")]
[AllowAnonymous]
public sealed class CultureController(IOptions<RequestLocalizationOptions> localizationOptions) : Controller
{
    /// <summary>Sets the requested UI culture cookie when supported.</summary>
    /// <param name="culture">The culture code.</param>
    /// <param name="redirectUri">The local redirect URI.</param>
    /// <returns>A local redirect result.</returns>
    [HttpGet]
    public IActionResult Set(string? culture, string? redirectUri)
    {
        var supported = localizationOptions.Value.SupportedUICultures;
        if (!string.IsNullOrWhiteSpace(culture)
            && supported?.Any(c => string.Equals(c.Name, culture, StringComparison.OrdinalIgnoreCase)) is true)
        {
            this.Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                new CookieOptions
                {
                    SameSite = SameSiteMode.Lax,
                    Secure = this.Request.IsHttps,
                });
        }

        return this.LocalRedirect(!string.IsNullOrEmpty(redirectUri) && this.Url.IsLocalUrl(redirectUri) ? redirectUri : "/");
    }
}
