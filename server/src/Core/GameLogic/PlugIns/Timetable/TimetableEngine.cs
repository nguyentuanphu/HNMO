// <copyright file="TimetableEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using System.Globalization;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.InvasionEvents;

/// <summary>Collects scheduled events/invasions/bosses and builds <c>HnmoTimetableState</c> JSON snapshots.</summary>
public static class TimetableEngine
{
    private static readonly JsonSerializerOptions PlainAsciiJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Collects built-in timetable entries from active plug-ins in <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="config">The timetable configuration.</param>
    /// <returns>The collected entries.</returns>
    public static IReadOnlyList<TimetableCustomEntry> CollectFromContext(IGameContext context, TimetableConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(config);

        var entries = new List<TimetableCustomEntry>();
        var container = new FeaturePlugInContainer(context.PlugInManager);
        var isClassic = Seasons.SeasonRegistry.Get(context.Realm).IsClassic;

        if (config.ShowMiniGames)
        {
            foreach (var mg in context.Configuration.MiniGameDefinitions)
            {
                if (isClassic && (!mg.IsActive || !EventTimetableQuery.IsMiniGameAllowedInClassic097d(mg.Type)))
                {
                    continue;
                }

                entries.Add(new TimetableCustomEntry
                {
                    Id = $"minigame:{mg.Type}:{mg.GameLevel}",
                    Category = "event",
                    NameEn = mg.Name,
                    NameVi = mg.Name,
                    ScheduleTimes = "00:00",
                    DurationMinutes = Math.Clamp((int)mg.GameDuration.TotalMinutes, 1, 720),
                });
            }
        }

        if (config.ShowInvasions)
        {
            var idx = 0;
            foreach (var invasion in context.PlugInManager.GetActivePlugInsOf<IInvasionScheduleSpawns>())
            {
                if (isClassic && !EventTimetableQuery.IsAllowedInClassic097d(invasion))
                {
                    continue;
                }

                idx++;
                var sp = invasion.ScheduleSpawns;
                var times = sp.Timetable.Count > 0
                    ? string.Join(", ", sp.Timetable.Select(t => $"{t.Hour:D2}:{t.Minute:D2}"))
                    : "00:00";
                entries.Add(new TimetableCustomEntry
                {
                    Id = $"invasion:{idx}",
                    Category = "invasion",
                    NameEn = sp.StartMessage.ToString() is { Length: > 0 } msg ? msg : $"Invasion {idx}",
                    NameVi = sp.StartMessage.ToString() is { Length: > 0 } msgVi ? msgVi : $"Xâm lăng {idx}",
                    ScheduleTimes = times,
                    DurationMinutes = Math.Clamp((int)sp.TaskDuration.TotalMinutes, 1, 720),
                });
            }
        }

        if (!isClassic)
        {
            var bonus = container.GetPlugIn<BonusEventsPlugIn>();
            if (bonus?.Configuration is { Enabled: true } bonusCfg)
            {
                foreach (var ev in bonusCfg.Events.Where(e => e.Enabled))
                {
                    entries.Add(new TimetableCustomEntry
                    {
                        Id = $"bonus:{ev.Id}",
                        Category = "event",
                        NameEn = ev.NameEn,
                        NameVi = ev.NameVi,
                        MapsEn = ev.MapNumber.HasValue ? $"Map {ev.MapNumber.Value}" : "All maps",
                        MapsVi = ev.MapNumber.HasValue ? $"Bản đồ {ev.MapNumber.Value}" : "Mọi bản đồ",
                        ScheduleTimes = ev.StartTimeSydney,
                        DurationMinutes = Math.Clamp(ev.DurationMinutes, 1, 720),
                    });
                }
            }

            foreach (var arena in ArenaScheduleNoticesPlugIn.Schedules(context.Clock.UtcNow))
            {
                var isGw = arena.Kind.Equals("guildwar", StringComparison.OrdinalIgnoreCase);
                entries.Add(new TimetableCustomEntry
                {
                    Id = $"arena:{arena.Kind}:{arena.StartUtc:HHmm}",
                    Category = "event",
                    NameEn = isGw ? "Arena Guild War" : "Arena Royale",
                    NameVi = isGw ? "Đại Chiến Bang Hội Arena" : "Sinh Tử Arena",
                    MapsEn = "Arena",
                    MapsVi = "Arena",
                    ScheduleTimes = arena.StartUtc.ToString("HH:mm", CultureInfo.InvariantCulture),
                    DurationMinutes = Math.Clamp(arena.DurationMinutes, 1, 720),
                });
            }
        }

        return entries;
    }

