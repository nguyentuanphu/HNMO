// <copyright file="LateDamage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Threading;

/// <summary>
/// Deals the damage which arrives some time after its cause: reflections, poison and bleeding.
/// </summary>
/// <remarks>
/// The state of the target counts at the moment when the damage arrives. A player in a safezone isn't hurt then,
/// except by an own hit. The returned tasks end after the last damage. An error of the target ends the effect,
/// and the task carries it. So the caller has to watch the task.
/// </remarks>
public sealed class LateDamage
{
    /// <summary>The time until reflected damage arrives.</summary>
    public static readonly TimeSpan ReflectionDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>The time between two ticks of poison.</summary>
    public static readonly TimeSpan PoisonInterval = TimeSpan.FromMilliseconds(3000);

    /// <summary>The time between two ticks of bleeding.</summary>
    public static readonly TimeSpan BleedingInterval = TimeSpan.FromMilliseconds(1000);

    private readonly IClock _clock;
    private readonly IRandomizer _random;

    /// <summary>
    /// Initializes a new instance of the <see cref="LateDamage"/> class.
    /// </summary>
    /// <param name="clock">The clock; by default the one of the operating system.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public LateDamage(IClock? clock = null, IRandomizer? random = null)
    {
        this._clock = clock ?? SystemClock.Instance;
        this._random = random ?? Rand.GetRandomizer();
    }

    /// <summary>
    /// Reflects a hit. The standard and the full reflection are independent of each other. For a pet, the owner is hurt.
    /// </summary>
    /// <param name="hit">The hit which the player got.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The player who was hit.</param>
    /// <returns>A task which ends when all reflected damage has arrived.</returns>
    public Task ReflectAsync(HitInfo hit, ICombatant attacker, ICombatant defender)
    {
        if (!Reflection.IsPossible(hit))
        {
            return Task.CompletedTask;
        }

        var standard = Reflection.GetStandard(hit, defender.Attributes);
        var full = Reflection.RollFull(hit, attacker, defender.Attributes, this._random);
        if ((attacker.Kind == CombatantKind.Pet && attacker.Owner is { } owner ? owner : attacker) is not ICombatTarget target)
        {
            return Task.CompletedTask;
        }

        var originMap = (defender as IAttackable)?.CurrentMap;
        var originDuel = target is Player tp && defender is Player dp && tp.DuelRoom is { State: DuelState.DuelStarted } duel && dp.DuelRoom == duel ? duel : null;
        return Task.WhenAll(
            this.ReflectLaterAsync(standard, target, defender, originMap, originDuel),
            this.ReflectLaterAsync(full, target, defender, originMap, originDuel));
    }

