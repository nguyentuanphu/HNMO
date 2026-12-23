// <copyright file="OnDemandElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// An element which listens to its sources only as long as somebody listens to it.
/// </summary>
/// <remarks>
/// Many elements are made for a single skill cast, while their sources (the attributes of a player, the values of the
/// game configuration) live much longer. An element which listened from its creation on would be kept by its sources,
/// and every cast would leave some more behind.
/// </remarks>
public abstract class OnDemandElement : IElement, IDisposable
{
    private readonly object _listenerLock = new();

    private EventHandler? _valueChanged;

    /// <summary>The last value, when the element is disposed.</summary>
    private float? _lastValue;

    private bool _isDisposed;

    /// <inheritdoc />
    public event EventHandler? ValueChanged
    {
        add
        {
            lock (this._listenerLock)
            {
                var isFirst = this._valueChanged is null;
                this._valueChanged += value;
                if (isFirst && this._valueChanged is not null && !this._isDisposed)
                {
                    this.StartListening();
                }
            }
        }

        remove
        {
            lock (this._listenerLock)
            {
                var hadListeners = this._valueChanged is not null;
                this._valueChanged -= value;
                if (hadListeners && this._valueChanged is null && !this._isDisposed)
                {
                    this.StopListening();
                }
            }
        }
    }

    /// <inheritdoc />
    public float Value => this._lastValue ?? this.CalculateValue();

    /// <inheritdoc />
    public abstract AggregateType AggregateType { get; }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"{this.Value} ({this.AggregateType})";
    }

    /// <summary>
    /// Lets go of the sources for good and keeps the last value. A buff which is still active at another player when its
    /// caster leaves the game keeps its strength this way.
    /// </summary>
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Lets go of the sources, see <see cref="Dispose()"/>.
    /// </summary>
    /// <param name="disposing"><c>true</c> to release managed resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        lock (this._listenerLock)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._lastValue = this.CalculateValue();
            this._isDisposed = true;
            if (this._valueChanged is not null)
            {
                this.StopListening();
            }
        }
    }

    /// <summary>
    /// Calculates the current value from the sources.
    /// </summary>
    /// <returns>The value.</returns>
    protected abstract float CalculateValue();

    /// <summary>
    /// Subscribes to the sources. Called for the first listener.
    /// </summary>
    protected abstract void StartListening();

    /// <summary>
    /// Unsubscribes from the sources. Called when the last listener is gone.
    /// </summary>
    protected abstract void StopListening();

    /// <summary>
    /// Tells the listeners that a source changed.
    /// </summary>
    /// <param name="sender">The source.</param>
    /// <param name="e">The event arguments.</param>
    protected void OnSourceChanged(object? sender, EventArgs e) => this._valueChanged?.Invoke(this, EventArgs.Empty);
}
