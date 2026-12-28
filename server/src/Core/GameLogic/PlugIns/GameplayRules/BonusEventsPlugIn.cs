// <copyright file="BonusEventsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Applies scheduled additive EXP, item drop, and Zen drop bonuses per map or globally.</summary>
[Guid("7F3B4D92-1E5C-4B8A-9C64-4E2A9D1F7B50")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BonusEventsPlugIn_Name), Description = nameof(PlugInResources.BonusEventsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BonusEventsPlugIn : IFeaturePlugIn, IPeriodicTaskPlugIn, IExperienceCalculationPlugIn, ISupportCustomConfiguration<BonusEventsConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<GameContext, ContextAnnouncementState> _states = [];
    private int _forced;

    /// <inheritdoc />
    public BonusEventsConfiguration? Configuration { get; set; }

    /// <summary>Converts a summed percentage bonus (-90..2000) into a multiplier.</summary>
    /// <param name="percentSum">The additive percentage sum.</param>
    /// <returns>The multiplier factor.</returns>
    public static double PercentToMultiplier(int percentSum)
        => Math.Max(0.1, 1.0 + (Math.Clamp(percentSum, -90, 2000) / 100.0));

    /// <summary>Computes active item and Zen drop multipliers for <paramref name="map"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="map">The target map.</param>
    /// <returns>The active item and Zen drop multipliers.</returns>
    public static (double ItemDropMultiplier, double ZenDropMultiplier) GetDropMultipliers(IGameContext context, GameMap? map)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<BonusEventsPlugIn>();
        if (plugIn is null)
        {
            return (1.0, 1.0);
        }

        var active = plugIn.GetActiveEntries(context.Clock.UtcNow, map?.Definition.Number);
        if (active.Count == 0)
        {
            return (1.0, 1.0);
        }

        var itemSum = active.Sum(e => Math.Clamp(e.ItemDropBonusPercent, -90, 2000));
        var zenSum = active.Sum(e => Math.Clamp(e.ZenDropBonusPercent, -90, 2000));
        return (PercentToMultiplier(itemSum), PercentToMultiplier(zenSum));
    }

    /// <summary>Resolves a configured time zone ID with Sydney fallback.</summary>
    /// <param name="timeZoneId">The configured time zone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        foreach (var fallback in new[] { "Australia/Sydney", "AUS Eastern Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(fallback);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BonusEventsConfiguration();

    /// <inheritdoc />
    public void ForceStart() => System.Threading.Interlocked.Increment(ref this._forced);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var state = this._states.GetValue(gameContext, _ => new());
        var now = gameContext.Clock.UtcNow;
        if (System.Threading.Interlocked.Exchange(ref this._forced, 0) == 0
            && state.LastCheckUtc != DateTime.MinValue
            && now - state.LastCheckUtc < TimeSpan.FromSeconds(15))
        {
            return;
        }

        state.LastCheckUtc = now;
        var cfg = this.Configuration;
        var currentActive = this.GetActiveEntries(now, null)
            .ToDictionary(e => e.Id, e => e, StringComparer.Ordinal);

        if (cfg is { AnnounceInChat: true })
        {
            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            foreach (var started in currentActive.Values.Where(e => !state.ActiveIds.ContainsKey(e.Id)))
            {
                var en = $"[Bonus Event] {started.NameEn} has started (+{started.ExpBonusPercent}% EXP, +{started.ItemDropBonusPercent}% Drop, +{started.ZenDropBonusPercent}% Zen).";
                var vi = $"[Sự Kiện Vàng] {started.NameVi} đã bắt đầu (+{started.ExpBonusPercent}% EXP, +{started.ItemDropBonusPercent}% Rơi đồ, +{started.ZenDropBonusPercent}% Zen).";
                foreach (var p in players)
                {
                    p.ShowMessage(() => p.GetText(en, vi), MessageType.GoldenCenter);
                }
            }

            foreach (var (endedId, ended) in state.ActiveIds)
            {
                if (!currentActive.ContainsKey(endedId))
                {
                    var en = $"[Bonus Event] {ended.NameEn} has ended.";
                    var vi = $"[Sự Kiện Vàng] {ended.NameVi} đã kết thúc.";
                    foreach (var p in players)
                    {
                        p.ShowMessage(() => p.GetText(en, vi), MessageType.GoldenCenter);
                    }
                }
            }
        }

        state.ActiveIds.Clear();
        foreach (var kvp in currentActive)
        {
            state.ActiveIds[kvp.Key] = kvp.Value;
        }
    }

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
    {
        var mapNumber = args.KilledObject.CurrentMap?.Definition.Number;
        var active = this.GetActiveEntries(args.Player.GameContext.Clock.UtcNow, mapNumber);
        if (active.Count > 0)
        {
            var expSum = active.Sum(e => Math.Clamp(e.ExpBonusPercent, -90, 2000));
            args.Experience *= PercentToMultiplier(expSum);
        }

        return default;
    }

    /// <summary>Gets all currently active bonus event entries at <paramref name="utcNow"/>.</summary>
    /// <param name="utcNow">The current UTC time.</param>
    /// <param name="mapNumber">Optional map number filter (<c>null</c> returns all active entries).</param>
    /// <returns>The matching active entries.</returns>
    public IReadOnlyList<BonusEventEntry> GetActiveEntries(DateTime utcNow, short? mapNumber)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true } || cfg.Events.Count == 0)
        {
            return [];
        }

        var tz = ResolveTimeZone(cfg.TimeZone);
        var utc = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var result = new List<BonusEventEntry>();

        foreach (var entry in cfg.Events)
        {
            if (!entry.Enabled)
            {
                continue;
            }

            if (mapNumber.HasValue && entry.MapNumber.HasValue && entry.MapNumber.Value != mapNumber.Value)
            {
                continue;
            }

            if (IsEntryActiveAt(entry, localNow))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    private static bool IsEntryActiveAt(BonusEventEntry entry, DateTime localNow)
    {
        if (!TryParseTime(entry.StartTimeSydney, out var startTime))
        {
            return false;
        }

        var duration = TimeSpan.FromMinutes(Math.Clamp(entry.DurationMinutes, 1, 1440));
        foreach (var dayOffset in new[] { 0, -1 })
        {
            var startDate = localNow.Date.AddDays(dayOffset);
            if (entry.DaysOfWeek.Count > 0 && !entry.DaysOfWeek.Contains(startDate.DayOfWeek))
            {
                continue;
            }

            var windowStart = startDate + startTime;
            var windowEnd = windowStart + duration;
            if (localNow >= windowStart && localNow < windowEnd)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseTime(string? value, out TimeSpan time)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && TimeSpan.TryParseExact(value.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out time)
            && time >= TimeSpan.Zero
            && time < TimeSpan.FromDays(1))
        {
            return true;
        }

        time = default;
        return false;
    }

    private sealed class ContextAnnouncementState
    {
        public DateTime LastCheckUtc { get; set; } = DateTime.MinValue;

        public Dictionary<string, BonusEventEntry> ActiveIds { get; } = new(StringComparer.Ordinal);
    }
}
