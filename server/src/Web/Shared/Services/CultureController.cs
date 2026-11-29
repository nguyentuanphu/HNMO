// <copyright file="CultureController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

/// <summary>
/// A controller which sets the culture to the specified value and redirects to the specified uri.
/// </summary>
[Route("[controller]/[action]")]
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class CultureController : Controller
{
    private readonly IOptions<RequestLocalizationOptions> _localizationOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="CultureController"/> class.
    /// </summary>
    /// <param name="localizationOptions">The localization options which define the supported cultures.</param>
    public CultureController(IOptions<RequestLocalizationOptions> localizationOptions)
    {
        this._localizationOptions = localizationOptions;
    }

    /// <summary>
    /// Sets the current UI culture by writing a culture cookie and redirects to the specified URI.
    /// </summary>
    /// <param name="culture">The culture name to set, for example &quot;en-US&quot; or &quot;de-DE&quot;. If <see langword="null"/>, the culture is not changed.</param>
    /// <param name="redirectUri">The URI to which the client should be redirected after the culture has been set.</param>
    /// <returns>
    /// A local redirect to <paramref name="redirectUri"/>, or a bad request if it is missing or non-local,
    /// or if the culture is not supported.
    /// </returns>
    public IActionResult Set(string? culture, string? redirectUri)
    {
        if (string.IsNullOrEmpty(redirectUri) || !this.Url.IsLocalUrl(redirectUri))
        {
            return this.BadRequest();
        }

        if (culture is not null)
        {
            var supported = this._localizationOptions.Value.SupportedUICultures?
                .FirstOrDefault(c => string.Equals(c.Name, culture, StringComparison.OrdinalIgnoreCase));
            if (supported is null)
            {
                return this.BadRequest();
            }

            var requestCulture = new RequestCulture(supported.Name, supported.Name);
            var cookieName = CookieRequestCultureProvider.DefaultCookieName;
            var cookieValue = CookieRequestCultureProvider.MakeCookieValue(requestCulture);

            this.HttpContext.Response.Cookies.Append(cookieName, cookieValue);
        }

        return this.LocalRedirect(redirectUri);
    }
}