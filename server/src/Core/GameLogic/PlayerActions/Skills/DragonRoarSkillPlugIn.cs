// <copyright file="DragonRoarSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets a Dragon Roar also hit up to seven others around its target.</summary>
/// <remarks>Unconfirmed: each of the others gets one hit without a combo.</remarks>
[PlugIn]
[Guid("A797A6AD-AC92-4731-A0FB-D46D4C1DD0DF")]
public class DragonRoarSkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public virtual short Key => 264;

    /// <inheritdoc />
    public ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
    {
        if (attacker is not Player player)
        {
            return default;
        }

        var position = target.Position;
        var others = SkillUse.GetEnemies(player, position, byte.MaxValue).Select(x => (x, x.Position));
        return SkillUse.HitOthersAsync(player, skillEntry, SkillTargets.AddNearby(target, position, others).Skip(1));
    }
}
