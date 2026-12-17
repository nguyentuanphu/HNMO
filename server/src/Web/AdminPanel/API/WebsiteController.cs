// <copyright file="WebsiteController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Publishes an allowlisted snapshot of player-facing game configuration.</summary>
/// <param name="servers">The running game servers.</param>
/// <param name="worldRegistry">Optional multi-world registry.</param>
/// <param name="persistence">Optional persistence provider for host website metadata.</param>
/// <param name="hostSettings">Optional host settings service for shared brand &amp; logo.</param>
[ApiController]
[AllowAnonymous]
[Route("api/website")]
public sealed class WebsiteController(
    IDictionary<int, IGameServer> servers,
    WorldRegistryService? worldRegistry = null,
    IPersistenceContextProvider? persistence = null,
    IHostSettingsService? hostSettings = null) : ControllerBase
{
    /// <summary>Serves the uploaded host brand logo bytes with validated raster MIME type and nosniff header.</summary>
    /// <returns>The sanitized logo image, or 404 when no uploaded logo exists.</returns>
    [HttpGet("brand-logo")]
    public IActionResult GetBrandLogo()
    {
        var settingsPath = HostBrandResolver.ResolveSettingsPath(hostSettings);
        var settings = HostSettingsStore.TryLoad(settingsPath);
        var loaded = HostBrandLogoProcessor.TryLoadLogo(settingsPath, settings?.Brand?.LogoFileName);
        if (loaded is null)
        {
            return this.NotFound();
        }

        if (this.Response is not null)
        {
            this.Response.Headers["X-Content-Type-Options"] = "nosniff";
            this.Response.Headers.CacheControl = "public, max-age=300";
        }

        return this.File(loaded.Value.Bytes, loaded.Value.ContentType);
    }
    /// <summary>Reads configured worlds grouped with their sub-servers and Sydney opening times.</summary>
    /// <returns>Grouped worlds list.</returns>
    [HttpGet("worlds")]
    public IActionResult GetWorlds()
    {
        var registry = worldRegistry ?? new WorldRegistryService();
        var running = servers.Values.OfType<IGameServer>().OrderBy(s => s.Id).ToArray();
        var worlds = registry.BuildGroupedSnapshot(running, DateTimeOffset.UtcNow, GetPublicPlayerCount);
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
        var worlds = registry.BuildGroupedSnapshot(running, nowUtc, GetPublicPlayerCount);
        var playersOnline = running.Sum(GetPublicPlayerCount);

        WebsiteConfiguration? siteConfig = null;
        NewsConfiguration? newsConfig = null;
        var ct = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        if (persistence is not null)
        {
            siteConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), ct).ConfigureAwait(false);
            newsConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(NewsPlugIn), () => new NewsConfiguration(), ct).ConfigureAwait(false);
        }

        var snapshot = await HostBrandResolver.LoadAsync(hostSettings, persistence, ct).ConfigureAwait(false);
        var hasBrandName = !string.IsNullOrWhiteSpace(snapshot.Brand.Name);
        var name = hasBrandName
            ? snapshot.EffectiveName
            : running.FirstOrDefault()?.Description ?? snapshot.EffectiveName;
        var description = !string.IsNullOrWhiteSpace(snapshot.Brand.ShortDescription)
            ? snapshot.Brand.ShortDescription.Trim()
            : !string.IsNullOrWhiteSpace(siteConfig?.ContentAboutEn)
                ? siteConfig!.ContentAboutEn!
                : "MU Online Season 6.3 & Season 9";
        var logoUrl = !string.IsNullOrWhiteSpace(snapshot.WebsiteLogoUrl) ? snapshot.WebsiteLogoUrl : SafeLogoUrl(snapshot.Brand.LogoUrl);

        string[] news = [];
        if (newsConfig is not null && (newsConfig.AllowWebsite || newsConfig.ShowLoginPanel))
        {
            var store = NewsStore.Open(newsConfig.FileName);
            news = store.ListPublished(nowUtc.UtcDateTime, 3)
                .Select(e => string.IsNullOrWhiteSpace(e.TitleEn) ? e.BodyEn : e.TitleEn)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t!.Trim())
                .ToArray();
        }

        if (news.Length == 0 && !string.IsNullOrWhiteSpace(siteConfig?.ContentRoadmapEn))
        {
            news = siteConfig!.ContentRoadmapEn!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3).ToArray();
        }

        var loadedSettings = snapshot.Settings;
        var connectPort = loadedSettings.ConnectServerPort is >= 1 and <= 65535 ? loadedSettings.ConnectServerPort : 44406;
        var s9Port = connectPort + 100 <= 65535 ? connectPort + 100 : 44506;
        var serverId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))).ToLowerInvariant()[..16];
        var version = ReadAppVersion();

        var seasonsList = new List<object>
        {
            new { id = "s6", name = "Season 6.3", port = connectPort, online = running.Length > 0 },
            new { id = "s9", name = "Season 9", port = s9Port, online = worlds.Any(w => string.Equals(w.Season, "s9", StringComparison.OrdinalIgnoreCase)) },
        };
        if (loadedSettings.ClassicEnabled)
        {
            seasonsList.Add(new { id = "classic", name = "Classic 0.97d", port = 44405, online = running.Length > 0 });
        }

        var seasons = seasonsList.ToArray();

        return this.Ok(new
        {
            serverId,
            name,
            description,
            news,
            logoUrl,
            accentColor = snapshot.Brand.AccentColor,
            status = running.Length > 0 ? "online" : "offline",
            maintenanceNote = string.Empty,
            playersOnline,
            version,
            connectPort,
            seasons,
            webPlayUrl = "/account.html#play",
        });
    }

    private static int GetPublicPlayerCount(IGameServer server)
        => server is IGameServerContextProvider provider
            ? provider.Context.HumanLoggedInPlayerCount
            : server.ServerState == ServerState.Started
                ? server.CurrentConnections
                : 0;

    private static string SafeLogoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 500
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            return !trimmed.StartsWith("//", StringComparison.Ordinal) ? trimmed : string.Empty;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return string.Empty;
        }

        var isLocalHttp = uri.Scheme == Uri.UriSchemeHttp
            && (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        return uri.Scheme == Uri.UriSchemeHttps || isLocalHttp
            ? uri.AbsoluteUri
            : string.Empty;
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
        var worlds = registry.BuildGroupedSnapshot(running.Cast<IGameServer>(), nowUtc, GetPublicPlayerCount);
        var worldByServerId = worlds
            .SelectMany(w => w.Servers.Select(s => (ServerId: s.Id, World: w)))
            .GroupBy(x => x.ServerId)
            .ToDictionary(g => g.Key, g => g.First().World);

        if (this.HttpContext is not null)
        {
            this.Response.Headers.CacheControl = "no-store";
        }

        var defaultSeason = WorldSeasonExtensions.ParseSeasonKey(HnmoSeasonInstance.Current);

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
                    season = ownerWorld?.Season ?? defaultSeason.ToKey(),
                    seasonBadge = ownerWorld?.SeasonBadge ?? defaultSeason.ToBadge(),
                    isOpen = ownerWorld?.IsOpen ?? true,
                    openingDateUtc = ownerWorld?.OpeningDateUtc,
                    openingDateSydney = ownerWorld?.OpeningDateSydney ?? string.Empty,
                    players = context.HumanLoggedInPlayerCount,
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
                        .Select(item => new { id = item.Number, name = item.Name.ToString(), requiredLevel = item.LevelRequirementByCreation }),
                    maps = context.ServerConfiguration.Maps.Where(item => item.IsActive)
                        .Select(item => new { id = item.Number, name = item.Name.ToString(), item.ExpMultiplier }),
                    events = config.MiniGameDefinitions.Where(item => item.IsActive)
                        .Select(item => new
                        {
                            type = item.Type.ToString(),
                            typeName = new { en = EventTypeName(item.Type.ToString(), "en"), vi = EventTypeName(item.Type.ToString(), "vi") },
                            name = item.Name.ToString(),
                            description = item.Description.ToString(),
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
