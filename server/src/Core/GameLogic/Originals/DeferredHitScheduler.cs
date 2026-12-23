// <copyright file="DeferredHitScheduler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Stands in for the schedule of HNMO for hits which come later than their skill.</summary>
/// <remarks>Unconfirmed: a hit ends with the life of the player or its stay on the map, and doesn't come if the target got away.</remarks>
/// <param name="player">The player.</param>
/// <param name="skillEntry">The learned skill.</param>
/// <param name="skill">The skill.</param>
/// <param name="settings">Its settings.</param>
/// <param name="targetAreaCenter">The place at which the skill is aimed.</param>
/// <param name="rotation">The rotation of the player.</param>
/// <param name="extraTargetId">The number of the named target.</param>
/// <param name="extraProjectiles">Additional projectiles.</param>
/// <param name="applyHitAsync">Hits a target.</param>
public sealed class DeferredHitScheduler(
    Player player,
    SkillEntry skillEntry,
    Skill skill,
    AreaSkillSettings settings,
    Point targetAreaCenter,
    byte rotation,
    ushort extraTargetId,
    int extraProjectiles,
    Func<IAttackable, ValueTask> applyHitAsync)
{
    private readonly GameMap? _map = player.CurrentMap;

    /// <summary>Lets a hit come later. The farther away the target is, the longer it takes.</summary>
    /// <param name="target">The target.</param>
    /// <param name="attackDelay">The time which passes in any case.</param>
    /// <param name="projectileIndex">The index of the projectile.</param>
    /// <returns>The task. It doesn't wait for the hit.</returns>
    public ValueTask DeliverHitAsync(IAttackable target, TimeSpan attackDelay, int projectileIndex)
    {
        var delay = attackDelay + (settings.DelayPerOneDistance * (int)player.Position.EuclideanDistanceTo(target.Position));
        if (delay <= TimeSpan.Zero)
        {
            return this.HitAsync(target);
        }

        player.RunInBackground(async () =>
        {
            await player.GameContext.Clock.Delay(delay).ConfigureAwait(false);
            await this.HitAsync(target).ConfigureAwait(false);
        });
        return default;
    }

    /// <summary>Lets further rounds of hits follow. Each round finds its targets anew.</summary>
    /// <param name="excludedIds">The numbers of those who aren't hit any more. Whoever is hit is added.</param>
    /// <param name="attackRound">The index of the first round.</param>
    /// <param name="remainingAttacks">The number of hits which are left.</param>
    /// <param name="roundDelay">The time between two rounds.</param>
    public void ScheduleWavefrontSweeps(HashSet<ushort> excludedIds, int attackRound, int remainingAttacks, TimeSpan roundDelay)
        => player.RunInBackground(async () =>
        {
            for (var round = attackRound; remainingAttacks > 0 && round < attackRound + settings.MaximumNumberOfHitsPerTarget; round++)
            {
                await player.GameContext.Clock.Delay(roundDelay).ConfigureAwait(false);
                if (skillEntry.Skill != skill || player.CurrentMap != this._map)
                {
                    return;
                }

                var isAdded = false;
                foreach (var target in AreaSkillTargetSelector.GetTargets(player, targetAreaCenter, skill, rotation, extraTargetId).ToList())
                {
                    if (remainingAttacks > 0 && excludedIds.Add(target.Id))
                    {
                        (isAdded, remainingAttacks) = (true, remainingAttacks - 1);
                        await this.HitAsync(target).ConfigureAwait(false);
                    }
                }

                if (!isAdded && extraProjectiles == 0)
                {
                    return;
                }
            }
        });

    private ValueTask HitAsync(IAttackable target)
        => player.CurrentMap == this._map && SkillUse.CanAttack(player, target, byte.MaxValue) ? applyHitAsync(target) : default;
}
