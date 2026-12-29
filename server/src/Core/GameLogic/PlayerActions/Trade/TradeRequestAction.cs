// <copyright file="TradeRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using HNMO.GameLogic.Views.Trade;

/// <summary>Asks another player for a trade.</summary>
/// <remarks>
/// Missing until their parts are there: accounts for tests, which can't trade with others, players who don't want any requests, and the lock for the
/// safety of the account of the other player.
/// </remarks>
public class TradeRequestAction : BaseTradeAction
{
    /// <summary>Asks a player. The distance doesn't matter, and the question doesn't end by itself.</summary>
    /// <param name="player">The one who asks.</param>
    /// <param name="partner">The one who is asked.</param>
    /// <returns><c>false</c> if it's not possible now.</returns>
    public async ValueTask<bool> RequestTradeAsync(ITrader player, ITrader partner)
    {
        if (ReferenceEquals(player, partner) || player is not Player requester || partner is not Player receiver)
        {
            return false;
        }

        var restrictions = requester.GameContext.Restrictions;
        if (await restrictions.RefuseInRealmAsync(requester, RestrictedAction.Trade).ConfigureAwait(false)
            || CannotTrade(requester)
            || CannotTrade(receiver))
        {
            return false;
        }

        if (PlugIns.QolPlugIn.Find(requester.GameContext)?.IsBlockingRequests(receiver) is true)
        {
            requester.ShowMessage(() => requester.GetText(
                $"{receiver.Name} is not accepting requests right now.",
                $"{receiver.Name} hiện đang tắt nhận lời mời."));
            return false;
        }

        if (restrictions.IsTestAccount(requester.Account) != restrictions.IsTestAccount(receiver.Account))
        {
            requester.ShowMessage(() => requester.GetText("Test accounts cannot trade with real players.", "Tài khoản thử nghiệm không thể giao dịch với người chơi thật."));
            return false;
        }

        if (await restrictions.RefuseLockedAsync(requester, RestrictedAction.Trade, null).ConfigureAwait(false))
        {
            return false;
        }

        if (restrictions.IsLocked(receiver, RestrictedAction.Trade))
        {
            requester.ShowMessage(() => requester.GetText($"{receiver.Name} has to enter their second password before trading.", $"{receiver.Name} cần nhập mật khẩu cấp 2 trước khi giao dịch."));
            return false;
        }

        var (first, second) = PersistenceTurns.Sort(requester, receiver);
        if (!await first.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false))
        {
            return false;
        }

        if (!await second.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false))
        {
            await first.PlayerState.TryAdvanceFromAsync([PlayerState.TradeRequested], PlayerState.EnteredWorld).ConfigureAwait(false);
            return false;
        }

        // Whoever leaves changes the state first and looks for a trade afterwards. So one of both sees the other.
        var session = new TradeSession(requester, receiver, requester.GameContext.Clock);
        requester.TradeSession = session;
        receiver.TradeSession = session;
        if (requester.PlayerState.CurrentState != PlayerState.TradeRequested || receiver.PlayerState.CurrentState != PlayerState.TradeRequested)
        {
            await CancelTradeAsync(requester, session).ConfigureAwait(false);
            return false;
        }

        receiver.Show<IShowTradeRequestPlugIn>(x => x.ShowTradeRequestAsync(requester));
        return true;
    }

    /// <summary>Checks for somebody whose items aren't real, or who can't answer.</summary>
    private static bool CannotTrade(Player player) => player.IsTemplatePlayer || player.Account?.IsBot is true || player.GameContext.DuelRules.IsUnattended(player);
}
