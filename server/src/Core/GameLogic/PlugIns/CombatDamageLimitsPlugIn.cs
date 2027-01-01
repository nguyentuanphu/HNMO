// <copyright file="CombatDamageLimitsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Caps maximum hit damage and applies PvP and Castle Siege damage reductions.</summary>
[Guid("4a8d5e12-6c7f-4d90-b123-8f5e0a2c9d41")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CombatDamageLimitsPlugIn_Name), Description = nameof(PlugInResources.CombatDamageLimitsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CombatDamageLimitsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<CombatDamageLimitsConfiguration>, ISupportDefaultCustomConfiguration
{
    private const int MaxReductionPercent = 95;
    private const int MaxDamageCap = 100_000_000;

    /// <inheritdoc />
    public CombatDamageLimitsConfiguration? Configuration { get; set; }

    /// <summary>Gets the ordered damage adjustments from active combat plug-ins for an attack.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="attacker">The attacking combatant, if any.</param>
    /// <returns>The adjustments list.</returns>
    public static IReadOnlyList<IDamageAdjustment> GetAdjustments(IGameContext? context, ICombatant? attacker = null)
    {
        if (context is null)
        {
            return [];
        }

        var classAdjustment = RateBalanceTuningPlugIn.GetClassDamageAdjustment(context, attacker);
        var limits = GetActiveAdjustment(context);
        var siege = CastleSiegePlugIn.GetContext(context)?.Battle is { IsRunning: true, OpposingSideDamageReductionPercent: > 0 } battle
            ? new CastleSiege.CastleSiegeDamageAdjustment(battle)
            : null;
        var customModule = context.CustomModules is { Current.EffectiveSwitches.PvmRanksAndTransformRings: true }
            ? new CustomModules.CustomModuleDamageAdjustment(context)
            : null;
        if (siege is null && customModule is null)
        {
            return (classAdjustment, limits) switch
            {
                (not null, not null) => [classAdjustment, limits],
                (not null, null) => [classAdjustment],
                (null, not null) => [limits],
                _ => [],
            };
        }

        var result = new List<IDamageAdjustment>(4);
        if (classAdjustment is not null)
        {
            result.Add(classAdjustment);
        }

        if (limits is not null)
        {
            result.Add(limits);
        }

        if (siege is not null)
        {
            result.Add(siege);
        }

        if (customModule is not null)
        {
            result.Add(customModule);
        }

        return result;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CombatDamageLimitsConfiguration();

    /// <summary>Gets the active <see cref="DamageLimits"/> adjustment for the given game context, or <c>null</c> when inactive or disabled.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active damage limits adjustment, if enabled.</returns>
    internal static DamageLimits? GetActiveAdjustment(IGameContext? context)
        => context is not null
            && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<CombatDamageLimitsPlugIn>()?.Configuration is { Enabled: true } settings
            ? new DamageLimits(
                Math.Clamp(settings.PvpDamageReductionPercent, 0, MaxReductionPercent),
                Math.Clamp(settings.CastleSiegeDamageReductionPercent, 0, MaxReductionPercent),
                settings.MaxDamagePerHit > 0 ? Math.Clamp(settings.MaxDamagePerHit, 1, MaxDamageCap) : null)
            : null;
}
