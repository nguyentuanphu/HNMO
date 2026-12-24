// <copyright file="PeriodicTaskConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings of a task with a timetable.</summary>
public class PeriodicTaskConfiguration
{
    /// <summary>The time after an entry of the timetable during which the task still begins.</summary>
    public static readonly TimeSpan StartWindow = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the time between the first message and the beginning.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_PreStartMessageDelay_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan PreStartMessageDelay { get; set; }

    /// <summary>Gets or sets how long the task runs.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_TaskDuration_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan TaskDuration { get; set; }

    /// <summary>Gets or sets the message before the beginning.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_StartMessage_Name), Description = nameof(PlugInResources.PeriodicTaskConfiguration_StartMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString StartMessage { get; set; }

    /// <summary>Gets or sets the message at the end.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_EndMessage_Name), Description = nameof(PlugInResources.PeriodicTaskConfiguration_EndMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString EndMessage { get; set; }

    /// <summary>Gets or sets the times of each day at which the task begins, in the time zone of the server.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_Timetable_Name), ResourceType = typeof(PlugInResources))]
    public IList<TimeOnly> Timetable { get; set; } = [];

    /// <summary>Gets or sets the servers on which the task runs. Without any it runs on all.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicTaskConfiguration_AllowedServerIds_Name), Description = nameof(PlugInResources.PeriodicTaskConfiguration_AllowedServerIds_Description), ResourceType = typeof(PlugInResources))]
    public IList<byte> AllowedServerIds { get; set; } = [];

    /// <summary>Makes a timetable with the same time between all entries.</summary>
    /// <param name="interval">The time between two entries.</param>
    /// <param name="first">The first entry; by default midnight.</param>
    /// <returns>The entries of one day.</returns>
    public static IList<TimeOnly> Every(TimeSpan interval, TimeOnly first = default)
    {
        var result = new List<TimeOnly>();
        for (var time = first.ToTimeSpan(); time < TimeSpan.FromDays(1); time += interval)
        {
            result.Add(TimeOnly.FromTimeSpan(time));
        }

        return result;
    }

    /// <summary>Checks whether the task begins now.</summary>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetable.</param>
    /// <returns><c>true</c> if an entry was at most a few seconds ago.</returns>
    public bool IsItTimeToStart(DateTime utcNow, TimeZoneInfo serverTimeZone)
    {
        // The difference of two times of a day goes over midnight.
        var now = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, serverTimeZone));
        return this.Timetable.Any(x => now - x <= StartWindow);
    }

    /// <summary>Gets when the task begins next.</summary>
    /// <param name="utcNow">The present time.</param>
    /// <param name="serverTimeZone">The time zone of the timetable.</param>
    /// <returns>The time; <c>null</c> without a timetable.</returns>
    /// <remarks>
    /// An entry which doesn't exist on a day because the clock goes forward is left out. Unconfirmed: when the clock goes back, an
    /// entry comes twice, because the task also begins twice.
    /// </remarks>
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone)
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(utcNow, serverTimeZone).Date;

        // With a single entry in the missing hour, it's only the day after tomorrow.
        return Enumerable.Range(0, 3)
            .SelectMany(day => this.Timetable.Select(x => today.AddDays(day) + x.ToTimeSpan()))
            .Where(x => !serverTimeZone.IsInvalidTime(x))
            .SelectMany(x => serverTimeZone.IsAmbiguousTime(x) ? serverTimeZone.GetAmbiguousTimeOffsets(x).Select(offset => x - offset) : [x - serverTimeZone.GetUtcOffset(x)])
            .Where(x => x >= utcNow)
            .Order()
            .Select(x => (DateTime?)DateTime.SpecifyKind(x, DateTimeKind.Utc))
            .FirstOrDefault();
    }
}
