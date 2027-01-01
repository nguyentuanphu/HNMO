// <copyright file="EventEntryAndRankingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Enforces daily entry caps per account using the host's <see cref="IGameContext.ServerTimeZone"/>
/// for Chaos Castle and Arca Battle across restarts.
/// </summary>
public sealed class EventEntryAndRankingService
{
    /// <summary>Maximum daily entries allowed per account per event by default.</summary>
    public const int MaxDailyEntries = 6;

    /// <summary>Event key for Chaos Castle.</summary>
    public const string ChaosCastleEventKey = "chaos_castle";

    /// <summary>Event key for Arca Battle.</summary>
    public const string ArcaBattleEventKey = "arca_battle";

    private const string DailyEntryFeature = "event_daily_entries";

    private const int MaxCommitRetries = 16;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeZoneInfo DefaultHostTz = HostSettings.CurrentTimeZone();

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
        ?? HnmoPlayerStateRowStoreRegistry.GetBackend(
            HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? Path.GetFullPath(HnmoStateStore.StateFileName));

    /// <summary>Atomically checks and consumes one daily entry if under <paramref name="maxDailyEntries"/>.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="newCount">Updated entry count today when admitted.</param>
    /// <param name="usedToday">Entries already used today when rejected.</param>
    /// <param name="timeZone">Host server time zone (defaults to <see cref="HostSettings.CurrentTimeZone"/>).</param>
    /// <param name="maxDailyEntries">Daily limit (&lt;= 0 means unlimited).</param>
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
        => this.TryConsumeDailyEntry(accountId, eventKey, out newCount, out usedToday, out _, timeZone, maxDailyEntries, realmKey);

    /// <summary>Atomically checks and consumes one daily entry if under <paramref name="maxDailyEntries"/>.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="newCount">Updated entry count today when admitted.</param>
    /// <param name="usedToday">Entries already used today when rejected.</param>
    /// <param name="loadFailed">True when the persisted daily counts could not be loaded (entry is refused rather than counting from zero).</param>
    /// <param name="timeZone">Host server time zone (defaults to <see cref="HostSettings.CurrentTimeZone"/>).</param>
    /// <param name="maxDailyEntries">Daily limit (&lt;= 0 means unlimited).</param>
    /// <param name="realmKey">Realm/season key so two running seasons keep separate counts.</param>
    /// <returns><see langword="true"/> if admitted.</returns>
    public bool TryConsumeDailyEntry(
        Guid accountId,
        string eventKey,
        out int newCount,
        out int usedToday,
        out bool loadFailed,
        TimeZoneInfo? timeZone = null,
        int maxDailyEntries = MaxDailyEntries,
        string realmKey = "default")
    {
        var now = this._utcNow();
        var dayKey = GetDayKey(now, timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            if (this.Backend is IHnmoVersionedRowBackend versioned)
            {
                for (var attempt = 0; attempt < MaxCommitRetries; attempt++)
                {
                    if (!TryReadVersionedDailyCount(versioned, scope, out usedToday, out var expectedVersion))
                    {
                        loadFailed = true;
                        newCount = 0;
                        return false;
                    }

                    loadFailed = false;
                    if (maxDailyEntries > 0 && usedToday >= maxDailyEntries)
                    {
                        newCount = usedToday;
                        return false;
                    }

                    HnmoStateOwnership.EnsureFeatureWritableHere(DailyEntryFeature);
                    newCount = usedToday + 1;
                    var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, newCount, now), JsonOptions);
                    try
                    {
                        if (versioned.TryCommit(
                                new HnmoVersionedWrite(
                                    new HnmoFeatureRow(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2)),
                                    expectedVersion),
                                [],
                                []))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        loadFailed = true;
                        newCount = 0;
                        return false;
                    }
                }

