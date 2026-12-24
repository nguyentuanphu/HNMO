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

    /// <summary>Finds the period of a time.</summary>
    /// <param name="schedule">The timetable.</param>
    /// <param name="time">The time, in the time zone of the server.</param>
    /// <returns>The period; <c>null</c> without a timetable.</returns>
    /// <remarks>Unconfirmed: if two entries have the same time, the one with the higher state counts.</remarks>
    public static CastleSiegePeriod? Find(IEnumerable<CastleSiegeStateScheduleEntry> schedule, DateTime time)
    {
        var entries = schedule.ToList();
        if (entries.Count == 0)
        {
            return null;
        }

        var (state, start) = entries.Select(x => (x.State, Start: GetNextStart(x, time).AddDays(-DaysOfWeek))).OrderBy(x => x.Start).ThenBy(x => x.State).Last();
        return new(state, start, entries.Min(x => GetNextStart(x, time)));
    }

    /// <summary>Finds when a state begins the next time.</summary>
    /// <param name="schedule">The timetable.</param>
    /// <param name="state">The state.</param>
    /// <param name="time">The time, in the time zone of the server.</param>
    /// <returns>The time after the given one; <c>null</c> if the timetable doesn't have the state.</returns>
    public static DateTime? FindNextStart(IEnumerable<CastleSiegeStateScheduleEntry> schedule, CastleSiegeState state, DateTime time)
        => schedule.Where(x => x.State == state).Select(x => (DateTime?)GetNextStart(x, time)).Min();

    private static DateTime GetNextStart(CastleSiegeStateScheduleEntry entry, DateTime time)
    {
        var days = ((int)entry.DayOfWeek - (int)time.DayOfWeek + DaysOfWeek) % DaysOfWeek;
        var result = time.Date.AddDays(days).AddHours(entry.Hour).AddMinutes(entry.Minute);
        return result > time ? result : result.AddDays(DaysOfWeek);
    }
}
