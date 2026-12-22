// <copyright file="ObservableObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using Nito.AsyncEx;

/// <summary>
/// The base of objects which can be seen.
/// </summary>
public abstract class ObservableObject : IObservable
{
    /// <inheritdoc />
    public ISet<IWorldObserver> Observers { get; } = new HashSet<IWorldObserver>();

    /// <inheritdoc />
    public AsyncReaderWriterLock ObserverLock { get; } = new();

    /// <inheritdoc />
    public async ValueTask AddObserverAsync(IWorldObserver observer)
    {
        using var writing = await this.ObserverLock.WriterLockAsync().ConfigureAwait(false);
        this.Observers.Add(observer);
    }

    /// <inheritdoc />
    public async ValueTask RemoveObserverAsync(IWorldObserver observer)
    {
        using var writing = await this.ObserverLock.WriterLockAsync().ConfigureAwait(false);
        this.Observers.Remove(observer);
    }
}
