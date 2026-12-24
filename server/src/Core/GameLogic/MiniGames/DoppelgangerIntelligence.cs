// <copyright file="DoppelgangerIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;

/// <summary>The behaviour of the monsters of the Doppelganger event: they go to the magic circle, and never follow anybody.</summary>
/// <param name="monster">The monster.</param>
/// <param name="areas">The areas of its way.</param>
/// <param name="attacksFirst">Whether it attacks those who haven't hit it.</param>
/// <param name="walks">Whether it walks at all.</param>
/// <param name="arrive">Is called when it has come to the last area. That can be more than once.</param>
/// <remarks>
/// It finds a way to an area which is up to about 60 tiles away; without any way it stands and tries it again at its next turn. A calm one turns to whoever has hit it
/// last, and forgets it when it can't be attacked any more. Unconfirmed: it goes as far in one turn as it can until the next one.
/// </remarks>
public sealed class DoppelgangerIntelligence(Monster monster, IReadOnlyList<DoppelgangerPathArea> areas, bool attacksFirst, bool walks, Func<ValueTask> arrive) : INpcIntelligence
{
    private readonly Lock _lock = new();
    private int _position;
    private IAttackable? _attacker;

    /// <summary>Gets the furthest area in which it has been.</summary>
    public int Position
    {
        get
        {
            lock (this._lock)
            {
                return this._position;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        var delay = monster.Definition.AttackDelay;
        await this.TrackAsync().ConfigureAwait(false);
        if (!monster.CanAttack)
        {
            return delay;
        }

        if (this.FindTarget() is { } target)
        {
            await monster.AttackAsync(target).ConfigureAwait(false);
        }
        else if (walks && monster.CanWalk && this.Position + 1 is var next && next < areas.Count
            && areas[next].GetTarget(monster.CurrentMap.Terrain) is { } goal
            && this.FindSteps(goal, delay) is { Length: > 0 } steps)
        {
            await monster.WalkToAsync(steps[^1].To, steps).ConfigureAwait(false);
        }
        else
        {
            // It waits.
        }

        return delay;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker) => Volatile.Write(ref this._attacker, attacker as IAttackable);

    /// <inheritdoc />
    public void Forget() => Volatile.Write(ref this._attacker, null);

    /// <summary>Looks where it stands now. It's called after each step.</summary>
    /// <returns>The task.</returns>
    public ValueTask TrackAsync()
    {
        if (!walks || !monster.IsAlive)
        {
            return default;
        }

        var place = monster.Position;
        lock (this._lock)
        {
            for (var i = areas.Count - 1; i > this._position; i--)
            {
                if (areas[i].Contains(place))
                {
                    this._position = i;
                }
            }

            if (this._position < areas.Count - 1)
            {
                return default;
            }
        }

        return arrive();
    }

    private IAttackable? FindTarget()
    {
        var range = monster.Definition.AttackRange;
        if (!attacksFirst)
        {
            var attacker = Volatile.Read(ref this._attacker);
            if (attacker is null || this.CanBeTarget(attacker, range))
            {
                return attacker;
            }

            // Somebody else can have hit it in between.
            Interlocked.CompareExchange(ref this._attacker, null, attacker);
            return null;
        }

        return monster.CurrentMap.GetAttackablesInRange(monster.Position, range)
            .Where(x => x.Kind == CombatantKind.Player && this.CanBeTarget(x, range))
            .MinBy(x => monster.Position.EuclideanDistanceSquaredTo(x.Position));
    }

    private bool CanBeTarget(IAttackable target, int range)
        => target is { IsAlive: true, IsTeleporting: false, IsInvisible: false, IsInSafezone: false }
            && target.CurrentMap == monster.CurrentMap
            && NpcAttack.IsInRange(monster.Position, target.Position, range)
            && monster.CurrentMap.Terrain.HasLineOfSight(monster.Position, target.Position);

    private WalkingStep[] FindSteps(Point goal, TimeSpan time)
    {
        var result = new List<WalkingStep>();
        var left = time;
        foreach (var step in PathFinderPool.FindWay(monster.CurrentMap.Terrain, monster.Position, goal, true, true).Take(Walker.MaximumSteps))
        {
            left -= monster.GetStepDelay(step);
            if (left < TimeSpan.Zero && result.Count > 0)
            {
                break;
            }

            result.Add(step);
        }

        return [.. result];
    }
}
