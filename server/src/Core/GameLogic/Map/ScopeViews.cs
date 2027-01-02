// <copyright file="ScopeViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;

/// <summary>
/// Shows an observer which objects appear and disappear.
/// </summary>
/// <remarks>
/// Only the queue of the observer uses it.
/// Unconfirmed: the order in which the kinds of objects are shown, and that only objects which are new on the map are
/// shown as new, not the ones which come into view by moving. Players come with their own class.
/// </remarks>
internal static class ScopeViews
{
    /// <summary>Shows objects which come into view.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="objects">The objects.</param>
    /// <param name="notShown">The numbers of objects which the observer never got to see, although they were near.</param>
    /// <param name="isNew">If set to <c>true</c>, they are new on the map; otherwise they were elsewhere before.</param>
    /// <returns>The task.</returns>
    public static async ValueTask AppearAsync(IWorldObserver observer, IReadOnlyCollection<NumberedObject> objects, ISet<ushort> notShown, bool isNew)
    {
        // What has already left the map again would be shown with a wrong number. Unconfirmed: a dead monster isn't shown to
        // those who come to it, because this view has no way to say that it's dead. They see it when it comes back.
        var current = new List<ILocateable>();
        foreach (var obj in objects)
        {
            if (obj.IsCurrent && !(obj.Object is NonPlayerCharacter npc && (obj.WasDead || npc.IsHidden)))
            {
                current.Add(obj.Object);
            }
            else
            {
                notShown.Add(obj.Id);
            }
        }

        if (current.OfType<Player>().ToList() is { Count: > 0 } players)
        {
            await observer.ShowAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync(players, isNew)).ConfigureAwait(false);
            foreach (var player in players)
            {
                if (player == observer)
                {
                    continue;
                }

                foreach (var effect in player.MagicEffectList.VisibleEffects)
                {
                    await observer.ShowAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, player)).ConfigureAwait(false);
                }
            }
        }

        if (current.OfType<NonPlayerCharacter>().ToList() is { Count: > 0 } npcs)
        {
            await observer.ShowAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync(npcs, isNew)).ConfigureAwait(false);
            foreach (var npc in npcs)
            {
                if (npc is not AttackableNpcBase attackable)
                {
                    continue;
                }

                foreach (var effect in attackable.MagicEffectList.VisibleEffects)
                {
                    await observer.ShowAsync<IActivateMagicEffectPlugIn>(x => x.ActivateMagicEffectAsync(effect, attackable)).ConfigureAwait(false);
                }
            }
        }

        if (current.OfType<DroppedItem>().ToList() is { Count: > 0 } items)
        {
            await observer.ShowAsync<IShowDroppedItemsPlugIn>(x => x.ShowDroppedItemsAsync(items, isNew)).ConfigureAwait(false);
        }

        foreach (var money in current.OfType<DroppedMoney>())
        {
            await observer.ShowAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(money.Id, isNew, money.Amount, money.Position)).ConfigureAwait(false);
        }
    }

    /// <summary>Removes objects from the view.</summary>
    /// <param name="observer">The observer.</param>
    /// <param name="objects">The objects.</param>
    /// <param name="notShown">The numbers of objects which the observer never got to see, although they were near.</param>
    /// <returns>The task.</returns>
    public static async ValueTask DisappearAsync(IWorldObserver observer, IReadOnlyCollection<NumberedObject> objects, ISet<ushort> notShown)
    {
        var shown = objects.Where(x => !notShown.Remove(x.Id)).ToList();
        if (shown.Where(x => x.Object is NonPlayerCharacter or Player).ToList() is { Count: > 0 } others)
        {
            await observer.ShowAsync<IObjectsOutOfScopePlugIn>(x => x.ObjectsOutOfScopeAsync(others)).ConfigureAwait(false);
        }

        if (shown.Where(x => x.Object is MapDrop).Select(x => x.Id).ToList() is { Count: > 0 } drops)
        {
            await observer.ShowAsync<IDroppedItemsDisappearedPlugIn>(x => x.DroppedItemsDisappearedAsync(drops)).ConfigureAwait(false);
        }
    }
}
