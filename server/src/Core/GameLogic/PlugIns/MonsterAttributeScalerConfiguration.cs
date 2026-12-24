// <copyright file="MonsterAttributeScalerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>How much stronger the monsters are.</summary>
public class MonsterAttributeScalerConfiguration
{
    /// <summary>Gets or sets the percentage for all values; 0 if each one has its own.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_ScaleAllPercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float ScaleAllPercentage { get; set; }

    /// <summary>Gets or sets the percentage which is added to the damage.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_DamagePercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float DamagePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the attack rate.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_AttackRatePercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float AttackRatePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the defense rate.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_DefenseRatePercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float DefenseRatePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the defense.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_DefensePercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float DefensePercentage { get; set; } = 25;

    /// <summary>Gets or sets the percentage which is added to the health.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAttributeScalerConfiguration_HealthPercentage_Caption), ResourceType = typeof(PlugInResources))]
    public float HealthPercentage { get; set; } = 25;

    /// <summary>Gets or sets the maps with their own percentage, which counts for all values there.</summary>
    public ICollection<MapPercentage> PerMap { get; set; } = [];

    /// <summary>The percentage of one map.</summary>
    public class MapPercentage
    {
        /// <summary>Gets or sets the number of the map.</summary>
        public short Map { get; set; }

        /// <summary>Gets or sets the percentage.</summary>
        public float Percentage { get; set; } = 25;
    }
}
