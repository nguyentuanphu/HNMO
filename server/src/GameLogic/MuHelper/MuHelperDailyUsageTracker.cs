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
/// Tracks and persists per-character daily Auto Play / MU Helper usage in <c>hnmo.player_feature_state</c>,
/// pruning rows older than yesterday.
/// </summary>
internal static class MuHelperDailyUsageTracker
{
    /// <summary>Feature key for persisted per-character daily Auto Play usage.</summary>
    public const string DailyUsageFeatureKey = "autoplay.dailyUsage";

    internal static string DefaultStateKey => System.IO.Path.Combine(AppContext.BaseDirectory, "save", HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);

    private static readonly ConcurrentDictionary<string, TimeSpan> DailyUsage = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Clears in-memory tracked daily Auto Play usage (for tests).</summary>
    internal static void ResetForTests() => DailyUsage.Clear();

    /// <summary>Gets the character's recorded Auto Play usage for today in <paramref name="hostZone"/>.</summary>
    public static TimeSpan GetDailyUsage(Player player, TimeZoneInfo hostZone, DateTime? utcNowOverride = null, string? stateFilePath = null)
    {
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
    /// Adds elapsed time since <paramref name="lastUsageUtc"/>, persists to the character's state row,
    /// prunes rows older than yesterday, and returns whether <paramref name="dailyHoursLimit"/> is reached.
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
        var total = AddUsage(player, hostZone, ref lastUsageUtc, utcNow, resetLastUsage, stateFilePath);
        return dailyHoursLimit > 0 && total >= TimeSpan.FromHours(dailyHoursLimit);
    }

    /// <summary>Flushes remaining elapsed usage since <paramref name="lastUsageUtc"/> and resets <paramref name="lastUsageUtc"/>.</summary>
    public static void FlushUsage(
        Player player,
        TimeZoneInfo hostZone,
        ref DateTime lastUsageUtc,
        DateTime utcNow,
        string? stateFilePath = null)
    {
        if (lastUsageUtc == default)
        {
            return;
        }

        _ = AddUsage(player, hostZone, ref lastUsageUtc, utcNow, resetLastUsage: true, stateFilePath);
    }

    private static TimeSpan AddUsage(
        Player player,
        TimeZoneInfo hostZone,
        ref DateTime lastUsageUtc,
        DateTime utcNow,
        bool resetLastUsage,
        string? stateFilePath)
    {
        var delta = lastUsageUtc == default ? TimeSpan.Zero : utcNow - lastUsageUtc;
        lastUsageUtc = resetLastUsage ? default : utcNow;
        if (delta < TimeSpan.Zero)
        {
            delta = TimeSpan.Zero;
        }

        var todayLocal = ToLocalDate(utcNow, hostZone);
        var charKey = GetCharacterKey(player);
        var memKey = MemoryKey(charKey, todayLocal);

        var total = DailyUsage.AddOrUpdate(
            memKey,
            _ => LoadFromStore(charKey, todayLocal, stateFilePath) + delta,
            (_, existing) => existing + delta);

        if (delta > TimeSpan.Zero && player.SelectedCharacter is { Id: var cid } && cid != Guid.Empty)
        {
            SaveToStore(charKey, todayLocal, total, utcNow, stateFilePath);
        }

        return total;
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

    private static void SaveToStore(string charKey, DateOnly todayLocal, TimeSpan total, DateTime utcNow, string? stateFilePath)
    {
        try
        {
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFilePath ?? DefaultStateKey);
            var scopeId = ScopeId(charKey, todayLocal);
            var json = JsonSerializer.Serialize(new DailyUsagePayload(total.Ticks), JsonOptions);

            var yesterday = todayLocal.AddDays(-1);
            var seasonPrefix = $"{HnmoSeasonInstance.Current}:";
            var staleScopeIds = backend.LoadAll(DailyUsageFeatureKey)
                .Where(r => r.ScopeId.StartsWith(seasonPrefix, StringComparison.Ordinal) && IsOlderThan(r.ScopeId, yesterday))
                .Select(r => (DailyUsageFeatureKey, r.ScopeId))
                .ToList();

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
