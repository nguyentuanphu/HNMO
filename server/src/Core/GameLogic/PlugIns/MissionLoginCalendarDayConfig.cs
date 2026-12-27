// <copyright file="MissionLoginCalendarDayConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines a monthly login calendar milestone day coin override.</summary>
public class MissionLoginCalendarDayConfig
{
    /// <summary>Gets or sets the 1-based login day number.</summary>
    public int Day { get; set; }

    /// <summary>Gets or sets the coin reward on that day.</summary>
    public int Coins { get; set; }
}
