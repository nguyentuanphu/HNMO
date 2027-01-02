// <copyright file="WebsiteTrackerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

/// <summary>Serves a bounded, allowlisted event feed with current host and player privacy controls.</summary>
/// <param name="persistence">The host configuration source.</param>
/// <param name="servers">The running servers.</param>
/// <param name="cache">Short-lived cache of raw activity rows.</param>
/// <param name="clock">The clock for the retention window.</param>
[ApiController]
[AllowAnonymous]
[Route("api/website/tracker")]
public sealed class WebsiteTrackerController(IPersistenceContextProvider persistence, IDictionary<int, IGameServer> servers, IMemoryCache cache, TimeProvider clock, IHostSettingsService? hostSettings = null) : ControllerBase
{
    internal const int MaximumEvents = 24;
    private const int TrackerQueryWindow = MaximumEvents * 2;
    private static readonly MemoryCache ItemCache = new(new MemoryCacheOptions { SizeLimit = 128 });
    private const string CacheKey = "website-tracker-events";
    private const string BotKeysCacheKey = "website-tracker-bot-keys";
    private static readonly HashSet<ActivityKind> PublicActivityKinds =
    [
        ActivityKind.Trade,
        ActivityKind.Drop,
        ActivityKind.Pickup,
        ActivityKind.ChaosMix,
        ActivityKind.NpcBuy,
        ActivityKind.NpcSell,
        ActivityKind.PersonalStore,
        ActivityKind.ItemMarket,
        ActivityKind.Loot,
        ActivityKind.Upgrade,
        ActivityKind.Consume,
        ActivityKind.Grant,
    ];

    private TimeZoneInfo ResolveHostTimeZone() => hostSettings is not null
        ? HostSettings.ResolveTimeZone(hostSettings.Load().TimeZoneId)
        : HostSettings.CurrentTimeZone();

    /// <summary>Returns only eligible event types, Sydney timestamps and permitted character labels.</summary>
    /// <returns>A bounded snapshot with its source retention.</returns>
    [HttpGet]
    public async ValueTask<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        if (await this.ReadActiveTrackerAsync().ConfigureAwait(false) is not { } tracker)
        {
            return this.Ok(new { enabled = false, events = Array.Empty<object>() });
        }

        var (settings, config) = tracker;
        var retentionDays = Math.Clamp(config.RetentionDays, 1, 3650);
        var from = clock.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        const bool hideBots = true;
        var botAccounts = await this.GetBotAccountsAsync(hideBots, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (!cache.TryGetValue<RawWindow>(CacheKey, out var window)
            || window is null || window.FileName != config.FileName || window.RetentionDays != retentionDays || window.HideBots != hideBots)
        {
            var rows = ActivityLogStore.Open(config.FileName).QueryRecent(
                from,
                TrackerQueryWindow,
                excludeBots: hideBots,
                excludedAccounts: botAccounts,
                allowedKinds: PublicActivityKinds,
                requireAccount: true);
            window = new(config.FileName, retentionDays, hideBots, rows);
            cache.Set(CacheKey, window, TimeSpan.FromSeconds(15));
        }

        var activeRows = window.Rows.Where(entry => entry.TimestampUtc >= from).ToArray();
        var hostZone = this.ResolveHostTimeZone();
        var result = Project(activeRows, settings.TrackerShowCharacterNames, WebsiteTrackerPrivacyStore.Open(), hostZone, hideBots, botAccounts);
        return this.Ok(new { enabled = true, retentionDays, timeZone = hostZone.Id, events = result });
    }

