// <copyright file="BaseTradeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.Views.Trade;

/// <summary>What the actions of a trade have in common.</summary>
/// <remarks>
/// Only one caller ends a trade, and only this one waits for the turn of the other player. So nobody waits for each other, even if
/// both are just changing their stored data. Whoever accepts a trade also waits for the other one, who can only wait for an answer then.
/// </remarks>
public class BaseTradeAction
{
    private static readonly Meter Meter = new("HNMO.GameLogic.PlayerActions.Trade");
    private static readonly Counter<int> FinishedTrades = Meter.CreateCounter<int>("FinishedTradesCount");
    private static readonly Counter<int> CancelledTrades = Meter.CreateCounter<int>("CancelledTradesCount");
    private static readonly ConditionalWeakTable<object, StrongBox<long>> Ranks = [];
    private static long _lastRank;

    /// <summary>Cancels a trade, unless somebody else has ended it or is just finishing it.</summary>
    /// <param name="player">The one who cancels.</param>
    /// <param name="session">The trade. If the player has another one meanwhile, that one goes on.</param>
    /// <returns>The task.</returns>
    internal static ValueTask CancelTradeAsync(Player player, TradeSession session)
        => session.TryClose() ? EndAsync(player, session, TradeResult.Cancelled) : default;

    /// <summary>Takes back the agreement of both, because an offer has changed.</summary>
    /// <param name="player">The one player.</param>
    /// <param name="partner">The other one.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask ResetAgreementAsync(Player player, Player partner)
    {
        foreach (var trader in new[] { player, partner })
        {
            await trader.PlayerState.TryAdvanceFromAsync([PlayerState.TradeButtonPressed], PlayerState.TradeOpened).ConfigureAwait(false);
            trader.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(TradeButtonState.Red));
        }
    }

    /// <summary>Lets both players go on after the end of their trade.</summary>
    /// <param name="player">The one who has caused it.</param>
    /// <param name="session">The trade, which is closed already.</param>
    /// <param name="result">The result to show; <c>null</c> if nothing is shown.</param>
    /// <returns>The task. If the player is just changing stored data, it doesn't wait for the other one.</returns>
    private protected static async ValueTask EndAsync(Player player, TradeSession session, TradeResult? result)
    {
        (result == TradeResult.Success ? FinishedTrades : CancelledTrades).Add(1);
        var partner = Task.CompletedTask;
        if (session.GetPartner(player) is Player other)
        {
            partner = RunSeparatelyAsync(() => other.EndTradeAsync(session, result));
        }

        await player.EndTradeAsync(session, result).ConfigureAwait(false);
        if (!player.IsChangingStoredData)
        {
#pragma warning disable VSTHRD003 // It runs on its own and doesn't need this one.
            await partner.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Runs something without what the caller holds, such as its turn to change stored data.</summary>
    /// <param name="action">What has to be done.</param>
    /// <returns>The task.</returns>
    private protected static Task RunSeparatelyAsync(Func<Task> action)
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
    private protected static (Player First, Player Second) Sort(Player player, Player partner)
        => GetRank(player) < GetRank(partner) ? (player, partner) : (partner, player);

    private static long GetRank(object trader) => Ranks.GetValue(trader, _ => new(Interlocked.Increment(ref _lastRank))).Value;
}
