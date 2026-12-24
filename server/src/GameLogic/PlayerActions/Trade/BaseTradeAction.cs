// <copyright file="BaseTradeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Diagnostics.Metrics;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>
/// Action to cancel a trade.
/// </summary>
public class BaseTradeAction
{
    private static readonly Meter TradeMeter = new(MeterName);

    /// <summary>
    /// Gets the name of the meter of this class.
    /// </summary>
    internal static string MeterName => typeof(BaseTradeAction).Namespace ?? nameof(BaseTradeAction);

    /// <summary>
    /// Gets the counter for finished trades.
    /// </summary>
    protected static Counter<int> FinishedTrades { get; } = TradeMeter.CreateCounter<int>("FinishedTradesCount");

    /// <summary>
    /// Gets the counter for cancelled trades.
    /// </summary>
    private static Counter<int> CancelledTrades { get; } = TradeMeter.CreateCounter<int>("CancelledTradesCount");

    /// <summary>
    /// Cancels the trade.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <param name="checkState">If set to <c>true</c>, the player state is checked. Otherwise, it's ignored.</param>
    /// <param name="expectedSession">Optional trade session that <paramref name="trader"/> must still own.</param>
    /// <returns><c>true</c> if the trader's trade state was cancelled; otherwise <c>false</c>.</returns>
    protected async ValueTask<bool> CancelTradeAsync(ITrader trader, bool checkState = true, TradeSession? expectedSession = null)
    {
        CancelledTrades.Add(1);
        await using (var context = await trader.PlayerState.TryBeginAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            if (expectedSession is not null && !ReferenceEquals(trader.TradeSession, expectedSession))
            {
                context.Allowed = false;
                return false;
            }

            if (checkState && !context.Allowed)
            {
                if (expectedSession is not null && ReferenceEquals(trader.TradeSession, expectedSession))
                {
                    this.ResetTradeState(trader, expectedSession, trader.BackupInventory != null);
                }

                return false;
            }

            // Without a backup, the trade never opened: then the temporary storage can only contain items which a crafting
            // dialog could not return, and they must not get lost.
            var wasOpened = trader.BackupInventory != null;
            trader.TradingMoney = 0;
            if (trader.BackupInventory != null)
            {
                trader.Inventory!.Clear();
                trader.BackupInventory.RestoreItemStates();
                foreach (var item in trader.BackupInventory.Items)
                {
                    try
                    {
                        if (!await trader.Inventory.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false)
                            && !await trader.Inventory.AddItemAsync(item).ConfigureAwait(false))
                        {
                            trader.Logger.LogError(
                                "Failed to restore item {item} during trade cancellation for {trader}.",
                                item,
                                trader.Name);
                        }
                    }
                    catch (Exception ex)
                    {
                        trader.Logger.LogError(
                            ex,
                            "Error restoring item {item} during trade cancellation for {trader}.",
                            item,
                            trader.Name);
                    }
                }

                trader.Inventory.ItemStorage.Money = trader.BackupInventory.Money;
                trader.BackupInventory = null;
            }

            this.ResetTradeState(trader, expectedSession, wasOpened);
            return true;
        }
    }

    /// <summary>
    /// Resets the trade.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <param name="expectedSession">Optional trade session that <paramref name="trader"/> must still own.</param>
    /// <param name="clearItems">If set to <c>true</c>, the temporary storage contains the items of the trade and is cleared.</param>
    protected void ResetTradeState(ITrader trader, TradeSession? expectedSession = null, bool clearItems = true)
    {
        if (expectedSession is not null && !ReferenceEquals(trader.TradeSession, expectedSession))
        {
            return;
        }

        trader.TradeSession = null;
        trader.TradingPartner = null;
        trader.BackupInventory = null;
        if (clearItems)
        {
            trader.TemporaryStorage!.Clear();
        }
    }

    /// <summary>
    /// Sends the message to the trader.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <param name="messageKey">The key of the message in <see cref="PlayerMessage"/>.</param>
    protected async ValueTask SendMessageAsync(ITrader trader, string messageKey)
    {
        if (trader is Player player)
        {
            try
            {
                await player.ShowLocalizedBlueMessageAsync(messageKey).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                trader.Logger.LogError(ex, "Error sending a message");
            }
        }
    }
}
