// <copyright file="MagicEffectsList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using Microsoft.Extensions.Logging;

/// <summary>
/// The magic effects which somebody has at the moment. There is one of each number at most.
/// </summary>
/// <remarks>
/// Unconfirmed: an effect always replaces the one with the same number, also a stronger one, and it isn't shown that the old one
/// ended; the sub type of an effect has no meaning; whoever has an effect always sees it, others only if its definition says so;
/// the dead take no new effects; when an effect on the maximum of health ends, the health stays as it is.
/// <para>
/// Whoever leaves the map keeps its effects until their time is over. Not here yet: those who come later don't get to know which
/// effects are active, but they are told when one ends. The caller must not begin an effect of less than a second (gamelogic-core 5.5).
/// </para>
/// </remarks>
/// <param name="owner">Who has the effects.</param>
/// <param name="attributes">The attributes of the owner.</param>
/// <param name="clock">The clock.</param>
/// <param name="logger">Gets the errors of effects.</param>
public sealed class MagicEffectsList(IAttackable owner, IAttributeSystem attributes, IClock clock, ILogger logger) : IDisposable
{
    /// <summary>The highest possible number of an effect.</summary>
    public const short MaximumNumber = 0xFF;

    private readonly Lock _lock = new();
    private readonly SortedDictionary<short, (MagicEffect Effect, CancellationTokenSource End)> _effects = [];

    // It's taken before the lock, so that everything is shown in the order in which it happened, and to others only while the
    // owner is on the map.
    private readonly MapPresence _presence = MapPresence.Of(owner);
    private bool _isDisposed;

