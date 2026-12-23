// <copyright file="AreaSkillAttackHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Pathfinding;

/// <summary>Uses a skill at a place, with an old client.</summary>
public abstract class AreaSkillAttackHandlerPlugInBase : PlayerPacketHandler
{
    private readonly AreaSkillAttackAction _action = new();

    /// <summary>Uses a skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillIndex">Its place in the list of the client.</param>
    /// <param name="target">The place at which it's aimed.</param>
    /// <param name="rotation">The direction.</param>
    /// <returns>The task.</returns>
    protected async ValueTask AttackAsync(Player player, byte skillIndex, Point target, byte rotation)
    {
        if (player.GetSkillNumber(skillIndex) is { } skill)
        {
            await this._action.AttackAsync(player, 0, skill, target, rotation).ConfigureAwait(false);
        }
    }
}
