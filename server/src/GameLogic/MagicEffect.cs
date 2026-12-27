// <copyright file="MagicEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// A magic effect, usually given by an applied skill or consumed item.
/// </summary>
public class MagicEffect : AsyncDisposable
{
    private readonly Timer _finishTimer;
    private readonly Lock _timerSync = new();
    private long _finishAtTimestamp;
    private bool _timerDisposed;
    private volatile bool _isTimedOut;

    /// <summary>
    /// Gets or sets the longest period of the timer. A <see cref="System.Threading.Timer"/> period is at most
    /// <see cref="int.MaxValue"/> milliseconds (about 24.8 days); a longer effect re-arms its timer until its time is
    /// over. Changed by tests only.
    /// </summary>
    internal static TimeSpan MaximumTimerPeriod { get; set; } = TimeSpan.FromMilliseconds(int.MaxValue);

    /// <summary>
    /// Initializes a new instance of the <see cref="MagicEffect"/> class.
    /// </summary>
    /// <param name="powerUp">The power up.</param>
    /// <param name="definition">The definition.</param>
    /// <param name="duration">The duration.</param>
    public MagicEffect(IElement powerUp, MagicEffectDefinition definition, TimeSpan duration)
        : this(
            duration,
            definition,
            definition.PowerUpDefinitions
                .Select(def => new ElementWithTarget(powerUp, def.TargetAttribute ?? throw new InvalidOperationException($"MagicEffectDefinition {definition.GetId()} has no target attribute.")))
                .ToArray())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MagicEffect"/> class.
    /// </summary>
    /// <param name="duration">The duration.</param>
    /// <param name="definition">The definition.</param>
    /// <param name="powerUps">The power ups.</param>
    public MagicEffect(TimeSpan duration, MagicEffectDefinition definition, params ElementWithTarget[] powerUps)
    {
        this.PowerUpElements = powerUps;
        this.Definition = definition;
        this.Duration = duration;
        this._finishAtTimestamp = GetTimestampAfter(duration);
        this._finishTimer = new Timer(this.OnTimerTimeout, null, TimerPeriod(duration), Timeout.Infinite);
    }

    /// <summary>
    /// Occurs when the effect has been timed out.
    /// </summary>
    public event AsyncEventHandler<MagicEffect>? EffectTimeOut;

    /// <summary>
    /// Gets the identifier of the effect.
    /// </summary>
    public short Id => this.Definition.Number;

    /// <summary>
    /// Gets or sets the duration of the effect.
    /// </summary>
    public TimeSpan Duration { get; set; }