    /// <summary>Gets all effects, ordered by their numbers.</summary>
    public IReadOnlyList<MagicEffect> ActiveEffects
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._effects.Values.Select(x => x.Effect)];
            }
        }
    }

    /// <summary>Gets the effects which others see, ordered by their numbers.</summary>
    public IReadOnlyList<MagicEffect> VisibleEffects => [.. this.ActiveEffects.Where(x => x.Definition.InformObservers)];

    /// <summary>Determines whether an effect is active.</summary>
    /// <param name="number">The number of the effect.</param>
    /// <returns><c>true</c> if it is active.</returns>
    public bool HasEffect(short number)
    {
        lock (this._lock)
        {
            return this._effects.ContainsKey(number);
        }
    }

    /// <summary>Begins an effect. If the owner is dead or disposed, nothing happens.</summary>
    /// <param name="effect">The effect.</param>
    /// <returns>A task which ends when the views are on their way.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The number of the effect isn't between 0 and <see cref="MaximumNumber"/>, or the clock can't wait for its duration.
    /// </exception>
    public async ValueTask AddEffectAsync(MagicEffect effect)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(effect.Id, nameof(effect));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(effect.Id, MaximumNumber, nameof(effect));
        if (effect.HasEnd)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(effect.Duration, TimeSpan.Zero, nameof(effect));
        }

        if (owner is AttackableNpcBase npc && !npc.Accepts(effect))
        {
            return;
        }

        var end = new CancellationTokenSource();
        var time = effect.HasEnd ? clock.Delay(effect.Duration, end.Token) : Task.Delay(effect.Duration, end.Token);
        var views = new List<AreaChange>();
        CancellationTokenSource? rejected = null;
        CancellationTokenSource? replaced = null;
        lock (this._presence.Gate)
        {
            // Under the gate it can't die in between.
            var isDead = owner is { IsAlive: false, LastDeath: not null };
            lock (this._lock)
            {
                if (isDead || this._isDisposed)
                {
                    rejected = end;
                }
                else
                {
                    if (effect.HasEnd && effect.ExpiresAtUtc is null)
                    {
                        effect.ExpiresAtUtc = clock.UtcNow + effect.Duration;
                    }

                    if (this._effects.TryGetValue(effect.Id, out var existing))
                    {
                        // Preserve active Poison/Bleeding tick timers when re-applied.
                        if (existing.Effect is PoisonMagicEffect or BleedingMagicEffect
                            && effect is PoisonMagicEffect or BleedingMagicEffect)
                        {
                            rejected = end;
                        }
                        else if (existing.Effect.IsPurchased && !effect.IsPurchased)
                        {
                            // Do not let non-purchased effects overwrite or shorten paid boosts.
                            rejected = end;
                        }
                        else if (ShouldKeepExistingBuff(existing.Effect, effect))
                        {
                            // Do not let weaker buffs overwrite stronger ones or shorten equal buffs.
                            rejected = end;
                        }
                    }

                    if (rejected is null)
                    {
                        replaced = this.TakeOut(effect.Id);
                        foreach (var powerUp in effect.PowerUps)
                        {
                            attributes.AddElement(powerUp.Element, powerUp.Target);
                        }

                        this._effects.Add(effect.Id, (effect, end));
                        this.QueueView<IActivateMagicEffectPlugIn>(effect, x => x.ActivateMagicEffectAsync(effect, owner), views);
                    }
                }
            }
        }

        if (rejected is not null)
        {
            await rejected.CancelAsync().ConfigureAwait(false);
            return;
        }

        if (replaced is not null)
        {
            await replaced.CancelAsync().ConfigureAwait(false);
        }

        _ = this.WorkAsync(effect, end.Token);
        _ = this.EndLaterAsync(effect, time, end.Token);
        await this.ShowAsync(views).ConfigureAwait(false);
    }

    /// <summary>Ends an effect before its time.</summary>
    /// <param name="number">The number of the effect.</param>
    /// <returns><c>false</c> if it wasn't active.</returns>
    public async ValueTask<bool> RemoveEffectAsync(short number) => await this.RemoveAsync(x => x.Id == number).ConfigureAwait(false);

    /// <summary>Ends all effects.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClearAllEffectsAsync() => await this.RemoveAsync(_ => true).ConfigureAwait(false);

    /// <summary>Ends all effects which would end by themselves some time.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClearTimedEffectsAsync() => await this.RemoveAsync(x => x.HasEnd).ConfigureAwait(false);

    /// <summary>Ends the effects which don't outlast a death.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClearEffectsAfterDeathAsync() => await this.RemoveAsync(x => x.Definition.StopByDeath && !x.IsPurchased).ConfigureAwait(false);

    /// <summary>Ends all effects without showing it.</summary>
    public void Dispose()
    {
        List<CancellationTokenSource> toCancel = [];
        lock (this._lock)
        {
            this._isDisposed = true;
            foreach (var number in this._effects.Keys.ToList())
            {
                if (this.TakeOut(number) is { } end)
                {
                    toCancel.Add(end);
                }
            }
        }

        foreach (var end in toCancel)
        {
            end.Cancel();
        }
    }

    private static Task CancelAllAsync(List<CancellationTokenSource> toCancel)
        => toCancel.Count switch
        {
            0 => Task.CompletedTask,
            1 => toCancel[0].CancelAsync(),
            _ => Task.WhenAll(toCancel.Select(x => x.CancelAsync())),
        };

    private static bool ShouldKeepExistingBuff(MagicEffect existing, MagicEffect incoming)
    {
        if (existing.PowerUps.Count == 0 || incoming.PowerUps.Count == 0)
        {
            return false;
        }

        var existingPower = existing.PowerUps.Sum(p => Math.Abs(p.Element.Value));
        var incomingPower = incoming.PowerUps.Sum(p => Math.Abs(p.Element.Value));
        if (incomingPower < existingPower)
        {
            return true;
        }

        return Math.Abs(incomingPower - existingPower) < 1e-6
            && existing.ExpiresAtUtc is { } existingExp
            && incoming.ExpiresAtUtc is { } incomingExp
            && existingExp > incomingExp;
    }

    private async ValueTask<bool> RemoveAsync(Predicate<MagicEffect> condition, bool isTimeOver = false)
    {
        var isActive = false;
        var views = new List<AreaChange>();
        List<CancellationTokenSource> toCancel = [];
        lock (this._presence.Gate)
        {
            lock (this._lock)
            {
                foreach (var effect in this._effects.Values.Select(x => x.Effect).Where(x => condition(x)).ToList())
                {
                    isActive = true;
                    if (this.TakeOut(effect.Id, isTimeOver) is { } end)
                    {
                        toCancel.Add(end);
                    }

                    this.QueueView<IDeactivateMagicEffectPlugIn>(effect, x => x.DeactivateMagicEffectAsync(effect, owner), views);
                }
            }
        }

        await CancelAllAsync(toCancel).ConfigureAwait(false);
        await this.ShowAsync(views).ConfigureAwait(false);
        return isActive;
    }

    private CancellationTokenSource? TakeOut(short number, bool isTimeOver = false)
    {
        if (!this._effects.Remove(number, out var entry))
        {
            return null;
        }

        foreach (var powerUp in entry.Effect.PowerUps)
        {
            attributes.RemoveElement(powerUp.Element, powerUp.Target);
        }

        // What it wakes up must not run under the lock.
        return isTimeOver ? null : entry.End;
    }

    private void QueueView<TView>(MagicEffect effect, Func<TView, ValueTask> action, List<AreaChange> views)
        where TView : class, IViewPlugIn
    {
        if (owner is IWorldObserver observer)
        {
            this._presence.Views.Add(() => observer.ShowAsync(action));
        }

        if (effect.Definition.InformObservers && owner.CurrentMap?.QueueNotice(owner, x => x.ShowAsync(action)) is { } notice)
        {
            views.Add(notice);
        }
    }

    private async ValueTask ShowAsync(List<AreaChange> views)
    {
        this._presence.Views.Start();
        foreach (var view in views)
        {
            await view.ShowAsync().ConfigureAwait(false);
        }
    }

    private async Task WorkAsync(MagicEffect effect, CancellationToken cancellationToken)
    {
        try
        {
            await effect.WorkAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The effect ended early.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Effect {Number} failed.", effect.Id);
        }
    }

    private async Task EndLaterAsync(MagicEffect effect, Task time, CancellationToken cancellationToken)
    {
        try
        {
#pragma warning disable VSTHRD003 // It's the time which began together with the effect.
            await time.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            await this.RemoveAsync(x => x == effect, true).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The effect ended early.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The end of effect {Number} failed.", effect.Id);
        }
    }
}
