// <copyright file="ObservableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Core.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Shows something to observers.
/// </summary>
public static class ObservableExtensions
{
    /// <summary>
    /// Shows something to an observer, after everything which was shown before. Inside of a view of the same observer, it
    /// belongs to this view and is shown at once. Nothing happens if their client doesn't know this view.
    /// </summary>
    /// <remarks>
    /// An error of a client must not stop the game. It's logged if the observer has a log; otherwise the caller gets it.
    /// </remarks>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="observer">The observer.</param>
    /// <param name="action">Uses the view.</param>
    /// <returns>A task which ends when it was shown. Inside of a view of somebody else it doesn't wait for that.</returns>
    public static async ValueTask InvokeViewPlugInAsync<TView>(this IWorldObserver observer, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        var queue = MapPresence.Of(observer).Views;
        if (queue.IsCaller)
        {
            await observer.ShowAsync(action).ConfigureAwait(false);
            return;
        }

        var done = queue.Add(() => observer.ShowAsync(action));
        queue.Start();
        await WorkQueue.WaitAsync(done).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows something to everybody who sees an object. It doesn't wait for their clients, so that one of them can't hold
    /// up the others. If the object is an observer and leaves the map, others who weren't told until then aren't told anymore,
    /// because the object doesn't have its number anymore. Its own client doesn't need the number and is still told.
    /// </summary>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="observable">The object.</param>
    /// <param name="action">Uses the view.</param>
    /// <param name="includeThis">If set to <c>true</c>, the object is told too, if it's an observer.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ForEachWorldObserverAsync<TView>(this IObservable observable, Func<TView, ValueTask> action, bool includeThis)
        where TView : class, IViewPlugIn
    {
        // It's read before the observers. If the object leaves in between, it's either still the right number or 0 at once.
        var numbered = observable is ILocateable obj ? new NumberedObject(obj) : null;
        var observers = await observable.GetObserversAsync().ConfigureAwait(false);
        if (includeThis && observable is IWorldObserver self)
        {
            observers.Add(self);
        }

        foreach (var observer in observers)
        {
            var queue = MapPresence.Of(observer).Views;
            queue.Add(() => observer == observable || numbered is null or { IsCurrent: true } ? observer.ShowAsync(action) : default);
            queue.Start();
        }
    }

    /// <summary>Determines whether somebody sees an object at this moment.</summary>
    /// <param name="observable">The object.</param>
    /// <param name="observer">The observer.</param>
    /// <returns><c>true</c>, if it's seen.</returns>
    public static async ValueTask<bool> IsObservedByAsync(this IObservable observable, IWorldObserver observer)
        => (await observable.GetObserversAsync().ConfigureAwait(false)).Contains(observer);

    /// <summary>Gets the others who see an object at this moment.</summary>
    /// <param name="observable">The object.</param>
    /// <returns>The observers.</returns>
    internal static async ValueTask<List<IWorldObserver>> GetObserversAsync(this IObservable observable)
    {
        using (await observable.ObserverLock.ReaderLockAsync().ConfigureAwait(false))
        {
            return [.. observable.Observers.Where(x => x != observable)];
        }
    }

    /// <summary>Shows something at once. Only the queue of the observer may use it.</summary>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="observer">The observer.</param>
    /// <param name="action">Uses the view.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask ShowAsync<TView>(this IWorldObserver observer, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        try
        {
            if (observer.ViewPlugIns.GetPlugIn<TView>() is { } view)
            {
                await action(view).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (observer is ILoggerOwner)
        {
            ((ILoggerOwner)observer).Logger.LogError(exception, "The view {View} failed.", typeof(TView).Name);
        }
    }
}
