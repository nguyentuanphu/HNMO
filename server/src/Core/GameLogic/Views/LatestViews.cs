// <copyright file="LatestViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

using System.Runtime.CompilerServices;

/// <summary>
/// Shows something which changes all the time. A client which doesn't answer gets nothing new until it does, so that it can't collect
/// more and more.
/// </summary>
internal sealed class LatestViews
{
    private readonly ConditionalWeakTable<Player, TaskCompletionSource> _last = [];

    /// <summary>Shows something, unless the player is still busy with the last one.</summary>
    /// <typeparam name="TView">The kind of view.</typeparam>
    /// <param name="player">The player.</param>
    /// <param name="action">Shows it.</param>
    public void Show<TView>(Player player, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        if (this._last.TryGetValue(player, out var last) && !last.Task.IsCompleted)
        {
            return;
        }

        var queue = MapPresence.Of(player).Views;
        this._last.AddOrUpdate(player, queue.Add(() => player.ShowAsync(action)));
        queue.Start();
    }
}
