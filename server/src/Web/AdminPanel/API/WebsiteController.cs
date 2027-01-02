// <copyright file="WebsiteController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Publishes an allowlisted snapshot of player-facing game configuration.</summary>
/// <param name="servers">The running game servers.</param>
/// <param name="worldRegistry">Optional multi-world registry.</param>
/// <param name="persistence">Optional persistence provider for host website metadata.</param>
/// <param name="hostSettingsService">Optional host settings service for active season toggles, shared brand &amp; logo.</param>
/// <param name="brandState">Optional shared brand cache.</param>
/// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
[ApiController]
[AllowAnonymous]
[Route("api/website")]
public sealed class WebsiteController(
    IDictionary<int, IGameServer> servers,
    WorldRegistryService? worldRegistry = null,
    IPersistenceContextProvider? persistence = null,
    IHostSettingsService? hostSettingsService = null,
    HostBrandState? brandState = null,
    IHubFeatureGate? featureGate = null) : ControllerBase
{
    private static readonly HashSet<string> DefaultMainWorldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "World 1 — Origin",
        "Thế giới 1 — Khởi Nguyên",
        "World 1",
        "Thế giới 1",
    };

    private static bool IsUncustomizedMainWorldName(string? value) =>
        string.IsNullOrWhiteSpace(value) || DefaultMainWorldNames.Contains(value.Trim());

    private async ValueTask<string> ResolveEffectiveHostBrandNameAsync(HostSettings? hostSettings, CancellationToken cancellationToken)
    {
        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return string.Empty;
        }

        if (hostSettingsService is null)
        {
            var envBrandName = HostBrandSettings.SanitizeName(hostSettings?.Brand?.Name);
            if (!string.IsNullOrWhiteSpace(envBrandName))
            {
                return envBrandName;
            }
        }

        var snapshot = await HostBrandResolver.LoadAsync(hostSettingsService, persistence, brandState, featureGate, cancellationToken).ConfigureAwait(false);
        return HostBrandSettings.SanitizeName(snapshot.Brand.Name);
    }

    private static void ApplyHostBrandToDefaultMainWorld(IReadOnlyList<WorldPublicSummary> worlds, string configuredBrandName)
    {
        if (string.IsNullOrWhiteSpace(configuredBrandName))
        {
            return;
        }

        foreach (var world in worlds)
        {
            if (!string.Equals(world.WorldId, "main", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsUncustomizedMainWorldName(world.NameEn) && IsUncustomizedMainWorldName(world.NameVi))
            {
                world.NameEn = configuredBrandName;
                world.NameVi = configuredBrandName;
            }
        }
    }

    /// <summary>Serves the uploaded host brand logo bytes with validated raster MIME type and nosniff header.</summary>
    /// <returns>The sanitized logo image, or 404 when white-labeling is disabled or no uploaded logo exists.</returns>
    [HttpGet("brand-logo")]
    public IActionResult GetBrandLogo()
    {
        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return this.NotFound();
        }

        var settingsPath = HostBrandResolver.ResolveSettingsPath(hostSettingsService);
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

    /// <summary>Serves the uploaded host brand icon bytes with validated raster MIME type and nosniff header.</summary>
    /// <returns>The sanitized icon image, or 404 when white-labeling is disabled or no uploaded icon exists.</returns>
    [HttpGet("brand-icon")]
    public IActionResult GetBrandIcon() => this.GetBrandSlot("icon", b => b.IconFileName);

    /// <summary>Serves the uploaded host brand background bytes with validated raster MIME type and nosniff header.</summary>
    /// <returns>The sanitized background image, or 404 when white-labeling is disabled or no uploaded background exists.</returns>
    [HttpGet("brand-background")]
    public IActionResult GetBrandBackground() => this.GetBrandSlot("background", b => b.BackgroundFileName);

    private IActionResult GetBrandSlot(string slot, Func<HostBrandSettings, string?> selectFileName)
    {
        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return this.NotFound();
        }

        var settingsPath = HostBrandResolver.ResolveSettingsPath(hostSettingsService);
        var settings = HostSettingsStore.TryLoad(settingsPath);
        var fileName = settings?.Brand is { } brand ? selectFileName(brand) : null;
        var loaded = HostBrandLogoProcessor.TryLoadSlot(settingsPath, slot, fileName);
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

    /// <summary>Determines whether a world summary currently represents an online world.</summary>
    /// <param name="world">The grouped world summary.</param>
    /// <returns><c>true</c> when the world is running and any matched in-process servers are started.</returns>
    [NonAction]
    public static bool IsWorldOnline(WorldPublicSummary world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.IsRunning && (world.Servers.Count == 0 || world.Servers.Any(s => s.IsRunning));
    }

    /// <summary>Determines whether a season realm should be marked online in launcher info.</summary>
    /// <param name="season">The season key (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</param>
    /// <param name="currentProcessSeason">The active season key of the serving process.</param>
    /// <param name="startedServers">Started game servers hosted in the current process.</param>
    /// <param name="worlds">Grouped world snapshots from the world registry.</param>
    /// <returns><c>true</c> if the season is currently online.</returns>
    [NonAction]
    public static bool IsSeasonOnline(
        string season,
        string currentProcessSeason,
        IReadOnlyCollection<IGameServer> startedServers,
        IReadOnlyList<WorldPublicSummary> worlds)
    {
        ArgumentNullException.ThrowIfNull(startedServers);
        ArgumentNullException.ThrowIfNull(worlds);

        var matchingWorlds = worlds
            .Where(w => string.Equals(w.Season, season, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (string.Equals(currentProcessSeason, season, StringComparison.OrdinalIgnoreCase))
        {
            return startedServers.Count > 0 && (matchingWorlds.Length == 0 || matchingWorlds.Any(IsWorldOnline));
        }

        return matchingWorlds.Any(IsWorldOnline);
    }
    /// <summary>Reads configured worlds grouped with their sub-servers and Sydney opening times.</summary>
    /// <returns>Grouped worlds list filtered to enabled playable seasons.</returns>
    [HttpGet("worlds")]
    public async ValueTask<IActionResult> GetWorldsAsync()
    {
        var registry = worldRegistry ?? CreateDefaultWorldRegistry();
        var registered = servers.Values.OfType<IGameServer>().OrderBy(s => s.Id).ToArray();
        var hostSettings = this.LoadHostSettings();
        var ct = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        var worlds = registry.BuildGroupedSnapshot(registered, DateTimeOffset.UtcNow, GetPublicPlayerCount, GetLiveServerRates)
            .Where(w => HnmoSeasonInstance.TryParse(w.Season, out var canonical)
                && HnmoSeasonInstance.IsEnabled(hostSettings, canonical))
            .ToArray();
        ApplyHostBrandToDefaultMainWorld(worlds, await this.ResolveEffectiveHostBrandNameAsync(hostSettings, ct).ConfigureAwait(false));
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

        var registered = servers.Values.OfType<IGameServer>().OrderBy(s => s.Id).ToArray();
        var started = registered.Where(s => s.ServerState == ServerState.Started).ToArray();
        var nowUtc = DateTimeOffset.UtcNow;
        var registry = worldRegistry ?? CreateDefaultWorldRegistry();
        var hostSettings = this.LoadHostSettings();
        var allWorlds = registry.BuildGroupedSnapshot(registered, nowUtc, GetPublicPlayerCount);
        var visibleWorlds = allWorlds
            .Where(w => HnmoSeasonInstance.TryParse(w.Season, out var canonical)
                && HnmoSeasonInstance.IsEnabled(hostSettings, canonical)
                && hostSettings.IsSeasonVisible(canonical))
            .ToArray();
        var playersOnline = registered.Sum(GetPublicPlayerCount);

        WebsiteConfiguration? siteConfig = null;
        NewsConfiguration? newsConfig = null;
        var ct = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        if (persistence is not null)
        {
            siteConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), ct).ConfigureAwait(false);
            newsConfig = await PlugInSettings.ReadActiveAsync(persistence, typeof(NewsPlugIn), () => new NewsConfiguration(), ct).ConfigureAwait(false);
        }

        var whiteLabelAllowed = (featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId);
        var snapshot = await HostBrandResolver.LoadAsync(hostSettingsService, persistence, brandState, featureGate, ct).ConfigureAwait(false);
        var name = !whiteLabelAllowed
            ? HostBrandSettings.DefaultName
            : snapshot.EffectiveName;
        var description = !whiteLabelAllowed
            ? string.Empty
            : (!string.IsNullOrWhiteSpace(snapshot.Brand.EffectiveShortDescription)
                ? snapshot.Brand.EffectiveShortDescription
                : !string.IsNullOrWhiteSpace(siteConfig?.ContentAboutEn)
                    ? HostBrandSettings.SanitizeDescription(siteConfig!.ContentAboutEn!)
                    : "MU Online Season 6.3 & Season 9");
        var logoUrl = snapshot.WebsiteLogoUrl;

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

        var configuredHostSettings = this.TryLoadHostSettings();
        var effectiveSettings = configuredHostSettings ?? hostSettings;
        var s6Port = effectiveSettings.ConnectServerPort is >= 1 and <= 65535 ? effectiveSettings.ConnectServerPort : 44406;
        static int OffsetPort(int basePort, int offset, int fallback) =>
            basePort + offset is >= 1 and <= 65535 ? basePort + offset : fallback;
        var s9Port = OffsetPort(s6Port, HnmoSeasonInstance.SeasonNinePortOffset, 44506);
        var arenaPort = OffsetPort(s6Port, HnmoSeasonInstance.ArenaPortOffset, 44606);
        var classicPort = OffsetPort(s6Port, HnmoSeasonInstance.ClassicPortOffset, 44706);
        var seasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0";
        var s6Enabled = effectiveSettings.SeasonSixEnabled;
        var s9Enabled = effectiveSettings.SeasonNineEnabled && seasonNineDataAvailable;
        var classicEnabled = HnmoSeasonInstance.SupportsClassicStandalone && effectiveSettings.ClassicEnabled;
        var arenaEnabled = effectiveSettings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Enabled, classicEnabled);
        var connectPort = effectiveSettings.GetPrimarySeason() switch
        {
            HnmoSeasonInstance.SeasonNine => s9Port,
            HnmoSeasonInstance.Arena => arenaPort,
            HnmoSeasonInstance.Classic => classicPort,
            _ => s6Port,
        };
        var serverId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name))).ToLowerInvariant()[..16];
        var version = ReadAppVersion();
        var currentSeason = HnmoSeasonInstance.Current;
        var includeAllDefaultCatalog = configuredHostSettings is null;
        bool SeasonOnline(string key, bool enabled) =>
            enabled
            && (IsSeasonOnline(key, currentSeason, started, visibleWorlds)
                || (registered.Length == 0 && visibleWorlds.Any(w => string.Equals(w.Season, key, StringComparison.OrdinalIgnoreCase) && IsWorldOnline(w)))
                || (includeAllDefaultCatalog && key == HnmoSeasonInstance.SeasonSix && started.Length > 0 && visibleWorlds.Length == 0));

        var seasons = new List<object>(4);
        if (includeAllDefaultCatalog || s6Enabled)
        {
            seasons.Add(new
            {
                id = HnmoSeasonInstance.SeasonSix,
                name = "Season 6.3",
                badge = "S6.3",
                port = s6Port,
                enabled = s6Enabled,
                online = SeasonOnline(HnmoSeasonInstance.SeasonSix, s6Enabled),
                descriptionEn = "Season 6 Episode 3 with 6 classes and classic-modern progression.",
                descriptionVi = "Season 6 Episode 3 với 6 lớp nhân vật và tiến trình cân bằng.",
            });
        }

        if (includeAllDefaultCatalog || s9Enabled)
        {
            seasons.Add(new
            {
                id = HnmoSeasonInstance.SeasonNine,
                name = "Season 9",
                badge = "S9",
                port = s9Port,
                enabled = s9Enabled,
                online = SeasonOnline(HnmoSeasonInstance.SeasonNine, s9Enabled),
                descriptionEn = "Extended endgame, Acheron, and Season 9 systems.",
                descriptionVi = "Nội dung mở rộng, Acheron và hệ thống Season 9.",
            });
        }

        if (includeAllDefaultCatalog || arenaEnabled)
        {
            seasons.Add(new
            {
                id = HnmoSeasonInstance.Arena,
                name = "Arena",
                badge = "Arena",
                port = arenaPort,
                enabled = arenaEnabled,
                online = SeasonOnline(HnmoSeasonInstance.Arena, arenaEnabled),
                descriptionEn = "Dedicated Arena battlegrounds.",
                descriptionVi = "Đấu trường Arena chuyên biệt.",
            });
        }

        if (includeAllDefaultCatalog || classicEnabled)
        {
            seasons.Add(new
            {
                id = HnmoSeasonInstance.Classic,
                name = "Classic 0.97d",
                badge = "0.97d",
                port = classicPort,
                enabled = classicEnabled,
                online = SeasonOnline(HnmoSeasonInstance.Classic, classicEnabled)
                    || (classicEnabled && visibleWorlds.Any(w => string.Equals(w.WorldId, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase) && IsWorldOnline(w))),
                descriptionEn = "Classic 0.97d realm: 4 classic classes (DW, DK, Elf, MG), Blood Castle & Devil Square.",
                descriptionVi = "Server Classic 0.97d: 4 lớp nhân vật (DW, DK, Elf, MG), Huyết Lâu & Quảng Trường Quỷ.",
            });
        }

        return this.Ok(new
        {
            serverId,
            name,
            description,
            news,
            logoUrl,
            accentColor = whiteLabelAllowed ? snapshot.Brand.AccentColor : string.Empty,
            backgroundColor = whiteLabelAllowed ? snapshot.Brand.BackgroundColor : string.Empty,
            panelColor = whiteLabelAllowed ? snapshot.Brand.PanelColor : string.Empty,
            textColor = whiteLabelAllowed ? snapshot.Brand.TextColor : string.Empty,
            status = started.Length > 0 ? "online" : "offline",
            maintenanceNote = string.Empty,
            playersOnline,
            version,
            connectPort,
            classicEnabled = hostSettings.ClassicEnabled,
            seasons,
            webPlayUrl = "/account.html#play",
        });
    }

    /// <summary>Publishes only yes/no availability for host-toggleable guide features on this realm.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Feature availability booleans, or 503 when persistence is unavailable.</returns>
    [HttpGet("guide-features")]
    public async ValueTask<IActionResult> GetGuideFeaturesAsync(CancellationToken cancellationToken)
    {
        if (this.HttpContext is not null)
        {
            this.Response.Headers.CacheControl = "no-store";
        }

        if (persistence is null)
        {
            return this.StatusCode(Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable);
        }

        var gate = featureGate ?? HubFeatureGate.Default;
        var cashShop = CashShopFeaturePlugIn.GivesNewCoins
            && await ReadGuidePlugInAsync<CashShopSettings>(persistence, typeof(CashShopFeaturePlugIn), () => new CashShopSettings(), gate, cancellationToken).ConfigureAwait(false) is not null;
        var missionsConfig = await ReadGuidePlugInAsync<MissionsConfiguration>(persistence, typeof(MissionsPlugIn), () => new MissionsConfiguration(), gate, cancellationToken).ConfigureAwait(false);
        var eventAlerts = await ReadGuidePlugInAsync<EventAlertsConfiguration>(persistence, typeof(EventAlertsPlugIn), () => new EventAlertsConfiguration(), gate, cancellationToken).ConfigureAwait(false);
        var teleportNpc = await ReadGuidePlugInAsync<TeleportNpcConfiguration>(persistence, typeof(TeleportNpcPlugIn), () => new TeleportNpcConfiguration(), gate, cancellationToken).ConfigureAwait(false);
        var marketConfig = await ReadGuidePlugInAsync<MarketConfiguration>(persistence, typeof(MarketPlugIn), () => new MarketConfiguration(), gate, cancellationToken).ConfigureAwait(false);
        var escrowConfig = await ReadGuidePlugInAsync<EscrowConfiguration>(persistence, typeof(EscrowContractsPlugIn), () => new EscrowConfiguration(), gate, cancellationToken).ConfigureAwait(false);
        var vipConfig = await ReadGuidePlugInAsync<VipConfiguration>(persistence, typeof(VipPlugIn), () => new VipConfiguration(), gate, cancellationToken).ConfigureAwait(false);

        var features = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["cashShop"] = cashShop,
            ["freeCoins"] = cashShop && missionsConfig is not null,
            ["topUpMilestones"] = await ReadGuidePlugInAsync<TopUpMilestonesConfiguration>(persistence, typeof(TopUpMilestonesPlugIn), () => new TopUpMilestonesConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["resetAndRelife"] = await ReadGuidePlugInAsync<ResetOptionsConfiguration>(persistence, typeof(ResetOptionsPlugIn), () => new ResetOptionsConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["missions"] = missionsConfig is not null,
            ["guildLevels"] = await ReadGuidePlugInAsync<GuildsConfiguration>(persistence, typeof(GuildsPlugIn), () => new GuildsConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["races"] = await ReadGuidePlugInAsync<TopRacesConfiguration>(persistence, typeof(TopRacesPlugIn), () => new TopRacesConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["rankings"] = await ReadGuidePlugInAsync<PlayerRankingConfiguration>(persistence, typeof(PlayerRankingPlugIn), () => new PlayerRankingConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["community"] = await ReadGuidePlugInAsync<CommunityConfiguration>(persistence, typeof(CommunityPlugIn), () => new CommunityConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["notifications"] = eventAlerts?.Enabled == true,
            ["worldBosses"] = await ReadGuidePlugInAsync<WorldBossesConfiguration>(persistence, typeof(WorldBossesPlugIn), () => new WorldBossesConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["starterKit"] = await ReadGuidePlugInAsync<OnboardingConfiguration>(persistence, typeof(OnboardingPlugIn), () => new OnboardingConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["giftCodes"] = await ReadGuidePlugInAsync<GiftCodesConfiguration>(persistence, typeof(GiftCodesPlugIn), () => new GiftCodesConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["offlineTrade"] = await ReadGuidePlugInAsync<OfflineTradeConfiguration>(persistence, typeof(OfflineTradePlugIn), () => new OfflineTradeConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["customTitles"] = await ReadGuidePlugInAsync<CustomRankConfiguration>(persistence, typeof(CustomRanksPlugIn), () => new CustomRankConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["helperNpc"] = await ReadGuidePlugInAsync<BufferNpcConfiguration>(persistence, typeof(BufferNpcPlugIn), () => new BufferNpcConfiguration(), gate, cancellationToken).ConfigureAwait(false) is not null,
            ["teleportNpc"] = teleportNpc?.Enabled == true,
            ["market"] = marketConfig is not null && !gate.IsFeatureClosing("payments-vip:market") && marketConfig.IsActiveForRealm(ClassicRules.Active),
            ["escrow"] = escrowConfig?.Enabled == true && !gate.IsFeatureClosing("payments-vip:escrow") && (!ClassicRules.Active || escrowConfig.ClassicOptIn),
            ["vip"] = vipConfig?.Enabled == true && (!ClassicRules.Active || vipConfig.ClassicOptIn),
        };

        return this.Ok(new { features });
    }

    private static async Task<T?> ReadGuidePlugInAsync<T>(
        IPersistenceContextProvider persistence,
        Type plugInType,
        Func<T> defaults,
        IHubFeatureGate gate,
        CancellationToken cancellationToken)
        where T : class
    {
        if (typeof(IDisabledByDefault).IsAssignableFrom(plugInType))
        {
            var (exists, _, _) = await PlugInSettings.ReadStoredAsync<T>(persistence, plugInType, cancellationToken).ConfigureAwait(false);
            if (!exists)
            {
                return null;
            }
        }

        return await PlugInSettings.ReadActiveAsync(persistence, plugInType, defaults, gate, null, cancellationToken).ConfigureAwait(false);
    }

    private HostSettings? TryLoadHostSettings()
    {
        if (hostSettingsService is not null)
        {
            return hostSettingsService.Load();
        }

        var fromEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        return !string.IsNullOrWhiteSpace(fromEnv) ? HostSettingsStore.TryLoad(fromEnv) : null;
    }

    private HostSettings LoadHostSettings() => this.TryLoadHostSettings() ?? new HostSettings();

    private static WorldRegistryService CreateDefaultWorldRegistry() =>
        new(defaultSeason: WorldSeasonExtensions.ParseSeasonKey(HnmoSeasonInstance.Current));

    private static int GetPublicPlayerCount(IGameServer server)
        => server is IGameServerContextProvider provider
            ? provider.Context.HumanLoggedInPlayerCount
            : server.ServerState == ServerState.Started
                ? server.CurrentConnections
                : 0;

    private static (double ExperienceRate, double MasterExperienceRate, double DropRate, double ZenRate)? GetLiveServerRates(IGameServer server)
    {
        if (server is not IGameServerContextProvider provider)
        {
            return null;
        }

        var context = provider.Context;
        var (dropRate, zenRate) = GameServerRateStore.OpenDefault().GetRates(context.Id);
        return (context.ExperienceRate, context.MasterExperienceRate, dropRate, zenRate);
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

    /// <summary>Forwards <c>GET /api/website/public/item-trail</c> to <see cref="HNMO.Web.Api.PublicItemTrailEndpoints"/>.</summary>
    [HttpGet("public/item-trail")]
    public Task<IResult> GetPublicItemTrailAsync(
        [FromQuery] string? realm = null,
        [FromQuery] string? fromDate = null,
        [FromQuery] string? toDate = null,
        [FromQuery] string? character = null,
        [FromQuery] string? itemQuery = null,
        [FromQuery] string? eventType = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 25)
    {
        var writer = this.HttpContext.RequestServices.GetRequiredService<HNMO.GameLogic.ItemTrail.PublicItemTrailWriter>();
        var rateLimiter = this.HttpContext.RequestServices.GetRequiredService<HNMO.Web.Api.PublicItemTrailRateLimiter>();
        return HNMO.Web.Api.PublicItemTrailEndpoints.HandleGetAsync(
            this.HttpContext,
            writer,
            rateLimiter,
            realm,
            fromDate,
            toDate,
            character,
            itemQuery,
            eventType,
            page,
            limit);
    }

    /// <summary>Forwards <c>GET /api/website/client/maps/{mapId}/override.json</c> to <see cref="HNMO.Web.Api.MapStudioEndpoints"/>.</summary>
    [HttpGet("client/maps/{mapId:int}/override.json")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public IResult GetMapOverride(
        int mapId,
        [FromQuery] string? realm = null,
        [FromQuery] string? season = null)
    {
        var store = this.HttpContext.RequestServices.GetRequiredService<HNMO.GameLogic.MapStudio.MapOverridePackStore>();
        return HNMO.Web.Api.MapStudioEndpoints.HandleGetOverride(this.HttpContext, store, mapId, realm, season);
    }

    /// <summary>Serves <c>GET /api/website/client/custom-visuals</c> with ETag/304, SHA-256, or 204 when off/expired.</summary>
    [HttpGet("client/custom-visuals")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public IResult GetCustomVisuals(
        [FromQuery] string? season = null,
        [FromQuery] string? realm = null)
    {
        var target = string.IsNullOrWhiteSpace(season) ? (realm ?? "s6") : season;
        var ifNoneMatch = this.HttpContext.Request.Headers.IfNoneMatch.ToString();
        var packStore = this.HttpContext.RequestServices.GetService<HNMO.GameLogic.CustomModules.CustomModulesPackStore>();
        var resp = ClientCustomContentEndpoints.ServeCustomVisualsSlice(target, ifNoneMatch, DateTimeOffset.UtcNow, packStore);
        if (!string.IsNullOrEmpty(resp.ETag))
        {
            this.HttpContext.Response.Headers.ETag = resp.ETag;
        }

        if (!string.IsNullOrEmpty(resp.Sha256Hex))
        {
            this.HttpContext.Response.Headers["X-HNMO-SHA256"] = resp.Sha256Hex;
        }

        this.HttpContext.Response.Headers.CacheControl = "private, max-age=30, must-revalidate";
        return resp.StatusCode switch
        {
            StatusCodes.Status204NoContent => Results.NoContent(),
            StatusCodes.Status304NotModified => Results.StatusCode(StatusCodes.Status304NotModified),
            _ => Results.Bytes(resp.BodyBytes, "application/json; charset=utf-8"),
        };
    }

    /// <summary>Forwards <c>GET /api/website/events/timetable</c> to <see cref="HNMO.Web.Api.EventsTimetableEndpoints"/>.</summary>
    [HttpGet("events/timetable")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public Task<IResult> GetEventsTimetableAsync([FromQuery] string? realm = null)
    {
        var scheduleProvider = this.HttpContext.RequestServices.GetRequiredService<HNMO.Web.Api.IPortalEventsScheduleProvider>();
        return HNMO.Web.Api.EventsTimetableEndpoints.HandleGetAsync(this.HttpContext, scheduleProvider, realm);
    }

    /// <summary>Forwards <c>GET /api/website/inspect</c> to <see cref="HNMO.Web.Api.PlayerInspectEndpoints"/>.</summary>
    [HttpGet("inspect")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public Task<IResult> InspectPlayerAsync(
        [FromQuery] string? realm = null,
        [FromQuery] string? target = null,
        [FromQuery] string? lang = null)
    {
        var inspectService = this.HttpContext.RequestServices.GetRequiredService<HNMO.GameLogic.Inspect.PlayerInspectService>();
        return HNMO.Web.Api.PlayerInspectEndpoints.HandleInspectAsync(this.HttpContext, inspectService, realm, target, lang);
    }

    /// <summary>Forwards <c>GET /api/website/account/inspect-privacy</c> to <see cref="HNMO.Web.Api.PlayerInspectEndpoints"/>.</summary>
    [HttpGet("account/inspect-privacy")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public Task<IResult> GetInspectPrivacyAsync(
        [FromQuery] string? realm = null,
        [FromQuery] string? characterName = null)
    {
        var inspectService = this.HttpContext.RequestServices.GetRequiredService<HNMO.GameLogic.Inspect.PlayerInspectService>();
        return HNMO.Web.Api.PlayerInspectEndpoints.HandleGetPrivacyAsync(this.HttpContext, inspectService, realm, characterName);
    }

    /// <summary>Forwards <c>PUT /api/website/account/inspect-privacy</c> to <see cref="HNMO.Web.Api.PlayerInspectEndpoints"/>.</summary>
    [HttpPut("account/inspect-privacy")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public Task<IResult> PutInspectPrivacyAsync([FromBody] HNMO.GameLogic.Inspect.InspectPrivacyDto? request)
    {
        var inspectService = this.HttpContext.RequestServices.GetRequiredService<HNMO.GameLogic.Inspect.PlayerInspectService>();
        return HNMO.Web.Api.PlayerInspectEndpoints.HandlePutPrivacyAsync(this.HttpContext, inspectService, request);
    }

    /// <summary>Reads current rates, maps, classes and event rules without account data.</summary>
    /// <returns>A fresh snapshot, or 503 while no game server is available.</returns>
    [HttpGet]
    public async ValueTask<IActionResult> GetAsync()
    {
        var running = servers.Values.OfType<GameServer>().OrderBy(server => server.Context.Id).ToArray();
        if (running.Length == 0)
        {
            return this.StatusCode(503);
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var ct = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        var configuredBrandName = await this.ResolveEffectiveHostBrandNameAsync(this.TryLoadHostSettings(), ct).ConfigureAwait(false);
        var brandName = string.IsNullOrWhiteSpace(configuredBrandName) ? HostBrandSettings.DefaultName : configuredBrandName;
        var fallbackWorldNameEn = string.IsNullOrWhiteSpace(configuredBrandName) ? "World 1" : configuredBrandName;
        var fallbackWorldNameVi = string.IsNullOrWhiteSpace(configuredBrandName) ? "Thế giới 1" : configuredBrandName;
        var registry = worldRegistry ?? CreateDefaultWorldRegistry();
        var worlds = registry.BuildGroupedSnapshot(running.Cast<IGameServer>(), nowUtc, GetPublicPlayerCount, GetLiveServerRates);
        ApplyHostBrandToDefaultMainWorld(worlds, configuredBrandName);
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
            brandName,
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
                    worldNameEn = ownerWorld?.NameEn ?? fallbackWorldNameEn,
                    worldNameVi = ownerWorld?.NameVi ?? fallbackWorldNameVi,
                    season = ownerWorld?.Season ?? defaultSeason.ToKey(),
                    seasonBadge = ownerWorld?.SeasonBadge ?? defaultSeason.ToBadge(),
                    isOpen = ownerWorld?.IsOpen ?? true,
                    openingDateUtc = ownerWorld?.OpeningDateUtc,
                    openingDateSydney = ownerWorld?.OpeningDateSydney ?? string.Empty,
                    players = context.HumanLoggedInPlayerCount,
                    capacity = context.ServerConfiguration.MaximumPlayers,
                    context.ExperienceRate,
                    context.MasterExperienceRate,
                    dropRate = Math.Round(dropRate * DifficultyPlugIn.GetItemDropFactor(context), 2),
                    zenRate = Math.Round(zenRate * DifficultyPlugIn.GetZenDropFactor(context), 2),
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
