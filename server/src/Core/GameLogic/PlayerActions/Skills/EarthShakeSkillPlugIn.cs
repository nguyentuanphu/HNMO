// <copyright file="EarthShakeSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets an Earthshake push its targets away.</summary>
[PlugIn]
[Guid("5D00F012-B0A3-41D6-B2FD-66D37A81615C")]
public class EarthShakeSkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public virtual short Key => 62;

    /// <inheritdoc />
    public ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
        => attacker is Player player ? SkillUse.PushAsync(player, target, SkillPush.EarthshakeDistance) : default;
}
