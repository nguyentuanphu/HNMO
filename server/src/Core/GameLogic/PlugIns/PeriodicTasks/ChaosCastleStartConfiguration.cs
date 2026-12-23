// <copyright file="ChaosCastleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The settings for opening the Chaos Castle.</summary>
public class ChaosCastleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>Gets the usual settings.</summary>
    public static ChaosCastleStartConfiguration Default
    {
        get
        {
            var result = new ChaosCastleStartConfiguration { TaskDuration = TimeSpan.FromMinutes(15), Timetable = Every(TimeSpan.FromHours(4), new(2, 0)) };
            result.SetMessages("Chaos Castle");
            return result;
        }
    }
}
