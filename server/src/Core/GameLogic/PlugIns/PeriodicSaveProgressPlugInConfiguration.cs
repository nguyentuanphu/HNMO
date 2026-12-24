// <copyright file="PeriodicSaveProgressPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The settings for the regular save.</summary>
public class PeriodicSaveProgressPlugInConfiguration
{
    /// <summary>Gets or sets the time between two saves of a player.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);
}
