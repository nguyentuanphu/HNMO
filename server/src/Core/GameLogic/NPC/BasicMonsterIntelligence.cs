// <copyright file="BasicMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Combat;
using HNMO.Pathfinding;

/// <summary>
/// The usual behaviour of a monster: it follows and attacks players whom it sees, and wanders around when there is nobody.
/// </summary>
/// <remarks>
/// Unconfirmed: after an attack it waits for the attack delay, otherwise for the time of a step; it takes one step at a time and
/// looks for the way anew each time, without preferring a straight one among equally short ones; without a way it stands still and
/// keeps the target; it takes the nearest target; who hits it only becomes the target if it has none; a random step goes to one of
/// the eight neighbours, or nowhere; one which was led away wanders back; from outside it doesn't walk into a safezone; and a
/// summoned one only fights back, but not against its owner.
/// </remarks>
/// <param name="monster">The monster.</param>
public class BasicMonsterIntelligence(Monster monster) : INpcIntelligence
{
    /// <summary>How much further than it sees a monster follows its target.</summary>
    private const int FollowMargin = 2;

    private Goal? _goal;

    /// <summary>Gets the target at the moment.</summary>
    public IAttackable? Target => this._goal?.Target;

    /// <summary>Gets a value indicating whether it also walks into a safezone.</summary>
    protected virtual bool WalksInSafezone => false;

    /// <summary>Gets the monster.</summary>
    protected Monster Monster => monster;

    /// <inheritdoc />
    public virtual async ValueTask<TimeSpan> ActAsync()
    {
        var definition = monster.Definition;
        if (!monster.CanAttack)
        {
            return definition.MoveDelay;
        }

        if (this.SelectTarget() is not { } target)
        {
            return await this.ActWithoutTargetAsync().ConfigureAwait(false);
        }

        if (NpcAttack.IsInRange(monster.Position, target.Position, definition.AttackRange))
        {
            await this.AttackAsync(target).ConfigureAwait(false);
            return definition.AttackDelay;
        }

        return await this.StepTowardsAsync(target.Position).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public virtual void RegisterHit(ICombatant attacker)
    {
        if (attacker is IAttackable target && attacker != monster.SummonedBy)
        {
            Interlocked.CompareExchange(ref this._goal, new(target, true), null);
        }
    }

    /// <inheritdoc />
    public virtual void Forget() => this._goal = null;

    /// <summary>Determines whether it attacks somebody who can be attacked and is in its view.</summary>
    /// <param name="target">The other one.</param>
    /// <returns><c>true</c> if it attacks.</returns>
    protected virtual bool IsEnemy(IAttackable target) => target.Kind == CombatantKind.Player && monster.SummonedBy is null;

    /// <summary>Attacks a target which is in reach.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask AttackAsync(IAttackable target) => monster.AttackAsync(target);

    /// <summary>Does what the monster does without a target: it walks around.</summary>
    /// <returns>The time until it acts again.</returns>
    protected virtual ValueTask<TimeSpan> ActWithoutTargetAsync() => this.StepAsync(this.SelectRandomStep());

    /// <summary>Takes one step towards a place.</summary>
    /// <param name="target">The place.</param>
    /// <param name="isLong">Whether the place can be further away than the view of a usual monster.</param>
    /// <returns>The time until the monster acts again.</returns>
    protected ValueTask<TimeSpan> StepTowardsAsync(Point target, bool isLong = false)
        => this.StepAsync(monster.CanWalk && PathFinderPool.FindWay(monster.CurrentMap.Terrain, monster.Position, target, this.MayEnterSafezone(), isLong) is [var first, ..] ? first : null);

    /// <summary>Determines whether somebody can be attacked at a distance.</summary>
    /// <param name="target">The other one.</param>
    /// <param name="range">The highest distance.</param>
    /// <returns><c>true</c> if it's possible.</returns>
    protected bool CanBeTarget(IAttackable target, int range)
    {
        return target is { IsAlive: true, IsTeleporting: false, IsInvisible: false, IsInSafezone: false }
            && target.CurrentMap == monster.CurrentMap
            && NpcAttack.IsInRange(monster.Position, target.Position, range)
            && (monster.SummonedBy is null || PlayerFights.AreAllowed(monster, target));
    }

    private bool MayEnterSafezone() => this.WalksInSafezone || monster.CurrentMap.Terrain.SafezoneMap[monster.Position.X, monster.Position.Y];

    private IAttackable? SelectTarget()
    {
        var old = this._goal;
        var known = old?.Target;
        var range = monster.Definition.ViewRange;
        if (known is not null && (!this.CanBeTarget(known, range + FollowMargin) || (!old!.IsProvoked && !this.IsEnemy(known))))
        {
            known = null;
        }

        if (known is null || !this.CanBeTarget(known, range))
        {
            known = this.FindTarget(range) ?? known;
        }

        // A hit or a new life in between counts more.
        if (known != old?.Target)
        {
            Interlocked.CompareExchange(ref this._goal, known is null ? null : new(known, false), old);
        }

        return known;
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
        var isAllowed = terrain.WalkMap[x, y] && (this.MayEnterSafezone() || !terrain.SafezoneMap[x, y])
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

    /// <summary>Whom it follows.</summary>
    /// <param name="Target">The other one.</param>
    /// <param name="IsProvoked">Whether it only follows because of a hit, so that also somebody who isn't its enemy stays the target.</param>
    private sealed record Goal(IAttackable Target, bool IsProvoked);
}
