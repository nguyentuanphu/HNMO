// <copyright file="PlayerStorePendingSaleReconciler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Reconciles durable <see cref="PendingPlayerStoreSale"/> reservations against authoritative database proofs:
/// delivers the item once (via <see cref="HeldItems"/>) and ensures the seller's pending grant when the buyer's debit
/// landed; drops any unapplied seller grant and unlocks the store slot when the debit did not land.
/// </summary>
public static class PlayerStorePendingSaleReconciler
{
    /// <summary>Default minimum age before releasing a pending row whose buyer receipt was not found in the database.</summary>
    public static readonly TimeSpan DefaultMinAgeForRelease = TimeSpan.FromMinutes(3);

    private const string GrantedBy = "Player store";

    /// <summary>Serializes offline seller moves per character id so concurrent reconcilers cannot create two holding storages.</summary>
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> OfflineSellerGates = new();

    /// <summary>
    /// Reconciles <paramref name="player"/>'s own side of pending personal-store sales (never taking a counterpart player's
    /// persistence lock so concurrent crossed logins cannot deadlock; counterpart steps are left to that player's login or
    /// the periodic <see cref="ReconcileAsync"/> timer).
    /// </summary>
    /// <param name="player">The player entering the world.</param>
    /// <param name="minAgeForRelease">Optional grace period before releasing an unpaid pending row.</param>
    /// <returns>The number of pending sales settled (removed).</returns>
    public static async ValueTask<int> ReconcileForPlayerAsync(Player player, TimeSpan? minAgeForRelease = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var accountId = player.Account?.GetId() ?? Guid.Empty;
        var characterId = player.SelectedCharacter?.GetId() ?? Guid.Empty;
        if (accountId == Guid.Empty && characterId == Guid.Empty)
        {
            return 0;
        }

        try
        {
            return await ReconcileCoreAsync(
                player.GameContext,
                minAgeForRelease ?? DefaultMinAgeForRelease,
                p =>
                {
                    var isBuyer = (accountId != Guid.Empty && p.BuyerAccountId == accountId)
                        || (characterId != Guid.Empty && p.BuyerCharacterId == characterId);
                    var isSeller = (accountId != Guid.Empty && p.SellerAccountId == accountId)
                        || (characterId != Guid.Empty && p.SellerCharacterId == characterId);
                    if (p.State == PendingPlayerStoreSaleState.AwaitingDelivery || p.HeldStorageId != Guid.Empty)
                    {
                        return isBuyer;
                    }

                    // At login, only the seller can advance a paid Pending row into held storage.
                    // Avoid claiming ActiveAttempts on a buyer login so a concurrent seller login is never starved.
                    return isSeller;
                },
                onlySelf: player).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Personal store reconciliation failed for player {Player}; pending rows stay locked for retry.", player);
            return 0;
        }
    }

