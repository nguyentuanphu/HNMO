// <copyright file="DevilSquareStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The settings for opening the Devil Square.</summary>
public class DevilSquareStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>Gets the usual settings.</summary>
    public static DevilSquareStartConfiguration Default
    {
        get
        {
            var result = new DevilSquareStartConfiguration { TaskDuration = TimeSpan.FromMinutes(25), Timetable = Every(TimeSpan.FromHours(4)) };
            result.SetMessages("Devil Square");
            return result;
        }
    }
}
