// <copyright file="BasicMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// The usual behaviour of a monster: it follows and attacks players whom it sees, and wanders around when there is nobody.
/// </summary>
/// <remarks>
/// Unconfirmed: after an attack it waits for the attack delay, otherwise for the time of a step; it takes one step at a time and
/// looks for the way anew each time, without preferring a straight one among equally short ones; it takes the nearest target; who hits it only becomes the target if it has none; a random step goes
/// to one of the eight neighbours, or nowhere; and one which was led away wanders back.
/// </remarks>
/// <param name="monster">The monster.</param>
public class BasicMonsterIntelligence(Monster monster) : INpcIntelligence
{
    /// <summary>How much further than it sees a monster follows its target.</summary>
    private const int FollowMargin = 2;

    private volatile IAttackable? _target;

    // It also attacks somebody who isn't its enemy, such as a summoned monster, after a hit.
    private volatile IAttackable? _provoker;

    /// <summary>Gets the target at the moment.</summary>
    public IAttackable? Target => this._target;

    /// <summary>Gets the monster.</summary>
    protected Monster Monster => monster;

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        var definition = monster.Definition;
        if (!monster.CanAttack)
        {
            return definition.MoveDelay;
        }

        if (this.SelectTarget() is not { } target)
        {
            return await this.StepAsync(this.SelectRandomStep()).ConfigureAwait(false);
        }

        if (NpcAttack.IsInRange(monster.Position, target.Position, definition.AttackRange))
        {
            await monster.AttackAsync(target).ConfigureAwait(false);
            return definition.AttackDelay;
        }

        return await this.StepAsync(monster.CanWalk ? PathFinderPool.FindFirstStep(monster.CurrentMap.Terrain, monster.Position, target.Position, false) : null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker)
    {
        if (this._target is null && attacker is IAttackable target)
        {
            this._provoker = target;
            this._target = target;
        }
    }

    /// <inheritdoc />
    public void Forget() => this._target = this._provoker = null;

    /// <summary>Determines whether it attacks somebody who can be attacked and is in its view.</summary>
    /// <param name="target">The other one.</param>
    /// <returns><c>true</c> if it attacks.</returns>
    protected virtual bool IsEnemy(IAttackable target) => target.Kind == CombatantKind.Player;

    private IAttackable? SelectTarget()
    {
        var known = this._target;
        var range = monster.Definition.ViewRange;
        if (known is not null && (!this.CanBeTarget(known, range + FollowMargin) || (known != this._provoker && !this.IsEnemy(known))))
        {
            known = null;
        }

        if (known is null || !this.CanBeTarget(known, range))
        {
            known = this.FindTarget(range) ?? known;
        }

        this._target = known;
        return known;
    }

    private bool CanBeTarget(IAttackable target, int range)
    {
        return target is { IsAlive: true, IsTeleporting: false, IsInvisible: false, IsInSafezone: false }
            && target.CurrentMap == monster.CurrentMap
            && NpcAttack.IsInRange(monster.Position, target.Position, range);
    }

    private IAttackable? FindTarget(int range)
    {
        var nearest = monster.CurrentMap.GetAttackablesInRange(monster.Position, range)
            .Where(x => x != monster && this.IsEnemy(x) && this.CanBeTarget(x, range))
            .GroupBy(x => monster.Position.EuclideanDistanceSquaredTo(x.Position))
            .MinBy(x => x.Key)?
            .ToList();
        return nearest is null or [_] ? nearest?[0] : nearest[monster.Random.NextInt(0, nearest.Count)];
    }

    private WalkingStep? SelectRandomStep()
    {
        var range = monster.Definition.MoveRange;
        if (range == 0 || !monster.CanWalk || monster.Random.NextInt(0, 2) != 0)
        {
            return null;
        }

        var from = monster.Position;
        var x = from.X + monster.Random.NextInt(-1, 2);
        var y = from.Y + monster.Random.NextInt(-1, 2);
        if (x is < 0 or > byte.MaxValue || y is < 0 or > byte.MaxValue || (x == from.X && y == from.Y))
        {
            return null;
        }

        var to = new Point((byte)x, (byte)y);
        var terrain = monster.CurrentMap.Terrain;
        var isAllowed = terrain.WalkMap[x, y] && !terrain.SafezoneMap[x, y]
            && (NpcAttack.IsInRange(monster.Origin, to, range)
                || monster.Origin.EuclideanDistanceSquaredTo(to) < monster.Origin.EuclideanDistanceSquaredTo(from));
        return isAllowed ? new(from, to, from.GetDirectionTo(to)) : null;
    }

    private async ValueTask<TimeSpan> StepAsync(WalkingStep? step)
    {
        if (step is not { } value)
        {
            return monster.Definition.MoveDelay;
        }

        await monster.WalkToAsync(value.To, new[] { value }).ConfigureAwait(false);
        return monster.GetStepDelay(value);
    }
}
