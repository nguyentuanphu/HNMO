// <copyright file="AutoPlayDailyTimeTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Collections.Concurrent;
using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;

/// <summary>
/// Single shared Auto Play eligibility check and persistent daily usage tracker.
/// Splits sessions running across local midnight into per-day slices, flushes at most once a minute
/// per player during active play, always flushes on stop and logout, persists across restarts, and never limits bots.
/// </summary>
public static class AutoPlayDailyTimeTracker
{
    /// <summary>State store section key for persisted Auto Play daily usage.</summary>
    public const string SectionKey = "autoPlayDailyTime";

    /// <summary>Minimum interval between periodic active-session writes for one player.</summary>
    public static readonly TimeSpan PeriodicFlushInterval = TimeSpan.FromMinutes(1);

    private static readonly ConcurrentDictionary<string, DateTime> LastPeriodicFlushUtcByPlayer = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Single shared function answering whether Auto Play is currently allowed for <paramref name="player"/>.
    /// Never enforces the daily limit on bots.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="configuration">The MU Helper configuration.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="stateStore">Optional state store (defaults to <see cref="FileHnmoStateStore.Instance"/>).</param>
    /// <param name="fileName">Optional state file name.</param>
    /// <returns>Whether Auto Play is allowed and any bilingual refusal text.</returns>
    public static (bool Allowed, string ReasonEn, string ReasonVi) IsAutoPlayAllowed(
        Player player,
        MuHelperConfiguration? configuration,
        DateTime utcNow,
        IHnmoStateStore? stateStore = null,
        string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (BotFairnessRules.IsBot(player))
        {
            return (true, string.Empty, string.Empty);
        }

        if (configuration is not { Enabled: true } || configuration.PayInterval <= TimeSpan.Zero)
        {
            return (false, "Auto Play is currently disabled.", "Tự động đánh hiện đang tắt.");
        }

        if (player.Attributes is { } attributes)
        {
            var level = (int)attributes[Stats.Level];
            var min = configuration.GetMinimumLevel(attributes[Stats.IsVip] > 0);
            if (level < min)
            {
                return (false, $"Auto Play requires level {min}.", $"Tự động đánh yêu cầu cấp {min}.");
            }

            if (level > configuration.MaxLevel)
            {
                return (false, $"Auto Play is unavailable above level {configuration.MaxLevel}.", $"Tự động đánh không khả dụng trên cấp {configuration.MaxLevel}.");
            }
        }

        if (configuration.DailyLimitMinutes > 0)
        {
            var dayKey = EngagementTime.GetLocalDayKey(utcNow, configuration.TimeZoneId);
            var used = GetUsedSeconds(GetPlayerKey(player), dayKey, stateStore, fileName);
            var limitSeconds = configuration.DailyLimitMinutes * 60.0;
            if (used >= limitSeconds)
            {
                return (false, $"Daily Auto Play limit reached ({configuration.DailyLimitMinutes} min).", $"Đã hết thời gian Tự động đánh hôm nay ({configuration.DailyLimitMinutes} phút).");
            }
        }

        return (true, string.Empty, string.Empty);
    }

    /// <summary>
    /// Splits the UTC interval <c>[sessionStartUtc, sessionEndUtc]</c> into per-day slices in the host's time zone,
    /// so a session crossing midnight credits each day with its own portion.
    /// </summary>
    /// <param name="sessionStartUtc">UTC start timestamp.</param>
    /// <param name="sessionEndUtc">UTC end timestamp.</param>
    /// <param name="timeZoneId">Configured host time zone ID.</param>
    /// <returns>Ordered list of <c>(dayKey, seconds)</c> slices.</returns>
    public static IReadOnlyList<(string DayKey, double Seconds)> SplitByLocalDay(
        DateTime sessionStartUtc,
        DateTime sessionEndUtc,
        string? timeZoneId)
    {
        var start = sessionStartUtc.Kind == DateTimeKind.Utc
            ? sessionStartUtc
            : DateTime.SpecifyKind(sessionStartUtc, DateTimeKind.Utc);
        var end = sessionEndUtc.Kind == DateTimeKind.Utc
            ? sessionEndUtc
            : DateTime.SpecifyKind(sessionEndUtc, DateTimeKind.Utc);

        if (end <= start)
        {
            return [];
        }

        var timeZone = EngagementTime.ResolveTimeZone(timeZoneId);
        var slices = new List<(string DayKey, double Seconds)>();
        var cursor = start;

        while (cursor < end)
        {
            var localCursor = TimeZoneInfo.ConvertTimeFromUtc(cursor, timeZone);
            var localDate = DateOnly.FromDateTime(localCursor);
            var nextLocalMidnight = localDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var nextMidnightUtc = ConvertLocalMidnightToUtc(nextLocalMidnight, timeZone);

            var sliceEnd = nextMidnightUtc > cursor && nextMidnightUtc < end
                ? nextMidnightUtc
                : end;

            var seconds = (sliceEnd - cursor).TotalSeconds;
            if (seconds > 0)
            {
                slices.Add((localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), seconds));
            }

            if (sliceEnd <= cursor)
            {
                break;
            }

            cursor = sliceEnd;
        }

