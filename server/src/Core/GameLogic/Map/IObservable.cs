// <copyright file="IObservable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using Nito.AsyncEx;

/// <summary>
/// Something which can be seen by observers.
/// </summary>
public interface IObservable
{
    /// <summary>Gets everybody who sees it. Use it only under the <see cref="ObserverLock"/>.</summary>
    ISet<IWorldObserver> Observers { get; }

    /// <summary>Gets the lock for <see cref="Observers"/>. Nobody may show something or change the map while holding it.</summary>
    AsyncReaderWriterLock ObserverLock { get; }

    /// <summary>Adds somebody who sees it now.</summary>
    /// <param name="observer">The observer.</param>
    /// <returns>The task.</returns>
    ValueTask AddObserverAsync(IWorldObserver observer);

    /// <summary>Removes somebody who doesn't see it anymore.</summary>
    /// <param name="observer">The observer.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveObserverAsync(IWorldObserver observer);
}