    /// <summary>Reports whether public item history is available.</summary>
    /// <returns>The availability of the tracker and its activity log.</returns>
    [HttpGet("status")]
    public async ValueTask<IActionResult> GetStatusAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        var itemTrailWriter = this.HttpContext.RequestServices.GetService(typeof(HNMO.GameLogic.ItemTrail.PublicItemTrailWriter)) as HNMO.GameLogic.ItemTrail.PublicItemTrailWriter;
        var publicItemTrail = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["s6"] = itemTrailWriter?.IsActiveForRealm("s6") == true,
            ["s9"] = itemTrailWriter?.IsActiveForRealm("s9") == true,
            ["arena"] = itemTrailWriter?.IsActiveForRealm("arena") == true,
            ["classic"] = itemTrailWriter?.IsActiveForRealm("classic") == true,
        };
        return this.Ok(new
        {
            enabled = await this.ReadActiveTrackerAsync().ConfigureAwait(false) is not null,
            publicItemTrail,
        });
    }

    /// <summary>Reads recent activity for a supplied origin serial, without opening private inventories.</summary>
    /// <param name="serial">The real origin serial, using the 32-character or dashed GUID format.</param>
    /// <returns>A privacy-filtered snapshot limited to the active log's retention.</returns>
    [HttpGet("item")]
    [RequiresHubFeature("enterprise-security:item-trace", allowDisabledJsonOnAnonymousGet: true)]
    public async ValueTask<IActionResult> GetItemAsync([FromQuery] Guid serial)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (serial == Guid.Empty)
        {
            return this.BadRequest();
        }

        if (await this.ReadActiveTrackerAsync().ConfigureAwait(false) is not { } tracker)
        {
            return this.Ok(new { enabled = false, events = Array.Empty<object>() });
        }

        var (settings, config) = tracker;
        var retentionDays = Math.Clamp(config.RetentionDays, 1, 3650);
        var from = clock.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        const bool hideBots = true;
        var botAccounts = await this.GetBotAccountsAsync(hideBots, this.HttpContext.RequestAborted).ConfigureAwait(false);
        var rows = ItemCache.GetOrCreate((config.FileName, retentionDays, hideBots, serial), entry =>
        {
            entry.Size = 1;
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
            return ActivityLogStore.Open(config.FileName).QueryItemHistory(
                serial,
                from,
                TrackerQueryWindow,
                excludeBots: hideBots,
                excludedAccounts: botAccounts,
                allowedKinds: PublicActivityKinds,
                requireAccount: true);
        })!;
        var activeRows = rows.Where(row => row.TimestampUtc >= from).ToArray();
        var hostZone = this.ResolveHostTimeZone();
        var result = ProjectItemHistory(activeRows, serial, settings.TrackerShowCharacterNames, WebsiteTrackerPrivacyStore.Open(), hostZone, hideBots, botAccounts);
        return this.Ok(new { enabled = true, retentionDays, timeZone = hostZone.Id, events = result });
    }

    /// <summary>Reads the most recent verified jewel snapshot under the current tracker policy.</summary>
    /// <returns>The snapshot and visible hunters, or a disabled or unavailable result.</returns>
    [HttpGet("jewels")]
    public async ValueTask<IActionResult> GetJewelsAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        if (await this.ReadActiveTrackerAsync().ConfigureAwait(false) is not { } tracker)
        {
            return this.Ok(new { enabled = false });
        }

        var cancellationToken = this.HttpContext.RequestAborted;
        var economy = await PlugInSettings.ReadActiveAsync<EconomyConfiguration>(persistence, typeof(EconomyDashboardPlugIn), cancellationToken).ConfigureAwait(false);
        if (economy is not { Enabled: true })
        {
            return this.Ok(new { enabled = false });
        }

        var cached = cache.GetOrCreate("website-tracker-jewels", options =>
        {
            options.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
            return new JewelCache(economy.FileName, EconomyStore.Open(economy.FileName).ReadLatestJewelSnapshot());
        });
        if (cached is null || cached.FileName != economy.FileName)
        {
            cached = new JewelCache(economy.FileName, EconomyStore.Open(economy.FileName).ReadLatestJewelSnapshot());
            cache.Set("website-tracker-jewels", cached, TimeSpan.FromSeconds(15));
        }

        if (cached.Snapshot is not { JewelActivity: { } info } snapshot)
        {
            return this.Ok(new { enabled = true, available = false });
        }

        var hostZone = this.ResolveHostTimeZone();
        var capturedUtc = DateTime.SpecifyKind(snapshot.CapturedAtUtc, DateTimeKind.Utc);
        var capturedAt = TimeZoneInfo.ConvertTime(new DateTimeOffset(capturedUtc), hostZone);
        var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(capturedAt.Date, hostZone);
        var hunterWindowAvailable = dayStartUtc >= clock.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(tracker.Config.RetentionDays, 1, 3650));
        var hunters = Array.Empty<object>();
        if (hunterWindowAvailable && tracker.Settings.TrackerShowCharacterNames && info.Hunters.Count > 0
            && servers.Values.OfType<IGameServerContextProvider>().OrderBy(server => server.Context.Id).FirstOrDefault() is { } server)
        {
            var candidates = info.Hunters.Take(50).ToArray();
            var logins = candidates.Select(row => row.AccountKey);
            using var playerContext = persistence.CreateNewPlayerContext(server.Context.Configuration);
            var eligible = await playerContext.ReadEligibleAccountKeysAsync(logins, cancellationToken).ConfigureAwait(false);
            var hidden = WebsiteTrackerPrivacyStore.Open().ReadOptOuts(logins);
            hunters = candidates.Where(row => eligible.Contains(row.AccountKey)
                    && !hidden.Contains(WebsiteTrackerPrivacyStore.Key(row.AccountKey))
                    && IsCharacterName(row.Character) && !string.Equals(row.AccountKey, row.Character, StringComparison.OrdinalIgnoreCase))
                .Take(10).Select(row => (object)new { row.Character, row.Pieces }).ToArray();
        }

        return this.Ok(new
        {
            enabled = true,
            available = true,
            snapshot.DateSydney,
            capturedAt,
            info.InventoryAndVaultPieces,
            info.BankPieces,
            info.LogWindowCapped,
            showHunters = tracker.Settings.TrackerShowCharacterNames,
            hunterWindowAvailable,
            hunters,
        });
    }

    /// <summary>Reads recorded PvP defeats by mode under the current host and player settings.</summary>
    /// <returns>A bounded set of combat groups and the active retention.</returns>
    [HttpGet("pvp")]
    public async ValueTask<IActionResult> GetPvpAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        if (await this.ReadActiveTrackerAsync().ConfigureAwait(false) is not { } tracker)
        {
            return this.Ok(new { enabled = false });
        }

        var (settings, config) = tracker;
        var retentionDays = Math.Clamp(config.RetentionDays, 1, 3650);
        var from = clock.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        const bool hideBots = true;
        var botAccounts = await this.GetBotAccountsAsync(hideBots, this.HttpContext.RequestAborted).ConfigureAwait(false);
        var window = cache.GetOrCreate("website-tracker-pvp", options =>
        {
            options.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
            return ReadPvpWindow(config.FileName, retentionDays, from, hideBots, botAccounts);
        });

        if (window is null || window.FileName != config.FileName || window.RetentionDays != retentionDays || window.HideBots != hideBots)
        {
            window = ReadPvpWindow(config.FileName, retentionDays, from, hideBots, botAccounts);
            cache.Set("website-tracker-pvp", window, TimeSpan.FromSeconds(15));
        }

        var hostZone = this.ResolveHostTimeZone();
        var privacy = WebsiteTrackerPrivacyStore.Open();
        var groups = window.Groups.Select(group => new
        {
            mode = group.Mode,
            events = ProjectPvp(group.Rows, from, settings.TrackerShowCharacterNames, privacy, hostZone, hideBots, botAccounts),
        }).ToArray();
        return this.Ok(new { enabled = true, retentionDays, timeZone = hostZone.Id, groups });
    }

    /// <summary>Projects recent combat rows; either player's choice can remove a row.</summary>
    /// <param name="rows">The recorded defeats.</param>
    /// <param name="from">The live retention cutoff.</param>
    /// <param name="showNames">Whether character names may be shown.</param>
    /// <param name="privacy">Account-level privacy choices.</param>
    /// <param name="timeZone">Optional host time zone (defaults to <see cref="HostSettings.CurrentTimeZone"/>).</param>
    /// <param name="hideBots">Whether bot rows are excluded from public output.</param>
    /// <param name="botAccounts">Resolved bot account identifiers for rows without explicit <see cref="ActivityLogEntry.IsBot"/>.</param>
    /// <returns>The bounded set of safe defeat records.</returns>
    internal static object[] ProjectPvp(IEnumerable<ActivityLogEntry> rows, DateTime from, bool showNames, WebsiteTrackerPrivacyStore privacy, TimeZoneInfo? timeZone = null, bool hideBots = true, IReadOnlySet<string>? botAccounts = null)
        => AllowedEvents(rows.Where(row => row.Kind == ActivityKind.PvpKill && row.TimestampUtc >= from && !string.IsNullOrWhiteSpace(row.PartnerAccount)), privacy, isPvp: true, hideBots: hideBots, botAccounts: botAccounts)
            .Select(entry => (object)new
            {
                time = Time(entry, timeZone ?? HostSettings.CurrentTimeZone()),
                winner = showNames ? CharacterName(entry.Character, entry) : null,
                defeated = showNames ? CharacterName(entry.PartnerCharacter, entry) : null,
                entry.ServerId,
                entry.MapNumber,
            }).ToArray();

    private static PvpWindow ReadPvpWindow(string? fileName, int retentionDays, DateTime from, bool hideBots, IReadOnlySet<string>? botAccounts)
    {
        var store = ActivityLogStore.Open(fileName);
        return new(fileName, retentionDays, hideBots,
        [
            ("field", store.QueryPvpKills(ActivityPvpMode.Field, from, TrackerQueryWindow, hideBots, botAccounts)),
            ("duel", store.QueryPvpKills(ActivityPvpMode.Duel, from, TrackerQueryWindow, hideBots, botAccounts)),
            ("arena", store.QueryPvpKills(ActivityPvpMode.Arena, from, TrackerQueryWindow, hideBots, botAccounts)),
            ("siege", store.QueryPvpKills(ActivityPvpMode.Siege, from, TrackerQueryWindow, hideBots, botAccounts)),
        ]);
    }

    /// <summary>Projects recent rows with live privacy preferences, without returning raw activity records.</summary>
    /// <param name="rows">The recent raw activity rows.</param>
    /// <param name="showNames">Whether the host permits character names.</param>
    /// <param name="privacy">The authoritative account preferences.</param>
    /// <param name="timeZone">Optional host time zone (defaults to <see cref="HostSettings.CurrentTimeZone"/>).</param>
    /// <param name="hideBots">Whether bot rows are excluded from public output.</param>
    /// <param name="botAccounts">Resolved bot account identifiers for rows without explicit <see cref="ActivityLogEntry.IsBot"/>.</param>
    /// <returns>The eligible public page.</returns>
    public static object[] Project(IEnumerable<ActivityLogEntry> rows, bool showNames, WebsiteTrackerPrivacyStore privacy, TimeZoneInfo? timeZone = null, bool hideBots = true, IReadOnlySet<string>? botAccounts = null)
    {
        var zone = timeZone ?? HostSettings.CurrentTimeZone();
        return AllowedEvents(rows, privacy, hideBots: hideBots, botAccounts: botAccounts)
            .Select(entry => (object)new
            {
                kind = PublicKind(entry.Kind),
                time = Time(entry, zone),
                character = showNames ? CharacterName(entry.Character, entry) : null,
                partner = showNames && !string.IsNullOrWhiteSpace(entry.PartnerAccount) ? CharacterName(entry.PartnerCharacter, entry) : null,
            }).ToArray();
    }

    /// <summary>Projects only the queried item's snapshots and filters current opt-outs.</summary>
    /// <param name="rows">Matching rows returned by the activity store.</param>
    /// <param name="serial">The requested item serial.</param>
    /// <param name="showNames">Whether this host permits character names.</param>
    /// <param name="privacy">Current account preferences.</param>
    /// <param name="timeZone">Optional host time zone (defaults to <see cref="HostSettings.CurrentTimeZone"/>).</param>
    /// <param name="hideBots">Whether bot rows are excluded from public output.</param>
    /// <param name="botAccounts">Resolved bot account identifiers for rows without explicit <see cref="ActivityLogEntry.IsBot"/>.</param>
    /// <returns>The bounded public history.</returns>
    internal static object[] ProjectItemHistory(IEnumerable<ActivityLogEntry> rows, Guid serial, bool showNames, WebsiteTrackerPrivacyStore privacy, TimeZoneInfo? timeZone = null, bool hideBots = true, IReadOnlySet<string>? botAccounts = null)
    {
        var zone = timeZone ?? HostSettings.CurrentTimeZone();
        var token = serial.ToString("N");
        return AllowedEvents(rows.Where(row => row.ItemSerials?.Split(',').Contains(token, StringComparer.Ordinal) is true), privacy, hideBots: hideBots, botAccounts: botAccounts)
            .Select(entry => (object)new
            {
                kind = PublicKind(entry.Kind),
                time = Time(entry, zone),
                character = showNames ? CharacterName(entry.Character, entry) : null,
                partner = showNames && !string.IsNullOrWhiteSpace(entry.PartnerAccount) ? CharacterName(entry.PartnerCharacter, entry) : null,
                before = ItemSnapshot(entry.BeforeItems?.FirstOrDefault(item => item.Serial == serial)),
                after = ItemSnapshot(entry.AfterItems?.FirstOrDefault(item => item.Serial == serial)),
            }).ToArray();
    }

    private static object? ItemSnapshot(ActivityItemState? item)
        => item is null ? null : new { item.Group, item.Number, item.Level, item.Quantity, item.Durability, item.Sockets, item.HasSkill };

    private static DateTimeOffset Time(ActivityLogEntry entry, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(entry.TimestampUtc, DateTimeKind.Utc)), zone);

    private async ValueTask<IReadOnlySet<string>?> GetBotAccountsAsync(bool hideBots, CancellationToken cancellationToken)
    {
        if (!hideBots)
        {
            return null;
        }

        if (cache.TryGetValue<IReadOnlySet<string>>(BotKeysCacheKey, out var cached))
        {
            return cached;
        }

        var worldConfig = servers.Values.OfType<IGameServerContextProvider>().OrderBy(server => server.Context.Id).FirstOrDefault()?.Context.Configuration
            ?? new HNMO.DataModel.Configuration.GameConfiguration();
        using var context = persistence.CreateNewPlayerContext(worldConfig);
        var botKeys = await context.ReadBotAccountKeysAsync(cancellationToken).ConfigureAwait(false);
        cache.Set(BotKeysCacheKey, botKeys, TimeSpan.FromSeconds(60));
        return botKeys;
    }

    private static bool IsBotKey(string? value, IReadOnlySet<string>? botAccounts)
        => !string.IsNullOrWhiteSpace(value) && botAccounts is not null && botAccounts.Contains(value);

    private static IEnumerable<ActivityLogEntry> AllowedEvents(IEnumerable<ActivityLogEntry> rows, WebsiteTrackerPrivacyStore privacy, bool isPvp = false, bool hideBots = true, IReadOnlySet<string>? botAccounts = null)
    {
        var candidates = rows.Where(row => !string.IsNullOrWhiteSpace(row.Account)
                && (isPvp || PublicKind(row.Kind) is not null)
                && (!hideBots || (!row.IsBot
                    && !IsBotKey(row.Account, botAccounts)
                    && !IsBotKey(row.PartnerAccount, botAccounts)
                    && !IsBotKey(row.Character, botAccounts)
                    && !IsBotKey(row.PartnerCharacter, botAccounts))))
            .Take(TrackerQueryWindow).ToArray();
        var optedOut = privacy.ReadOptOuts(candidates.SelectMany(entry => new[] { entry.Account, entry.PartnerAccount }).Where(login => !string.IsNullOrWhiteSpace(login)));
        return candidates.Where(entry => !optedOut.Contains(WebsiteTrackerPrivacyStore.Key(entry.Account))
                && (string.IsNullOrWhiteSpace(entry.PartnerAccount) || !optedOut.Contains(WebsiteTrackerPrivacyStore.Key(entry.PartnerAccount))))
            .Take(MaximumEvents);
    }

    private async ValueTask<(WebsiteConfiguration Settings, ActivityLogConfiguration Config)?> ReadActiveTrackerAsync()
    {
        var settings = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (settings is not { TrackerEnabled: true })
        {
            return null;
        }

        var activity = servers.Values.OfType<IGameServerContextProvider>().OrderBy(server => server.Context.Id)
            .Select(server => ActivityLogPlugIn.Get(server.Context)).FirstOrDefault(plugin => plugin is not null && plugin.Configuration?.Enabled is not false);
        return activity is not null ? (settings, activity.Configuration ?? new()) : null;
    }

    private static bool IsCharacterName(string? name)
        => name is { Length: > 0 and <= 10 } && name.All(character => char.IsLetterOrDigit(character) || character is '_' or '-');

    private static string? CharacterName(string? name, ActivityLogEntry entry)
        => IsCharacterName(name)
            && !string.Equals(entry.Account, name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(entry.PartnerAccount, name, StringComparison.OrdinalIgnoreCase)
            ? name : null;

    private static string? PublicKind(ActivityKind kind) => kind switch
    {
        ActivityKind.Trade => "trade",
        ActivityKind.Drop => "drop",
        ActivityKind.Pickup => "pickup",
        ActivityKind.ChaosMix => "mix",
        ActivityKind.NpcBuy => "npc-buy",
        ActivityKind.NpcSell => "npc-sell",
        ActivityKind.PersonalStore => "personal-store",
        ActivityKind.ItemMarket => "item-market",
        ActivityKind.Loot => "loot",
        ActivityKind.Upgrade => "upgrade",
        ActivityKind.Consume => "consume",
        ActivityKind.Grant => "grant",
        _ => null,
    };

    private sealed record RawWindow(string FileName, int RetentionDays, bool HideBots, IReadOnlyList<ActivityLogEntry> Rows);
    private sealed record JewelCache(string FileName, EconomyDailySnapshot? Snapshot);
    private sealed record PvpWindow(string? FileName, int RetentionDays, bool HideBots, (string Mode, IReadOnlyList<ActivityLogEntry> Rows)[] Groups);
}
