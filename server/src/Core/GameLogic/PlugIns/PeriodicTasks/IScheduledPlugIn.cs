// <copyright file="IScheduledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>Something which begins by a timetable.</summary>
public interface IScheduledPlugIn
{
    /// <summary>Gets when it begins next.</summary>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetable.</param>
    /// <returns>The time; <c>null</c> if it doesn't begin any more.</returns>
    DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone);
}
