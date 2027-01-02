// <copyright file="TradeButtonAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.SeasonRules;
using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence;

/// <summary>
/// Action to change the trade button state.
/// </summary>
public class TradeButtonAction : BaseTradeAction
{
    /// <summary>
    /// A number per trader which gives every pair of traders the same order to lock their state machines in.
    /// </summary>
    private static readonly ConditionalWeakTable<ITrader, StrongBox<long>> LockOrder = new();

    private static long _lockOrderCounter;

    /// <summary>
    /// Tries to change the trade button state to the new <paramref name="tradeButtonState"/>.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <param name="tradeButtonState">The new state of the trade button.</param>
    public ValueTask TradeButtonChangedAsync(ITrader trader, TradeButtonState tradeButtonState)
        => this.TradeButtonChangedAsync(trader, tradeButtonState, operationId: null);

    /// <summary>
    /// Tries to change the trade button state to the new <paramref name="tradeButtonState"/> with an explicit operation id.
    /// </summary>
    /// <param name="trader">The trader.</param>
    /// <param name="tradeButtonState">The new state of the trade button.</param>
    /// <param name="operationId">Optional idempotent asset operation id for crash recovery tests.</param>
    internal async ValueTask TradeButtonChangedAsync(ITrader trader, TradeButtonState tradeButtonState, Guid? operationId)
    {
        using var loggerScope = (trader as Player)?.Logger.BeginScope(this.GetType());
        var success = (tradeButtonState == TradeButtonState.Checked && await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeButtonPressed).ConfigureAwait(false))
                      || (tradeButtonState == TradeButtonState.Unchecked
                          && trader.PlayerState.CurrentState == PlayerState.TradeButtonPressed // not from a request which isn't accepted yet
                          && await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false));
        if (!success)
        {
            return;
        }

        var tradingPartner = trader.TradingPartner;

        if (trader.PlayerState.CurrentState == PlayerState.TradeButtonPressed
            && tradingPartner is not null
            && tradingPartner.PlayerState.CurrentState == PlayerState.TradeButtonPressed)
        {
            ValueTask FinishAsync() => this.FinishTradeWithOrderedLocksAsync(trader, tradingPartner, operationId);
            if (trader is Player player && player.TryDeferAfterPacketExclusive(FinishAsync))
            {
                return;
            }

            await FinishAsync().ConfigureAwait(false);
        }
        else if (tradingPartner is not null)
        {
            // The partner sees the button as it is now: a trader who takes back the confirmation
            // (e.g. after the other changed the offer) shows as unchecked, not as checked.
            var shownState = trader.PlayerState.CurrentState == PlayerState.TradeButtonPressed ? TradeButtonState.Checked : TradeButtonState.Unchecked;
            await tradingPartner.InvokeViewPlugInAsync<IChangeTradeButtonStatePlugIn>(p => p.ChangeTradeButtonStateAsync(shownState)).ConfigureAwait(false);
        }
        else
        {
            // nothing to do.
        }
    }

    /// <summary>
    /// Takes back the confirmations of both traders and resets the button of both, as a changed offer does.
    /// It's used when a button change of a trader isn't applied: the client has changed its own button already.
    /// </summary>
    /// <param name="trader">The trader whose button change isn't applied.</param>
    public async ValueTask WithdrawConfirmationsAsync(ITrader trader)
    {
        if (trader.TradingPartner is not { } tradingPartner
            || trader.TradeSession is not { } session
            || !ReferenceEquals(tradingPartner.TradeSession, session))
        {
            return;
        }

        foreach (var side in new[] { trader, tradingPartner })
        {
            if (side.PlayerState.CurrentState == PlayerState.TradeButtonPressed)
            {
                await side.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);
            }
        }

        foreach (var side in new[] { trader, tradingPartner })
        {
            // The trade may have ended meanwhile, or it isn't accepted yet.
            if (ReferenceEquals(side.TradeSession, session)
                && (side.PlayerState.CurrentState == PlayerState.TradeOpened || side.PlayerState.CurrentState == PlayerState.TradeButtonPressed))
            {
                await side.InvokeViewPlugInAsync<IChangeTradeButtonStatePlugIn>(p => p.ChangeTradeButtonStateAsync(TradeButtonState.Red)).ConfigureAwait(false);
            }
        }
    }

    private static (Player First, Player Second) OrderPlayersForPersistenceLock(Player first, Player second)
    {
        var firstId = first.SelectedCharacter?.Id ?? Guid.Empty;
        var secondId = second.SelectedCharacter?.Id ?? Guid.Empty;
        var cmp = firstId.CompareTo(secondId);
        if (cmp == 0)
        {
            cmp = RuntimeHelpers.GetHashCode(first).CompareTo(RuntimeHelpers.GetHashCode(second));
        }

        return cmp <= 0 ? (first, second) : (second, first);
    }

    private static ValueTask<T> RunBothPersistenceExclusiveAsync<T>(ITrader trader, ITrader partner, Func<ValueTask<T>> action)
    {
        if (trader is Player firstPlayer && partner is Player secondPlayer && !ReferenceEquals(firstPlayer, secondPlayer))
        {
            var (orderedFirst, orderedSecond) = OrderPlayersForPersistenceLock(firstPlayer, secondPlayer);
            return orderedFirst.RunPersistenceExclusiveAsync(() => orderedSecond.RunPersistenceExclusiveAsync(action));
        }

        if (trader is Player singleTrader)
        {
            return singleTrader.RunPersistenceExclusiveAsync(action);
        }

        if (partner is Player singlePartner)
        {
            return singlePartner.RunPersistenceExclusiveAsync(action);
        }

        return action();
    }

    private async ValueTask FinishTradeWithOrderedLocksAsync(ITrader trader, ITrader tradingPartner, Guid? operationId)
    {
        // Both traders may press the button at the same time on two connections. Finishing runs
        // after HandlePacketExclusiveAsync has released the caller's own persistence turn, then
        // takes both players' persistence locks in deterministic order before locking the state machines.
        var (finished, result) = await RunBothPersistenceExclusiveAsync(trader, tradingPartner, async () =>
        {
            var (first, second) = InLockOrder(trader, tradingPartner);
            var finishResult = await this.InternalFinishTradeAsync(first, second, operationId).ConfigureAwait(false);
            if (finishResult is { } resolvedResult && resolvedResult != TradeResult.Success)
            {
                var session = trader.TradeSession;
                session?.TryClose();
                await this.CancelTradeAsync(tradingPartner, false, session).ConfigureAwait(false);
                await this.CancelTradeAsync(trader, false, session).ConfigureAwait(false);
                (trader as Player)?.Logger.LogDebug($"Cancelled the trade because of unfinished state. trader: {trader.Name}, partner:{tradingPartner.Name}");
            }

            return (finishResult is not null, finishResult.GetValueOrDefault());
        }).ConfigureAwait(false);

        if (!finished)
        {
            if (trader.PlayerState.CurrentState == PlayerState.TradeButtonPressed && ReferenceEquals(trader.TradingPartner, tradingPartner))
            {
                // The partner took back the confirmation meanwhile: the trade stays open, and this one still counts.
                await tradingPartner.InvokeViewPlugInAsync<IChangeTradeButtonStatePlugIn>(p => p.ChangeTradeButtonStateAsync(TradeButtonState.Checked)).ConfigureAwait(false);
            }

            return;
        }

        await trader.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(result)).ConfigureAwait(false);
        await tradingPartner.InvokeViewPlugInAsync<ITradeFinishedPlugIn>(p => p.TradeFinishedAsync(result)).ConfigureAwait(false);
    }

    private static (ITrader First, ITrader Second) InLockOrder(ITrader trader, ITrader partner)
    {
        return LockOrder.GetValue(trader, _ => new StrongBox<long>(Interlocked.Increment(ref _lockOrderCounter))).Value
               < LockOrder.GetValue(partner, _ => new StrongBox<long>(Interlocked.Increment(ref _lockOrderCounter))).Value
            ? (trader, partner)
            : (partner, trader);
    }

    private static bool ExceedsMaximumMoney(ITrader receiver, int receivedMoney)
    {
        // A trader who receives no zen keeps their money, so an item-only trade is never refused,
        // even if the money is already above a limit which was lowered afterwards.
        if (receivedMoney <= 0)
        {
            return false;
        }

        var maximumMoney = receiver.GameContext?.Configuration?.MaximumInventoryMoney ?? int.MaxValue;
        return (long)receiver.Money + receivedMoney > maximumMoney;
    }

    private static async ValueTask<bool> TryAddItemsOfTradingPartnerAsync(ITrader trader)
    {
        if (trader.TradingPartner?.TemporaryStorage?.Items.Any() ?? false)
        {
            return await trader.Inventory!.TryTakeAllAsync(trader.TradingPartner.TemporaryStorage!).ConfigureAwait(false);
        }

        return true;
    }

    private static void TakeOverItems(IEnumerable<Item> items, IContext newContext, IContext previousContext)
    {
        foreach (var item in items)
        {
            newContext.TakeOver(item, previousContext);
        }
    }

    /// <summary>
    /// Gives the items of a trade which isn't written back to the persistence context of their owner. They leave the
    /// inventory and the context of the receiver before the cancellation puts them back into the inventory of their
    /// owner, so that they belong to only one of them at any time. They are put back into the offer of their owner,
    /// because the cancellation returns what is in the offer.
    /// </summary>
    private static async ValueTask GiveBackItemsAsync(IEnumerable<(Item Item, byte OfferSlot)> items, ITrader owner, ITrader receiver, IContext itemContext)
    {
        foreach (var (item, offerSlot) in items)
        {
            await receiver.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            receiver.PersistenceContext.Detach(item);
            owner.PersistenceContext.TakeOver(item, itemContext);
            if (!owner.TemporaryStorage!.Items.Contains(item))
            {
                await owner.TemporaryStorage.AddItemAsync(offerSlot, item).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Finishes the trade: checks it, moves the items and the zen and saves it.
    /// </summary>
    /// <param name="trader">The trader whose state machine is locked first.</param>
    /// <param name="tradingPartner">The other trader.</param>
    /// <returns>The result, or <c>null</c> if the other trader finished the trade in the meantime.</returns>
    // The inventory's storage is an adapter around the character's stored storage; the database row is the wrapped one.
    private static ItemStorage? ActualStorageOf(ItemStorage? storage) => storage is ItemStorageAdapter adapter ? adapter.ActualStorage : storage;

    private async ValueTask<TradeResult?> InternalFinishTradeAsync(ITrader trader, ITrader tradingPartner, Guid? operationId = null)
    {
        await using var context = await trader.PlayerState.TryBeginAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await using var partnerContext = await tradingPartner.PlayerState.TryBeginAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        if (!ReferenceEquals(trader.TradingPartner, tradingPartner)
            || !ReferenceEquals(tradingPartner.TradingPartner, trader)
            || trader.TradeSession is not { } activeSession
            || !ReferenceEquals(tradingPartner.TradeSession, activeSession))
        {
            // The other trader's press finished (or cancelled) this trade while we waited for the locks.
            context.Allowed = false;
            partnerContext.Allowed = false;
            return null;
        }

        if (trader.PlayerState.CurrentState != PlayerState.TradeButtonPressed
            || tradingPartner.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
        {
            // Both confirmations are checked again under both locks: one trader may have taken
            // back the confirmation after the other pressed and before the locks were taken.
            // The trade stays open; nothing is moved.
            context.Allowed = false;
            partnerContext.Allowed = false;
            (trader as Player)?.Logger.LogDebug($"Trade not finished, a confirmation was taken back. {trader.Name}:{trader.PlayerState.CurrentState}, {tradingPartner.Name}:{tradingPartner.PlayerState.CurrentState}");
            return null;
        }

        if (!context.Allowed || !partnerContext.Allowed)
        {
            context.Allowed = false;
            partnerContext.Allowed = false;
            (trader as Player)?.Logger.LogDebug($"Unexpected player states. {trader.Name}:{trader.PlayerState}, {tradingPartner.Name}:{tradingPartner.PlayerState}");
            return TradeResult.Cancelled;
        }

        using var itemContext = trader.GameContext.PersistenceContextProvider.CreateNewTradeContext();
        var traderItems = trader.TemporaryStorage!.Items.ToList();
        var tradePartnerItems = tradingPartner.TemporaryStorage!.Items.ToList();
        var traderOffer = traderItems.Select(item => (item, item.ItemSlot)).ToList();
        var partnerOffer = tradePartnerItems.Select(item => (item, item.ItemSlot)).ToList();
        var traderMoney = trader.TradingMoney;
        var partnerMoney = tradingPartner.TradingMoney;

        // Checked here, and not only when an item is moved into the trade: the temporary storage
        // is shared with other windows (e.g. the chaos machine), so it may already contain items.
        // Both are checked, so that each trader gets the message about their own items.
        var traderItemsAreTradable = await this.CheckItemsAreTradableAsync(trader, traderItems).ConfigureAwait(false);
        var partnerItemsAreTradable = await this.CheckItemsAreTradableAsync(tradingPartner, tradePartnerItems).ConfigureAwait(false);
        if (!traderItemsAreTradable || !partnerItemsAreTradable)
        {
            return TradeResult.Cancelled;
        }

        // The escrowed zen is added to the inventory money of the partner below. Like in classic MU,
        // the trade fails when that would exceed the maximum inventory money - otherwise the money
        // grows past the configured limit, or even wraps around to a negative amount.
        if (ExceedsMaximumMoney(trader, partnerMoney) || ExceedsMaximumMoney(tradingPartner, traderMoney))
        {
            await this.SendMessageAsync(trader, nameof(PlayerMessage.TradeMoneyExceedsMaximum)).ConfigureAwait(false);
            await this.SendMessageAsync(tradingPartner, nameof(PlayerMessage.TradeMoneyExceedsMaximum)).ConfigureAwait(false);
            return TradeResult.Cancelled;
        }

        var itemsCommitted = false;
        var commitAcquired = false;
        var (traderInventory, partnerInventory) = (ActualStorageOf(trader.Inventory?.ItemStorage), ActualStorageOf(tradingPartner.Inventory?.ItemStorage));
        List<(Item Item, string? PentagramErrtels)>? pentagramSnapshots = null;
        try
        {
            if (!activeSession.TryBeginCommit())
            {
                // A graceful shutdown or concurrent cancel closed this session before commit started.
                context.Allowed = false;
                partnerContext.Allowed = false;
                return null;
            }

            commitAcquired = true;

            // The items keep their state: a new item is inserted, and changes which their owner didn't save yet are written.
            TakeOverItems(traderItems, itemContext, trader.PersistenceContext);
            TakeOverItems(tradePartnerItems, itemContext, tradingPartner.PersistenceContext);
            if (!await TryAddItemsOfTradingPartnerAsync(trader).ConfigureAwait(false) || !await TryAddItemsOfTradingPartnerAsync(tradingPartner).ConfigureAwait(false))
            {
                // TODO: Maybe notify which player has the full inventory.
                await this.SendMessageAsync(trader, nameof(PlayerMessage.InventoryFull)).ConfigureAwait(false);
                await this.SendMessageAsync(tradingPartner, nameof(PlayerMessage.InventoryFull)).ConfigureAwait(false);
                return TradeResult.FailedByFullInventory;
            }

            pentagramSnapshots = SnapshotPentagrams(traderItems, tradePartnerItems);
            IncrementPentagramTradeCounts(traderItems);
            IncrementPentagramTradeCounts(tradePartnerItems);

            if (itemContext is IAtomicTradeContext atomicTradeContext
                && ActualStorageOf(trader.Inventory?.ItemStorage) is { } traderStorage
                && ActualStorageOf(tradingPartner.Inventory?.ItemStorage) is { } partnerStorage
                && traderStorage.GetId() != Guid.Empty
                && partnerStorage.GetId() != Guid.Empty
                && (trader as Player ?? tradingPartner as Player) is { Account: { } receiptAccount } receiptPlayer
                && receiptAccount.GetId() is var receiptAccountId
                && receiptAccountId != Guid.Empty)
            {
                var opId = operationId ?? Guid.NewGuid();
                var payload = $"{traderStorage.GetId():N}|{partnerStorage.GetId():N}|{traderMoney}|{partnerMoney}|{string.Join(",", traderItems.Concat(tradePartnerItems).Select(i => i.GetId().ToString("N")).OrderBy(s => s))}";
                var request = new AssetOperationRequest(
                    opId,
                    receiptAccountId,
                    "trade",
                    AssetOperationCommitter.PayloadHash(payload),
                    "game",
                    null,
                    []);

                // The offered Zen already left the inventories, the other one's comes when the trade is written.
                MoneyHandover[] moneyChanges = traderMoney == 0 && partnerMoney == 0
                    ? []
                    :
                    [
                        new(trader.PersistenceContext, traderStorage, partnerMoney - traderMoney, partnerMoney),
                        new(tradingPartner.PersistenceContext, partnerStorage, traderMoney - partnerMoney, traderMoney),
                    ];
                var otherPlayer = ReferenceEquals(receiptPlayer, trader) ? tradingPartner as Player : null;
                if (!await AssetOperationCommitter.CommitHandoverAsync(receiptPlayer, otherPlayer, atomicTradeContext, request, moneyChanges).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("Trade asset transaction was not committed.");
                }
            }
            else if (!await itemContext.SaveChangesAsync().ConfigureAwait(false))
            {
                throw new InvalidOperationException("Trade item changes were not saved.");
            }

            itemsCommitted = true;

            // Item ownership is now committed. Move the escrowed money before any
            // post-commit attachment or client notification can fail.
            // The offers are empty then: a later cancellation gives back what is offered.
            trader.TradingMoney = 0;
            tradingPartner.TradingMoney = 0;
            GiveMoney(trader, traderInventory, partnerMoney);
            GiveMoney(tradingPartner, partnerInventory, traderMoney);

            // Attaching a transferred item's entire graph would walk the receiving
            // inventory and can collide with items that context already tracks.
            this.AttachTransferredItemsToPersistenceContext(traderItems, trader.TradingPartner.PersistenceContext);
            this.AttachTransferredItemsToPersistenceContext(tradePartnerItems, trader.PersistenceContext);
            await trader.TradingPartner.InvokeViewPlugInAsync<IChangeTradeButtonStatePlugIn>(p => p.ChangeTradeButtonStateAsync(TradeButtonState.Checked)).ConfigureAwait(false);
            this.ResetTradeState(trader.TradingPartner);
            this.ResetTradeState(trader);
            activeSession.CompleteCommit();
            this.CallPlugIn(traderItems, trader, tradingPartner);
            this.CallPlugIn(tradePartnerItems, tradingPartner, trader);
            PlugIns.AccountSafety.AccountSafetyPlugIn.Get(trader.GameContext)?.RecordTrade(trader, tradingPartner, traderItems, tradePartnerItems, traderMoney, partnerMoney);
            PlugIns.ActivityLog.ActivityLogPlugIn.Get(trader.GameContext)?.RecordTrade(trader, tradingPartner, traderItems, tradePartnerItems, traderMoney, partnerMoney);
            foreach (var traded in traderItems)
            {
                ItemTraceHelper.RecordMove(traded, "Trade", trader as Player, (tradingPartner as Player)?.Account?.LoginName, (tradingPartner as Player)?.Name);
            }

            foreach (var traded in tradePartnerItems)
            {
                ItemTraceHelper.RecordMove(traded, "Trade", tradingPartner as Player, (trader as Player)?.Account?.LoginName, (trader as Player)?.Name);
            }
            FinishedTrades.Add(1);
            return TradeResult.Success;
        }
        catch (Exception exception)
        {
            if (itemsCommitted)
            {
                // SaveChanges already committed item ownership. Cancelling the trade
                // here would give the offers back although they changed their owner.
                // A remaining attachment failure needs operator investigation, but it
                // must never turn a persisted trade into a reported cancellation.
                (trader as Player)?.Logger.LogCritical(
                    exception,
                    "Trade was committed but post-commit completion failed. trader: {Trader}, partner: {Partner}.",
                    trader.Name,
                    tradingPartner.Name);
                trader.TradeSession?.TryClose();
                this.ResetTradeState(tradingPartner);
                this.ResetTradeState(trader);
                activeSession.CompleteCommit();
                FinishedTrades.Add(1);
                return TradeResult.Success;
            }

            await this.SendMessageAsync(trader, nameof(PlayerMessage.UnexpectedErrorDuringClosingTrade)).ConfigureAwait(false);
            await this.SendMessageAsync(tradingPartner, nameof(PlayerMessage.UnexpectedErrorDuringClosingTrade)).ConfigureAwait(false);
            context.Allowed = false;
            partnerContext.Allowed = false;
            (trader as Player)?.Logger.LogError(exception, $"An unexpected error occured during closing the trade. trader: {trader.Name}, partner:{tradingPartner.Name}");
            return TradeResult.Cancelled;
        }
        finally
        {
            if (commitAcquired && !itemsCommitted)
            {
                try
                {
                    if (pentagramSnapshots is not null)
                    {
                        foreach (var (item, errtels) in pentagramSnapshots)
                        {
                            item.PentagramErrtels = errtels;
                        }
                    }

                    await GiveBackItemsAsync(traderOffer, trader, tradingPartner, itemContext).ConfigureAwait(false);
                    await GiveBackItemsAsync(partnerOffer, tradingPartner, trader, itemContext).ConfigureAwait(false);
                }
                finally
                {
                    activeSession.AbortCommit();
                }
            }
            else if (commitAcquired && itemsCommitted)
            {
                activeSession.CompleteCommit();
            }
        }
    }

    // A player who is just leaving has no character anymore, and would lose the Zen: it goes into the inventory itself then.
    private static void GiveMoney(ITrader trader, ItemStorage? inventory, int amount)
    {
        if (trader is Player { SelectedCharacter: null } && inventory is not null)
        {
            inventory.Money += amount;
            return;
        }

        trader.Money += amount;
    }

    private async ValueTask<bool> CheckItemsAreTradableAsync(ITrader trader, IEnumerable<Item> items)
    {
        if (trader is Player tradePlayer)
        {
            foreach (var item in items)
            {
                if (item.IsBoundToOwner())
                {
                    await tradePlayer.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeTraded)).ConfigureAwait(false);
                    return false;
                }
            }
        }

        // HNMO's account safety: a locked item can't be traded (it may have been locked after it went into the trade).
        if (trader is Player player && PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext) is { } safety)
        {
            foreach (var item in items)
            {
                if (await safety.RefuseLockedItemAsync(player, item).ConfigureAwait(false))
                {
                    return false;
                }

                if (await PlugIns.Escrow.EscrowContractsPlugIn.RefuseCooldownItemAsync(player, item).ConfigureAwait(false))
                {
                    return false;
                }
            }
        }
        else if (trader is Player escrowPlayer)
        {
            foreach (var item in items)
            {
                if (await PlugIns.Escrow.EscrowContractsPlugIn.RefuseCooldownItemAsync(escrowPlayer, item).ConfigureAwait(false))
                {
                    return false;
                }
            }
        }

        var notTradable = items.FirstOrDefault(item => item.Definition is { IsTradable: false } || !CanTradePentagramItem(item));
        if (notTradable is null)
        {
            return true;
        }

        (trader as Player)?.Logger.LogWarning(
            "Trader {0} offered {1}, which its item definition doesn't allow to trade. The trade is cancelled.",
            trader.Name,
            notTradable);
        await this.SendMessageAsync(trader, nameof(PlayerMessage.ItemCannotBeTraded)).ConfigureAwait(false);
        return false;
    }

    internal static Func<(string SeasonKey, HNMO.Integrity.EffectiveFeaturePolicyState Policy, SeasonRules.S6S9QuirksConfig Config)>? PentagramRulesOverrideForTests { get; set; }

    private static bool CanTradePentagramItem(Item item)
    {
        if (!Pentagram.IsPentagram(item.Definition))
        {
            return true;
        }

        var (seasonKey, policy, s6S9Cfg) = PentagramRulesOverrideForTests?.Invoke()
            ?? (HNMO.Interfaces.HnmoSeasonInstance.Current, DeveloperHub.EvaluateFeaturePolicy(), LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks);
        return S6S9QuirksEvaluator.CanTradePentagram(seasonKey, policy, s6S9Cfg, Pentagram.ReadTradeCount(item));
    }

    private static List<(Item Item, string? PentagramErrtels)> SnapshotPentagrams(IEnumerable<Item> first, IEnumerable<Item> second)
    {
        var list = new List<(Item, string?)>();
        foreach (var item in first.Concat(second))
        {
            if (Pentagram.IsPentagram(item.Definition))
            {
                list.Add((item, item.PentagramErrtels));
            }
        }

        return list;
    }

    private static void IncrementPentagramTradeCounts(IEnumerable<Item> items)
    {
        var seasonKey = PentagramRulesOverrideForTests?.Invoke().SeasonKey ?? HNMO.Interfaces.HnmoSeasonInstance.Current;
        if (!string.Equals(seasonKey?.Trim(), "s9", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var item in items)
        {
            if (Pentagram.IsPentagram(item.Definition))
            {
                Pentagram.IncrementTradeCount(item);
            }
        }
    }

    private void CallPlugIn(IEnumerable<Item> items, ITrader source, ITrader target)
    {
        var point = target.GameContext.PlugInManager.GetPlugInPoint<IItemTradedToOtherPlayerPlugIn>();
        if (point is null)
        {
            return;
        }

        foreach (var item in items)
        {
            point.ItemTraded(source, target, item);
        }
    }

    private void AttachTransferredItemsToPersistenceContext(IEnumerable<Item> items, IContext itemContext)
    {
        foreach (var item in items)
        {
            itemContext.AttachWithoutParent(item);
        }
    }
}