    /// <summary>Poisons a target. Each tick takes a part of the health which is left, and never hurts the shield.</summary>
    /// <param name="target">The target.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <param name="duration">The duration of the effect.</param>
    /// <param name="cancellationToken">Ends the effect early.</param>
    /// <returns>A task which ends with the effect.</returns>
    public Task PoisonAsync(ICombatTarget target, ICombatant attacker, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        return this.RepeatAsync(PoisonInterval, duration, target, TickAsync, cancellationToken);

        async ValueTask TickAsync()
        {
            if (CanHurt(target, attacker))
            {
                var damage = (uint)(target.Attributes[CombatAttribute.CurrentHealth] * attacker.Attributes[CombatAttribute.PoisonDamageMultiplier]);
                await target.TakeHitAsync(new(new(damage, 0, DamageAttributes.Poison)), attacker).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Lets a target bleed.</summary>
    /// <param name="target">The target.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <param name="damage">The damage of each tick, see <see cref="Bleeding"/>. Without damage nothing happens.</param>
    /// <param name="duration">The duration of the effect.</param>
    /// <param name="drainer">Who gets the damage of each tick as health, if somebody does.</param>
    /// <param name="cancellationToken">Ends the effect early.</param>
    /// <returns>A task which ends with the effect.</returns>
    public Task BleedAsync(
        ICombatTarget target,
        ICombatant attacker,
        float damage,
        TimeSpan duration,
        ICombatTarget? drainer = null,
        CancellationToken cancellationToken = default)
    {
        return damage > 0 ? this.RepeatAsync(BleedingInterval, duration, target, TickAsync, cancellationToken) : Task.CompletedTask;

        async ValueTask TickAsync()
        {
            var wholeDamage = (uint)damage;
            if (!CanHurt(target, attacker))
            {
                return;
            }

            var healthBefore = target.Attributes[CombatAttribute.CurrentHealth];
            var shieldBefore = target.Attributes[CombatAttribute.CurrentShield];
            await this.HitAsync(new DamageOutcome(unchecked((int)wholeDamage)), target, attacker).ConfigureAwait(false);
            if (drainer is not null)
            {
                var healthDealt = Math.Max(0.0, (double)healthBefore - target.Attributes[CombatAttribute.CurrentHealth]);
                var shieldDealt = Math.Max(0.0, (double)shieldBefore - target.Attributes[CombatAttribute.CurrentShield]);
                var dealt = (uint)Math.Min(wholeDamage, Math.Round(healthDealt + shieldDealt));
                if (dealt > 0)
                {
                    drainer.Heal(dealt);
                }
            }
        }
    }

    /// <summary>Heals a target once per second for <paramref name="duration"/> (used by Drain Life HoT).</summary>
    /// <param name="target">The healed target.</param>
    /// <param name="healPerTick">Health restored each second.</param>
    /// <param name="duration">Total HoT duration.</param>
    /// <param name="cancellationToken">Cancels the HoT early.</param>
    /// <returns>A task completing when the HoT ends.</returns>
    internal Task HealOverTimeAsync(ICombatTarget target, uint healPerTick, TimeSpan duration, CancellationToken cancellationToken = default)
        => healPerTick > 0
            ? this.RepeatAsync(
                BleedingInterval,
                duration,
                target,
                () =>
                {
                    target.Heal(healPerTick);
                    return default;
                },
                cancellationToken)
            : Task.CompletedTask;

    private static bool CanHurt(ICombatTarget target, ICombatant attacker)
    {
        return target.Kind != CombatantKind.Player || !target.IsInSafezone || ReferenceEquals(target, attacker);
    }

    private static bool AreOnOriginMap(ICombatTarget target, ICombatant defender, GameMap? originMap)
        => target is not IAttackable targetLoc || defender is not IAttackable defenderLoc
            || (originMap is not null && targetLoc.CurrentMap == originMap && defenderLoc.CurrentMap == originMap);

    private static bool IsDuelStillActive(DuelRoom? originDuel, ICombatTarget target, ICombatant defender)
        => originDuel is null
            || (target is Player tp && defender is Player dp
                && tp.DuelRoom == originDuel
                && dp.DuelRoom == originDuel
                && originDuel.State == DuelState.DuelStarted);

    private async Task ReflectLaterAsync(int damage, ICombatTarget target, ICombatant defender, GameMap? originMap, DuelRoom? originDuel)
    {
        if (damage <= 0)
        {
            return;
        }

        await this._clock.Delay(ReflectionDelay).ConfigureAwait(false);
        if (target.IsAlive && AreOnOriginMap(target, defender, originMap) && IsDuelStillActive(originDuel, target, defender) && CanHurt(target, defender))
        {
            await this.HitAsync(new DamageOutcome(damage, DamageAttributes.Reflected), target, defender).ConfigureAwait(false);
        }
    }

    private ValueTask HitAsync(DamageOutcome damage, ICombatTarget target, ICombatant attacker)
    {
        return target.TakeHitAsync(HitSplit.Split(damage, attacker, target, null, this._random), attacker);
    }

    private async Task RepeatAsync(TimeSpan interval, TimeSpan duration, ICombatTarget target, Func<ValueTask> tick, CancellationToken cancellationToken)
    {
        var begin = this._clock.GetTimestamp();
        for (var due = interval; ; due += interval)
        {
            try
            {
                var rest = due - Stopwatch.GetElapsedTime(begin, this._clock.GetTimestamp());
                await this._clock.Delay(rest > TimeSpan.Zero ? rest : TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var isOver = due >= duration || Stopwatch.GetElapsedTime(begin, this._clock.GetTimestamp()) >= duration;
            if (isOver || cancellationToken.IsCancellationRequested || !target.IsAlive)
            {
                return;
            }

            await tick().ConfigureAwait(false);
        }
    }
}
