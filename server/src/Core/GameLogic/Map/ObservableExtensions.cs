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
    /// Shows something to an observer. Nothing happens if their client doesn't know this view.
    /// </summary>
    /// <remarks>
    /// An error of a client must not stop the game. It's logged if the observer has a log; otherwise the caller gets it.
    /// </remarks>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="observer">The observer.</param>
    /// <param name="action">Uses the view.</param>
    /// <returns>The task.</returns>
    public static async ValueTask InvokeViewPlugInAsync<TView>(this IWorldObserver observer, Func<TView, ValueTask> action)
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

    /// <summary>
    /// Shows something to everybody who sees an object. An error at one observer doesn't keep it from the others.
    /// </summary>
    /// <typeparam name="TView">The view.</typeparam>
    /// <param name="observable">The object.</param>
    /// <param name="action">Uses the view.</param>
    /// <param name="includeThis">If set to <c>true</c>, the object is told too, if it's an observer.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ForEachWorldObserverAsync<TView>(this IObservable observable, Func<TView, ValueTask> action, bool includeThis)
        where TView : class, IViewPlugIn
    {
        IWorldObserver[] observers;
        using (await observable.ObserverLock.ReaderLockAsync().ConfigureAwait(false))
        {
            observers = [.. observable.Observers];
        }

        List<Exception>? errors = null;
        foreach (var observer in observers)
        {
            if (!includeThis && ReferenceEquals(observer, observable))
            {
                continue;
            }

            try
            {
                await observer.InvokeViewPlugInAsync(action).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                (errors ??= []).Add(exception);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }
}
