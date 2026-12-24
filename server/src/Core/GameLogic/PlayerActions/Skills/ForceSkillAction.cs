// <copyright file="ForceSkillAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Performs Force, which hits everybody between the player and the end of its reach.</summary>
/// <remarks>Unconfirmed: a skill without settings for its cone only hits the named target.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ForceSkillAction_Name), Description = nameof(PlugInResources.ForceSkillAction_Description), ResourceType = typeof(PlugInResources))]
[Guid("552e4e3d-8215-44f4-bee3-b006da049eb2")]
public class ForceSkillAction : TargetedSkillDefaultPlugin
{
    /// <summary>The number of Force Wave, which works in the same way.</summary>
    public const short ForceWave = 66;

    /// <inheritdoc />
    public override short Key => 60;

    /// <inheritdoc />
    protected override bool IsAttack(Skill skill) => true;

    /// <inheritdoc />
    protected override IEnumerable<IAttackable> GetTargets(Player player, IAttackable target, Skill skill)
    {
        if (skill.AreaSkillSettings is not { UseFrustumFilter: true } settings)
        {
            return [target];
        }

        var position = player.Position;
        var filter = new FrustumBasedTargetFilter(settings.FrustumStartWidth, settings.FrustumEndWidth, settings.FrustumDistance);
        var rotation = FrustumBasedTargetFilter.GetRotation(position, target.Position);
        return player.CurrentMap!.GetAttackablesInRange(position, (int)Math.Ceiling(settings.FrustumDistance))
            .Where(x => x != target && filter.IsTargetWithinBounds(position, x.Position, rotation))
            .Prepend(target);
    }
}
