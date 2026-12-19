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
/// <param name="hostSettingsService">Optional host settings service for active season toggles and ports.</param>
[ApiController]
[AllowAnonymous]
[Route("api/website")]
public sealed class WebsiteController(
    IDictionary<int, IGameServer> servers,
    WorldRegistryService? worldRegistry = null,
    IPersistenceContextProvider? persistence = null,
    IHostSettingsService? hostSettingsService = null) : ControllerBase
{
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
        GameNameConfiguration? gameConfig = null;
        NewsConfiguration? newsConfig = null;
        var ct = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        if (persistence is not null)
        {
            siteConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), ct).ConfigureAwait(false);
            gameConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(GameNamePlugIn), () => new GameNameConfiguration(), ct).ConfigureAwait(false);
            newsConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(NewsPlugIn), () => new NewsConfiguration(), ct).ConfigureAwait(false);
        }

        var name = !string.IsNullOrWhiteSpace(gameConfig?.Name)
            ? gameConfig!.Name.Trim()
            : running.FirstOrDefault()?.Description ?? "HNMO Server";
        var description = !string.IsNullOrWhiteSpace(gameConfig?.ShortDescription)
            ? gameConfig!.ShortDescription.Trim()
            : !string.IsNullOrWhiteSpace(siteConfig?.ContentAboutEn)
                ? siteConfig!.ContentAboutEn!
                : "MU Online Season 6.3 & Season 9";
        var logoUrl = SafeLogoUrl(gameConfig?.LogoUrl);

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

        var hostSettings = hostSettingsService?.Load()
            ?? HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))
            ?? new HostSettings();
        var s6Port = hostSettings.ConnectServerPort is >= 1 and <= 65535 ? hostSettings.ConnectServerPort : 44406;
        static int OffsetPort(int basePort, int offset, int fallback) =>
            basePort + offset is >= 1 and <= 65535 ? basePort + offset : fallback;
        var s9Port = OffsetPort(s6Port, HnmoSeasonInstance.SeasonNinePortOffset, 44506);
        var arenaPort = OffsetPort(s6Port, HnmoSeasonInstance.ArenaPortOffset, 44606);
        var classicPort = OffsetPort(s6Port, HnmoSeasonInstance.ClassicPortOffset, 44706);
        var connectPort = !hostSettings.SeasonSixEnabled && hostSettings.SeasonNineEnabled ? s9Port : s6Port;
        var serverId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))).ToLowerInvariant()[..16];
        var version = ReadAppVersion();

        bool IsSeasonOnline(string key, bool enabled, bool allowProcessFallback = false) =>
            enabled
            && ((allowProcessFallback && running.Length > 0 && string.Equals(HnmoSeasonInstance.Current, key, StringComparison.OrdinalIgnoreCase))
                || worlds.Any(w => string.Equals(w.Season, key, StringComparison.OrdinalIgnoreCase) && w.IsRunning));

        var s6Enabled = hostSettings.SeasonSixEnabled;
        var s9Enabled = hostSettings.SeasonNineEnabled;
        var arenaEnabled = hostSettings.ArenaEnabled && s6Enabled && s9Enabled;
        var classicEnabled = HnmoSeasonInstance.SupportsClassicStandalone && hostSettings.IsExtensionFlagTrue(HostSettings.ClassicEnabledKey);

        var seasons = new[]
        {
            new { id = "s6", name = "Season 6.3", port = s6Port, online = IsSeasonOnline("s6", s6Enabled, allowProcessFallback: true) || (s6Enabled && running.Length > 0 && !worlds.Any()) },
            new { id = "s9", name = "Season 9", port = s9Port, online = IsSeasonOnline("s9", s9Enabled, allowProcessFallback: true) },
            new { id = "arena", name = "Arena", port = arenaPort, online = IsSeasonOnline("arena", arenaEnabled, allowProcessFallback: true) },
            new { id = "classic", name = "Classic 0.97d", port = classicPort, online = IsSeasonOnline("classic", classicEnabled) },
        };

        return this.Ok(new
        {
            serverId,
            name,
            description,
            news,
            logoUrl,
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

    /// <summary>Resolves the application version from <c>VERSION</c> or <c>version.json</c> above <paramref name="baseDirectory"/>.</summary>
    /// <param name="baseDirectory">Optional starting directory; defaults to the application base directory.</param>
    /// <returns>The resolved semantic version string.</returns>
    internal static string ReadAppVersion(string? baseDirectory = null)
    {
        if (TryReadVersionFromTree(baseDirectory ?? AppContext.BaseDirectory) is { } fromBase)
        {
            return fromBase;
        }

        if (baseDirectory is null)
        {
            if (PackageBuildInfo.Running.Version is { Length: > 0 } runningVersion)
            {
                return runningVersion;
            }

            if (TryReadVersionFromTree(Directory.GetCurrentDirectory()) is { } fromCwd)
            {
                return fromCwd;
            }
        }

        return typeof(WebsiteController).Assembly.GetName().Version?.ToString(3) ?? "1.0.7";
    }

    private static string? TryReadVersionFromTree(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
        {
            return null;
        }

        var dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        for (var depth = 0; depth < 12 && dir is not null; depth++, dir = dir.Parent)
        {
            var versionFile = Path.Combine(dir.FullName, "VERSION");
            if (System.IO.File.Exists(versionFile))
            {
                var text = System.IO.File.ReadAllText(versionFile).Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }

            if (PackageBuildInfo.Read(dir.FullName).Version is { Length: > 0 } packageVersion)
            {
                return packageVersion;
            }
        }

        return null;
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
