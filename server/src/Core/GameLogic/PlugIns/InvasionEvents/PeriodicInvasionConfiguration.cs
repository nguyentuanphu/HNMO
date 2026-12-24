// <copyright file="PeriodicInvasionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;

/// <summary>The settings of an invasion.</summary>
public class PeriodicInvasionConfiguration : PeriodicTaskConfiguration
{
    /// <summary>Gets or sets a value indicating whether all monsters come to the same map.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicInvasionConfiguration_ForceSingleMap_Name), ResourceType = typeof(PlugInResources))]
    public bool ForceSingleMap { get; set; }

    /// <summary>Gets or sets the monsters.</summary>
    [Display(Name = nameof(PlugInResources.PeriodicInvasionConfiguration_Mobs_Name), ResourceType = typeof(PlugInResources))]
    public IList<InvasionSpawnConfiguration> Mobs { get; set; } = [];
}
