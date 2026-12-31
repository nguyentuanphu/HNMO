// <copyright file="EventEntryAndRankingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;

/// <summary>
/// Enforces daily entry caps (6 entries/day per account in Sydney time) and maintains
/// lasting leaderboards for Chaos Castle and Arca Battle across restarts.
/// </summary>
public sealed class EventEntryAndRankingService
{
    /// <summary>Maximum daily entries allowed per account per event.</summary>
    public const int MaxDailyEntries = 6;

    /// <summary>Event key for Chaos Castle.</summary>
    public const string ChaosCastleEventKey = "chaos_castle";

    /// <summary>Event key for Arca Battle.</summary>
    public const string ArcaBattleEventKey = "arca_battle";

    private const string DailyEntryFeature = "event_daily_entries";
    private const string LastingRankingFeature = "event_lasting_ranking";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeZoneInfo SydneyTz = ResolveSydneyTimeZone();

    private readonly IHnmoPlayerStateRowBackend? _backendOverride;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Dictionary<string, int> _dailyCountCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LastingEventRankEntry> _rankingCache = new(StringComparer.Ordinal);
    private bool _dailyLoaded;
    private bool _rankingsLoaded;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="EventEntryAndRankingService"/> class.</summary>
    /// <param name="backend">Persistence backend.</param>
    /// <param name="utcNow">Optional clock delegate.</param>
    public EventEntryAndRankingService(IHnmoPlayerStateRowBackend backend, Func<DateTimeOffset>? utcNow = null)
    {
        this._backendOverride = backend ?? throw new ArgumentNullException(nameof(backend));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    private EventEntryAndRankingService()
    {
        this._utcNow = () => DateTimeOffset.UtcNow;
    }

    /// <summary>Gets the shared default instance backed by the save folder.</summary>
    public static EventEntryAndRankingService Shared { get; } = new();

    private IHnmoPlayerStateRowBackend Backend => this._backendOverride
        ?? HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName));

    /// <summary>Checks whether <paramref name="accountId"/> can enter <paramref name="eventKey"/> today.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key (<see cref="ChaosCastleEventKey"/> or <see cref="ArcaBattleEventKey"/>).</param>
    /// <param name="usedToday">Entries already used today.</param>
    /// <param name="timeZone">Server time zone (defaults to <see cref="SydneyTz"/>).</param>
    /// <param name="maxDailyEntries">Daily limit (defaults to <see cref="MaxDailyEntries"/>; &lt;= 0 means unlimited).</param>
    /// <param name="realmKey">Realm/season key so two running seasons keep separate counts.</param>
    /// <returns><see langword="true"/> if under the limit.</returns>
    public bool CanEnterToday(
        Guid accountId,
        string eventKey,
        out int usedToday,
        TimeZoneInfo? timeZone = null,
        int maxDailyEntries = MaxDailyEntries,
        string realmKey = "default")
    {
        if (maxDailyEntries <= 0)
        {
            usedToday = 0;
            return true;
        }

        var dayKey = GetDayKey(this._utcNow(), timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            usedToday = this.LoadDailyCount(scope);
            return usedToday < maxDailyEntries;
        }
    }

    /// <summary>Atomically checks and consumes one daily entry if under <paramref name="maxDailyEntries"/>.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="newCount">Updated entry count today when admitted.</param>
    /// <param name="usedToday">Entries already used today when rejected.</param>
    /// <param name="timeZone">Server time zone (defaults to <see cref="SydneyTz"/>).</param>
    /// <param name="maxDailyEntries">Daily limit (defaults to <see cref="MaxDailyEntries"/>; &lt;= 0 means unlimited).</param>
    /// <param name="realmKey">Realm/season key so two running seasons keep separate counts.</param>
    /// <returns><see langword="true"/> if admitted.</returns>
    public bool TryConsumeDailyEntry(
        Guid accountId,
        string eventKey,
        out int newCount,
        out int usedToday,
        TimeZoneInfo? timeZone = null,
        int maxDailyEntries = MaxDailyEntries,
        string realmKey = "default")
    {
        var now = this._utcNow();
        var dayKey = GetDayKey(now, timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            usedToday = this.LoadDailyCount(scope);
            if (maxDailyEntries > 0 && usedToday >= maxDailyEntries)
            {
                newCount = usedToday;
                return false;
            }

            newCount = usedToday + 1;
            this._dailyCountCache[scope] = newCount;
            var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, newCount, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
            return true;
        }
    }

    /// <summary>Releases one previously consumed daily entry when event admission subsequently fails.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="timeZone">Server time zone (defaults to <see cref="SydneyTz"/>).</param>
    /// <param name="realmKey">Realm/season key.</param>
    public void ReleaseDailyEntry(Guid accountId, string eventKey, TimeZoneInfo? timeZone = null, string realmKey = "default")
    {
        var now = this._utcNow();
        var dayKey = GetDayKey(now, timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            var current = this.LoadDailyCount(scope);
            if (current <= 0)
            {
                return;
            }

            var next = current - 1;
            this._dailyCountCache[scope] = next;
            var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, next, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
        }
    }

    /// <summary>Records one event entry for <paramref name="accountId"/> today.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="timeZone">Server time zone (defaults to <see cref="SydneyTz"/>).</param>
    /// <param name="realmKey">Realm/season key.</param>
    /// <returns>Updated entry count today.</returns>
    public int RecordEntry(Guid accountId, string eventKey, TimeZoneInfo? timeZone = null, string realmKey = "default")
    {
        var now = this._utcNow();
        var dayKey = GetDayKey(now, timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            var next = this.LoadDailyCount(scope) + 1;
            this._dailyCountCache[scope] = next;
            var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, next, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
            return next;
        }
    }

    /// <summary>Records a lasting ranking result for a participant in Chaos Castle or Arca Battle.</summary>
    /// <param name="eventKey">Event key.</param>
    /// <param name="participantId">Character or guild ID.</param>
    /// <param name="displayName">Character or guild name.</param>
    /// <param name="won">Whether this participant won the match.</param>
    /// <param name="scoreDelta">Score points earned in this match.</param>
    /// <param name="killsDelta">Kills earned in this match.</param>
    public void RecordRankingResult(
        string eventKey,
        Guid participantId,
        string displayName,
        bool won,
        long scoreDelta,
        int killsDelta = 0)
    {
        if (participantId == Guid.Empty || string.IsNullOrWhiteSpace(displayName))
        {
            return;
        }

        var now = this._utcNow();
        var scope = $"{eventKey}:{participantId:N}";
        lock (this._gate)
        {
            this.EnsureRankingsLoaded();
            this._rankingCache.TryGetValue(scope, out var existing);
            var updated = existing is null
                ? new LastingEventRankEntry(eventKey, participantId, displayName, won ? 1 : 0, 1, Math.Max(0, scoreDelta), Math.Max(0, killsDelta), now)
                : existing with
                {
                    DisplayName = displayName,
                    Wins = existing.Wins + (won ? 1 : 0),
                    MatchesPlayed = existing.MatchesPlayed + 1,
                    TotalScore = existing.TotalScore + Math.Max(0, scoreDelta),
                    TotalKills = existing.TotalKills + Math.Max(0, killsDelta),
                    LastUpdatedUtc = now,
                };
            this._rankingCache[scope] = updated;
            this.Backend.UpsertBatch(
                [new(LastingRankingFeature, scope, JsonSerializer.Serialize(updated, JsonOptions), now.UtcDateTime)],
                []);
        }
    }

    /// <summary>Gets the top lasting ranking entries for <paramref name="eventKey"/>.</summary>
    /// <param name="eventKey">Event key.</param>
    /// <param name="top">Maximum entries to return.</param>
    /// <returns>Ordered leaderboard entries.</returns>
    public IReadOnlyList<LastingEventRankEntry> GetTopRankings(string eventKey, int top = 10)
    {
        lock (this._gate)
        {
            this.EnsureRankingsLoaded();
            return this._rankingCache.Values
                .Where(e => string.Equals(e.EventKey, eventKey, StringComparison.Ordinal))
                .OrderByDescending(e => e.Wins)
                .ThenByDescending(e => e.TotalScore)
                .ThenByDescending(e => e.TotalKills)
                .ThenBy(e => e.LastUpdatedUtc)
                .Take(Math.Clamp(top, 1, 50))
                .ToList();
        }
    }

    private static LastingEventRankEntry? TryDeserializeRanking(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<LastingEventRankEntry>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string GetDayKey(DateTimeOffset utcNow, TimeZoneInfo? timeZone)
        => TimeZoneInfo.ConvertTime(utcNow, timeZone ?? SydneyTz).ToString("yyyy-MM-dd");

    private static TimeZoneInfo ResolveSydneyTimeZone()
    {
        foreach (var id in new[] { "Australia/Sydney", "AUS Eastern Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    private void EnsureRankingsLoaded()
    {
        if (this._rankingsLoaded)
        {
            return;
        }

        foreach (var row in this.Backend.LoadAll(LastingRankingFeature))
        {
            if (TryDeserializeRanking(row.PayloadJson) is { } entry)
            {
                this._rankingCache[row.ScopeId] = entry;
            }
        }

        this._rankingsLoaded = true;
    }

    private int LoadDailyCount(string scope)
    {
        if (!this._dailyLoaded)
        {
            foreach (var row in this.Backend.LoadAll(DailyEntryFeature))
            {
                try
                {
                    if (JsonSerializer.Deserialize<DailyEntryRecord>(row.PayloadJson, JsonOptions) is { } rec)
                    {
                        this._dailyCountCache[row.ScopeId] = rec.Count;
                    }
                }
                catch
                {
                }
            }

            this._dailyLoaded = true;
        }

        return this._dailyCountCache.GetValueOrDefault(scope);
    }

    private sealed record DailyEntryRecord(Guid AccountId, string EventKey, string DayKey, int Count, DateTimeOffset UpdatedAtUtc);
}

/// <summary>Lasting leaderboard entry for Chaos Castle or Arca Battle.</summary>
/// <param name="EventKey">Event key.</param>
/// <param name="ParticipantId">Character or guild ID.</param>
/// <param name="DisplayName">Character or guild name.</param>
/// <param name="Wins">Total wins.</param>
/// <param name="MatchesPlayed">Total completed matches.</param>
/// <param name="TotalScore">Cumulative score.</param>
/// <param name="TotalKills">Cumulative kills.</param>
/// <param name="LastUpdatedUtc">Last updated timestamp.</param>
public sealed record LastingEventRankEntry(
    string EventKey,
    Guid ParticipantId,
    string DisplayName,
    int Wins,
    int MatchesPlayed,
    long TotalScore,
    int TotalKills,
    DateTimeOffset LastUpdatedUtc);
