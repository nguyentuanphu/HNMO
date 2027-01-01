// <copyright file="MapRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.DropRules;
using HNMO.PlugIns;

/// <summary>
/// Enforces per-map PvP on/off, PK penalty exemption, EXP bonus %, item drop %, and zen drop % (ROADMAP 14.1).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapRulesPlugIn_Name), Description = nameof(PlugInResources.MapRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2E6F3A91-8D4B-4C7E-9A15-6B8D0E4C1F32")]
public sealed class MapRulesPlugIn :
    IFeaturePlugIn,
    IPlayerAttackRestrictionPlugIn,
    IPlayerKillPenaltyExemptionPlugIn,
    IExperienceCalculationPlugIn,
    IMapExperienceRule,
    ISupportCustomConfiguration<MapRulesConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public MapRulesConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="MapRulesPlugIn"/> from <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static MapRulesPlugIn? Get(IGameContext? gameContext) =>
        gameContext?.FeaturePlugIns.GetPlugIn<MapRulesPlugIn>()
        ?? gameContext?.PlugInManager.GetActivePlugInsOf<IExperienceCalculationPlugIn>().OfType<MapRulesPlugIn>().FirstOrDefault();

    /// <summary>Gets item and zen drop multipliers for <paramref name="player"/>'s current map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Tuple of <c>(ItemDropMultiplier, ZenDropMultiplier)</c>.</returns>
    public static (double ItemDropMultiplier, double ZenDropMultiplier) GetDropModifiers(Player? player)
        => player?.CurrentMap?.Definition is { } map ? GetDropModifiersOfMap(player.GameContext, map.Number) : (1.0, 1.0);

    /// <summary>Gets item and zen drop multipliers of a map.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns>Tuple of <c>(ItemDropMultiplier, ZenDropMultiplier)</c>.</returns>
    public static (double ItemDropMultiplier, double ZenDropMultiplier) GetDropModifiersOfMap(IGameContext? gameContext, short mapNumber)
    {
        var rule = Get(gameContext)?.FindRule(mapNumber);
        if (rule is null)
        {
            return (1.0, 1.0);
        }

        return (PercentToMultiplier(rule.ItemDropBonusPercent), PercentToMultiplier(rule.ZenDropBonusPercent));
    }

    /// <summary>Converts a percentage delta (-90..2000) to a multiplier (e.g., 50 -> 1.5).</summary>
    /// <param name="bonusPercent">Bonus percentage.</param>
    /// <returns>Multiplier.</returns>
    public static double PercentToMultiplier(int bonusPercent) => Math.Max(0.1, (100.0 + bonusPercent) / 100.0);

    /// <summary>Gets the configured speed multiplier of <paramref name="mapNumber"/> (1.0 when unchanged or disabled).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <returns>The clamped speed multiplier (1.0 by default).</returns>
    public static double GetSpeedMultiplierOfMap(IGameContext? gameContext, short mapNumber)
    {
        var rule = Get(gameContext)?.FindRule(mapNumber);
        if (rule is null || !double.IsFinite(rule.SpeedMultiplier) || rule.SpeedMultiplier <= 0)
        {
            return 1.0;
        }

        return Math.Clamp(rule.SpeedMultiplier, 0.5, 3.0);
    }

    /// <summary>Applies configured per-map speed multipliers to all maps currently hosted on <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>A task representing the update.</returns>
    public static async ValueTask ApplyToMapsAsync(IGameContext? gameContext)
    {
        if (gameContext is null)
        {
            return;
        }

        foreach (var map in await gameContext.GetMapsAsync().ConfigureAwait(false))
        {
            map.MapSpeedMultiplier = GetSpeedMultiplierOfMap(gameContext, map.Definition.Number);
        }
    }

    /// <summary>Scales a delay by the per-map speed multiplier stored on <paramref name="map"/> (lock-free).</summary>
    /// <param name="map">The current map.</param>
    /// <param name="normal">The unscaled delay.</param>
    /// <param name="minimum">The minimum allowed delay when speeding up.</param>
    /// <returns>The scaled delay.</returns>
    public static TimeSpan ScaleDelay(GameMap? map, TimeSpan normal, TimeSpan minimum)
    {
        if (map is null)
        {
            return normal;
        }

        var mult = map.MapSpeedMultiplier;
        if (!double.IsFinite(mult) || mult <= 0 || Math.Abs(mult - 1.0) < 0.001 || normal <= minimum)
        {
            return normal;
        }

        var scaled = normal / Math.Clamp(mult, 0.5, 3.0);
        return mult > 1.0 && scaled < minimum ? minimum : scaled;
    }

    /// <summary>Finds the matching rule for <paramref name="mapNumber"/> when enabled.</summary>
    /// <param name="mapNumber">Target map number.</param>
    /// <returns>Matching rule, or <c>null</c>.</returns>
    public MapRuleEntry? FindRule(short mapNumber)
    {
        if (this.Configuration is not { Enabled: true, Rules.Count: > 0 } cfg)
        {
            return null;
        }

        return cfg.Rules.FirstOrDefault(r => r.MapNumber == mapNumber);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MapRulesConfiguration();

    /// <inheritdoc />
    public void CheckAttack(Player attacker, Player defender, CancelEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        if (defender.CurrentMap?.Definition is not { } map)
        {
            return;
        }

        if (this.FindRule(map.Number) is { PvpEnabled: false })
        {
            eventArgs.Cancel = true;
        }
    }

    /// <inheritdoc />
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        if (attacker.CurrentMap?.Definition is not { } map)
        {
            return;
        }

        if (this.FindRule(map.Number) is { PkPenaltyEnabled: false })
        {
            eventArgs.IsExempted = true;
        }
    }

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(Player player, ExperienceCalculationArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (player.CurrentMap?.Definition is { } map)
        {
            args.Experience *= this.GetExperienceFactor(player.GameContext, map.Number);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public double GetExperienceFactor(IGameContext gameContext, short mapNumber)
        => this.FindRule(mapNumber) is { ExpBonusPercent: not 0 } rule ? PercentToMultiplier(rule.ExpBonusPercent) : 1.0;
}
