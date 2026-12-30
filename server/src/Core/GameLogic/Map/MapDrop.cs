// <copyright file="MapDrop.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// Something which lies on the ground until somebody takes it or its time is over.
/// </summary>
public abstract class MapDrop : ObservableObject, ILocateable, ISupportIdUpdate
{
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _removed = new();
    private readonly TimeSpan _duration;
    private readonly IClock _clock;
    private readonly IReadOnlyCollection<object>? _owners;
    private State _state;
    private bool _isTimeOver;

    /// <summary>Initializes a new instance of the <see cref="MapDrop"/> class.</summary>
    /// <param name="position">The place on the map.</param>
    /// <param name="map">The map.</param>
    /// <param name="duration">The time after which it disappears.</param>
    /// <param name="owners">Those who may take it; <c>null</c> if everybody may.</param>
    /// <param name="clock">The clock; by default the one of the operating system.</param>
    protected MapDrop(Point position, GameMap map, TimeSpan duration, IReadOnlyCollection<object>? owners, IClock? clock)
    {
        this.Position = position;
        this.CurrentMap = map;
        this._owners = owners;
        this._duration = duration;
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Occurs after it has disappeared because its time is over. Nobody has got it.</summary>
    public event AsyncEventHandler? Expired;

    private enum State
    {
        New,
        OnGround,
        Taken,
        Gone,
    }

    /// <inheritdoc cref="ISupportIdUpdate.Id" />
    public ushort Id { get; set; }

    /// <summary>Gets the map.</summary>
    public GameMap CurrentMap { get; }

    /// <inheritdoc />
    GameMap? ILocateable.CurrentMap => this.CurrentMap;

    /// <inheritdoc />
    public Point Position { get; set; }

    /// <summary>Gets those who may take it; <c>null</c> if everybody may. The caller of <see cref="TryTake"/> checks it.</summary>
    public IReadOnlyCollection<object>? Owners => this._clock.UtcNow < this.OwnedUntil ? this._owners : null;

    /// <summary>Gets the time from which everybody may take it; by default the owners stay until it disappears.</summary>
    internal DateTime OwnedUntil { get; init; } = DateTime.MaxValue;

    /// <summary>Gets a value indicating whether it was never on a map.</summary>
    internal bool IsNew => this._state == State.New;

    /// <summary>
    /// Reserves it for the caller, who then removes it from the map or puts it back with <see cref="PutBackAsync"/>.
    /// </summary>
    /// <returns><c>false</c> if somebody else was faster or if it isn't on the ground.</returns>
    /// <remarks>The caller only gets it if <see cref="GameMap.RemoveAsync"/> returns <c>true</c> afterwards.</remarks>
    public bool TryTake() => this.TryChange(State.OnGround, State.Taken);

    /// <summary>Gives it free again. Only whoever got <c>true</c> from <see cref="TryTake"/> may call it. If its time is over, it disappears now.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PutBackAsync()
    {
        this.TryChange(State.Taken, State.OnGround);
        if (this._isTimeOver)
        {
            await this.ExpireAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Is called right before it lies on the map. From then on it can be taken.</summary>
    internal void OnAdded() => this.TryChange(State.New, State.OnGround);

    /// <summary>Is called if there was no place for it on the map.</summary>
    internal void OnNotAdded() => this.TryChange(State.OnGround, State.New);

    /// <summary>Begins its time. It's called without a lock after <see cref="OnAdded"/>.</summary>
    /// <remarks>Unconfirmed: whether the time begins before or after the drop is shown.</remarks>
    internal void StartTime()
    {
        Task delay;
        try
        {
            // Schedule the timer synchronously without capturing caller execution context so drop expiry is immediate on fake clocks and isolated from ambient contexts.
            if (ExecutionContext.IsFlowSuppressed())
            {
                delay = this._clock.Delay(this._duration, this._removed.Token);
            }
            else
            {
                using (ExecutionContext.SuppressFlow())
                {
                    delay = this._clock.Delay(this._duration, this._removed.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Somebody has taken it.
            return;
        }
        catch (Exception exception)
        {
            this.CurrentMap.Logger.LogError(exception, "The time of a drop can't be measured, so it doesn't disappear.");
            return;
        }

#pragma warning disable VSTHRD003 // The lambda only awaits the clock delay started above.
        _ = BackgroundWork.StartAsync(() => this.WaitForEndAsync(delay));
#pragma warning restore VSTHRD003
    }

    /// <summary>Is called when it's removed from the map, or when the game ends.</summary>
    internal void OnRemoved()
    {
        lock (this._lock)
        {
            this._state = State.Gone;
        }

        this._removed.Cancel();
    }

    private async Task WaitForEndAsync(Task delay)
    {
        try
        {
#pragma warning disable VSTHRD003 // It only waits for the clock.
            await delay.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
        catch (OperationCanceledException)
        {
            // Somebody has taken it.
            return;
        }
        catch (Exception exception)
        {
            this.CurrentMap.Logger.LogError(exception, "The time of a drop can't be measured, so it doesn't disappear.");
            return;
        }

        try
        {
            this._isTimeOver = true;
            await this.ExpireAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this.CurrentMap.Logger.LogError(exception, "A plug-in failed at the end of a drop.");
        }
    }

    private async ValueTask ExpireAsync()
    {
        if (this.TryChange(State.OnGround, State.Gone))
        {
            try
            {
                await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
            }
            finally
            {
                await this.Expired.SafeInvokeAsync().ConfigureAwait(false);
            }
        }
    }

    private bool TryChange(State from, State to)
    {
        lock (this._lock)
        {
            if (this._state != from)
            {
                return false;
            }

            this._state = to;
            return true;
        }
    }
}
