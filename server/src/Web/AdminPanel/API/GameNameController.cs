// <copyright file="GameNameController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The game's shared name, links, and brand summary which players see across the website and web game
/// (no login needed: shown on the login and home screens). Reads unified <see cref="HostBrandSettings"/>
/// with automatic one-time migration from Season 6.3 <see cref="GameNamePlugIn"/>.
/// </summary>
[Route("api/")]
[AllowAnonymous]
public class GameNameController : Controller
{
    private readonly IPersistenceContextProvider _contextProvider;
    private readonly IHostSettingsService? _hostSettings;
    private readonly HostBrandState? _brandState;
    private readonly IHubFeatureGate? _featureGate;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameNameController"/> class.
    /// </summary>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="hostSettings">Optional host settings service.</param>
    /// <param name="brandState">Optional shared brand cache.</param>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    public GameNameController(IPersistenceContextProvider contextProvider, IHostSettingsService? hostSettings = null, HostBrandState? brandState = null, IHubFeatureGate? featureGate = null)
    {
        this._contextProvider = contextProvider;
        this._hostSettings = hostSettings;
        this._brandState = brandState;
        this._featureGate = featureGate;
    }

    /// <summary>
    /// Gets the game's unified name and safe community links.
    /// </summary>
    /// <returns>The name, logo URL, and HTTPS links.</returns>
    [HttpGet]
    [Route("game-name")]
    public async Task<IActionResult> GetGameNameAsync()
    {
        if (this.Response is not null)
        {
            this.Response.Headers.CacheControl = "no-cache";
        }

        if (!(this._featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return this.Json(new
            {
                name = HostBrandSettings.DefaultName,
                shortDescription = string.Empty,
                logoUrl = string.Empty,
                accentColor = string.Empty,
                links = new
                {
                    website = string.Empty,
                    zalo = string.Empty,
                    discord = string.Empty,
                    facebook = string.Empty,
                },
            });
        }

        var snapshot = await HostBrandResolver.LoadAsync(this._hostSettings, this._contextProvider, this._brandState, this._featureGate, this.HttpContext?.RequestAborted ?? default).ConfigureAwait(false);
        var b = snapshot.Brand;
        return this.Json(new
        {
            name = snapshot.EffectiveName,
            shortDescription = b.EffectiveShortDescription,
            logoUrl = snapshot.WebsiteLogoUrl,
            accentColor = b.AccentColor,
            links = new
            {
                website = HostSettingsValidator.ValidateBrand(b, requireName: false).Count == 0 ? b.WebsiteLink : string.Empty,
                zalo = SafeLink(b.ZaloLink),
                discord = SafeLink(b.DiscordLink),
                facebook = SafeLink(b.FacebookLink),
            },
        });
    }

    /// <summary>
    /// Only https links go to the players' pages; anything else is left out.
    /// </summary>
    private static string SafeLink(string link)
    {
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) ? uri.AbsoluteUri : string.Empty;
    }
}
