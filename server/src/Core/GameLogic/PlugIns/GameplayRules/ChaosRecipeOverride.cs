// <copyright file="ChaosRecipeOverride.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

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
