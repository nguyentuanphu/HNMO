// <copyright file="MuHelperDailyUsageTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Tracks and persists per-character daily Auto Play / MU Helper usage in <c>hnmo.player_feature_state</c>.
/// Accumulates in memory on every tick, writes to the store at most once per minute per character
/// (plus on stop, logout, and map-change stop), splits time across midnight in the host time zone,
/// prunes rows older than yesterday once per day change, and performs zero database work when
/// <c>DailyHoursLimit &lt;= 0</c>.
/// </summary>
internal static class MuHelperDailyUsageTracker
{
    /// <summary>Feature key for persisted per-character daily Auto Play usage.</summary>
    public const string DailyUsageFeatureKey = "autoplay.dailyUsage";

    private static readonly TimeSpan PersistInterval = TimeSpan.FromMinutes(1);
    private static readonly ConcurrentDictionary<string, TimeSpan> DailyUsage = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, DateTime> LastSavedUtc = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, DateOnly> LastPrunedDateByStore = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static string DefaultStateKey => System.IO.Path.Combine(AppContext.BaseDirectory, "save", HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);

    /// <summary>Clears in-memory tracked daily Auto Play usage, write timestamps, and prune state (for tests).</summary>
    internal static void ResetForTests()
    {
        DailyUsage.Clear();
        LastSavedUtc.Clear();
        LastPrunedDateByStore.Clear();
    }

    /// <summary>Gets the character's recorded Auto Play usage for today in <paramref name="hostZone"/>.</summary>
    public static TimeSpan GetDailyUsage(
        Player player,
        TimeZoneInfo hostZone,
        DateTime? utcNowOverride = null,
        double dailyHoursLimit = 1,
        string? stateFilePath = null)
    {
        if (dailyHoursLimit <= 0)
        {
            return TimeSpan.Zero;
        }

        var utcNow = utcNowOverride ?? DateTime.UtcNow;
        var todayLocal = ToLocalDate(utcNow, hostZone);
        var charKey = GetCharacterKey(player);
        var memKey = MemoryKey(charKey, todayLocal);

        if (DailyUsage.TryGetValue(memKey, out var cached))
        {
            return cached;
        }

        var loaded = LoadFromStore(charKey, todayLocal, stateFilePath);
        if (loaded > TimeSpan.Zero)
        {
            DailyUsage.TryAdd(memKey, loaded);
        }

        return loaded;
    }

    /// <summary>
    /// Adds elapsed time since <paramref name="lastUsageUtc"/> (splitting across midnight if the local date changed),
    /// writes to the store at most once per minute per character, and returns whether <paramref name="dailyHoursLimit"/> is reached.
    /// When <paramref name="dailyHoursLimit"/> is <c>0</c> or negative, no database reads or writes occur; if the host
    /// enables a positive limit mid-day, tracking starts from that moment forward without retroactive usage from earlier ticks.
    /// </summary>
    public static bool RecordAndCheckExceeded(
        Player player,
        TimeZoneInfo hostZone,
        double dailyHoursLimit,
        ref DateTime lastUsageUtc,
        DateTime utcNow,
        bool resetLastUsage = false,
        string? stateFilePath = null)
    {
        if (dailyHoursLimit <= 0)
        {
            // No limit configured: skip all store reads/writes. If the host sets a limit later in the day,
            // usage tracking starts from that moment forward (prior unlimited ticks are not backfilled).
            lastUsageUtc = resetLastUsage ? default : utcNow;
            return false;
        }

        var totalToday = AddUsage(player, hostZone, ref lastUsageUtc, utcNow, resetLastUsage, forcePersist: false, stateFilePath);
        return totalToday >= TimeSpan.FromHours(dailyHoursLimit);
    }

    /// <summary>Flushes remaining elapsed usage since <paramref name="lastUsageUtc"/> to the store and resets <paramref name="lastUsageUtc"/>.</summary>
    public static void FlushUsage(
        Player player,
        TimeZoneInfo hostZone,
        double dailyHoursLimit,
        ref DateTime lastUsageUtc,
        DateTime utcNow,
        string? stateFilePath = null)
    {
        if (lastUsageUtc == default)
        {
            return;
        }

        if (dailyHoursLimit <= 0)
        {
            lastUsageUtc = default;
            return;
        }

        _ = AddUsage(player, hostZone, ref lastUsageUtc, utcNow, resetLastUsage: true, forcePersist: true, stateFilePath);
    }

