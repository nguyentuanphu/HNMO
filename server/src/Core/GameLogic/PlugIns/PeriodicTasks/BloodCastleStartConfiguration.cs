// <copyright file="BloodCastleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The settings for opening the Blood Castle.</summary>
public class BloodCastleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>Gets the usual settings.</summary>
    public static BloodCastleStartConfiguration Default
    {
        get
        {
            var result = new BloodCastleStartConfiguration { TaskDuration = TimeSpan.FromMinutes(20), Timetable = Every(TimeSpan.FromHours(4), new(1, 0)) };
            result.SetMessages("Blood Castle");
            return result;
        }
    }
}
