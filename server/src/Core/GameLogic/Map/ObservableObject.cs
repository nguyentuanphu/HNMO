// <copyright file="ObservableObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using Nito.AsyncEx;

/// <summary>
/// The base of objects which can be seen.
/// </summary>
public abstract class ObservableObject : IObservable
{
    private int _observerCount;

    /// <inheritdoc />
    public ISet<IWorldObserver> Observers { get; } = new HashSet<IWorldObserver>();

    /// <inheritdoc />
    public AsyncReaderWriterLock ObserverLock { get; } = new();

    /// <summary>Gets a value indicating whether at least one observer currently sees this object.</summary>
    internal bool HasObservers => Volatile.Read(ref this._observerCount) > 0;

    /// <inheritdoc />
    public async ValueTask AddObserverAsync(IWorldObserver observer)
    {
        bool becameObserved;
        using (await this.ObserverLock.WriterLockAsync().ConfigureAwait(false))
        {
            var before = this.Observers.Count;
            this.Observers.Add(observer);
            var after = this.Observers.Count;
            Volatile.Write(ref this._observerCount, after);
            becameObserved = before == 0 && after > 0;
        }

        if (becameObserved)
        {
            this.OnFirstObserverAdded();
        }
    }

    /// <inheritdoc />
    public async ValueTask RemoveObserverAsync(IWorldObserver observer)
    {
        using var writing = await this.ObserverLock.WriterLockAsync().ConfigureAwait(false);
        this.Observers.Remove(observer);
        Volatile.Write(ref this._observerCount, this.Observers.Count);
    }

    /// <summary>Called outside <see cref="ObserverLock"/> when the observer count transitions from 0 to 1.</summary>
    protected virtual void OnFirstObserverAdded()
    {
    }
}
