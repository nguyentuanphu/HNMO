// <copyright file="PersistenceTurns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>Helps when the stored data of two players changes together.</summary>
internal static class PersistenceTurns
{
    private static readonly ConditionalWeakTable<object, StrongBox<long>> Ranks = [];
    private static long _lastRank;

    /// <summary>Runs something without what the caller holds, such as its turn to change stored data.</summary>
    /// <param name="action">What has to be done.</param>
    /// <returns>The task.</returns>
    public static Task RunSeparatelyAsync(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.UnsafeQueueUserWorkItem(_ => _ = RunAsync(), null);
        return done.Task;

        async Task RunAsync()
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            finally
            {
                done.SetResult();
            }
        }
    }

    /// <summary>Brings two players into the order in which their turns are taken.</summary>
    /// <param name="player">The one player.</param>
    /// <param name="partner">The other one.</param>
    /// <returns>The players in this order. It's always the same for the same two.</returns>
    public static (Player First, Player Second) Sort(Player player, Player partner)
        => GetRank(player) < GetRank(partner) ? (player, partner) : (partner, player);

    /// <summary>Lets both players leave without a save, because it's unknown what the database has kept.</summary>
    /// <param name="first">The one player.</param>
    /// <param name="second">The other one.</param>
    /// <returns>The task. It must not be awaited by somebody who has the turn of one of them.</returns>
    public static Task DisconnectWithoutSaveAsync(Player first, Player second)
        => Task.WhenAll(
            RunSeparatelyAsync(() => first.DisconnectWithoutSaveAsync().AsTask()),
            RunSeparatelyAsync(() => second.DisconnectWithoutSaveAsync().AsTask()));

    /// <summary>Saves both players after items and money have changed hands. It runs in the turn of both.</summary>
    /// <param name="first">The one player.</param>
    /// <param name="second">The other one.</param>
    /// <param name="toFirst">The items which the first one has got.</param>
    /// <param name="toSecond">The items which the second one has got.</param>
    /// <returns>What became of it. If that's unknown, none of them is saved any more.</returns>
    public static async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
    {
        var result = TradeSaveResult.Unknown;
        try
        {
            result = await first.GameContext.TradeSaver.SaveAsync(first, second, toFirst, toSecond).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The error doesn't tell what is stored.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            first.Logger.LogError(ex, "It's unknown whether a trade was saved.");
        }

        if (result == TradeSaveResult.Unknown)
        {
            // It has to happen within the turns: somebody could already wait to save one of them.
            first.BlockSaves();
            second.BlockSaves();
        }

        return result;
    }

    private static long GetRank(object trader) => Ranks.GetValue(trader, _ => new(Interlocked.Increment(ref _lastRank))).Value;
}
