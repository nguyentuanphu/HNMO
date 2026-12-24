// <copyright file="TwistingSlashMasterySkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets the mastery of the Twisting Slash push its targets away, by the chance of the player.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TwistingSlashMasterySkillPlugIn_Name), Description = nameof(PlugInResources.TwistingSlashMasterySkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9F4B2C1D-E7A6-4B3C-8D9E-0FAB12C3D4E5")]
public class TwistingSlashMasterySkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public virtual short Key => 332;

    /// <inheritdoc />
    public ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
        => attacker is Player player ? SkillUse.PushAsync(player, target, null) : default;
}
