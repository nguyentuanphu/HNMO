// <copyright file="CashShopBannerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Public endpoint for the host's custom Cash Shop banner metadata and 152x62 JPEG image.
/// </summary>
[Route("api/website/cash-shop-banner")]
[AllowAnonymous]
public sealed class CashShopBannerController : Controller
{
    private readonly IHostSettingsService? _hostSettings;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopBannerController"/> class.
    /// </summary>
    /// <param name="hostSettings">Optional host settings service.</param>
    public CashShopBannerController(IHostSettingsService? hostSettings = null)
    {
        this._hostSettings = hostSettings;
    }

    /// <summary>
    /// Returns whether the host has uploaded a custom Cash Shop banner, its version, and its host-website link path.
    /// </summary>
    /// <returns>JSON metadata.</returns>
    [HttpGet]
    public IActionResult GetMetadata()
    {
        this.Response.Headers.CacheControl = "no-cache";
        var baseDir = this.ResolveBaseDir();
        var meta = CashShopBannerProcessor.LoadMetadata(baseDir);
        if (meta is null)
        {
            return this.Json(new { hasCustomBanner = false, version = string.Empty, linkPath = string.Empty });
        }

        return this.Json(new { hasCustomBanner = true, version = meta.Version, linkPath = meta.LinkPath });
    }

    /// <summary>
    /// Returns the host's 152x62 JPEG Cash Shop banner image.
    /// </summary>
    /// <returns>JPEG bytes, or 404 when no custom banner is configured.</returns>
    [HttpGet("image")]
    public IActionResult GetImage()
    {
        var baseDir = this.ResolveBaseDir();
        var bytes = CashShopBannerProcessor.LoadImageBytes(baseDir);
        if (bytes is null)
        {
            return this.NotFound();
        }

        this.Response.Headers.CacheControl = string.IsNullOrEmpty(this.Request.Query["v"])
            ? "no-cache"
            : "public, max-age=300";
        return this.File(bytes, "image/jpeg");
    }

    private string ResolveBaseDir() =>
        this._hostSettings?.SettingsPath is { Length: > 0 } path
            ? path
            : AppContext.BaseDirectory;
}
