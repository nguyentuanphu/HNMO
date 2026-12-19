// <copyright file="WebsiteLeftoversController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Public Combining Leftovers &amp; Surplus Material Exchange endpoint (<c>GET /api/website/leftovers</c>).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/website/leftovers")]
[RequiresHubFeature("studio-content:rules-balance", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteLeftoversController(IPersistenceContextProvider persistence) : ControllerBase
{
    /// <summary>Gets configured leftover upgrade recipes and surplus exchange offers.</summary>
    /// <returns>Plain-ASCII JSON; <c>"enabled":false</c> when disabled.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        var cancellationToken = this.HttpContext.RequestAborted;
        var configuration = await PlugInSettings.ReadActiveAsync<CombiningLeftoversConfiguration>(
            persistence,
            typeof(CombiningLeftoversPlugIn),
            () => new CombiningLeftoversConfiguration(),
            cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            return this.Content("{\"v\":1,\"enabled\":false}", "application/json");
        }

        // A Season Plan without saved settings is off in game too (its configuration stays null). The Season Plan cap lowers the Admin cap (only while the Season Plan is on and its opened stages give one).
        var seasonConfiguration = await PlugInSettings.ReadActiveAsync<SeasonPlanConfiguration>(
            persistence,
            typeof(SeasonPlanPlugIn),
            cancellationToken).ConfigureAwait(false);
        var seasonCap = SeasonPlanEngine.CapFor(seasonConfiguration, DateTime.UtcNow);
        var engine = new CombiningLeftoversEngine(configuration, CombiningLeftoversStore.Open(configuration.FileName), enabled: true);
        return this.Content(CombiningLeftoversStateWriter.WritePublic(engine, seasonCap > 0 ? seasonCap : null), "application/json");
    }
}
