// <copyright file="TradeButtonAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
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
    /// <returns>The task. If the player is just changing stored data, it doesn't wait for the exchange.</returns>
    public async ValueTask TradeButtonChangedAsync(ITrader trader, TradeButtonState tradeButtonState)
    {
        if (trader is not Player player || player.TradeSession is not { } session || session.GetPartner(player) is not Player partner)
        {
            return;
        }

        if (tradeButtonState == TradeButtonState.Checked && session.IsConfirmationBlocked())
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

        if (tradeButtonState == TradeButtonState.Unchecked)
        {
            session.StartConfirmationCooldown();
        }

        partner.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(tradeButtonState));

        // Guard crossing confirm + partner withdrawal: ensure the withdrawn partner sees our current Checked state.
        if (tradeButtonState == TradeButtonState.Unchecked && HasAgreed(partner))
        {
            player.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(TradeButtonState.Checked));
        }

        if (HasAgreed(player) && HasAgreed(partner))
        {
            await RunForBothAsync(player, () => TryFinishAsync(player, partner, session)).ConfigureAwait(false);
        }
    }

    private static bool HasAgreed(Player player) => player.PlayerState.CurrentState == PlayerState.TradeButtonPressed;

    private static async ValueTask TryFinishAsync(Player player, Player partner, TradeSession session)
    {
        // Somebody can agree again while the last try ends, so it's asked again after each one.
        while (HasAgreed(player) && HasAgreed(partner) && session.TryBeginFinish())
        {
            var given = new List<(Player From, Player To, Item Item)>();
            var outcome = await FinishAsync(player, partner, session, given).ConfigureAwait(false);
            if (!session.EndFinish(outcome != Outcome.NotAgreed))
            {
                if (outcome == Outcome.NotAgreed)
                {
                    if (HasAgreed(player) && !HasAgreed(partner))
                    {
                        partner.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(TradeButtonState.Checked));
                    }
                    else if (HasAgreed(partner) && !HasAgreed(player))
                    {
                        player.Show<IChangeTradeButtonStatePlugIn>(x => x.ChangeTradeButtonStateAsync(TradeButtonState.Checked));
                    }
                }

                continue;
            }

            await CloseAsync(player, partner, session, outcome).ConfigureAwait(false);
            if (outcome == Outcome.Success && player.GameContext.PlugInManager.GetPlugInPoint<IItemTradedToOtherPlayerPlugIn>() is { } traded)
            {
                foreach (var (from, to, item) in given)
                {
                    player.RunLogged(() => traded.ItemTraded(from, to, item));
                }
            }

            return;
        }
    }

    private static async ValueTask CloseAsync(Player player, Player partner, TradeSession session, Outcome outcome)
    {
        if (outcome == Outcome.Unknown)
        {
            // They are saved never again, so nothing is given back.
            await PersistenceTurns.DisconnectWithoutSaveAsync(player, partner).ConfigureAwait(false);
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

    private static async ValueTask<Outcome> FinishAsync(Player player, Player partner, TradeSession session, List<(Player From, Player To, Item Item)> given)
    {
        var (first, second) = PersistenceTurns.Sort(player, partner);
        try
        {
            return await first.RunPersistenceExclusiveAsync(
                () => second.RunPersistenceExclusiveAsync(() => ExchangeAsync(first, second, session, given))).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Both get back what they have offered.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "The trade {Session} failed.", session.SessionId);
            player.ShowMessage(() => PlayerMessage.UnexpectedErrorDuringClosingTrade);
            partner.ShowMessage(() => PlayerMessage.UnexpectedErrorDuringClosingTrade);
            return Outcome.Cancelled;
        }
    }

    /// <summary>Exchanges the offers and saves. It runs in the turn of both players.</summary>
    private static async ValueTask<Outcome> ExchangeAsync(Player first, Player second, TradeSession session, List<(Player From, Player To, Item Item)> given)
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

        if (firstOffer.Items.Any(i => AntiDupe.DuplicateItemDetector.IsItemFrozen(first, i))
            || secondOffer.Items.Any(i => AntiDupe.DuplicateItemDetector.IsItemFrozen(second, i)))
        {
            first.ShowMessage(() => first.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            second.ShowMessage(() => second.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            return Outcome.Cancelled;
        }

        var (firstMoney, secondMoney) = (first.TradingMoney, second.TradingMoney);
        if (!TradeOffer.Finish(new(first.Money, firstMoney), new(second.Money, secondMoney), first.MaximumMoney).Succeeded)
        {
            first.ShowMessage(() => PlayerMessage.TradeMoneyExceedsMaximum);
            second.ShowMessage(() => PlayerMessage.TradeMoneyExceedsMaximum);
            return Outcome.Cancelled;
        }

        var (toFirst, toSecond) = (secondOffer.Items, firstOffer.Items);
        foreach (var item in toFirst)
        {
            second.BackupInventory?.MarkOffered(item);
        }

        foreach (var item in toSecond)
        {
            first.BackupInventory?.MarkOffered(item);
        }

        var prices = toFirst.Concat(toSecond).Select(x => (Item: x, Price: ShopPrice.Of(x))).ToList();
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

            // It was the price in the store of the other one.
            prices.ForEach(x => ShopPrice.Set(x.Item, null));
            var saved = await PersistenceTurns.SaveAsync(first, second, toFirst, toSecond).ConfigureAwait(false);
            isKept = saved != TradeSaveResult.NotSaved;
            if (saved == TradeSaveResult.Saved)
            {
                var sentToSecond = toSecond.ToList();
                var sentToFirst = toFirst.ToList();
                ActivityLogEmitter.EmitTrade(first, second, sentToSecond, sentToFirst, firstMoney, secondMoney);
                first.ForgetOffer();
                second.ForgetOffer();
                given.AddRange(sentToSecond.Select(x => (first, second, x)).Concat(sentToFirst.Select(x => (second, first, x))));
                return Outcome.Success;
            }

            if (!isKept)
            {
                first.ShowMessage(() => first.GetText("Trade couldn't be saved. Nothing was exchanged.", "Không thể lưu giao dịch. Không có gì bị thay đổi."));
                second.ShowMessage(() => second.GetText("Trade couldn't be saved. Nothing was exchanged.", "Không thể lưu giao dịch. Không có gì bị thay đổi."));
            }

            return isKept ? Outcome.Unknown : Outcome.Cancelled;
        }
        finally
        {
            if (!isKept)
            {
                // What each one had before comes back at the end of the trade.
                prices.ForEach(x => ShopPrice.Set(x.Item, x.Price));
                first.TryRemoveMoney(firstGot);
                second.TryRemoveMoney(secondGot);
                await RemoveAsync(firstBag, toFirst).ConfigureAwait(false);
                await RemoveAsync(secondBag, toSecond).ConfigureAwait(false);
            }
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
