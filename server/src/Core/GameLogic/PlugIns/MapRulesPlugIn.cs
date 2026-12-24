// <copyright file="MapRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives single maps their own rules for fights between players, for experience and for drops.</summary>
/// <remarks>
/// Unconfirmed: the map of the attacker counts, for the penalty the one of the victim, and the rule also counts in duels and events. The bonus
/// of the experience is only for kills.
/// </remarks>
[Guid("2E6F3A91-8D4B-4C7E-9A15-6B8D0E4C1F32")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MapRulesPlugIn_Name), Description = nameof(PlugInResources.MapRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MapRulesPlugIn : IFeaturePlugIn, IPlayerAttackRestrictionPlugIn, IPlayerKillPenaltyExemptionPlugIn, IExperienceCalculationPlugIn, ISupportCustomConfiguration<MapRulesConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public MapRulesConfiguration? Configuration { get; set; }

    /// <summary>Finds the rule of a map.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="map">The map.</param>
    /// <returns>The rule, if there is one and if it counts.</returns>
    public static MapRule? Find(IGameContext context, GameMap map) => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MapRulesPlugIn>()?.Find(map);

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MapRulesConfiguration();

    /// <inheritdoc />
    public void PlayerAttacking(PlayerAttackingArgs args) => args.Cancel |= this.Find(args.Attacker.CurrentMap) is { PvpEnabled: false };

    /// <inheritdoc />
    public void CheckExemption(PlayerKillPenaltyExemptionArgs args) => args.IsExempted |= this.Find(args.Victim.CurrentMap) is { PkPenaltyEnabled: false };

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
    {
        if (this.Find(args.KilledObject.CurrentMap) is { } rule)
        {
            args.Experience *= MapRule.GetFactor(rule.ExpBonusPercent);
        }

        return default;
    }

    private MapRule? Find(GameMap? map)
        => map is not null && this.Configuration is { Enabled: true } settings ? settings.Rules.FirstOrDefault(x => x.MapNumber == map.Definition.Number) : null;
}
