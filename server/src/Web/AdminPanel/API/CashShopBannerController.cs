// <copyright file="CashShopBannerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The host's cash shop banner for the game clients: whether there is one, its link and its picture. It's the same banner in
/// every season, because the file is next to the host settings.
/// </summary>
[Route("api/website/cash-shop-banner")]
[AllowAnonymous]
public sealed class CashShopBannerController : Controller
{
    private readonly IHostSettingsService _hostSettings;

    /// <summary>Initializes a new instance of the <see cref="CashShopBannerController"/> class.</summary>
    /// <param name="hostSettings">The host settings service.</param>
    public CashShopBannerController(IHostSettingsService hostSettings)
    {
        this._hostSettings = hostSettings;
    }

    /// <summary>Tells whether there is a banner, its version and its link (a path on the host's own website, or empty).</summary>
    /// <returns>The JSON answer.</returns>
    [HttpGet]
    public IActionResult Get()
    {
        this.Response.Headers.CacheControl = "no-cache";
        var banner = CashShopBannerStore.Load(this._hostSettings.SettingsFilePath);
        return this.Json(new { hasCustomBanner = banner is not null, version = banner?.Version ?? string.Empty, linkPath = banner?.LinkPath ?? string.Empty });
    }

    /// <summary>Gives the picture.</summary>
    /// <param name="v">The version the client knows; only the picture of the current version may be cached.</param>
    /// <returns>The JPEG, or 404 when there is no banner.</returns>
    [HttpGet("image")]
    public IActionResult GetImage([FromQuery] string? v)
    {
        var banner = CashShopBannerStore.Load(this._hostSettings.SettingsFilePath);
        this.Response.Headers.CacheControl = banner is not null && v == banner.Version ? "public, max-age=300" : "no-cache";
        if (banner is null)
        {
            return this.NotFound();
        }

        this.Response.Headers.XContentTypeOptions = "nosniff";
        return this.File(banner.Image, "image/jpeg");
    }
}
