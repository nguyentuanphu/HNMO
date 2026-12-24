// <copyright file="CastleSiegePeriod.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A part of the week in which the castle siege has one state. The times are in the time zone of the server.</summary>
/// <param name="State">The state.</param>
/// <param name="Start">When it begins.</param>
/// <param name="End">When the next one begins.</param>
public readonly record struct CastleSiegePeriod(CastleSiegeState State, DateTime Start, DateTime End)
{
    private const int DaysOfWeek = 7;

    /// <summary>Determines whether a timetable is possible: at least two states, none of them twice, and no two at the same time.</summary>
    /// <param name="schedule">The timetable.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsPossible(IEnumerable<CastleSiegeStateScheduleEntry> schedule)
    {
        var entries = schedule.ToList();
        return entries.Count > 1
            && entries.DistinctBy(x => x.State).Count() == entries.Count
            && entries.DistinctBy(x => (x.DayOfWeek, x.Hour, x.Minute)).Count() == entries.Count;
    }

    /// <summary>Finds the period of a time, as it's written in the timetable.</summary>
    /// <param name="schedule">The timetable. It must be possible.</param>
    /// <param name="time">The time, in the time zone of the server.</param>
    /// <returns>The period.</returns>
    public static CastleSiegePeriod Find(IEnumerable<CastleSiegeStateScheduleEntry> schedule, DateTime time)
    {
        var entries = schedule.Select(x => (x.State, Next: GetNextStart(x, time))).OrderBy(x => x.Next).ToList();
        return new(entries[^1].State, entries[^1].Next.AddDays(-DaysOfWeek), entries[0].Next);
    }

    /// <summary>Finds the period of a time. The guilds can register as soon as the week is over, and until the planned end of that time.</summary>
    /// <param name="schedule">The timetable. It must be possible.</param>
    /// <param name="time">The time, in the time zone of the server.</param>
    /// <returns>The period.</returns>
    public static CastleSiegePeriod FindUsual(IReadOnlyCollection<CastleSiegeStateScheduleEntry> schedule, DateTime time)
    {
        var result = Find(schedule, time);
        if (!IsBetweenWeeks(result.State))
        {
            return result;
        }

        var (first, last) = (result, result);
        for (var i = 1; i < schedule.Count && Find(schedule, first.Start.AddTicks(-1)) is var previous && IsBetweenWeeks(previous.State); i++)
        {
            first = previous;
        }

        for (var i = 1; i < schedule.Count && Find(schedule, last.End) is var next && IsBetweenWeeks(next.State); i++)
        {
            last = next;
        }

        return new(CastleSiegeState.RegisterGuild, first.Start, last.End);
    }

    /// <summary>Finds when a state begins the next time.</summary>
    /// <param name="schedule">The timetable.</param>
    /// <param name="state">The state.</param>
    /// <param name="time">The time, in the time zone of the server.</param>
    /// <returns>The time after the given one; <c>null</c> if the timetable doesn't have the state.</returns>
    public static DateTime? FindNextStart(IEnumerable<CastleSiegeStateScheduleEntry> schedule, CastleSiegeState state, DateTime time)
        => schedule.Where(x => x.State == state).Select(x => (DateTime?)GetNextStart(x, time)).Min();

    /// <summary>Creates the period of a state which doesn't begin at its planned time, but lasts as long as planned.</summary>
    /// <param name="schedule">The timetable. It must be possible.</param>
    /// <param name="state">The state.</param>
    /// <param name="start">The start.</param>
    /// <returns>The period. Unconfirmed: a state which isn't in the timetable lasts until the next planned change.</returns>
    public static CastleSiegePeriod Shift(IReadOnlyCollection<CastleSiegeStateScheduleEntry> schedule, CastleSiegeState state, DateTime start)
        => state == CastleSiegeState.EndCycle ? new(state, start, start)
            : FindNextStart(schedule, state, start) is { } planned ? new(state, start, start + (Find(schedule, planned).End - planned))
            : new(state, start, Find(schedule, start).End);

    /// <summary>Converts a time of the server. One which doesn't exist because the clock goes forward is an hour later.</summary>
    /// <param name="time">The time.</param>
    /// <param name="timeZone">The time zone of the server.</param>
    /// <returns>The time in UTC.</returns>
    public static DateTime ToUtc(DateTime time, TimeZoneInfo timeZone)
    {
        var local = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(timeZone.IsInvalidTime(local) ? local.AddHours(1) : local, timeZone);
    }

    /// <summary>Finds what follows.</summary>
    /// <param name="schedule">The timetable. It must be possible.</param>
    /// <param name="isShifted">Whether this period doesn't belong to the timetable.</param>
    /// <returns>The next period.</returns>
    public CastleSiegePeriod GetNext(IReadOnlyCollection<CastleSiegeStateScheduleEntry> schedule, bool isShifted)
    {
        if (this.State == CastleSiegeState.EndCycle)
        {
            var time = Find(schedule, this.End) is var present && IsBetweenWeeks(present.State) ? this.End : FindNextStart(schedule, CastleSiegeState.RegisterGuild, this.End);
            return time is null ? present : new(CastleSiegeState.RegisterGuild, this.End, FindUsual(schedule, time.Value).End);
        }

        if (isShifted && FindNextStart(schedule, this.State, this.End) is { } planned)
        {
            return Shift(schedule, Find(schedule, Find(schedule, planned).End).State, this.End);
        }

        var next = Find(schedule, this.End);
        return next.State == CastleSiegeState.EndCycle ? next with { End = next.Start } : IsBetweenWeeks(next.State) ? FindUsual(schedule, this.End) : next;
    }

    private static bool IsBetweenWeeks(CastleSiegeState state) => state is CastleSiegeState.EndCycle or CastleSiegeState.Idle1 or CastleSiegeState.RegisterGuild;

    private static DateTime GetNextStart(CastleSiegeStateScheduleEntry entry, DateTime time)
    {
        var days = ((int)entry.DayOfWeek - (int)time.DayOfWeek + DaysOfWeek) % DaysOfWeek;
        var result = time.Date.AddDays(days).AddHours(entry.Hour).AddMinutes(entry.Minute);
        return result > time ? result : result.AddDays(DaysOfWeek);
    }
}