    private static TimeSpan AddUsage(
        Player player,
        TimeZoneInfo hostZone,
        ref DateTime lastUsageUtc,
        DateTime utcNow,
        bool resetLastUsage,
        bool forcePersist,
        string? stateFilePath)
    {
        var previousUtc = lastUsageUtc;
        lastUsageUtc = resetLastUsage ? default : utcNow;

        var charKey = GetCharacterKey(player);
        var hasCharId = player.SelectedCharacter is { Id: var cid } && cid != Guid.Empty;
        var endLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), hostZone);
        var endDate = DateOnly.FromDateTime(endLocal);

        if (previousUtc == default || utcNow <= previousUtc)
        {
            var memKey = MemoryKey(charKey, endDate);
            var current = DailyUsage.GetOrAdd(memKey, _ => hasCharId ? LoadFromStore(charKey, endDate, stateFilePath) : TimeSpan.Zero);
            if (forcePersist && hasCharId && current > TimeSpan.Zero && (!LastSavedUtc.TryGetValue(memKey, out var lastSaved) || lastSaved != utcNow))
            {
                SaveToStore(charKey, endDate, current, utcNow, stateFilePath);
                LastSavedUtc[memKey] = utcNow;
            }

            return current;
        }

        var cursorLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(previousUtc, DateTimeKind.Utc), hostZone);
        var remaining = utcNow - previousUtc;
        var latestTotal = TimeSpan.Zero;

        while (remaining > TimeSpan.Zero)
        {
            var cursorDate = DateOnly.FromDateTime(cursorLocal);
            TimeSpan segment;
            if (cursorDate < endDate)
            {
                var nextMidnightLocal = cursorDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
                var toMidnight = nextMidnightLocal - cursorLocal;
                segment = toMidnight > TimeSpan.Zero && toMidnight < remaining ? toMidnight : remaining;
            }
            else
            {
                segment = remaining;
            }

            var memKey = MemoryKey(charKey, cursorDate);
            var totalForDate = DailyUsage.AddOrUpdate(
                memKey,
                _ => (hasCharId ? LoadFromStore(charKey, cursorDate, stateFilePath) : TimeSpan.Zero) + segment,
                (_, existing) => existing + segment);

            if (hasCharId)
            {
                // Persist immediately if flushing (stop/logout/map change), if this segment closed an old day before midnight,
                // or if at least 1 minute has elapsed since the last write for this character/day.
                var dayClosed = cursorDate < endDate;
                var dueForMinuteWrite = !LastSavedUtc.TryGetValue(memKey, out var lastSaved) || utcNow - lastSaved >= PersistInterval;
                if (forcePersist || dayClosed || dueForMinuteWrite)
                {
                    SaveToStore(charKey, cursorDate, totalForDate, utcNow, stateFilePath);
                    LastSavedUtc[memKey] = utcNow;
                }
            }

            latestTotal = totalForDate;
            remaining -= segment;
            cursorLocal = cursorLocal.Add(segment);
        }

        return latestTotal;
    }

    private static string GetCharacterKey(Player player)
        => player.SelectedCharacter is { Id: var cid } && cid != Guid.Empty
            ? cid.ToString("N")
            : player.Name;

    private static DateOnly ToLocalDate(DateTime utcNow, TimeZoneInfo hostZone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), hostZone);
        return DateOnly.FromDateTime(local);
    }

    private static string MemoryKey(string charKey, DateOnly date)
        => $"{HnmoSeasonInstance.Current}:{charKey}|{date:yyyy-MM-dd}";

    private static string ScopeId(string charKey, DateOnly date)
        => $"{HnmoSeasonInstance.Current}:{charKey}|{date:yyyy-MM-dd}";

    private static TimeSpan LoadFromStore(string charKey, DateOnly todayLocal, string? stateFilePath)
    {
        try
        {
            var scopeId = ScopeId(charKey, todayLocal);
            var row = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath ?? DefaultStateKey)
                .LoadAll(DailyUsageFeatureKey)
                .FirstOrDefault(r => string.Equals(r.ScopeId, scopeId, StringComparison.Ordinal));
            if (row is null || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                return TimeSpan.Zero;
            }

            var payload = JsonSerializer.Deserialize<DailyUsagePayload>(row.PayloadJson, JsonOptions);
            return payload is { UsedTicks: > 0 } ? TimeSpan.FromTicks(payload.UsedTicks) : TimeSpan.Zero;
        }
        catch (Exception)
        {
            return TimeSpan.Zero;
        }
    }

    private static void SaveToStore(string charKey, DateOnly dateLocal, TimeSpan total, DateTime utcNow, string? stateFilePath)
    {
        try
        {
            var storeKey = stateFilePath ?? DefaultStateKey;
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(storeKey);
            var scopeId = ScopeId(charKey, dateLocal);
            var json = JsonSerializer.Serialize(new DailyUsagePayload(total.Ticks), JsonOptions);

            IReadOnlyList<(string Feature, string ScopeId)> staleScopeIds = [];
            var pruneKey = $"{HnmoSeasonInstance.Current}:{storeKey}";
            if (!LastPrunedDateByStore.TryGetValue(pruneKey, out var lastPruned) || lastPruned != dateLocal)
            {
                var yesterday = dateLocal.AddDays(-1);
                var seasonPrefix = $"{HnmoSeasonInstance.Current}:";
                staleScopeIds = backend.LoadAll(DailyUsageFeatureKey)
                    .Where(r => r.ScopeId.StartsWith(seasonPrefix, StringComparison.Ordinal) && IsOlderThan(r.ScopeId, yesterday))
                    .Select(r => (DailyUsageFeatureKey, r.ScopeId))
                    .ToList();
                LastPrunedDateByStore[pruneKey] = dateLocal;
            }

            backend.UpsertBatch(
                [new HnmoFeatureRow(DailyUsageFeatureKey, scopeId, json, utcNow)],
                staleScopeIds);
        }
        catch (Exception)
        {
            // Best-effort persistence; in-memory tracking remains active.
        }
    }

    private static bool IsOlderThan(string scopeId, DateOnly minDate)
    {
        var sep = scopeId.LastIndexOf('|');
        if (sep < 0 || sep + 1 >= scopeId.Length)
        {
            return false;
        }

        return DateOnly.TryParseExact(scopeId[(sep + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date < minDate;
    }

    private sealed record DailyUsagePayload(long UsedTicks);
}
