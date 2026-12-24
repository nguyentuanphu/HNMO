// <copyright file="GoblinPointsForPlayTimeConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the points for playing.</summary>
public class GoblinPointsForPlayTimeConfiguration
{
    /// <summary>Gets or sets the time after which there are points.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Gets or sets the points.</summary>
    public int Points { get; set; } = 10;

    /// <summary>Gets or sets the lowest level of a character which gets points.</summary>
    public int MinimumLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether characters get points which go on without their players.</summary>
    /// <remarks>Missing: these characters. So nobody gets points this way yet.</remarks>
    public bool IncludeOfflineLeveling { get; set; }
}
