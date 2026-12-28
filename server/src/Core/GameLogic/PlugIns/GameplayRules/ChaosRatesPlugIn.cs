// <copyright file="ChaosRatesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Adjusts Chaos Machine crafting success rates globally and per recipe.</summary>
[Guid("3C9E1B47-5D28-4A6F-8E91-2B4C6D8A0E17")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosRatesPlugIn_Name), Description = nameof(PlugInResources.ChaosRatesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ChaosRatesPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ChaosRatesConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ChaosRatesConfiguration? Configuration { get; set; }

    /// <summary>Adjusts <paramref name="baseSuccessRate"/> for <paramref name="recipeNumber"/> according to active configuration.</summary>
    public static int AdjustSuccessRate(Player player, byte recipeNumber, int baseSuccessRate)
    {
        ArgumentNullException.ThrowIfNull(player);
        var plugIn = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<ChaosRatesPlugIn>();
        return plugIn is null ? baseSuccessRate : plugIn.AdjustSuccessRate(recipeNumber, baseSuccessRate);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ChaosRatesConfiguration();

    /// <summary>Computes the effective success rate (0..100) for <paramref name="recipeNumber"/>.</summary>
    public int AdjustSuccessRate(byte recipeNumber, int baseSuccessRate)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true })
        {
            return baseSuccessRate;
        }

        var ov = cfg.RecipeOverrides.FirstOrDefault(r => r.RecipeNumber == recipeNumber);
        if (baseSuccessRate == 0 && ov?.SuccessRateOverridePercent is null)
        {
            return 0;
        }

        double rate = ov?.SuccessRateOverridePercent ?? baseSuccessRate;
        if (ov is not null && Math.Abs(ov.RateMultiplier - 1.0) > 1e-9)
        {
            rate *= Math.Clamp(ov.RateMultiplier, 0.1, 10.0);
        }

        var serverMult = Math.Clamp(cfg.ServerWideMultiplier, 0.1, 10.0);
        var skipServerMult = ov?.SuccessRateOverridePercent is null && baseSuccessRate >= 100 && Math.Abs(serverMult - 1.0) <= 1e-9;
        if (!skipServerMult)
        {
            rate *= serverMult;
        }

        if (rate <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round(rate, MidpointRounding.AwayFromZero), 1, 100);
    }
}
