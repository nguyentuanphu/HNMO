// <copyright file="WebsiteArenaController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The HNMO Arena's ranked 1v1 leaderboards for the public website (all time and this Sydney week). Only the Arena
/// program's admin panel has them; the website asks it through the web server's /website/arena.
/// </summary>
[Route("api/website/arena")]
[AllowAnonymous]
[RequiresHubFeature("studio-content:arena", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteArenaController(IPersistenceContextProvider contextProvider) : Controller
{
    /// <summary>The leaderboards.</summary>
    /// <returns>Plain JSON: enabled, week, allTime, thisWeek.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        if (!CommunityPages.AreShown)
        {
            return this.Content(CommunityPages.NotShownJson, "application/json");
        }

        if (!HnmoSeasonInstance.IsArena)
        {
            return this.Content("{\"enabled\":false}", "application/json");
        }

        var cfg = await PlugInSettings.ReadActiveAsync<ArenaConfiguration>(contextProvider, typeof(ArenaPlugIn), () => new ArenaConfiguration(), this.HttpContext.RequestAborted).ConfigureAwait(false)
            ?? new ArenaConfiguration();
        var hostZone = this.ResolveHostTimeZone();
        var json = ArenaDuels.LeaderboardJson(ArenaStore.Open(cfg.FileName), hostZone);
        return this.Content("{\"enabled\":true," + json[1..], "application/json");
    }

    private TimeZoneInfo ResolveHostTimeZone()
    {
        var services = this.HttpContext?.RequestServices;
        if (services?.GetService(typeof(IServerProvider)) is IServerProvider provider
            && provider.Servers.OfType<HNMO.GameLogic.IGameServerContextProvider>().FirstOrDefault() is { } running)
        {
            return running.Context.ServerTimeZone;
        }

        if (services?.GetService(typeof(HNMO.Web.AdminPanel.Services.IHostSettingsService)) is HNMO.Web.AdminPanel.Services.IHostSettingsService hostSettings)
        {
            return HostSettings.ResolveTimeZone(hostSettings.Load().TimeZoneId);
        }

        return HostSettings.ResolveTimeZone(null);
    }
}