    /// <summary>
    /// Gets the time remaining before the effect times out.
    /// </summary>
    public TimeSpan TimeLeft
    {
        get
        {
            var remainingTicks = Interlocked.Read(ref this._finishAtTimestamp) - Stopwatch.GetTimestamp();
            return remainingTicks > 0
                ? TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency)
                : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Gets the value.
    /// </summary>
    public float Value
    {
        get
        {
            if (!this.PowerUpElements.Any())
            {
                return 0;
            }

            return this.PowerUpElements.First().Element.Value;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the effect is kept across a logout and a server restart, with the rest of its
    /// time (see <see cref="TimedEffectPersistence"/>). It's set for the timed effects of consumed items, like elixirs,
    /// seals and scrolls.
    /// </summary>
    public bool KeepsAcrossLogout { get; init; }

    /// <summary>
    /// Gets a value indicating whether the effect was bought for a time in the cash shop. It stays until its time is
    /// over: a death doesn't end it, and an effect which wasn't bought doesn't replace or change it.
    /// </summary>
    public bool IsPurchased { get; init; }

    /// <summary>
    /// Gets or sets the power up elements.
    /// </summary>
    public IEnumerable<ElementWithTarget> PowerUpElements { get; set; }

    /// <summary>
    /// Gets the definition.
    /// </summary>
    public MagicEffectDefinition Definition { get; }

    /// <summary>
    /// Gets a value indicating whether the time of the effect is over and its removal has begun. From then on it can't
    /// be renewed anymore: who wants to renew it has to replace it by a new effect.
    /// </summary>
    internal bool IsTimedOut => this._isTimedOut;

    /// <summary>
    /// Resets the timer.
    /// </summary>
    public void ResetTimer()
    {
        if (!this.TryResetTimer())
        {
            throw new ObjectDisposedException(nameof(MagicEffect));
        }
    }

    /// <summary>
    /// Attempts to reset the timer if the effect has not timed out, been disposed or started disposing.
    /// </summary>
    /// <returns><see langword="true"/> if the timer was reset; otherwise <see langword="false"/>.</returns>
    internal bool TryResetTimer()
    {
        lock (this._timerSync)
        {
            if (this._isTimedOut || this.IsDisposed || this.IsDisposing || this._timerDisposed)
            {
                return false;
            }

            this.ChangeTimer(this.Duration);
            return true;
        }
    }

    /// <summary>
    /// Decreases the timer by a given amount of <paramref name="seconds"/>.
    /// </summary>
    /// <param name="seconds">The seconds to decrease the timer for.</param>
    public void DecreaseTimer(int seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);

        if (!this.TryDecreaseTimer(seconds, skipExpired: false))
        {
            throw new ObjectDisposedException(nameof(MagicEffect));
        }
    }

    /// <summary>
    /// Attempts to decrease the timer by a given amount of <paramref name="seconds"/>, skipping disposed, disposing, or already expired effects.
    /// </summary>
    /// <param name="seconds">The seconds to decrease the timer for.</param>
    /// <returns><see langword="true"/> if the timer was shortened; otherwise <see langword="false"/>.</returns>
    internal bool TryDecreaseTimer(int seconds)
        => this.TryDecreaseTimer(seconds, skipExpired: true);

    private bool TryDecreaseTimer(int seconds, bool skipExpired)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);

        lock (this._timerSync)
        {
            if (this._isTimedOut || this.IsDisposed || this.IsDisposing || this._timerDisposed)
            {
                return false;
            }

            var remainingTicks = Interlocked.Read(ref this._finishAtTimestamp) - Stopwatch.GetTimestamp();
            if (skipExpired && remainingTicks <= 0)
            {
                return false;
            }

            var remainingTime = remainingTicks > 0
                ? TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency)
                : TimeSpan.Zero;
            var shortenedTime = remainingTime - TimeSpan.FromSeconds(seconds);
            this.ChangeTimer(shortenedTime > TimeSpan.Zero ? shortenedTime : TimeSpan.Zero);
            return true;
        }
    }

    /// <summary>
    /// Removes the effect after its time is over.
    /// </summary>
    protected virtual ValueTask RemoveAfterTimeOutAsync() => this.DisposeAsync();

    /// <inheritdoc/>
    protected override async ValueTask DisposeAsyncCore()
    {
        bool shouldDisposeTimer = false;
        lock (this._timerSync)
        {
            if (!this._timerDisposed)
            {
                this._timerDisposed = true;
                shouldDisposeTimer = true;
            }
        }

        if (shouldDisposeTimer)
        {
            await this._finishTimer.DisposeAsync().ConfigureAwait(false);
        }

        await this.OnEffectTimeOutAsync().ConfigureAwait(false);
        this.EffectTimeOut = null;

        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    private static int TimerPeriod(TimeSpan duration)
    {
        var maximum = MaximumTimerPeriod;
        var period = duration < maximum ? duration : maximum;
        return period > TimeSpan.Zero ? (int)Math.Ceiling(period.TotalMilliseconds) : 0;
    }

    private static long GetTimestampAfter(TimeSpan duration)
    {
        return Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnTimerTimeout(object? state)
    {
        try
        {
            lock (this._timerSync)
            {
                // A long effect: one period of the timer is over, but not the effect.
                var left = this.TimeLeft;
                if (!this.IsDisposed && !this.IsDisposing && !this._timerDisposed && left > TimeSpan.Zero)
                {
                    this._finishTimer.Change(TimerPeriod(left), Timeout.Infinite);
                    return;
                }

                // Decided while holding the lock: a renewal either came before and is seen above, or finds the effect
                // timed out and replaces it. It can't renew an effect which is removed right after.
                this._isTimedOut = true;
            }

            await this.RemoveAfterTimeOutAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"MagicEffect timeout callback failed: {ex}");
        }
    }

    private async ValueTask OnEffectTimeOutAsync()
    {
        try
        {
            if (this.EffectTimeOut is { } eventHandler)
            {
                await eventHandler(this).ConfigureAwait(false);
            }

            if (!this.IsDisposed && !this.IsDisposing)
            {
                await this.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError($"MagicEffect timeout callback failed: {ex}");
        }
    }

    private void ChangeTimer(TimeSpan duration)
    {
        Interlocked.Exchange(ref this._finishAtTimestamp, GetTimestampAfter(duration));
        this._finishTimer.Change(TimerPeriod(duration), Timeout.Infinite);
    }

    /// <summary>
    /// Holds the element containing the boost value with its target attribute.
    /// </summary>
    public class ElementWithTarget
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ElementWithTarget"/> class.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="target">The target attribute.</param>
        public ElementWithTarget(IElement element, AttributeDefinition target)
        {
            this.Element = element;
            this.Target = target;
        }

        /// <summary>
        /// Gets the element containing the boost value.
        /// </summary>
        public IElement Element { get; }

        /// <summary>
        /// Gets the target attribute.
        /// </summary>
        public AttributeDefinition Target { get; }
    }
}