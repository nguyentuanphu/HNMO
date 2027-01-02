// <copyright file="TradeCancelAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence;

/// <summary>
/// Action to cancel the trade.
/// </summary>
public class TradeCancelAction : BaseTradeAction
{
    /// <summary>
    /// Cancels the trade.
    /// </summary>
    /// <param name="trader">The trader.</param>
    public async ValueTask CancelTradeAsync(ITrader trader)
    {
        using var loggerScope = (trader as Player)?.Logger.BeginScope(this.GetType());
        var session = trader.TradeSession;
        if (session is null)
        {
            if (trader.TradingPartner is { } legacyPartner
                && ReferenceEquals(legacyPartner.TradingPartner, trader)
                && legacyPartner.TradeSession is null)
            {
                await base.CancelTradeAsync(legacyPartner).ConfigureAwait(false);
                await base.CancelTradeAsync(trader).ConfigureAwait(false);
                await trader.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
                await legacyPartner.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
                return;
            }

            if (trader.PlayerState.CurrentState == PlayerState.TradeRequested
                || trader.PlayerState.CurrentState == PlayerState.TradeOpened
                || trader.PlayerState.CurrentState == PlayerState.TradeButtonPressed)
            {
                await base.CancelTradeAsync(trader).ConfigureAwait(false);
                await trader.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
                return;
            }

            trader.Logger.LogWarning($"Trader {trader?.Name} invoked CancelTrade, but it probably wasn't in a trade (TradeSession = null).");
            if (trader is not null)
            {
                await trader.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
            }

            return;
        }

        var tradingPartner = session.GetPartner(trader);
        if (tradingPartner is null)
        {
            await this.CancelTradeAsync(trader, expectedSession: session).ConfigureAwait(false);
            return;
        }

        if (session.IsCommitting)
        {
            await WaitAndDisconnectIfTimedOutAsync(trader, session).ConfigureAwait(false);
            return;
        }

        if (!session.TryClose())
        {
            if (session.IsCommitting)
            {
                await WaitAndDisconnectIfTimedOutAsync(trader, session).ConfigureAwait(false);
                return;
            }

            if (ReferenceEquals(trader.TradeSession, session))
            {
                await this.CancelTradeAsync(trader, expectedSession: session).ConfigureAwait(false);
            }

            return;
        }

        var cancelledPartner = false;
        if (ReferenceEquals(tradingPartner.TradeSession, session))
        {
            cancelledPartner = await this.CancelTradeAsync(tradingPartner, expectedSession: session).ConfigureAwait(false);
        }

        await this.CancelTradeAsync(trader, expectedSession: session).ConfigureAwait(false);
        await trader.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
        if (cancelledPartner)
        {
            await tradingPartner.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(TradeResult.Cancelled)).ConfigureAwait(false);
        }
    }

    private static async ValueTask WaitAndDisconnectIfTimedOutAsync(ITrader trader, TradeSession session)
    {
        if (!await session.WaitForCommitCompletionAsync(TradeSession.DefaultCommitWaitTimeout).ConfigureAwait(false)
            && trader is Player player)
        {
            player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.Empty);
        }
    }
}