// <copyright file="MagicEffectsList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using Microsoft.Extensions.Logging;

/// <summary>
/// The magic effects which somebody has at the moment. There is one of each number at most.
/// </summary>
/// <remarks>
/// Unconfirmed: an effect always replaces the one with the same number, also a stronger one, and it isn't shown that the old one
/// ended; the sub type of an effect has no meaning; whoever has an effect always sees it, others only if its definition says so.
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

    // Filled under the lock, so that everything is shown in the order in which it happened.
    private readonly WorkQueue _views = new();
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

    /// <summary>Begins an effect. After the end of the owner nothing happens.</summary>
    /// <param name="effect">The effect.</param>
    /// <returns>A task which ends when the views are on their way.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number of the effect isn't between 0 and <see cref="MaximumNumber"/>.</exception>
    public async ValueTask AddEffectAsync(MagicEffect effect)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(effect.Id, nameof(effect));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(effect.Id, MaximumNumber, nameof(effect));
        var end = new CancellationTokenSource();
        TaskCompletionSource shown;
        lock (this._lock)
        {
            if (this._isDisposed)
            {
                return;
            }

            this.TakeOut(effect.Id);
            foreach (var powerUp in effect.PowerUps)
            {
                attributes.AddElement(powerUp.Element, powerUp.Target);
            }

            this._effects.Add(effect.Id, (effect, end));
            shown = this._views.Add(() => this.ShowAsync<IActivateMagicEffectPlugIn>(effect, x => x.ActivateMagicEffectAsync(effect, owner)));
        }

        _ = this.WorkAsync(effect, end.Token);
        _ = this.EndLaterAsync(effect, end.Token);
        await this.WaitForViewsAsync(shown).ConfigureAwait(false);
    }

    /// <summary>Ends an effect before its time.</summary>
    /// <param name="number">The number of the effect.</param>
    /// <returns><c>false</c> if it wasn't active.</returns>
    public async ValueTask<bool> RemoveEffectAsync(short number) => await this.RemoveAsync(x => x.Id == number).ConfigureAwait(false);

    /// <summary>Ends all effects.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClearAllEffectsAsync() => await this.RemoveAsync(_ => true).ConfigureAwait(false);

    /// <summary>Ends the effects which don't outlast a death.</summary>
    /// <returns>The task.</returns>
    public async ValueTask ClearEffectsAfterDeathAsync() => await this.RemoveAsync(x => x.Definition.StopByDeath).ConfigureAwait(false);

    /// <summary>Ends all effects without showing it.</summary>
    public void Dispose()
    {
        lock (this._lock)
        {
            this._isDisposed = true;
            foreach (var number in this._effects.Keys.ToList())
            {
                this.TakeOut(number);
            }
        }
    }

    private async ValueTask<bool> RemoveAsync(Predicate<MagicEffect> condition, bool isTimeOver = false)
    {
        TaskCompletionSource? shown = null;
        lock (this._lock)
        {
            foreach (var effect in this._effects.Values.Select(x => x.Effect).Where(x => condition(x)).ToList())
            {
                this.TakeOut(effect.Id, isTimeOver);
                shown = this._views.Add(() => this.ShowAsync<IDeactivateMagicEffectPlugIn>(effect, x => x.DeactivateMagicEffectAsync(effect, owner)));
            }
        }

        if (shown is null)
        {
            return false;
        }

        await this.WaitForViewsAsync(shown).ConfigureAwait(false);
        return true;
    }

    private void TakeOut(short number, bool isTimeOver = false)
    {
        if (!this._effects.Remove(number, out var entry))
        {
            return;
        }

        foreach (var powerUp in entry.Effect.PowerUps)
        {
            attributes.RemoveElement(powerUp.Element, powerUp.Target);
        }

        if (!isTimeOver)
        {
            // What it wakes up must not run under the lock.
            _ = entry.End.CancelAsync();
        }
    }

    private async ValueTask WaitForViewsAsync(TaskCompletionSource shown)
    {
        this._views.Start();
        await WorkQueue.WaitAsync(shown).ConfigureAwait(false);
    }

    private async ValueTask ShowAsync<TView>(MagicEffect effect, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        if (effect.Definition.InformObservers && owner is IObservable observable)
        {
            await observable.ForEachWorldObserverAsync(action, true).ConfigureAwait(false);
        }
        else if (owner is IWorldObserver observer)
        {
            await observer.InvokeViewPlugInAsync(action).ConfigureAwait(false);
        }
        else
        {
            // Nobody gets to know it.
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

    private async Task EndLaterAsync(MagicEffect effect, CancellationToken cancellationToken)
    {
        try
        {
            await clock.Delay(effect.Duration, cancellationToken).ConfigureAwait(false);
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
