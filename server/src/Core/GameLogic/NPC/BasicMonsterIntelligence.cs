// <copyright file="BasicMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.PlugIns;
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
    /// <summary>Minimum elapsed time without a player hit before a leashing monster restores health to full.</summary>
    public static readonly TimeSpan LeashHealCooldown = TimeSpan.FromSeconds(10);

    /// <summary>Sleep interval used when no player observer sees the monster and it has no target.</summary>
    public static readonly TimeSpan IdleSleepDelay = TimeSpan.FromSeconds(5);

    /// <summary>Maximum distance a summoned monster stays from its owner before stepping closer.</summary>
    private const int FollowOwnerDistance = 3;

    /// <summary>How much further than it sees a monster follows its target.</summary>
    private const int FollowMargin = 2;

    private Goal? _goal;
    private long _lastPlayerHitUtcTicks = -1;
    private int _isSleeping;

    /// <summary>Gets the target at the moment.</summary>
    public IAttackable? Target => this._goal?.Target;

    /// <summary>Gets a value indicating whether the monster is currently sleeping with no nearby player observer.</summary>
    public bool IsSleeping => Volatile.Read(ref this._isSleeping) != 0;

    /// <summary>Gets a value indicating whether it also walks into a safezone.</summary>
    protected virtual bool WalksInSafezone => false;

    /// <summary>Gets a value indicating whether the monster sleeps while no observer sees it.</summary>
    protected virtual bool SleepsWithoutObservers => monster.SummonedBy is null;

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

        if (this.ShouldLeash(out var healOnLeash))
        {
            this.Forget();
            if (healOnLeash)
            {
                monster.RestoreHealth();
            }

            return await this.StepTowardsAsync(monster.Origin, isLong: true).ConfigureAwait(false);
        }

        if (this.SelectTarget() is not { } target)
        {
            this.TryRegenerateHealth();

            if (this.SleepsWithoutObservers && !monster.HasObservers)
            {
                Volatile.Write(ref this._isSleeping, 1);
                return IdleSleepDelay;
            }

            Volatile.Write(ref this._isSleeping, 0);
            if (monster.SummonedBy is ILocateable owner
                && owner.CurrentMap == monster.CurrentMap
                && !NpcAttack.IsInRange(monster.Position, owner.Position, FollowOwnerDistance))
            {
                return await this.StepTowardsAsync(owner.Position, isLong: true).ConfigureAwait(false);
            }

            return await this.ActWithoutTargetAsync().ConfigureAwait(false);
        }

        Volatile.Write(ref this._isSleeping, 0);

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
        if (attacker.Kind == CombatantKind.Player || attacker.Owner?.Kind == CombatantKind.Player)
        {
            Interlocked.Exchange(ref this._lastPlayerHitUtcTicks, monster.Clock.UtcNow.ToUniversalTime().Ticks);
        }

        if (attacker is IAttackable target && attacker != monster.SummonedBy)
        {
            if (MonsterAiRulesPlugIn.GetSettings(monster.CurrentMap.GameContext) is { ChaseAttacker: false }
                && !this.CanBeTarget(target, monster.Definition.ViewRange))
            {
                return;
            }

            while (true)
            {
                var current = Volatile.Read(ref this._goal);
                if (current is not null && current.Target is not null)
                {
                    break;
                }

                if (Interlocked.CompareExchange(ref this._goal, new(new WeakReference<IAttackable>(target), true), current) == current)
                {
                    break;
                }
            }

            if (this.TryWakeFromSleep())
            {
                monster.WakeUp();
            }
        }
    }

    /// <inheritdoc />
    public virtual void Forget() => this._goal = null;

    /// <summary>Clears the recorded last player hit timestamp on spawn or respawn.</summary>
    internal void ResetLastPlayerHit() => Interlocked.Exchange(ref this._lastPlayerHitUtcTicks, -1);

    /// <summary>Clears the sleeping flag when someone enters reach; returns <c>true</c> if the monster was asleep.</summary>
    internal bool TryWakeFromSleep() => Interlocked.Exchange(ref this._isSleeping, 0) != 0;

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
        var oldTarget = old?.Target;
        var known = oldTarget;
        var range = monster.Definition.ViewRange;
        if (known is not null && (!this.CanBeTarget(known, range + FollowMargin) || (!old!.IsProvoked && !this.IsEnemy(known))))
        {
            known = null;
        }

        if (known is null || !this.CanBeTarget(known, range))
        {
            known = this.FindTarget(range) ?? known;
        }

        // A hit or a new life in between counts more; also clear a dead Goal whose weak target was collected.
        if (known != oldTarget || (known is null && old is not null))
        {
            Interlocked.CompareExchange(ref this._goal, known is null ? null : new(new WeakReference<IAttackable>(known), false), old);
        }

        return known;
    }

    private IAttackable? FindTarget(int range)
    {
        IAttackable? nearest = null;
        List<IAttackable>? ties = null;
        var bestDistance = double.PositiveInfinity;
        var origin = monster.Position;

        foreach (var candidate in monster.CurrentMap.GetAttackablesInRange(origin, range))
        {
            if (candidate == monster || !this.IsEnemy(candidate) || !this.CanBeTarget(candidate, range))
            {
                continue;
            }

            var distance = origin.EuclideanDistanceSquaredTo(candidate.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                nearest = candidate;
                ties?.Clear();
            }
            else if (distance == bestDistance)
            {
                ties ??= [nearest!];
                ties.Add(candidate);
            }
        }

        return ties is { Count: > 1 }
            ? ties[monster.Random.NextInt(0, ties.Count)]
            : nearest;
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
    private bool ShouldLeash(out bool healOnLeash)
    {
        healOnLeash = false;
        if (monster.SummonedBy is not null
            || monster.Definition.MoveRange == 0
            || !monster.CanWalk
            || MonsterAiRulesPlugIn.GetSettings(monster.CurrentMap.GameContext) is not { LeashToSpawnArea: true } rules)
        {
            return false;
        }

        var area = monster.SpawnArea;
        var minX = Math.Min(area.X1, area.X2);
        var maxX = Math.Max(area.X1, area.X2);
        var minY = Math.Min(area.Y1, area.Y2);
        var maxY = Math.Max(area.Y1, area.Y2);
        var nearestSpawn = new Point((byte)Math.Clamp(monster.Position.X, minX, maxX), (byte)Math.Clamp(monster.Position.Y, minY, maxY));
        var limit = monster.Definition.MoveRange + Math.Clamp(rules.LeashExtraRange, 0, 30);
        if (NpcAttack.IsInRange(nearestSpawn, monster.Position, limit))
        {
            return false;
        }

        var lastHitTicks = Interlocked.Read(ref this._lastPlayerHitUtcTicks);
        var healCooldownElapsed = lastHitTicks < 0
            || monster.Clock.UtcNow.ToUniversalTime() - new DateTime(lastHitTicks, DateTimeKind.Utc) >= LeashHealCooldown;
        healOnLeash = rules.HealToFullOnLeash && healCooldownElapsed;
        return true;
    }

    private void TryRegenerateHealth()
    {
        if (!monster.IsAlive)
        {
            return;
        }

        var maxHealth = (int)monster.Attributes[Stats.MaximumHealth];
        var currentHealth = monster.CurrentHealth;
        if (maxHealth <= 0 || currentHealth <= 0 || currentHealth >= maxHealth)
        {
            return;
        }

        var lastHitTicks = Interlocked.Read(ref this._lastPlayerHitUtcTicks);
        if (lastHitTicks >= 0
            && monster.Clock.UtcNow.ToUniversalTime() - new DateTime(lastHitTicks, DateTimeKind.Utc) < LeashHealCooldown)
        {
            return;
        }

        var rate = monster.Attributes[Stats.HealthRecoveryMultiplier];
        if (rate <= 0f)
        {
            rate = 0.1f;
        }

        var amount = Math.Max(1, (int)Math.Ceiling(maxHealth * rate));
        monster.Heal((uint)Math.Min(amount, maxHealth - currentHealth));
    }

    private sealed record Goal(WeakReference<IAttackable> TargetRef, bool IsProvoked)
    {
        public IAttackable? Target => this.TargetRef.TryGetTarget(out var target) ? target : null;
    }
}
