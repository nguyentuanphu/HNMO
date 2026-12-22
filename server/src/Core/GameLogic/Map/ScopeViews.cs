// <copyright file="ScopeViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;

/// <summary>
/// Shows an observer which objects appear and disappear, and keeps the observers of the objects up to date.
/// </summary>
/// <remarks>
/// Unconfirmed: the order in which the kinds of objects are shown. Players come with their own class.
/// </remarks>
internal static class ScopeViews
{
    /// <summary>Shows objects which come into view.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="objects">The objects.</param>
    /// <param name="isNew">If set to <c>true</c>, they are new on the map; otherwise they were elsewhere before.</param>
    /// <returns>The task.</returns>
    public static async ValueTask AppearAsync(IWorldObserver observer, IReadOnlyCollection<ILocateable> objects, bool isNew)
    {
        foreach (var observable in objects.OfType<IObservable>())
        {
            await observable.AddObserverAsync(observer).ConfigureAwait(false);
        }

        if (objects.OfType<NonPlayerCharacter>().ToList() is { Count: > 0 } npcs)
        {
            await observer.InvokeViewPlugInAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync(npcs, isNew)).ConfigureAwait(false);
        }

        if (objects.OfType<DroppedItem>().ToList() is { Count: > 0 } items)
        {
            await observer.InvokeViewPlugInAsync<IShowDroppedItemsPlugIn>(x => x.ShowDroppedItemsAsync(items, isNew)).ConfigureAwait(false);
        }

        foreach (var money in objects.OfType<DroppedMoney>())
        {
            await observer.InvokeViewPlugInAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(money.Id, isNew, money.Amount, money.Position)).ConfigureAwait(false);
        }
    }

    /// <summary>Removes objects from the view.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="objects">The objects.</param>
    /// <returns>The task.</returns>
    public static async ValueTask DisappearAsync(IWorldObserver observer, IReadOnlyCollection<LeavingObject> objects)
    {
        await DetachAsync(observer, objects.Select(x => x.Object)).ConfigureAwait(false);
        if (objects.Where(x => x.Object is NonPlayerCharacter).ToList() is { Count: > 0 } others)
        {
            await observer.InvokeViewPlugInAsync<IObjectsOutOfScopePlugIn>(x => x.ObjectsOutOfScopeAsync(others)).ConfigureAwait(false);
        }

        if (objects.Where(x => x.Object is MapDrop).Select(x => x.Id).ToList() is { Count: > 0 } drops)
        {
            await observer.InvokeViewPlugInAsync<IDroppedItemsDisappearedPlugIn>(x => x.DroppedItemsDisappearedAsync(drops)).ConfigureAwait(false);
        }
    }

    /// <summary>Ends the observation of objects without showing it, because the observer leaves the map.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="objects">The objects.</param>
    /// <returns>The task.</returns>
    public static async ValueTask DetachAsync(IWorldObserver observer, IEnumerable<ILocateable> objects)
    {
        foreach (var observable in objects.OfType<IObservable>())
        {
            await observable.RemoveObserverAsync(observer).ConfigureAwait(false);
        }
    }
}
