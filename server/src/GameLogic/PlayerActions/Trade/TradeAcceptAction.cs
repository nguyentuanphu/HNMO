// <copyright file="TradeAcceptAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using HNMO.GameLogic.Views.Trade;

/// <summary>
/// Action to accept the trade.
/// </summary>
public class TradeAcceptAction : BaseTradeAction
{
    /// <summary>
    /// Handles the trade request answer.
    /// </summary>
    /// <param name="tradeAccepter">The trader which answers the trade request.</param>
    /// <param name="accept">Indicates if the trader accepted the trade request.</param>
    public async ValueTask HandleTradeAcceptAsync(ITrader tradeAccepter, bool accept)
    {
        var session = tradeAccepter.TradeSession;
        if (session is null)
        {
            if (tradeAccepter.PlayerState.CurrentState == PlayerState.TradeRequested)
            {
                await this.CancelTradeAsync(tradeAccepter).ConfigureAwait(false);
            }

            if (tradeAccepter.PlayerState.CurrentState != PlayerState.TradeOpened
                && tradeAccepter.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
            {
                await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
            }

            return;
        }

        if (!ReferenceEquals(session.InvitedTarget, tradeAccepter))
        {
            tradeAccepter.Logger.LogWarning("Trader {Trader} attempted to answer trade session {SessionId} without being the invited target.", tradeAccepter.Name, session.SessionId);
            if (tradeAccepter.PlayerState.CurrentState != PlayerState.TradeOpened
                && tradeAccepter.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
            {
                await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
            }

            return;
        }

        var tradePartner = session.Requester;
        if (accept && TestModeGameSpeed.MustNotExchangeGoods(tradeAccepter as Player, tradePartner as Player))
        {
            // i230: the speed-up was used after the request.
            await TestModeGameSpeed.ShowExchangeRefusedAsync((Player)tradeAccepter).ConfigureAwait(false);
            accept = false;
        }

        if (accept)
        {
            if (!session.TryBeginAccept(tradeAccepter))
            {
                if (tradeAccepter.PlayerState.CurrentState != PlayerState.TradeOpened
                    && tradeAccepter.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
                {
                    await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
                }

                return;
            }

            try
            {
                await this.PrepareTradeAsync(tradeAccepter).ConfigureAwait(false);
                await this.PrepareTradeAsync(tradePartner).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                tradeAccepter.Logger.LogError(ex, "Error while preparing a trade between {tradeAccepter} and {tradePartner}", tradeAccepter, tradePartner);
                await this.CancelSessionAsync(session).ConfigureAwait(false);
                await NotifyCancelledAsync(tradePartner, session).ConfigureAwait(false);
                await NotifyCancelledAsync(tradeAccepter, session).ConfigureAwait(false);
                return;
            }

            if (session.IsClosed
                || !ReferenceEquals(tradeAccepter.TradeSession, session)
                || !ReferenceEquals(tradePartner.TradeSession, session))
            {
                await this.CancelSessionAsync(session).ConfigureAwait(false);
                return;
            }

            if (!await tradeAccepter.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false)
                || !await tradePartner.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false))
            {
                await this.CancelSessionAsync(session).ConfigureAwait(false);
                await NotifyCancelledAsync(tradePartner, session).ConfigureAwait(false);
                await NotifyCancelledAsync(tradeAccepter, session).ConfigureAwait(false);
                return;
            }

            await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(true)).ConfigureAwait(false);
            await tradePartner.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(true)).ConfigureAwait(false);
        }
        else
        {
            if (!session.TryDecline(tradeAccepter))
            {
                if (tradeAccepter.PlayerState.CurrentState != PlayerState.TradeOpened
                    && tradeAccepter.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
                {
                    await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
                }

                return;
            }

            var partnerInSession = ReferenceEquals(tradePartner.TradeSession, session);
            if (partnerInSession)
            {
                await this.CancelTradeAsync(tradePartner, expectedSession: session).ConfigureAwait(false);
                await tradePartner.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
            }

            if (ReferenceEquals(tradeAccepter.TradeSession, session))
            {
                await this.CancelTradeAsync(tradeAccepter, expectedSession: session).ConfigureAwait(false);
                await tradeAccepter.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Prepares the trade state (saves progress, clears temporary storage, and captures inventory backup)
    /// before the trader transitions to <see cref="PlayerState.TradeOpened"/>.
    /// </summary>
    /// <param name="trader">Trader for which the trade should be prepared.</param>
    /// <returns>A task.</returns>
    /// <remarks>
    /// It runs under the trader's own persistence lock, so the backup never holds a half finished change of the bag or the money.
    /// The save took the lock of both traders before, one after the other, so the order of the locks is the same.
    /// </remarks>
    internal ValueTask PrepareTradeAsync(ITrader trader)
        => trader is Player player
            ? player.RunPersistenceExclusiveAsync(() => PrepareTradeCoreAsync(trader))
            : PrepareTradeCoreAsync(trader);

    private static async ValueTask PrepareTradeCoreAsync(ITrader trader)
    {
        // first make sure that all items which could be transferred are already present in the database
        await trader.SaveProgressAsync().ConfigureAwait(false);

        // Items which another window (e.g. the chaos machine) left in the temporary storage go back to
        // the inventory first. The trade uses the same storage, so they would be offered in the trade,
        // and lost when it is cancelled, because a cancel restores the inventory backup made below.
        if (trader.TemporaryStorage is { } temporaryStorage
            && temporaryStorage.Items.Any()
            && !await trader.Inventory!.TryTakeAllAsync(temporaryStorage).ConfigureAwait(false))
        {
            if (trader is Player player)
            {
                await TemporaryStorageReturner.ReturnAfterDialogAsync(player).ConfigureAwait(false);
            }

            if (temporaryStorage.Items.Any())
            {
                // The trade is cancelled before it opens, which keeps the items in the temporary storage.
                throw new InvalidOperationException($"The items of the temporary storage of {trader.Name} could not be returned to the inventory before opening a trade.");
            }
        }

        trader.BackupInventory = new BackupItemStorage(trader.Inventory!.ItemStorage);
        trader.TradingMoney = 0;
    }

    private static ValueTask NotifyCancelledAsync(ITrader trader, TradeSession session)
    {
        if (trader.TradeSession is null || ReferenceEquals(trader.TradeSession, session))
        {
            return trader.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false));
        }

        return ValueTask.CompletedTask;
    }

    private async ValueTask CancelSessionAsync(TradeSession session)
    {
        session.TryClose();
        if (ReferenceEquals(session.InvitedTarget.TradeSession, session))
        {
            await this.CancelTradeAsync(session.InvitedTarget, expectedSession: session).ConfigureAwait(false);
        }

        if (ReferenceEquals(session.Requester.TradeSession, session))
        {
            await this.CancelTradeAsync(session.Requester, expectedSession: session).ConfigureAwait(false);
        }
    }
}