        return slices;
    }

    /// <summary>
    /// Records elapsed Auto Play session seconds when a player stops or logs out (never applies to bots).
    /// Splits any span crossing midnight across each local calendar day.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="sessionStartUtc">UTC start (or last-flushed) timestamp of the segment.</param>
    /// <param name="sessionEndUtc">UTC end timestamp of the segment.</param>
    /// <param name="timeZoneId">Configured host time zone ID.</param>
    /// <param name="stateStore">Optional state store (defaults to <see cref="FileHnmoStateStore.Instance"/>).</param>
    /// <param name="fileName">Optional state file name.</param>
    /// <returns>Total seconds added (0 for bots or non-positive durations).</returns>
    public static double RecordSessionEnd(
        Player player,
        DateTime sessionStartUtc,
        DateTime sessionEndUtc,
        string? timeZoneId,
        IHnmoStateStore? stateStore = null,
        string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (BotFairnessRules.IsBot(player))
        {
            return 0;
        }

        var slices = SplitByLocalDay(sessionStartUtc, sessionEndUtc, timeZoneId);
        if (slices.Count == 0)
        {
            return 0;
        }

        var playerKey = GetPlayerKey(player);
        var store = stateStore ?? FileHnmoStateStore.Instance;
        store.Update<AutoPlayDailyTimeState>(fileName, SectionKey, current =>
        {
            var next = current ?? new AutoPlayDailyTimeState();
            foreach (var (dayKey, seconds) in slices)
            {
                var key = $"{dayKey}:{playerKey}";
                next.UsedSecondsByDayAndPlayer.TryGetValue(key, out var existing);
                next.UsedSecondsByDayAndPlayer[key] = existing + seconds;
            }

            return next;
        });

        var endUtc = sessionEndUtc.Kind == DateTimeKind.Utc
            ? sessionEndUtc
            : DateTime.SpecifyKind(sessionEndUtc, DateTimeKind.Utc);
        LastPeriodicFlushUtcByPlayer[GetThrottleKey(player)] = endUtc;

        return slices.Sum(static s => s.Seconds);
    }

    /// <summary>
    /// Flushes elapsed Auto Play progress at most once per <see cref="PeriodicFlushInterval"/> per player.
    /// Returns <c>0</c> without writing if less than one minute has elapsed since the previous flush.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="lastFlushedUtc">UTC timestamp when the session started or was last flushed.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="timeZoneId">Configured host time zone ID.</param>
    /// <param name="stateStore">Optional state store (defaults to <see cref="FileHnmoStateStore.Instance"/>).</param>
    /// <param name="fileName">Optional state file name.</param>
    /// <returns>Total seconds flushed, or <c>0</c> if throttled or non-positive.</returns>
    public static double RecordPeriodicProgress(
        Player player,
        DateTime lastFlushedUtc,
        DateTime utcNow,
        string? timeZoneId,
        IHnmoStateStore? stateStore = null,
        string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (BotFairnessRules.IsBot(player))
        {
            return 0;
        }

        var nowUtc = utcNow.Kind == DateTimeKind.Utc
            ? utcNow
            : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var fromUtc = lastFlushedUtc.Kind == DateTimeKind.Utc
            ? lastFlushedUtc
            : DateTime.SpecifyKind(lastFlushedUtc, DateTimeKind.Utc);

        if (nowUtc - fromUtc < PeriodicFlushInterval)
        {
            return 0;
        }

        var throttleKey = GetThrottleKey(player);
        if (LastPeriodicFlushUtcByPlayer.TryGetValue(throttleKey, out var previous)
            && nowUtc >= previous
            && nowUtc - previous < PeriodicFlushInterval)
        {
            return 0;
        }

        return RecordSessionEnd(player, fromUtc, nowUtc, timeZoneId, stateStore, fileName);
    }

    /// <summary>Builds the process-wide throttle key scoped by season and character so same-name players never collide.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Season-and-character throttle key.</returns>
    public static string GetThrottleKey(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var season = SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm);
        var charKey = player.SelectedCharacter is { } character
            ? character.Id.ToString("N")
            : GetPlayerKey(player);
        return $"{season}:{charKey}";
    }

    /// <summary>Removes the in-memory periodic write throttle entry for <paramref name="player"/> (called on logout).</summary>
    /// <param name="player">The player logging out.</param>
    public static void ClearPeriodicThrottle(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        LastPeriodicFlushUtcByPlayer.TryRemove(GetThrottleKey(player), out _);
    }

    /// <summary>Checks whether a periodic throttle entry is currently tracked for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if tracked.</returns>
    public static bool HasPeriodicThrottleEntry(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return LastPeriodicFlushUtcByPlayer.ContainsKey(GetThrottleKey(player));
    }

    /// <summary>Clears the in-memory periodic write throttle entry for <paramref name="playerKey"/> (useful in tests).</summary>
    /// <param name="playerKey">The throttle key.</param>
    public static void ResetPeriodicThrottle(string playerKey)
        => LastPeriodicFlushUtcByPlayer.TryRemove(playerKey, out _);

    /// <summary>Gets persisted Auto Play seconds used by <paramref name="playerKey"/> on <paramref name="dayKey"/>.</summary>
    /// <param name="playerKey">Account or character key.</param>
    /// <param name="dayKey">Host-local day key.</param>
    /// <param name="stateStore">Optional state store.</param>
    /// <param name="fileName">Optional state file name.</param>
    /// <returns>Accumulated seconds used.</returns>
    public static double GetUsedSeconds(string playerKey, string dayKey, IHnmoStateStore? stateStore = null, string? fileName = null)
    {
        var store = stateStore ?? FileHnmoStateStore.Instance;
        try
        {
            var state = store.Read<AutoPlayDailyTimeState>(fileName, SectionKey);
            return state is not null && state.UsedSecondsByDayAndPlayer.TryGetValue($"{dayKey}:{playerKey}", out var used)
                ? used
                : 0;
        }
#pragma warning disable CA1031 // Fail open with 0 only when state file does not exist yet.
        catch
#pragma warning restore CA1031
        {
            return 0;
        }
    }

    /// <summary>Builds the stable usage key for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Stable player key.</returns>
    public static string GetPlayerKey(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return !string.IsNullOrWhiteSpace(player.Account?.LoginName)
            ? player.Account.LoginName.Trim()
            : player.SelectedCharacter?.Id.ToString("N") ?? player.Name;
    }

    private static DateTime ConvertLocalMidnightToUtc(DateTime localMidnight, TimeZoneInfo timeZone)
    {
        if (timeZone.IsInvalidTime(localMidnight))
        {
            var adjusted = localMidnight;
            for (var i = 0; i < 6 && timeZone.IsInvalidTime(adjusted); i++)
            {
                adjusted = adjusted.AddHours(1);
            }

            return new DateTimeOffset(adjusted, timeZone.GetUtcOffset(adjusted)).UtcDateTime;
        }

        if (timeZone.IsAmbiguousTime(localMidnight))
        {
            // Earliest UTC instant corresponding to the repeated local midnight.
            var offset = timeZone.GetAmbiguousTimeOffsets(localMidnight).Max();
            return new DateTimeOffset(localMidnight, offset).UtcDateTime;
        }

        return new DateTimeOffset(localMidnight, timeZone.GetUtcOffset(localMidnight)).UtcDateTime;
    }
}
