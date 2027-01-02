// <copyright file="WebsiteSettingsController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Net;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The website's settings (the "Website" plug-in). The secret admin path only goes to the website on
/// this computer; visitors receive only public appearance and sign-in settings.
/// </summary>
[Route("api/website/settings")]
[AllowAnonymous]
public class WebsiteSettingsController : Controller
{
    private readonly IPersistenceContextProvider _contextProvider;
    private readonly IHostSettingsService? _hostSettings;
    private readonly HostBrandState? _brandState;
    private readonly IHubFeatureGate? _featureGate;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebsiteSettingsController"/> class.
    /// </summary>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="hostSettings">Optional host settings service.</param>
    /// <param name="brandState">Optional shared brand cache.</param>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    public WebsiteSettingsController(IPersistenceContextProvider contextProvider, IHostSettingsService? hostSettings = null, HostBrandState? brandState = null, IHubFeatureGate? featureGate = null)
    {
        this._contextProvider = contextProvider;
        this._hostSettings = hostSettings;
        this._brandState = brandState;
        this._featureGate = featureGate;
    }

    /// <summary>
    /// What the website's pages may know: the theme and Google client id (empty: no Google sign-in).
    /// </summary>
    /// <returns>The public settings.</returns>
    [HttpGet("public")]
    public async Task<IActionResult> PublicAsync()
    {
        this.Response.Headers.CacheControl = "no-cache";
        var config = await this.ReadAsync().ConfigureAwait(false);
        var snapshot = await HostBrandResolver.LoadAsync(this._hostSettings, this._contextProvider, this._brandState, this._featureGate, this.HttpContext.RequestAborted).ConfigureAwait(false);
        var vip = await PlugInSettings.ReadActiveAsync<VipConfiguration>(this._contextProvider, typeof(VipPlugIn), this.HttpContext.RequestAborted).ConfigureAwait(false);
        // Also while escrow is being closed: the game then learns from the server which players still have something in it.
        var escrow = await PlugInSettings.ReadActiveOrClosingAsync<EscrowConfiguration>(this._contextProvider, typeof(EscrowContractsPlugIn), null, this.HttpContext.RequestAborted).ConfigureAwait(false);
        var hostTimeZoneId = (this._hostSettings is not null
            ? HostSettings.ResolveTimeZone(this._hostSettings.Load().TimeZoneId)
            : HostSettings.CurrentTimeZone()).Id;
        var isClassic = HNMO.GameLogic.PlugIns.ClassicRules.Active;
        var vipEnabled = vip is not null && vip.IsActiveForRealm(isClassic);
        var escrowEnabled = escrow is not null && escrow.IsActiveForRealm(isClassic);
        return this.Json(new { googleClientId = config.GoogleClientId.Trim(), theme = config.Theme.ToString().ToLowerInvariant(), requireWebsiteLogin = config.RequireWebsiteLogin, name = snapshot.EffectiveName, brand = HostBrandResolver.ToWebsiteBrand(snapshot.Brand, snapshot.WebsiteLogoUrl), vipEnabled, escrowEnabled, hostTimeZoneId });
    }

    /// <summary>
    /// What the website itself needs: the admin path too. Only for the website process on this computer,
    /// never for a request it forwarded from a visitor.
    /// </summary>
    /// <returns>The settings, or 404 for anyone else.</returns>
    [HttpGet("host")]
    public async Task<IActionResult> HostAsync()
    {
        if (WebsitePrefixMiddleware.IsThroughWebsite(this.Request)
            || this.HttpContext.Connection.RemoteIpAddress is not { } remote
            || !IPAddress.IsLoopback(remote))
        {
            return this.NotFound();
        }

        this.Response.Headers.CacheControl = "no-store";
        var config = await this.ReadAsync().ConfigureAwait(false);
        return this.Json(new { adminPath = config.AdminPath.Trim(), googleClientId = config.GoogleClientId.Trim(), requireWebsiteLogin = config.RequireWebsiteLogin });
    }

    private async Task<WebsiteConfiguration> ReadAsync() =>
        await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(this._contextProvider, typeof(WebsitePlugIn), this.HttpContext.RequestAborted).ConfigureAwait(false)
        ?? new WebsiteConfiguration();
}
