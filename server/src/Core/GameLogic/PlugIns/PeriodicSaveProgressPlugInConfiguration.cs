// <copyright file="PeriodicSaveProgressPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings for the regular save.</summary>
public class PeriodicSaveProgressPlugInConfiguration
{
    /// <summary>Gets or sets the time between two saves of a player.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicSaveProgressPlugInConfiguration_Interval_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);
}
