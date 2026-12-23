// <copyright file="TradeButtonAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Trade;
using Microsoft.Extensions.Logging;

/// <summary>Agrees to a trade, or takes the agreement back. When both agree, the offers change hands.</summary>
public class TradeButtonAction : BaseTradeAction
{
    private enum Outcome
    {
        NotAgreed,
        Success,
        Cancelled,
        NoSpace,
        Unknown,
    }

    /// <summary>Handles the button of a player.</summary>
    /// <param name="trader">The player.</param>
    /// <param name="tradeButtonState">What the player wants. Nobody can press the red button.</param>
    /// <returns>The task.</returns>
    public async ValueTask TradeButtonChangedAsync(ITrader trader, TradeButtonState tradeButtonState)
    {
        if (trader is not Player player || player.TradeSession is not { } session || session.GetPartner(player) is not Player partner)
        {
            return;
        }

        var isChanged = tradeButtonState switch
        {
            TradeButtonState.Checked => await player.PlayerState.TryAdvanceFromAsync([PlayerState.TradeOpened], PlayerState.TradeButtonPressed).ConfigureAwait(false),
            TradeButtonState.Unchecked => await player.PlayerState.TryAdvanceFromAsync([PlayerState.TradeButtonPressed], PlayerState.TradeOpened).ConfigureAwait(false),
            _ => false,
        };
        if (!isChanged)
        {
            return;
        }

        partner.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(tradeButtonState));

        // Somebody can agree again while the last try ends, so it's asked again after each one.
        while (HasAgreed(player) && HasAgreed(partner) && session.TryBeginFinish())
        {
            var outcome = await FinishAsync(player, partner, session).ConfigureAwait(false);
            if (!session.EndFinish(outcome != Outcome.NotAgreed))
            {
                continue;
            }

            await CloseAsync(player, partner, session, outcome).ConfigureAwait(false);
            return;
        }
    }

    private static bool HasAgreed(Player player) => player.PlayerState.CurrentState == PlayerState.TradeButtonPressed;

    private static async ValueTask CloseAsync(Player player, Player partner, TradeSession session, Outcome outcome)
    {
        if (outcome == Outcome.Unknown)
        {
            // They are saved never again, so nothing is given back.
            var leaving = Task.WhenAll(
                RunSeparatelyAsync(() => player.DisconnectWithoutSaveAsync().AsTask()),
                RunSeparatelyAsync(() => partner.DisconnectWithoutSaveAsync().AsTask()));
            if (!player.IsChangingStoredData)
            {
                await leaving.ConfigureAwait(false);
            }

            return;
        }

        var result = outcome switch
        {
            Outcome.Success => TradeResult.Success,
            Outcome.NoSpace => TradeResult.FailedByFullInventory,
            _ => TradeResult.Cancelled,
        };
        await EndAsync(player, session, result).ConfigureAwait(false);
    }

    private static async ValueTask<Outcome> FinishAsync(Player player, Player partner, TradeSession session)
    {
        // Whoever has a turn already can only take the other one. The partner never waits for it, see the base class.
        var (first, second) = player.IsChangingStoredData ? (player, partner) : Sort(player, partner);
        try
        {
            return await first.RunPersistenceExclusiveAsync(
                () => second.RunPersistenceExclusiveAsync(() => ExchangeAsync(first, second, session))).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Both get back what they have offered.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "The trade {Session} failed.", session.SessionId);
            player.ShowMessage(PlayerMessage.UnexpectedErrorDuringClosingTrade);
            partner.ShowMessage(PlayerMessage.UnexpectedErrorDuringClosingTrade);
            return Outcome.Cancelled;
        }
    }

    /// <summary>Exchanges the offers and saves. It runs in the turn of both players.</summary>
    private static async ValueTask<Outcome> ExchangeAsync(Player first, Player second, TradeSession session)
    {
        if (first.TradeSession != session || second.TradeSession != session || !HasAgreed(first) || !HasAgreed(second)
            || first is not { Inventory: { } firstBag, TemporaryStorage: { } firstOffer }
            || second is not { Inventory: { } secondBag, TemporaryStorage: { } secondOffer })
        {
            return Outcome.NotAgreed;
        }

        if (first.SavesDisabled || second.SavesDisabled)
        {
            return Outcome.Cancelled;
        }

        var (firstMoney, secondMoney) = (first.TradingMoney, second.TradingMoney);
        if (!TradeOffer.Finish(new(first.Money, firstMoney), new(second.Money, secondMoney), first.MaximumMoney).Succeeded)
        {
            first.ShowMessage(PlayerMessage.TradeMoneyExceedsMaximum);
            second.ShowMessage(PlayerMessage.TradeMoneyExceedsMaximum);
            return Outcome.Cancelled;
        }

        var (toFirst, toSecond) = (secondOffer.Items, firstOffer.Items);
        var (firstGot, secondGot) = (0, 0);
        var isKept = false;
        try
        {
            if (!await firstBag.TryTakeAllAsync(secondOffer).ConfigureAwait(false) || !await secondBag.TryTakeAllAsync(firstOffer).ConfigureAwait(false))
            {
                return Outcome.NoSpace;
            }

            if (!first.TryAddMoney(secondMoney))
            {
                return Outcome.Cancelled;
            }

            firstGot = secondMoney;
            if (!second.TryAddMoney(firstMoney))
            {
                return Outcome.Cancelled;
            }

            secondGot = firstMoney;
            var saved = await SaveAsync(first, second, toFirst, toSecond).ConfigureAwait(false);
            isKept = saved != TradeSaveResult.NotSaved;
            if (saved == TradeSaveResult.Saved)
            {
                first.ForgetOffer();
                second.ForgetOffer();
                return Outcome.Success;
            }

            if (!isKept)
            {
                return Outcome.Cancelled;
            }

            // It has to happen within the turns: somebody could already wait to save one of them.
            first.BlockSaves();
            second.BlockSaves();
            return Outcome.Unknown;
        }
        finally
        {
            if (!isKept)
            {
                // What each one had before comes back at the end of the trade.
                first.TryRemoveMoney(firstGot);
                second.TryRemoveMoney(secondGot);
                await RemoveAsync(firstBag, toFirst).ConfigureAwait(false);
                await RemoveAsync(secondBag, toSecond).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
    {
        try
        {
            return await first.GameContext.TradeSaver.SaveAsync(first, second, toFirst, toSecond).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The error doesn't tell what is stored.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            first.Logger.LogError(ex, "It's unknown whether a trade was saved.");
            return TradeSaveResult.Unknown;
        }
    }

    private static async ValueTask RemoveAsync(IStorage bag, IEnumerable<Item> items)
    {
        foreach (var item in items)
        {
            await bag.RemoveItemAsync(item).ConfigureAwait(false);
        }
    }
}
