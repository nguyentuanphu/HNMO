// <copyright file="BaseTradeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Diagnostics.Metrics;
using HNMO.GameLogic.Views.Trade;

/// <summary>What the actions of a trade have in common.</summary>
/// <remarks>
/// Only one caller ends a trade. Nobody waits for the turn of the other player while having the own one: a purchase or another trade can
/// need both turns at the same moment. What needs both runs separately and takes them in the order of <see cref="PersistenceTurns.Sort"/>.
/// </remarks>
public class BaseTradeAction
{
    /// <summary>The name of the meter for trades.</summary>
    internal const string MeterName = "HNMO.GameLogic.PlayerActions.Trade";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<int> FinishedTrades = Meter.CreateCounter<int>("FinishedTradesCount");
    private static readonly Counter<int> CancelledTrades = Meter.CreateCounter<int>("CancelledTradesCount");

    /// <summary>Withdraws confirmations for both traders (for example after a dropped confirm packet), sends red state to both, and blocks new confirmations for 2 seconds.</summary>
    /// <param name="player">The one player.</param>
    /// <param name="partner">The other one.</param>
    /// <param name="session">The active trade session.</param>
    /// <returns>The task.</returns>
    public static async ValueTask WithdrawConfirmationsAsync(Player player, Player partner, TradeSession session)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(partner);
        ArgumentNullException.ThrowIfNull(session);

        session.StartConfirmationCooldown();
        await ResetAgreementAsync(player, partner).ConfigureAwait(false);
    }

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

    /// <summary>Does something which needs the turns of both players, without having one of them already.</summary>
    /// <param name="player">The player who has caused it.</param>
    /// <param name="action">What has to be done.</param>
    /// <returns>The task. If the player is just changing stored data, it doesn't wait for the action.</returns>
    private protected static async ValueTask RunForBothAsync(Player player, Func<ValueTask> action)
    {
        var running = PersistenceTurns.RunSeparatelyAsync(() => player.RunLoggedAsync(action));
        if (!player.IsChangingStoredData)
        {
            await running.ConfigureAwait(false);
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
            partner = PersistenceTurns.RunSeparatelyAsync(() => other.EndTradeAsync(session, result));
        }

        await player.EndTradeAsync(session, result).ConfigureAwait(false);
        if (!player.IsChangingStoredData)
        {
#pragma warning disable VSTHRD003 // It runs on its own and doesn't need this one.
            await partner.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
    }
}
