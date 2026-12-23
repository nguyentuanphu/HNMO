// <copyright file="IllusionTempleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The settings for opening the Illusion Temple.</summary>
public class IllusionTempleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>Gets the usual settings.</summary>
    public static IllusionTempleStartConfiguration Default
    {
        get
        {
            var result = new IllusionTempleStartConfiguration { TaskDuration = TimeSpan.FromMinutes(15), Timetable = Every(TimeSpan.FromHours(2)) };
            result.SetMessages("Illusion Temple");
            return result;
        }
    }
}
