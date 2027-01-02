// <copyright file="TradeRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.Views.Trade;

/// <summary>
/// Action to request a trade with another player.
/// </summary>
public class TradeRequestAction
{
    private static readonly ConditionalWeakTable<ITrader, StrongBox<long>> LockOrder = new();

    private static long _lockOrderCounter;

    /// <summary>
    /// Requests the trade from the other player.
    /// </summary>
    /// <param name="player">The player who requests the trade.</param>
    /// <param name="partner">The partner which will be requested.</param>
    /// <returns>The success of sending the request to the <paramref name="partner"/>.</returns>
    public async ValueTask<bool> RequestTradeAsync(ITrader player, ITrader partner)
    {
        if (ReferenceEquals(player, partner))
        {
            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        if (player is Player arenaPlayer && await PlugIns.Arena.ArenaRules.RefuseAsync(arenaPlayer, PlugIns.Arena.ArenaRules.Action.Trade).ConfigureAwait(false))
        {
            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        // The bots of a test run live in a world without players, where they try the trade.
        var isTestRun = Bots.TestRuns.BotTestWorld.AreInSameWorld(player, partner);
        if (!isTestRun && (player.IsTemplatePlayer
            || partner.IsTemplatePlayer
            || player is Offline.OfflinePlayer
            || partner is Offline.OfflinePlayer
            || (player is Player requesterBot && Bots.BotFairnessRules.IsBot(requesterBot))
            || (partner is Player partnerBot && Bots.BotFairnessRules.IsBot(partnerBot))))
        {
            player.Logger.LogDebug("This or the requested player is template/bot player, cannot trade.");
            if (player is Player requestingPlayer)
            {
                var partnerPlayer = partner as Player;
                var delay = Bots.BotReplies.GetNaturalRefusalDelay();
                _ = Bots.BotReplies.DeclineAsync(requestingPlayer, partnerPlayer, Bots.BotReplies.Topic.Trade, delay);
            }

            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        var requesterIsTest = player is Player rp && HNMO.Interfaces.TestAccountRegistry.IsTestAccount(rp.Account?.LoginName);
        var partnerIsTest = partner is Player pp && HNMO.Interfaces.TestAccountRegistry.IsTestAccount(pp.Account?.LoginName);
        if (requesterIsTest != partnerIsTest)
        {
            if (player is Player requesterPlayer)
            {
                await requesterPlayer.ShowBlueMessageAsync(requesterPlayer.Culture.TwoLetterISOLanguageName == "vi"
                    ? "Tài khoản thử nghiệm không thể giao dịch với người chơi thật."
                    : "Test accounts cannot trade with real players.").ConfigureAwait(false);
            }

            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        if (TestModeGameSpeed.MustNotExchangeGoods(player as Player, partner as Player))
        {
            await TestModeGameSpeed.ShowExchangeRefusedAsync((Player)player).ConfigureAwait(false);
            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        if (partner is Player targetPlayer && PlugIns.Qol.QolPlugIn.AreRequestsBlocked(targetPlayer))
        {
            if (player is Player requesterPlayer)
            {
                await requesterPlayer.ShowBlueMessageAsync(requesterPlayer.Culture.TwoLetterISOLanguageName == "vi"
                    ? $"{partner.Name} đang tắt nhận lời mời (/requests off)."
                    : $"{partner.Name} has disabled incoming requests (/requests off).").ConfigureAwait(false);
            }

            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        // HNMO's account safety: both traders need their second password (when the admin requires it).
        if (PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext) is { } safety)
        {
            if (player is Player requester && await safety.RefuseAsync(requester, PlugIns.AccountSafety.SafetyAction.Trade).ConfigureAwait(false))
            {
                await SendRefusedAsync(player).ConfigureAwait(false);
                return false;
            }

            if (partner is Player requested && await safety.RefuseAsync(requested, PlugIns.AccountSafety.SafetyAction.Trade).ConfigureAwait(false))
            {
                if (player is Player requesterPlayer)
                {
                    await requesterPlayer.ShowBlueMessageAsync(requesterPlayer.Culture.TwoLetterISOLanguageName == "vi"
                        ? $"{partner.Name} cần nhập mật khẩu cấp 2 trước khi giao dịch."
                        : $"{partner.Name} has to enter their second password before trading.").ConfigureAwait(false);
                }

                await SendRefusedAsync(player).ConfigureAwait(false);
                return false;
            }
        }

        if (!isTestRun && (player.ViewPlugIns.GetPlugIn<IShowTradeRequestPlugIn>() is null || partner.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>() is null))
        {
            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        var (first, second) = InLockOrder(player, partner);
        await using var firstContext = await first.PlayerState.TryBeginAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        await using var secondContext = await second.PlayerState.TryBeginAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        if (!firstContext.Allowed || !secondContext.Allowed)
        {
            firstContext.Allowed = false;
            secondContext.Allowed = false;
            await SendRefusedAsync(player).ConfigureAwait(false);
            return false;
        }

        var session = new TradeSession(player, partner);
        player.TradeSession = session;
        partner.TradeSession = session;
        player.TradingPartner = partner;
        partner.TradingPartner = player;
        await partner.InvokeViewPlugInAsync<IShowTradeRequestPlugIn>(p => p.ShowTradeRequestAsync(player)).ConfigureAwait(false);
        return true;
    }

    private static ValueTask SendRefusedAsync(ITrader player) =>
        player.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(p => p.ShowTradeRequestAnswerAsync(false));

    private static (ITrader First, ITrader Second) InLockOrder(ITrader trader, ITrader partner)
    {
        return LockOrder.GetValue(trader, _ => new StrongBox<long>(Interlocked.Increment(ref _lockOrderCounter))).Value
               < LockOrder.GetValue(partner, _ => new StrongBox<long>(Interlocked.Increment(ref _lockOrderCounter))).Value
            ? (trader, partner)
            : (partner, trader);
    }
}