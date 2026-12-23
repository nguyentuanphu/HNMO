// <copyright file="AreaSkillHitHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views.World;

/// <summary>Hits what the client names after a skill was used at a place.</summary>
public abstract class AreaSkillHitHandlerPlugInBase : PlayerPacketHandler
{
    private readonly AreaSkillHitAction _action = new();

    /// <summary>Hits a target. If the player doesn't see it, the client is told so.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="targetId">The number of the target.</param>
    /// <param name="animationCounter">The number of the use of the skill.</param>
    /// <returns>The task.</returns>
    protected async ValueTask HitAsync(Player player, SkillEntry skill, ushort targetId, byte animationCounter)
    {
        if (player.CurrentMap?.GetObject(targetId) is not IAttackable target)
        {
            return;
        }

        if (target is IObservable observable && !await observable.IsObservedByAsync(player).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IObjectsOutOfScopePlugIn>(x => x.ObjectsOutOfScopeAsync([target])).ConfigureAwait(false);
        }
        else
        {
            await this._action.AttackTargetAsync(player, target, skill, animationCounter).ConfigureAwait(false);
        }
    }
}
