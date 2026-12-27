// <copyright file="ChaosRatesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Per-recipe Chaos Machine success rate override.</summary>
public sealed class ChaosRecipeOverride
{
    /// <summary>Gets or sets the Chaos Machine recipe number.</summary>
    public byte RecipeNumber { get; set; }

    /// <summary>Gets or sets an optional base success rate override percent (0..100).</summary>
    public int? SuccessRateOverridePercent { get; set; }

    /// <summary>Gets or sets the per-recipe multiplier (clamped 0.1..10.0).</summary>
    public double RateMultiplier { get; set; } = 1.0;
}

/// <summary>Configuration for <see cref="ChaosRatesPlugIn"/>.</summary>
public sealed class ChaosRatesConfiguration
{
    /// <summary>Gets or sets a value indicating whether Chaos Machine rate overrides are enabled.</summary>
    [Display(Name = nameof(PlugInResources.ChaosRatesConfiguration_Enabled_Name), Description = nameof(PlugInResources.ChaosRatesConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the server-wide Chaos Machine rate multiplier (0.1..10.0).</summary>
    [Range(0.1, 10.0)]
    [Display(Name = nameof(PlugInResources.ChaosRatesConfiguration_ServerWideMultiplier_Name), Description = nameof(PlugInResources.ChaosRatesConfiguration_ServerWideMultiplier_Description), ResourceType = typeof(PlugInResources))]
    public double ServerWideMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets per-recipe overrides.</summary>
    public List<ChaosRecipeOverride> RecipeOverrides { get; set; } = [];
}
