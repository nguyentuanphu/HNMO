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
    /// <returns><see langword="true"/> if under <see cref="MaxDailyEntries"/>.</returns>
    public bool CanEnterToday(Guid accountId, string eventKey, out int usedToday)
    {
        var dayKey = GetSydneyDayKey(this._utcNow());
        var scope = $"{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            usedToday = this.LoadDailyCount(scope);
            return usedToday < MaxDailyEntries;
        }
    }

    /// <summary>Atomically checks and consumes one daily entry if under <see cref="MaxDailyEntries"/>.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="newCount">Updated entry count today when admitted.</param>
    /// <param name="usedToday">Entries already used today when rejected.</param>
    /// <returns><see langword="true"/> if admitted.</returns>
    public bool TryConsumeDailyEntry(Guid accountId, string eventKey, out int newCount, out int usedToday)
    {
        var now = this._utcNow();
        var dayKey = GetSydneyDayKey(now);
        var scope = $"{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            usedToday = this.LoadDailyCount(scope);
            if (usedToday >= MaxDailyEntries)
            {
                newCount = usedToday;
                return false;
            }

            newCount = usedToday + 1;
            var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, newCount, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
            return true;
        }
    }

    /// <summary>Releases one previously consumed daily entry when event admission subsequently fails.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    public void ReleaseDailyEntry(Guid accountId, string eventKey)
    {
        var now = this._utcNow();
        var dayKey = GetSydneyDayKey(now);
        var scope = $"{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            var current = this.LoadDailyCount(scope);
            if (current <= 0)
            {
                return;
            }

            var next = current - 1;
            var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, next, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
        }
    }

    /// <summary>Records one event entry for <paramref name="accountId"/> today.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <returns>Updated entry count today.</returns>
    public int RecordEntry(Guid accountId, string eventKey)
    {
        var now = this._utcNow();
        var dayKey = GetSydneyDayKey(now);
        var scope = $"{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            var next = this.LoadDailyCount(scope) + 1;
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
            var row = this.Backend.LoadAll(LastingRankingFeature).FirstOrDefault(r => string.Equals(r.ScopeId, scope, StringComparison.Ordinal));
            var existing = row is not null ? TryDeserializeRanking(row.PayloadJson) : null;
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
            return this.Backend.LoadAll(LastingRankingFeature)
                .Select(r => TryDeserializeRanking(r.PayloadJson))
                .Where(e => e is not null && string.Equals(e.EventKey, eventKey, StringComparison.Ordinal))
                .Cast<LastingEventRankEntry>()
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

    private static string GetSydneyDayKey(DateTimeOffset utcNow)
        => TimeZoneInfo.ConvertTime(utcNow, SydneyTz).ToString("yyyy-MM-dd");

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

    private int LoadDailyCount(string scope)
    {
        var row = this.Backend.LoadAll(DailyEntryFeature).FirstOrDefault(r => string.Equals(r.ScopeId, scope, StringComparison.Ordinal));
        if (row is null)
        {
            return 0;
        }

        try
        {
            return JsonSerializer.Deserialize<DailyEntryRecord>(row.PayloadJson, JsonOptions)?.Count ?? 0;
        }
        catch
        {
            return 0;
        }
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