                loadFailed = true;
                usedToday = 0;
                newCount = 0;
                return false;
            }

            if (!this.TryLoadDailyCount(scope, out usedToday))
            {
                loadFailed = true;
                newCount = 0;
                return false;
            }

            loadFailed = false;
            if (maxDailyEntries > 0 && usedToday >= maxDailyEntries)
            {
                newCount = usedToday;
                return false;
            }

            HnmoStateOwnership.EnsureFeatureWritableHere(DailyEntryFeature);
            newCount = usedToday + 1;
            var fallbackPayload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, newCount, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, fallbackPayload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
            return true;
        }
    }

    /// <summary>Releases one previously consumed daily entry when event admission subsequently fails.</summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="eventKey">Event key.</param>
    /// <param name="timeZone">Host server time zone.</param>
    /// <param name="realmKey">Realm/season key.</param>
    public void ReleaseDailyEntry(Guid accountId, string eventKey, TimeZoneInfo? timeZone = null, string realmKey = "default")
    {
        var now = this._utcNow();
        var dayKey = GetDayKey(now, timeZone);
        var scope = $"{realmKey}:{eventKey}:{dayKey}:{accountId:N}";
        lock (this._gate)
        {
            if (this.Backend is IHnmoVersionedRowBackend versioned)
            {
                for (var attempt = 0; attempt < MaxCommitRetries; attempt++)
                {
                    if (!TryReadVersionedDailyCount(versioned, scope, out var current, out var expectedVersion) || current <= 0)
                    {
                        return;
                    }

                    HnmoStateOwnership.EnsureFeatureWritableHere(DailyEntryFeature);
                    var next = current - 1;
                    var payload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, next, now), JsonOptions);
                    try
                    {
                        if (versioned.TryCommit(
                                new HnmoVersionedWrite(
                                    new HnmoFeatureRow(DailyEntryFeature, scope, payload, now.UtcDateTime, now.UtcDateTime.AddDays(2)),
                                    expectedVersion),
                                [],
                                []))
                        {
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }
                }

                return;
            }

            if (!this.TryLoadDailyCount(scope, out var fallbackCurrent) || fallbackCurrent <= 0)
            {
                return;
            }

            HnmoStateOwnership.EnsureFeatureWritableHere(DailyEntryFeature);
            var fallbackNext = fallbackCurrent - 1;
            var fallbackPayload = JsonSerializer.Serialize(new DailyEntryRecord(accountId, eventKey, dayKey, fallbackNext, now), JsonOptions);
            this.Backend.UpsertBatch([new(DailyEntryFeature, scope, fallbackPayload, now.UtcDateTime, now.UtcDateTime.AddDays(2))], []);
        }
    }

    private static string GetDayKey(DateTimeOffset utcNow, TimeZoneInfo? timeZone)
    {
        var tz = timeZone ?? DefaultHostTz;
        var local = TimeZoneInfo.ConvertTime(utcNow, tz);
        return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static bool TryReadVersionedDailyCount(IHnmoVersionedRowBackend versioned, string scope, out int count, out long? expectedVersion)
    {
        count = 0;
        expectedVersion = null;
        try
        {
            var row = versioned.FindVersioned(DailyEntryFeature, scope);
            if (row is null)
            {
                return true;
            }

            var rec = JsonSerializer.Deserialize<DailyEntryRecord>(row.Row.PayloadJson, JsonOptions);
            if (rec is null || rec.Count < 0)
            {
                return false;
            }

            count = rec.Count;
            expectedVersion = row.Version;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryLoadDailyCount(string scope, out int count)
    {
        count = 0;
        try
        {
            foreach (var row in this.Backend.LoadAll(DailyEntryFeature))
            {
                if (!string.Equals(row.ScopeId, scope, StringComparison.Ordinal))
                {
                    continue;
                }

                var rec = JsonSerializer.Deserialize<DailyEntryRecord>(row.PayloadJson, JsonOptions);
                if (rec is null || rec.Count < 0)
                {
                    return false;
                }

                count = rec.Count;
                return true;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Obfuscation-safe payload for daily event entry rows.</summary>
    internal sealed class DailyEntryRecord
    {
        public DailyEntryRecord()
        {
        }

        public DailyEntryRecord(Guid accountId, string eventKey, string dayKey, int count, DateTimeOffset updatedAtUtc)
        {
            this.AccountId = accountId;
            this.EventKey = eventKey;
            this.DayKey = dayKey;
            this.Count = count;
            this.UpdatedAtUtc = updatedAtUtc;
        }

        [JsonPropertyName("accountId")]
        public Guid AccountId { get; set; }

        [JsonPropertyName("eventKey")]
        public string EventKey { get; set; } = string.Empty;

        [JsonPropertyName("dayKey")]
        public string DayKey { get; set; } = string.Empty;

        [JsonPropertyName("count")]
        public int Count { get; set; }

        [JsonPropertyName("updatedAtUtc")]
        public DateTimeOffset UpdatedAtUtc { get; set; }
    }
}