    /// <summary>Reconciles all stranded pending personal-store sales across <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="minAgeForRelease">Minimum age before releasing a pending row whose buyer receipt is absent.</param>
    /// <returns>The number of pending sales settled (removed).</returns>
    public static ValueTask<int> ReconcileAsync(IGameContext gameContext, TimeSpan minAgeForRelease)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        return ReconcileCoreAsync(gameContext, minAgeForRelease, filter: null);
    }

    private static async ValueTask<int> ReconcileCoreAsync(
        IGameContext gameContext,
        TimeSpan minAgeForRelease,
        Func<PendingPlayerStoreSale, bool>? filter,
        Player? onlySelf = null)
    {
        var logger = gameContext.LoggerFactory.CreateLogger(typeof(PlayerStorePendingSaleReconciler).FullName ?? nameof(PlayerStorePendingSaleReconciler));
        var pendingList = PlayerStorePendingSaleStore.ListAll(logger);
        if (pendingList.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var settled = 0;

        foreach (var candidate in pendingList)
        {
            if (filter is not null && !filter(candidate))
            {
                continue;
            }

            // Single-flight claim: prevents racing live BuyRequestAction or a second concurrent reconciler.
            if (!PlayerStorePendingSaleStore.TryBeginActiveAttempt(candidate.OperationId))
            {
                continue;
            }

            try
            {
                // Re-read latest state inside the single-flight claim.
                var pending = PlayerStorePendingSaleStore.GetByOperationId(candidate.OperationId, logger);
                if (pending is null)
                {
                    continue;
                }

                var onlinePlayers = onlySelf is not null
                    ? [onlySelf]
                    : (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
                if (await ReconcileSingleAsync(gameContext, onlinePlayers, pending, minAgeForRelease, now, logger, onlySelf).ConfigureAwait(false))
                {
                    settled++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Personal store reconciliation failed for operation {OperationId}; keeping reservation locked.", candidate.OperationId);
            }
            finally
            {
                PlayerStorePendingSaleStore.EndActiveAttempt(candidate.OperationId);
            }
        }

        return settled;
    }

    private static async ValueTask<bool> ReconcileSingleAsync(
        IGameContext gameContext,
        IReadOnlyList<Player> onlinePlayers,
        PendingPlayerStoreSale pending,
        TimeSpan minAgeForRelease,
        DateTime now,
        ILogger logger,
        Player? onlySelf)
    {
        if (pending.State == PendingPlayerStoreSaleState.Pending)
        {
            var debitLanded = await ProbeAndHandlePaymentProofAsync(gameContext, pending, minAgeForRelease, now, logger).ConfigureAwait(false);
            if (debitLanded is null)
            {
                return false;
            }

            if (debitLanded == false)
            {
                return true;
            }

            if (pending.HeldStorageId == Guid.Empty)
            {
                HoldOutcome moveResult;
                if (onlySelf is not null)
                {
                    // Login reconciliation never acquires a counterpart player's lock (prevents crossed-login AB-BA deadlock).
                    if (pending.SellerCharacterId == Guid.Empty || onlySelf.SelectedCharacter?.GetId() != pending.SellerCharacterId)
                    {
                        return false;
                    }

                    moveResult = await MoveItemFromOnlineSellerToHeldAsync(gameContext, onlinePlayers, onlySelf, pending, logger).ConfigureAwait(false);
                }
                else
                {
                    moveResult = await MoveItemFromSellerToHeldAsync(gameContext, onlinePlayers, pending, logger).ConfigureAwait(false);
                }

                if (moveResult == HoldOutcome.AlreadyDelivered)
                {
                    PlayerStorePendingSaleStore.Remove(pending.OperationId, logger);
                    logger.LogInformation("Personal store reconciliation: operation {OperationId} item {ItemId} was already in buyer inventory; cleared reservation.", pending.OperationId, pending.ItemId);
                    return true;
                }

                if (moveResult != HoldOutcome.Held)
                {
                    return false;
                }
            }
        }

        if (onlySelf is not null)
        {
            if (pending.BuyerCharacterId == Guid.Empty || onlySelf.SelectedCharacter?.GetId() != pending.BuyerCharacterId)
            {
                return false;
            }

            return await TryDeliverHeldItemAsync(gameContext, onlinePlayers, pending, logger).ConfigureAwait(false);
        }

        // Refresh online list in case the buyer entered while the item was being moved.
        onlinePlayers = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
        return await TryDeliverHeldItemAsync(gameContext, onlinePlayers, pending, logger).ConfigureAwait(false);
    }

    /// <summary>
    /// Probes the database for the buyer's debit receipt.
    /// Returns <c>true</c> when debit landed (and ensures seller grant exists), <c>false</c> when debit did not land and
    /// reservation was safely cleared (or unapplied grant removed), or <c>null</c> to keep waiting.
    /// </summary>
    private static async ValueTask<bool?> ProbeAndHandlePaymentProofAsync(
        IGameContext gameContext,
        PendingPlayerStoreSale pending,
        TimeSpan minAgeForRelease,
        DateTime now,
        ILogger logger)
    {
        using var probe = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var receipt = string.IsNullOrWhiteSpace(pending.ReceiptReference)
            ? null
            : await probe.GetCashShopCoinGrantByReferenceAsync(pending.ReceiptReference).ConfigureAwait(false);

        if (receipt is null)
        {
            if (minAgeForRelease > TimeSpan.Zero && now - pending.CreatedAtUtc < minAgeForRelease)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(pending.SellerGrantReference))
            {
                var strayGrant = await probe.GetCashShopCoinGrantByReferenceAsync(pending.SellerGrantReference).ConfigureAwait(false);
                if (strayGrant is not null)
                {
                    if (strayGrant.AppliedAt is not null)
                    {
                        logger.LogCritical(
                            "Personal store reconciliation: operation {OperationId} has NO buyer receipt {ReceiptRef}, but seller grant {SellerRef} is already applied; keeping locked for manual review.",
                            pending.OperationId,
                            pending.ReceiptReference,
                            pending.SellerGrantReference);
                        return null;
                    }

                    await CashShopBalanceReceipt.RemoveAsync(probe, strayGrant).ConfigureAwait(false);
                    if (!await probe.SaveChangesAsync().ConfigureAwait(false))
                    {
                        logger.LogWarning("Personal store reconciliation: couldn't remove unapplied seller grant {SellerRef}; will retry.", pending.SellerGrantReference);
                        return null;
                    }
                }
            }

            PlayerStorePendingSaleStore.Remove(pending.OperationId, logger);
            logger.LogInformation("Personal store reconciliation: operation {OperationId} debit did not land; released store slot {Slot}.", pending.OperationId, pending.ItemSlot);
            return false;
        }

        // Debit landed in DB: ensure the seller's pending grant exists (idempotent by SellerGrantReference).
        var sellerProceeds = pending.SellerProceeds ?? pending.Price;
        if (!string.IsNullOrWhiteSpace(pending.SellerGrantReference)
            && pending.SellerAccountId != Guid.Empty
            && sellerProceeds > 0
            && await probe.GetCashShopCoinGrantByReferenceAsync(pending.SellerGrantReference).ConfigureAwait(false) is null)
        {
            CashShopCoinExtensions.CreatePendingCoinGrant(
                probe,
                pending.SellerAccountId,
                pending.CoinType,
                sellerProceeds,
                CashShopBalanceReason.PlayerStoreSale,
                GrantedBy,
                "playerstore",
                pending.BuyerCharacterName,
                pending.SellerGrantReference);
            if (!await probe.SaveChangesAsync().ConfigureAwait(false))
            {
                logger.LogWarning("Personal store reconciliation: couldn't create missing seller grant {SellerRef}; will retry.", pending.SellerGrantReference);
                return null;
            }
        }

        return true;
    }

    private enum HoldOutcome
    {
        Retry,
        Held,
        AlreadyDelivered,
    }

    private static async ValueTask<HoldOutcome> MoveItemFromSellerToHeldAsync(
        IGameContext gameContext,
        IReadOnlyList<Player> onlinePlayers,
        PendingPlayerStoreSale pending,
        ILogger logger)
    {
        if (pending.ItemId == Guid.Empty)
        {
            logger.LogCritical("Personal store reconciliation: operation {OperationId} has empty ItemId; keeping locked for manual review.", pending.OperationId);
            return HoldOutcome.Retry;
        }

        var onlineSeller = onlinePlayers.FirstOrDefault(p =>
            pending.SellerCharacterId != Guid.Empty && p.SelectedCharacter?.GetId() == pending.SellerCharacterId);
        if (onlineSeller is not null)
        {
            return await MoveItemFromOnlineSellerToHeldAsync(gameContext, onlinePlayers, onlineSeller, pending, logger).ConfigureAwait(false);
        }

        if (pending.SellerCharacterId == Guid.Empty)
        {
            return LogMissingItem(pending, logger);
        }

        // Serialize offline seller moves per character id and re-check online status inside the gate.
        Player? newlyOnlineSeller = null;
        var gate = OfflineSellerGates.GetOrAdd(pending.SellerCharacterId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        var loginServer = (gameContext as IGameServerContext)?.LoginServer;
        var reservationId = 0;
        try
        {
            // The seller may play on another game server of the season, where this one doesn't see them. Then their own
            // server moves the item. The reservation also keeps them from logging in while the item is moved here.
            if (loginServer is not null && !string.IsNullOrEmpty(pending.SellerLogin))
            {
                var newId = Random.Shared.Next(byte.MaxValue + 1, int.MaxValue);
                if (!await loginServer.TryReserveAccountAsync(pending.SellerLogin, newId).ConfigureAwait(false))
                {
                    // Online here after all, or on another server: the next round looks again.
                    return HoldOutcome.Retry;
                }

                reservationId = newId;
            }

            var refreshedOnline = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
            newlyOnlineSeller = refreshedOnline.FirstOrDefault(p => p.SelectedCharacter?.GetId() == pending.SellerCharacterId);
            if (newlyOnlineSeller is null)
            {
                using var sellerCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
                var sellerChar = await sellerCtx.GetByIdAsync<Character>(pending.SellerCharacterId).ConfigureAwait(false);
                var offlineItem = sellerChar?.Inventory?.Items.FirstOrDefault(i => i.GetId() == pending.ItemId);
                if (offlineItem is null)
                {
                    return await IsItemAlreadyInBuyerInventoryAsync(gameContext, pending).ConfigureAwait(false)
                        ? HoldOutcome.AlreadyDelivered
                        : LogMissingItem(pending, logger);
                }

                var offlineHeldStorage = sellerCtx.CreateNew<ItemStorage>();
                var offlineHeldId = offlineHeldStorage.GetId();
                if (offlineHeldId == Guid.Empty)
                {
                    return HoldOutcome.Retry;
                }

                pending.HeldStorageId = offlineHeldId;
                pending.State = PendingPlayerStoreSaleState.AwaitingDelivery;
                PlayerStorePendingSaleStore.Update(pending);

                sellerChar!.Inventory!.Items.Remove(offlineItem);
                offlineItem.ItemSlot = 0;
                offlineItem.SetStorePrice(null);
                offlineHeldStorage.Items.Add(offlineItem);

                bool saved;
                try
                {
                    saved = await sellerCtx.SaveChangesAsync().ConfigureAwait(false);
                }
                catch (PersistenceConflictException ex)
                {
                    logger.LogWarning(ex, "Personal store reconciliation: conflict moving offline seller item for operation {OperationId}.", pending.OperationId);
                    saved = false;
                }

                if (!saved)
                {
                    pending.HeldStorageId = Guid.Empty;
                    pending.State = PendingPlayerStoreSaleState.Pending;
                    PlayerStorePendingSaleStore.Update(pending);
                    return HoldOutcome.Retry;
                }

                return HoldOutcome.Held;
            }
        }
        finally
        {
            try
            {
                if (reservationId != 0)
                {
                    await loginServer!.ReleaseAccountReservationAsync(pending.SellerLogin, reservationId).ConfigureAwait(false);
                }
            }
            finally
            {
                gate.Release();
            }
        }

        // Seller came online while waiting on the offline gate: take the online lock path outside the offline gate.
        var latestOnline = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).ToList();
        return await MoveItemFromOnlineSellerToHeldAsync(gameContext, latestOnline, newlyOnlineSeller, pending, logger).ConfigureAwait(false);
    }

    private static ValueTask<HoldOutcome> MoveItemFromOnlineSellerToHeldAsync(
        IGameContext gameContext,
        IReadOnlyList<Player> onlinePlayers,
        Player onlineSeller,
        PendingPlayerStoreSale pending,
        ILogger logger)
    {
        // Lock order matches CloseStoreAction (HandlePacketExclusiveAsync holds seller persistence lock
        // before CloseStoreAction takes StoreLock): seller persistence lock OUTSIDE ShopStorage.StoreLock.
        return onlineSeller.RunPersistenceExclusiveAsync(async () =>
        {
            using var storeLock = onlineSeller.ShopStorage is { } shop ? await shop.StoreLock.LockAsync().ConfigureAwait(false) : null;
            if (onlineSeller.SavesDisabled)
            {
                return HoldOutcome.Retry;
            }

            var item = onlineSeller.ShopStorage?.Items.FirstOrDefault(i => i.GetId() == pending.ItemId)
                ?? onlineSeller.SelectedCharacter?.Inventory?.Items.FirstOrDefault(i => i.GetId() == pending.ItemId);
            if (item is null)
            {
                return await IsItemAlreadyInBuyerInventoryAsync(gameContext, pending).ConfigureAwait(false)
                    ? HoldOutcome.AlreadyDelivered
                    : LogMissingItem(pending, logger);
            }

            var slot = item.ItemSlot;
            var heldStorage = onlineSeller.PersistenceContext.CreateNew<ItemStorage>();
            var heldId = heldStorage.GetId();
            if (heldId == Guid.Empty)
            {
                return HoldOutcome.Retry;
            }

            // Write-ahead state transition before removing the item from the seller's store.
            pending.HeldStorageId = heldId;
            pending.State = PendingPlayerStoreSaleState.AwaitingDelivery;
            PlayerStorePendingSaleStore.Update(pending);

            var fromShop = onlineSeller.ShopStorage?.GetItem(slot) == item;
            if (fromShop)
            {
                await onlineSeller.ShopStorage!.RemoveItemAsync(item).ConfigureAwait(false);
            }
            else
            {
                onlineSeller.SelectedCharacter?.Inventory?.Items.Remove(item);
            }

            var previousPrice = item.GetStorePrice();
            item.ItemSlot = 0;
            item.SetStorePrice(null);
            heldStorage.Items.Add(item);

            bool saved;
            var uncertain = false;
            try
            {
                saved = await onlineSeller.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                onlineSeller.Logger.LogWarning(ex, "Personal store reconciliation: conflict saving held move for operation {OperationId}.", pending.OperationId);
                saved = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onlineSeller.Logger.LogError(
                    ex,
                    "Personal store reconciliation: uncertain failure saving held move for operation {OperationId}; disconnecting seller without saving and keeping AwaitingDelivery and HeldStorageId {HeldStorageId}.",
                    pending.OperationId,
                    heldId);
                onlineSeller.DisconnectWithoutSave(onlineSeller.Account?.GetId() ?? Guid.Empty, pending.OperationId);
                uncertain = true;
                saved = false;
            }

            if (!saved)
            {
                if (uncertain || onlineSeller.SavesDisabled)
                {
                    if (!uncertain)
                    {
                        // H2 fail-safe: uncertain commit outcome; keep AwaitingDelivery and HeldStorageId intact.
                        onlineSeller.Logger.LogError(
                            "Personal store reconciliation: couldn't confirm held move for operation {OperationId} (SavesDisabled); keeping AwaitingDelivery and HeldStorageId {HeldStorageId}.",
                            pending.OperationId,
                            heldId);
                    }

                    return HoldOutcome.Retry;
                }

                // Proven pre-commit failure: safe to roll back in memory and revert Pending state.
                heldStorage.Items.Remove(item);
                await onlineSeller.PersistenceContext.DeleteAsync(heldStorage).ConfigureAwait(false);
                item.SetStorePrice(previousPrice);
                if (fromShop && onlineSeller.ShopStorage is not null)
                {
                    var wasOpen = onlineSeller.ShopStorage.StoreOpen;
                    onlineSeller.ShopStorage.StoreOpen = false;
                    try
                    {
                        await onlineSeller.ShopStorage.AddItemAsync(slot, item).ConfigureAwait(false);
                    }
                    finally
                    {
                        onlineSeller.ShopStorage.StoreOpen = wasOpen;
                    }
                }
                else
                {
                    item.ItemSlot = slot;
                    onlineSeller.SelectedCharacter?.Inventory?.Items.Add(item);
                }

                pending.HeldStorageId = Guid.Empty;
                pending.State = PendingPlayerStoreSaleState.Pending;
                PlayerStorePendingSaleStore.Update(pending);
                return HoldOutcome.Retry;
            }

            await onlineSeller.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
            if (fromShop && onlineSeller.ShopStorage is not null)
            {
                if (!onlineSeller.ShopStorage.Items.Any())
                {
                    onlineSeller.ShopStorage.StoreOpen = false;
                }
                else if (onlineSeller is OfflinePlayer { IsOffTrade: true } offTrader)
                {
                    offTrader.MarkOffTradePendingSave();
                }
            }

            _ = DetachedTask.Run(async () =>
            {
                try
                {
                    await onlineSeller.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    onlineSeller.Logger.LogWarning(ex, "Couldn't apply pending player store coin grant to {Seller} during reconciliation.", onlineSeller);
                }
            });

            return HoldOutcome.Held;
        });
    }

    private static async ValueTask<bool> TryDeliverHeldItemAsync(
        IGameContext gameContext,
        IReadOnlyList<Player> onlinePlayers,
        PendingPlayerStoreSale pending,
        ILogger logger)
    {
        if (pending.HeldStorageId == Guid.Empty)
        {
            return false;
        }

        var onlineBuyer = onlinePlayers.FirstOrDefault(p =>
            pending.BuyerCharacterId != Guid.Empty && p.SelectedCharacter?.GetId() == pending.BuyerCharacterId);
        if (onlineBuyer is null)
        {
            return false;
        }

        var result = await onlineBuyer.RunPersistenceExclusiveAsync(async () =>
        {
            if (onlineBuyer.SavesDisabled || onlineBuyer.Inventory is null)
            {
                return HeldItems.GiveResult.Failed;
            }

            return await HeldItems.GiveAsync(onlineBuyer, pending.HeldStorageId, pending.SellerAccountId).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (result == HeldItems.GiveResult.Given)
        {
            PlayerStorePendingSaleStore.Remove(pending.OperationId, logger);
            logger.LogInformation(
                "Personal store reconciliation: operation {OperationId} delivered item {ItemId} to buyer {Buyer}.",
                pending.OperationId,
                pending.ItemId,
                onlineBuyer.SelectedCharacter?.Name);
            return true;
        }

        if (result == HeldItems.GiveResult.Gone)
        {
            // Crash-safety: if the process stopped after write-ahead AwaitingDelivery but before saving heldStorage,
            // the item may still sit in the seller's store. Revert to Pending so the next pass moves it cleanly.
            if (await IsItemStillInSellerInventoryAsync(gameContext, pending).ConfigureAwait(false))
            {
                pending.HeldStorageId = Guid.Empty;
                pending.State = PendingPlayerStoreSaleState.Pending;
                PlayerStorePendingSaleStore.Update(pending);
                return false;
            }

            if (await IsItemAlreadyInBuyerInventoryAsync(gameContext, pending).ConfigureAwait(false))
            {
                PlayerStorePendingSaleStore.Remove(pending.OperationId, logger);
                logger.LogInformation(
                    "Personal store reconciliation: operation {OperationId} item {ItemId} was already delivered to buyer {Buyer}.",
                    pending.OperationId,
                    pending.ItemId,
                    onlineBuyer.SelectedCharacter?.Name);
                return true;
            }

            LogMissingItem(pending, logger);
            return false;
        }

        if (result == HeldItems.GiveResult.Bound)
        {
            logger.LogCritical(
                "Personal store reconciliation: held item {ItemId} (storage {StorageId}) for operation {OperationId} is bound now; leaving held for manual review.",
                pending.ItemId,
                pending.HeldStorageId,
                pending.OperationId);
        }

        return false;
    }

    private static async ValueTask<bool> IsItemStillInSellerInventoryAsync(
        IGameContext gameContext,
        PendingPlayerStoreSale pending)
    {
        if (pending.SellerCharacterId == Guid.Empty || pending.ItemId == Guid.Empty)
        {
            return false;
        }

        // Always verify authoritative DB state; never trust unpersisted in-memory inventory/store lists.
        using var sellerCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var sellerChar = await sellerCtx.GetByIdAsync<Character>(pending.SellerCharacterId).ConfigureAwait(false);
        return sellerChar?.Inventory?.Items.Any(i => i.GetId() == pending.ItemId) == true;
    }

    private static async ValueTask<bool> IsItemAlreadyInBuyerInventoryAsync(
        IGameContext gameContext,
        PendingPlayerStoreSale pending)
    {
        if (pending.BuyerCharacterId == Guid.Empty || pending.ItemId == Guid.Empty)
        {
            return false;
        }

        // Always verify authoritative DB state; a failed SaveSaleAsync can leave a phantom detached item in buyer memory.
        using var buyerCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var buyerChar = await buyerCtx.GetByIdAsync<Character>(pending.BuyerCharacterId).ConfigureAwait(false);
        return buyerChar?.Inventory?.Items.Any(i => i.GetId() == pending.ItemId) == true;
    }

    private static HoldOutcome LogMissingItem(PendingPlayerStoreSale pending, ILogger logger)
    {
        logger.LogCritical(
            "Personal store reconciliation: operation {OperationId} was paid (receipt {ReceiptRef}), but item {ItemId} was not found in seller {SellerCharId} or buyer {BuyerCharId}; keeping locked for manual review.",
            pending.OperationId,
            pending.ReceiptReference,
            pending.ItemId,
            pending.SellerCharacterId,
            pending.BuyerCharacterId);
        return HoldOutcome.Retry;
    }
}
