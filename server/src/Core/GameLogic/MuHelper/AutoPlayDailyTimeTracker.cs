// <copyright file="AutoPlayDailyTimeTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;

/// <summary>
/// Single shared Auto Play eligibility check and persistent daily usage tracker.
/// Counts used time on stop and logout, persists across restarts, and never limits bots.
/// </summary>
public static class AutoPlayDailyTimeTracker
{
    /// <summary>State store section key for persisted Auto Play daily usage.</summary>
    public const string SectionKey = "autoPlayDailyTime";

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

    /// <summary>Records elapsed Auto Play session seconds when a player stops or logs out (never applies to bots).</summary>
    /// <param name="player">The player.</param>
    /// <param name="sessionStartUtc">UTC start timestamp of the session.</param>
    /// <param name="sessionEndUtc">UTC end timestamp of the session.</param>
    /// <param name="timeZoneId">Configured host time zone ID.</param>
    /// <param name="stateStore">Optional state store (defaults to <see cref="FileHnmoStateStore.Instance"/>).</param>
    /// <param name="fileName">Optional state file name.</param>
    /// <returns>Seconds added (0 for bots or non-positive durations).</returns>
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

        var elapsed = (sessionEndUtc - sessionStartUtc).TotalSeconds;
        if (elapsed <= 0)
        {
            return 0;
        }

        var dayKey = EngagementTime.GetLocalDayKey(sessionEndUtc, timeZoneId);
        var key = $"{dayKey}:{GetPlayerKey(player)}";
        var store = stateStore ?? FileHnmoStateStore.Instance;
        store.Update<AutoPlayDailyTimeState>(fileName, SectionKey, current =>
        {
            var next = current ?? new AutoPlayDailyTimeState();
            next.UsedSecondsByDayAndPlayer.TryGetValue(key, out var existing);
            next.UsedSecondsByDayAndPlayer[key] = existing + elapsed;
            return next;
        });

        return elapsed;
    }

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
}
