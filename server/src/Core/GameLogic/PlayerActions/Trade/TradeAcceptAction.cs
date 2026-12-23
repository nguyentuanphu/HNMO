// <copyright file="TradeAcceptAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using HNMO.GameLogic.Views.Trade;

/// <summary>Answers a player who has asked for a trade.</summary>
public class TradeAcceptAction : BaseTradeAction
{
    /// <summary>Handles the answer. Only the asked one can give it.</summary>
    /// <param name="tradeAccepter">The one who answers.</param>
    /// <param name="accept">Whether the answer is yes.</param>
    /// <returns>The task. If the player is just changing stored data, it doesn't wait until the trade is open.</returns>
    /// <remarks>Unconfirmed: a yes is shown to both, a no only to the one who has asked.</remarks>
    public async ValueTask HandleTradeAcceptAsync(ITrader tradeAccepter, bool accept)
    {
        if (tradeAccepter is not Player player || player.TradeSession is not { } session || session.GetPartner(player) is not Player requester)
        {
            return;
        }

        if (!accept)
        {
            if (session.TryDecline(player))
            {
                requester.Show<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(false));
                await EndAsync(player, session, null).ConfigureAwait(false);
            }

            return;
        }

        if (session.TryBeginAccept(player))
        {
            await RunForBothAsync(player, () => OpenForBothAsync(player, requester, session)).ConfigureAwait(false);
        }
    }

    /// <summary>Opens the trade. It takes one turn after the other, and never both.</summary>
    private static async ValueTask OpenForBothAsync(Player player, Player requester, TradeSession session)
    {
        if (!await player.PrepareTradeAsync(session).ConfigureAwait(false)
            || !await requester.PrepareTradeAsync(session).ConfigureAwait(false)
            || !await OpenAsync(requester, session).ConfigureAwait(false)
            || !await OpenAsync(player, session).ConfigureAwait(false))
        {
            await CancelTradeAsync(player, session).ConfigureAwait(false);
            return;
        }

        requester.Show<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(true));
        player.Show<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(true));
    }

    /// <summary>Opens the trade for one of the two. It ends only within the turn of the player, so the state can't belong to another trade.</summary>
    private static ValueTask<bool> OpenAsync(Player player, TradeSession session)
        => player.RunPersistenceExclusiveAsync(async () => player.TradeSession == session
            && await player.PlayerState.TryAdvanceFromAsync([PlayerState.TradeRequested], PlayerState.TradeOpened).ConfigureAwait(false));
}
