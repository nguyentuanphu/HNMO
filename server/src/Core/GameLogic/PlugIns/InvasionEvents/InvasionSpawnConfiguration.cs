// <copyright file="InvasionSpawnConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>A kind of monster of an invasion.</summary>
public class InvasionSpawnConfiguration
{
    /// <summary>Gets or sets the number of the monster.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_MonsterId_Caption), ResourceType = typeof(PlugInResources))]
    public ushort MonsterId { get; set; }

    /// <summary>Gets or sets how many appear on each map.</summary>
    [Range(1, 254)]
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_Count_Caption), ResourceType = typeof(PlugInResources))]
    public ushort Count { get; set; } = 1;

    /// <summary>Gets or sets the numbers of the maps on which they can appear.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_MapIds_Caption), ResourceType = typeof(PlugInResources))]
    public IList<ushort> MapIds { get; set; } = [];

    /// <summary>Gets or sets on which of these maps they appear.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_MapStrategy_Caption), ResourceType = typeof(PlugInResources))]
    public SpawnMapStrategy MapStrategy { get; set; }

    /// <summary>Gets or sets a value indicating whether they appear on all of these maps. It's the same as <see cref="MapStrategy"/>, for older settings.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_IsSpawnOnAllMaps_Caption), ResourceType = typeof(PlugInResources))]
    public bool IsSpawnOnAllMaps
    {
        get => this.MapStrategy == SpawnMapStrategy.AllMaps;
        set => this.MapStrategy = value ? SpawnMapStrategy.AllMaps : SpawnMapStrategy.RandomMap;
    }

    /// <summary>Gets or sets the x-coordinate. Without both coordinates each one gets another place.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_X_Caption), ResourceType = typeof(PlugInResources))]
    public byte? X { get; set; }

    /// <summary>Gets or sets the y-coordinate.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_Y_Caption), ResourceType = typeof(PlugInResources))]
    public byte? Y { get; set; }

    /// <summary>Gets or sets a value indicating whether everybody hears who has killed one.</summary>
    [Display(Name = nameof(PlugInResources.InvasionSpawnConfiguration_AnnounceDeath_Caption), ResourceType = typeof(PlugInResources))]
    public bool AnnounceDeath { get; set; }
}