    /// <summary>Builds and serializes the <c>HnmoTimetableState</c> plain-ASCII JSON payload.</summary>
    /// <param name="config">The timetable configuration.</param>
    /// <param name="collected">Collected built-in entries.</param>
    /// <param name="winners">Recent Find-the-GM winners.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <param name="off">Whether the timetable feature is disabled.</param>
    /// <param name="effectiveTimeZone">Optional time zone override.</param>
    /// <returns>The plain-ASCII camelCase JSON string.</returns>
    public static string BuildSnapshotJson(
        TimetableConfiguration config,
        IReadOnlyList<TimetableCustomEntry> collected,
        IReadOnlyList<TimetableStore.FindGmWinnerEntry> winners,
        DateTime utcNow,
        bool off = false,
        TimeZoneInfo? effectiveTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(collected);
        ArgumentNullException.ThrowIfNull(winners);

        var tz = effectiveTimeZone ?? BonusEventsPlugIn.ResolveTimeZone(config.TimeZoneId);
        var utc = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var nowMs = new DateTimeOffset(utc).ToUnixTimeMilliseconds();
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);

        var merged = new Dictionary<string, TimetableCustomEntry>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var item in collected)
        {
            if (!string.IsNullOrWhiteSpace(item.Id) && merged.TryAdd(item.Id, item))
            {
                order.Add(item.Id);
            }
        }

        foreach (var custom in config.CustomEntries)
        {
            if (string.IsNullOrWhiteSpace(custom.Id))
            {
                continue;
            }

            if (merged.ContainsKey(custom.Id))
            {
                merged[custom.Id] = custom;
            }
            else
            {
                merged[custom.Id] = custom;
                order.Add(custom.Id);
            }
        }

        var entryDtos = new List<object>();
        foreach (var id in order)
        {
            var e = merged[id];
            if (!e.Enabled)
            {
                continue;
            }

            var (active, nextStartMs, endsAtMs) = EvaluateSchedule(e.ScheduleTimes, e.DurationMinutes, localNow, tz);
            entryDtos.Add(new
            {
                id = e.Id,
                category = e.Category,
                nameEn = e.NameEn,
                nameVi = e.NameVi,
                mapsEn = e.MapsEn,
                mapsVi = e.MapsVi,
                dropsEn = e.DropsEn,
                dropsVi = e.DropsVi,
                schedule = e.ScheduleTimes,
                durationMin = Math.Clamp(e.DurationMinutes, 1, 720),
                active,
                nextStart = nextStartMs,
                endsAt = endsAtMs,
            });
        }

        var winnerDtos = winners.Select(w => new
        {
            name = w.CharacterName,
            map = w.MapName,
            coins = w.Coins,
            coinType = w.CoinType.ToString(),
            zen = w.Zen,
            at = new DateTimeOffset(DateTime.SpecifyKind(w.WonAtUtc.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
        });

        var payload = new
        {
            v = 1,
            off,
            now = nowMs,
            timeZone = tz.Id,
            entries = entryDtos,
            findGmWinners = winnerDtos,
        };

        return JsonSerializer.Serialize(payload, PlainAsciiJsonOptions);
    }

    private static (bool Active, long? NextStartMs, long? EndsAtMs) EvaluateSchedule(
        string? scheduleTimes,
        int durationMinutes,
        DateTime localNow,
        TimeZoneInfo tz)
    {
        var times = ParseTimes(scheduleTimes);
        if (times.Count == 0)
        {
            return (false, null, null);
        }

        var duration = TimeSpan.FromMinutes(Math.Clamp(durationMinutes, 1, 720));
        DateTime? nextStartLocal = null;

        foreach (var dayOffset in new[] { -1, 0, 1 })
        {
            var baseDate = localNow.Date.AddDays(dayOffset);
            foreach (var tod in times)
            {
                var start = baseDate + tod;
                var end = start + duration;
                if (localNow >= start && localNow < end)
                {
                    var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(end, DateTimeKind.Unspecified), tz);
                    var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(start, DateTimeKind.Unspecified), tz);
                    return (
                        true,
                        new DateTimeOffset(startUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                        new DateTimeOffset(endUtc, TimeSpan.Zero).ToUnixTimeMilliseconds());
                }

                if (start > localNow && (nextStartLocal is null || start < nextStartLocal.Value))
                {
                    nextStartLocal = start;
                }
            }
        }

        if (nextStartLocal is { } next)
        {
            var nextUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), tz);
            return (false, new DateTimeOffset(nextUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(), null);
        }

        return (false, null, null);
    }

    private static List<TimeSpan> ParseTimes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var result = new List<TimeSpan>();
        foreach (var token in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TimeSpan.TryParseExact(token, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var tod)
                && tod >= TimeSpan.Zero
                && tod < TimeSpan.FromDays(1))
            {
                result.Add(tod);
            }
        }

        return result;
    }
}
