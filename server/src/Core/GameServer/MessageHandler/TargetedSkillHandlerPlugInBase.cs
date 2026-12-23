// <copyright file="TargetedSkillHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;

/// <summary>Uses a skill on something.</summary>
public abstract class TargetedSkillHandlerPlugInBase : PlayerPacketHandler
{
    private readonly TargetedSkillAction _action = new();

    /// <summary>Uses a skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillId">The number of the skill; <c>null</c> if the client named one which it doesn't have.</param>
    /// <param name="targetId">The number of the target.</param>
    /// <returns>The task.</returns>
    protected async ValueTask UseAsync(Player player, ushort? skillId, ushort targetId)
    {
        if (skillId is { } number && player.CurrentMap?.GetObject(targetId) is IAttackable target)
        {
            await this._action.PerformSkillAsync(player, target, number).ConfigureAwait(false);
        }
    }
}
