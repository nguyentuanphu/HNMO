// <copyright file="UpcomingEvents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Globalization;
using HNMO.Core.PlugIns;

/// <summary>Finds the events which begin soon.</summary>
public static class UpcomingEvents
{
    /// <summary>Gets the events which begin within some time.</summary>
    /// <param name="plugInManager">The plug-ins. Only those count which are switched on.</param>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetables.</param>
    /// <param name="timeSpan">The time.</param>
    /// <param name="culture">The language of the names.</param>
    /// <returns>The names and the times, the next one first.</returns>
    public static IReadOnlyList<(string Name, DateTime StartsAtUtc)> Get(PlugInManager plugInManager, DateTime utcNow, TimeZoneInfo serverTimeZone, TimeSpan timeSpan, CultureInfo culture)
        => [.. plugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>()
            .OfType<IScheduledPlugIn>()
            .Select(x => (PlugIn: x, Start: x.GetNextStartUtc(utcNow, serverTimeZone)))
            .Where(x => x.Start - utcNow <= timeSpan)
            .Select(x => (PlugInNames.Get(x.PlugIn.GetType(), culture), x.Start!.Value))
            .OrderBy(x => x.Value)];
}
