// <copyright file="EventsTimetableEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Maps <c>GET /portal/events/timetable?realm={realmKey}</c> (<c>QOL-AE-02</c>) backed by live
/// <see cref="TimetableSnapshot"/>, <see cref="LiveReloadDomain.EventsAndRewards"/> revision tracking,
/// <c>ETag</c>/<c>304</c> caching, and Classic <c>0.97d</c> event filtering.
/// </summary>
public static class EventsTimetableEndpoints
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "events_table_reminders";

    private static readonly TimeSpan StartingSoonThreshold = TimeSpan.FromMinutes(30);

    private static readonly HashSet<string> PostClassicEventIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "chaos_castle",
        "chaos-castle",
        "chaoscastle",
        "illusion_temple",
        "illusion-temple",
        "illusiontemple",
        "kanturu",
        "crywolf",
        "castle_siege",
        "castle-siege",
        "castlesiege",
        "raklion",
        "selupan",
        "medusa",
        "erohim",
        "doppelganger",
        "imperial_guardian",
    };

    /// <summary>
    /// Maps <c>/portal/events/timetable</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapEventsTimetableEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/portal/events/timetable", HandleGetAsync)
            .AllowAnonymous();

        return endpoints;
    }

    /// <summary>Handles <c>GET /portal/events/timetable?realm={realmKey}</c>.</summary>
    public static async Task<IResult> HandleGetAsync(
        HttpContext httpContext,
        IPortalEventsScheduleProvider scheduleProvider,
        string? realm = null)
    {
        if (!scheduleProvider.IsFeatureEnabled())
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Json(
                new InspectErrorDto { Error = "feature_disabled", Feature = FeatureSwitchKey },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (!HasAuthenticatedPlayer(httpContext))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Json(
                new InspectErrorDto { Error = "unauthorized" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        // The realm is a part of the ETag header, where other than ASCII characters raise an exception.
        var normalizedRealm = "default";
        if (!string.IsNullOrWhiteSpace(realm)
            && !string.Equals(realm.Trim(), normalizedRealm, StringComparison.OrdinalIgnoreCase)
            && !HnmoSeasonInstance.TryParse(realm, out normalizedRealm))
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Json(new InspectErrorDto { Error = "invalid_realm" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var data = await scheduleProvider.GetScheduleAsync(normalizedRealm, httpContext.RequestAborted).ConfigureAwait(false);
        var isClassic = LiveConfigReloadService.IsClassicTarget(normalizedRealm);
        var utcNow = DateTime.SpecifyKind(data.Snapshot.NowUtc, DateTimeKind.Utc);

        var events = BuildEvents(data.Snapshot, utcNow, isClassic);
        var etag = ComputeETag(normalizedRealm, data.ScheduleRevision, events);

        httpContext.Response.Headers.CacheControl = "private, max-age=60";
        httpContext.Response.Headers.ETag = etag;

        var ifNoneMatch = httpContext.Request.Headers.IfNoneMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifNoneMatch) && ETagMatches(ifNoneMatch, etag))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        var response = new PortalEventsTimetableResponseDto
        {
            SchemaVersion = 1,
            RealmKey = normalizedRealm,
            ScheduleRevision = data.ScheduleRevision,
            ServerNowUtc = utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ServerTimeZoneId = data.Snapshot.TimeZoneId,
            Events = events,
        };

        return Results.Json(response, statusCode: StatusCodes.Status200OK);
    }

    private static bool HasAuthenticatedPlayer(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var isApiKeyClient = user.HasClaim(c => c.Type == "hnmo:api-client-id")
            || string.Equals(user.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.OrdinalIgnoreCase);
        if (isApiKeyClient)
        {
            return !string.IsNullOrWhiteSpace(httpContext.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault());
        }

        return true;
    }

    private static List<PortalEventEntryDto> BuildEvents(TimetableSnapshot snapshot, DateTime utcNow, bool isClassic)
    {
        var list = new List<PortalEventEntryDto>(snapshot.Entries.Count);
        foreach (var entry in snapshot.Entries)
        {
            var eventId = NormalizeEventId(entry.Id);
            if (isClassic && IsPostClassicEvent(eventId, entry.Category))
            {
                continue;
            }

            var nextStart = entry.NextStartUtc.HasValue
                ? DateTime.SpecifyKind(entry.NextStartUtc.Value, DateTimeKind.Utc)
                : (DateTime?)null;

            var status = ResolveStatus(entry.IsActive, nextStart, utcNow);
            var (mapId, levelMin, levelMax) = ResolveEventMetadata(eventId, isClassic);

            list.Add(new PortalEventEntryDto
            {
                EventId = eventId,
                Category = NormalizeCategory(entry.Category),
                Title = new InspectLocalizedTextDto
                {
                    En = entry.NameEn,
                    Vi = string.IsNullOrWhiteSpace(entry.NameVi) ? entry.NameEn : entry.NameVi,
                },
                MapId = mapId,
                Status = status,
                NextStartUtc = nextStart?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                DurationSeconds = Math.Max(0, entry.DurationMinutes * 60),
                EntryLevelMin = levelMin,
                EntryLevelMax = isClassic ? Math.Min(levelMax, ClassicRules.MaximumLevel) : levelMax,
            });
        }

        return list;
    }

    private static string ResolveStatus(bool isActive, DateTime? nextStartUtc, DateTime utcNow)
    {
        if (isActive)
        {
            return "open_now";
        }

        if (nextStartUtc is { } next)
        {
            var delta = next - utcNow;
            if (delta >= TimeSpan.Zero && delta <= StartingSoonThreshold)
            {
                return "starting_soon";
            }
        }

        return "upcoming";
    }

    private static bool IsPostClassicEvent(string eventId, string category)
    {
        if (PostClassicEventIds.Contains(eventId))
        {
            return true;
        }

        return eventId.Contains("kanturu", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("crywolf", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("siege", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("illusion", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("chaos_castle", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("raklion", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("selupan", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("medusa", StringComparison.OrdinalIgnoreCase)
            || eventId.Contains("erohim", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeEventId(string rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return "event";
        }

        return rawId.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
    }

    private static string NormalizeCategory(string rawCategory)
    {
        if (string.IsNullOrWhiteSpace(rawCategory))
        {
            return "classic_instance";
        }

        return rawCategory.Trim().ToLowerInvariant() switch
        {
            "minigame" or "mini_game" or "classic_instance" => "classic_instance",
            "invasion" => "invasion",
            "boss" or "world_boss" => "world_boss",
            _ => rawCategory.Trim().ToLowerInvariant().Replace(' ', '_'),
        };
    }

    private static (int MapId, int LevelMin, int LevelMax) ResolveEventMetadata(string eventId, bool isClassic)
    {
        var maxLv = isClassic ? ClassicRules.MaximumLevel : 400;
        return eventId switch
        {
            "blood_castle" => (11, 15, maxLv),
            "devil_square" => (9, 15, maxLv),
            "chaos_castle" => (18, 15, maxLv),
            "illusion_temple" => (45, 220, maxLv),
            "kanturu" => (39, 250, maxLv),
            "crywolf" => (34, 150, maxLv),
            "castle_siege" => (30, 150, maxLv),
            "golden_invasion" => (0, 1, maxLv),
            "white_wizard" => (0, 1, maxLv),
            "red_dragon" => (0, 1, maxLv),
            _ => (0, 1, maxLv),
        };
    }

    private static string ComputeETag(string realmKey, long scheduleRevision, IReadOnlyList<PortalEventEntryDto> events)
    {
        var sb = new StringBuilder();
        sb.Append(realmKey).Append('|').Append(scheduleRevision);
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            sb.Append('|').Append(ev.EventId)
              .Append(':').Append(ev.Status)
              .Append(':').Append(ev.NextStartUtc ?? string.Empty);
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
        return $"\"{realmKey}-r{scheduleRevision}-{hash}\"";
    }

    private static bool ETagMatches(string ifNoneMatch, string currentETag)
    {
        foreach (var candidate in ifNoneMatch.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(candidate, "*", StringComparison.Ordinal)
                || string.Equals(candidate, currentETag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Schedule snapshot + revision pair returned by <see cref="IPortalEventsScheduleProvider"/>.</summary>
public sealed class PortalEventsScheduleData
{
    /// <summary>Gets or sets the timetable snapshot.</summary>
    public required TimetableSnapshot Snapshot { get; set; }

    /// <summary>Gets or sets the monotonic <see cref="LiveReloadDomain.EventsAndRewards"/> revision.</summary>
    public long ScheduleRevision { get; set; } = 1;
}

/// <summary>Abstraction for reading live timetable schedules and Hub switch state for <see cref="EventsTimetableEndpoints"/>.</summary>
public interface IPortalEventsScheduleProvider
{
    /// <summary>Returns whether <c>events_table_reminders</c> is enabled in Hub feature policy.</summary>
    bool IsFeatureEnabled();

    /// <summary>Returns the live timetable snapshot and current <see cref="LiveReloadDomain.EventsAndRewards"/> revision.</summary>
    ValueTask<PortalEventsScheduleData> GetScheduleAsync(string realmKey, CancellationToken cancellationToken = default);
}

/// <summary>Default live implementation of <see cref="IPortalEventsScheduleProvider"/>.</summary>
public sealed class LivePortalEventsScheduleProvider(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    IDictionary<int, IGameServer> servers,
    IHostSettingsService? hostSettings = null,
    EventsAndRewardsReloadHook? reloadHook = null) : IPortalEventsScheduleProvider
{
    /// <inheritdoc />
    public bool IsFeatureEnabled()
        => PlayerInspectService.IsHubSwitchEnabled(EventsTimetableEndpoints.FeatureSwitchKey, DeveloperHub.EvaluateFeaturePolicy());

    /// <inheritdoc />
    public async ValueTask<PortalEventsScheduleData> GetScheduleAsync(string realmKey, CancellationToken cancellationToken = default)
    {
        var revision = reloadHook?.Store.GetSnapshot(realmKey)?.Revision ?? 1L;
        var utcNow = DateTime.UtcNow;

        var (_, isActive, savedConfig) = await PlugInSettings.ReadStoredAsync<TimetableConfiguration>(
            persistence,
            typeof(TimetablePlugIn),
            cancellationToken).ConfigureAwait(false);

        var config = savedConfig ?? new TimetableConfiguration();
        var liveServer = servers.Values.OfType<GameServer>().OrderBy(s => s.Context.Id).FirstOrDefault();
        if (liveServer is not null)
        {
            var liveSources = TimetableSourceCollector.CollectFromContext(liveServer.Context, config, utcNow);
            var liveWinners = TimetableStore.Open(config.FileName).ReadFindGmWinners();
            var liveSnapshot = TimetableEngine.BuildSnapshot(
                config,
                enabled: isActive,
                utcNow,
                liveSources,
                liveWinners,
                liveServer.Context.ServerTimeZone);
            return new PortalEventsScheduleData { Snapshot = liveSnapshot, ScheduleRevision = revision };
        }

        var hostZone = hostSettings is not null
            ? HostSettings.ResolveTimeZone(hostSettings.Load().TimeZoneId)
            : HostSettings.CurrentTimeZone();
        var effectiveZone = hostSettings is not null || string.IsNullOrWhiteSpace(config.TimeZoneId)
            ? hostZone
            : TimetableEngine.ResolveTimeZone(config.TimeZoneId);

        GameConfiguration? gameConfiguration = null;
        try
        {
            gameConfiguration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Fallback to empty configuration when offline/uninitialized.
        }

        var sources = new List<TimetableSourceItem>();
        if (config.ShowMiniGames)
        {
            var specs = new (Type PlugInType, MiniGameType Key, Func<PeriodicTaskConfiguration> Defaults)[]
            {
                (typeof(BloodCastleStartPlugIn), MiniGameType.BloodCastle, () => BloodCastleStartConfiguration.Default),
                (typeof(DevilSquareStartPlugIn), MiniGameType.DevilSquare, () => DevilSquareStartConfiguration.Default),
                (typeof(ChaosCastleStartPlugIn), MiniGameType.ChaosCastle, () => ChaosCastleStartConfiguration.Default),
                (typeof(IllusionTempleStartPlugIn), MiniGameType.IllusionTemple, () => IllusionTempleStartConfiguration.Default),
                (typeof(KanturuStartPlugIn), MiniGameType.Kanturu, () => KanturuStartConfiguration.Default),
            };

            foreach (var spec in specs)
            {
                var taskConfig = await PlugInSettings.ReadActiveAsync(persistence, spec.PlugInType, spec.Defaults, cancellationToken).ConfigureAwait(false);
                if (taskConfig is not null)
                {
                    sources.Add(TimetableSourceCollector.FromMiniGame(
                        spec.Key,
                        taskConfig,
                        gameConfiguration,
                        taskConfig.GetNextStartUtc(utcNow, effectiveZone)));
                }
            }
        }

        if (config.ShowWorldBosses)
        {
            var bossConfig = await PlugInSettings.ReadActiveAsync<WorldBossesConfiguration>(
                persistence,
                typeof(WorldBossesPlugIn),
                () => new WorldBossesConfiguration(),
                cancellationToken).ConfigureAwait(false);
            if (bossConfig is not null)
            {
                foreach (var boss in bossConfig.Bosses.Where(b => b.Enabled))
                {
                    sources.Add(TimetableSourceCollector.FromWorldBoss(boss, effectiveZone, utcNow, gameConfiguration));
                }
            }
        }

        var winners = TimetableStore.Open(config.FileName).ReadFindGmWinners();
        var snapshot = TimetableEngine.BuildSnapshot(config, enabled: isActive, utcNow, sources, winners, effectiveZone);
        return new PortalEventsScheduleData { Snapshot = snapshot, ScheduleRevision = revision };
    }
}

/// <summary>Response DTO for <c>GET /portal/events/timetable</c> (Obfuscar-safe).</summary>
public sealed class PortalEventsTimetableResponseDto
{
    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the realm key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = "default";

    /// <summary>Gets or sets the monotonic schedule revision.</summary>
    [JsonPropertyName("scheduleRevision")]
    public long ScheduleRevision { get; set; } = 1;

    /// <summary>Gets or sets the authoritative server UTC timestamp (ISO-8601).</summary>
    [JsonPropertyName("serverNowUtc")]
    public string ServerNowUtc { get; set; } = string.Empty;

    /// <summary>Gets or sets the server time zone ID.</summary>
    [JsonPropertyName("serverTimeZoneId")]
    public string ServerTimeZoneId { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the filtered event rows.</summary>
    [JsonPropertyName("events")]
    public List<PortalEventEntryDto> Events { get; set; } = [];
}

/// <summary>Event row DTO for <c>GET /portal/events/timetable</c> (Obfuscar-safe).</summary>
public sealed class PortalEventEntryDto
{
    /// <summary>Gets or sets the canonical event ID.</summary>
    [JsonPropertyName("eventId")]
    public string EventId { get; set; } = string.Empty;

    /// <summary>Gets or sets the event category.</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = "classic_instance";

    /// <summary>Gets or sets the localized EN/VI event title.</summary>
    [JsonPropertyName("title")]
    public InspectLocalizedTextDto Title { get; set; } = new();

    /// <summary>Gets or sets the primary map ID.</summary>
    [JsonPropertyName("mapId")]
    public int MapId { get; set; }

    /// <summary>Gets or sets the status (<c>"open_now"</c>, <c>"starting_soon"</c>, or <c>"upcoming"</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "upcoming";

    /// <summary>Gets or sets the next start time in UTC (ISO-8601), or <see langword="null"/>.</summary>
    [JsonPropertyName("nextStartUtc")]
    public string? NextStartUtc { get; set; }

    /// <summary>Gets or sets the event duration in seconds.</summary>
    [JsonPropertyName("durationSeconds")]
    public int DurationSeconds { get; set; }

    /// <summary>Gets or sets the minimum entry level.</summary>
    [JsonPropertyName("entryLevelMin")]
    public int EntryLevelMin { get; set; }

    /// <summary>Gets or sets the maximum entry level.</summary>
    [JsonPropertyName("entryLevelMax")]
    public int EntryLevelMax { get; set; }
}
