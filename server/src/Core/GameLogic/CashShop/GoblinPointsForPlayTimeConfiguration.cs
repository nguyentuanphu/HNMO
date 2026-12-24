// <copyright file="GoblinPointsForPlayTimeConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the goblin points for the time in the game.</summary>
/// <remarks>Unconfirmed: the specifications have two different lists of names. These are the ones of the texts in the contract, and the limit of the other list.</remarks>
public class GoblinPointsForPlayTimeConfiguration
{
    /// <summary>Gets or sets after how much time there are points.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Gets or sets the points for each interval.</summary>
    public int Points { get; set; } = 1;

    /// <summary>Gets or sets the lowest level which gets points.</summary>
    public int MinimumLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether characters which play without their player get points, too.</summary>
    /// <remarks>Missing: these characters. So nobody gets points this way yet.</remarks>
    public bool IncludeOfflineLeveling { get; set; }

    /// <summary>Gets or sets the highest number of points for each day, which begins at midnight UTC; 0 for no limit.</summary>
    public int MaximumPointsPerDay { get; set; }
}
