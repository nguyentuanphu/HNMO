// <copyright file="WebsiteController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.IO;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Worlds;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Publishes an allowlisted snapshot of player-facing game configuration.</summary>
/// <param name="servers">The running game servers.</param>
/// <param name="worldRegistry">Optional multi-world registry.</param>
/// <param name="persistence">Optional persistence provider for host website metadata.</param>
[ApiController]
[AllowAnonymous]
[Route("api/website")]
public sealed class WebsiteController(
    IDictionary<int, IGameServer> servers,
    WorldRegistryService? worldRegistry = null,
    IPersistenceContextProvider? persistence = null) : ControllerBase
{
    /// <summary>Reads configured worlds grouped with their sub-servers and Sydney opening times.</summary>
    /// <returns>Grouped worlds list.</returns>
    [HttpGet("worlds")]
    public IActionResult GetWorlds()
    {
        var registry = worldRegistry ?? new WorldRegistryService();
        var running = servers.Values.OfType<IGameServer>().OrderBy(s => s.Id).ToArray();
        var worlds = registry.BuildGroupedSnapshot(running, DateTimeOffset.UtcNow);
        if (this.HttpContext is not null)
        {
            this.Response.Headers.CacheControl = "no-store";
        }

        return this.Ok(new
        {
            updatedAt = DateTimeOffset.UtcNow,
            worlds,
        });
    }

    /// <summary>Publishes server metadata for the desktop launcher (name, logo, description, news, seasons, status).</summary>
    /// <returns>Launcher server metadata.</returns>
    [HttpGet("launcher-info")]
    public async ValueTask<IActionResult> GetLauncherInfoAsync()
    {
        if (this.HttpContext is not null)
        {
            this.Response.Headers.CacheControl = "no-store";
        }

        var running = servers.Values.OfType<IGameServer>().OrderBy(s => s.Id).ToArray();
        var nowUtc = DateTimeOffset.UtcNow;
        var registry = worldRegistry ?? new WorldRegistryService();
        var worlds = registry.BuildGroupedSnapshot(running, nowUtc);
        var playersOnline = running.Sum(s => s.CurrentConnections);

        WebsiteConfiguration? siteConfig = null;
        if (persistence is not null)
        {
            siteConfig = await PlugInSettings.ReadActiveAsync(
                persistence,
                typeof(WebsitePlugIn),
                () => new WebsiteConfiguration(),
                this.HttpContext?.RequestAborted ?? CancellationToken.None).ConfigureAwait(false);
        }

        var name = running.FirstOrDefault()?.Description ?? "HNMO Server";
        var description = !string.IsNullOrWhiteSpace(siteConfig?.ContentAboutEn)
            ? siteConfig!.ContentAboutEn!
            : "MU Online Season 6.3 & Season 9";
        var news = string.IsNullOrWhiteSpace(siteConfig?.ContentRoadmapEn)
            ? Array.Empty<string>()
            : siteConfig!.ContentRoadmapEn!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3).ToArray();
        var serverId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))).ToLowerInvariant()[..16];
        var version = ReadAppVersion();

        var seasons = new[]
        {
            new { id = "s6", name = "Season 6.3", port = 44406, online = running.Length > 0 },
            new { id = "s9", name = "Season 9", port = 44506, online = worlds.Any(w => string.Equals(w.Season, "s9", StringComparison.OrdinalIgnoreCase)) },
        };

        return this.Ok(new
        {
            serverId,
            name,
            description,
            news,
            logoUrl = string.Empty,
            status = running.Length > 0 ? "online" : "offline",
            maintenanceNote = string.Empty,
            playersOnline,
            version,
            connectPort = 44406,
            seasons,
            webPlayUrl = "/account.html#play",
        });
    }

    private static string ReadAppVersion()
    {
        var baseDir = AppContext.BaseDirectory;
        var versionFile = Path.Combine(baseDir, "VERSION");
        if (System.IO.File.Exists(versionFile))
        {
            var text = System.IO.File.ReadAllText(versionFile).Trim();
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }
        }

        return typeof(WebsiteController).Assembly.GetName().Version?.ToString(3) ?? "1.0.7";
    }

    /// <summary>Reads current rates, maps, classes and event rules without account data.</summary>
    /// <returns>A fresh snapshot, or 503 while no game server is available.</returns>
    [HttpGet]
    public IActionResult Get()
    {
        var running = servers.Values.OfType<GameServer>().OrderBy(server => server.Context.Id).ToArray();
        if (running.Length == 0)
        {
            return this.StatusCode(503);
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var registry = worldRegistry ?? new WorldRegistryService();
        var worlds = registry.BuildGroupedSnapshot(running.Cast<IGameServer>(), nowUtc);
        var worldByServerId = worlds
            .SelectMany(w => w.Servers.Select(s => (ServerId: s.Id, World: w)))
            .GroupBy(x => x.ServerId)
            .ToDictionary(g => g.Key, g => g.First().World);

        if (this.HttpContext is not null)
        {
            this.Response.Headers.CacheControl = "no-store";
        }

        return this.Ok(new
        {
            updatedAt = nowUtc,
            worlds,
            servers = running.Select(server =>
            {
                var context = server.Context;
                var config = context.Configuration;
                var (dropRate, zenRate) = GameServerRateStore.OpenDefault().GetRates(context.Id);
                worldByServerId.TryGetValue(context.Id, out var ownerWorld);
                return new
                {
                    id = context.Id,
                    description = server.Description,
                    vipOnly = GameServerRateStore.IsVipOnly(context),
                    pvpEnabled = context.PvpEnabled,
                    worldId = ownerWorld?.WorldId ?? "main",
                    worldNameEn = ownerWorld?.NameEn ?? "World 1",
                    worldNameVi = ownerWorld?.NameVi ?? "Thế giới 1",
                    season = ownerWorld?.Season ?? "s6",
                    seasonBadge = ownerWorld?.SeasonBadge ?? "S6.3",
                    isOpen = ownerWorld?.IsOpen ?? true,
                    openingDateUtc = ownerWorld?.OpeningDateUtc,
                    openingDateSydney = ownerWorld?.OpeningDateSydney ?? string.Empty,
                    players = context.PlayerCount,
                    capacity = context.ServerConfiguration.MaximumPlayers,
                    context.ExperienceRate,
                    context.MasterExperienceRate,
                    dropRate,
                    zenRate,
                    config.MaximumLevel,
                    config.MaximumMasterLevel,
                    config.MaximumPartySize,
                    config.MaximumCharactersPerAccount,
                    classes = config.CharacterClasses.Where(item => item.IsActive && item.CanGetCreated)
                        .Select(item => new { id = item.Number, name = item.Name.Value, requiredLevel = item.LevelRequirementByCreation }),
                    maps = context.ServerConfiguration.Maps.Where(item => item.IsActive)
                        .Select(item => new { id = item.Number, name = item.Name.Value, item.ExpMultiplier }),
                    events = config.MiniGameDefinitions.Where(item => item.IsActive)
                        .Select(item => new
                        {
                            type = item.Type.ToString(),
                            typeName = new { en = EventTypeName(item.Type.ToString(), "en"), vi = EventTypeName(item.Type.ToString(), "vi") },
                            name = item.Name.Value,
                            description = item.Description.Value,
                            level = item.GameLevel,
                            minimumLevel = item.MinimumCharacterLevel,
                            maximumLevel = item.MaximumCharacterLevel,
                            durationSeconds = item.GameDuration.TotalSeconds,
                            capacity = item.MaximumPlayerCount,
                            item.EntranceFee,
                        }),
                };
            }),
        });
    }

    /// <summary>
    /// The event's name in a language, from the server's translations of its start plug-in
    /// ("BloodCastleStartPlugIn_Name"); the type itself when there is none.
    /// </summary>
    private static string EventTypeName(string type, string language)
    {
        var name = HNMO.GameLogic.Properties.PlugInResources.ResourceManager.GetString($"{type}StartPlugIn_Name", System.Globalization.CultureInfo.GetCultureInfo(language));
        return string.IsNullOrWhiteSpace(name) || name.EndsWith("PlugIn", StringComparison.Ordinal) ? type : name;
    }
}
