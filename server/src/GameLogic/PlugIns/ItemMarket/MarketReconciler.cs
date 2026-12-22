// <copyright file="MarketReconciler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Persistence;

/// <summary>
/// Shared crash-recovery reconciler for <see cref="MarketPendingPurchase"/> reservations and
/// <see cref="MarketPendingCoinPayout"/> seller coin payouts across startup, periodic ticks, and login.
/// </summary>
public static class MarketReconciler
{
    /// <summary>Default minimum age before live-tick reconciliation probes/releases a pending purchase (matches personal-store grace period).</summary>
    public static readonly TimeSpan DefaultMinAgeForRelease = TimeSpan.FromMinutes(3);

    /// <summary>Tracks in-process active purchase attempts so periodic ticks never race a live debit.</summary>
    private static readonly ConcurrentDictionary<Guid, byte> ActiveAttempts = new();

    /// <summary>Marks an in-process purchase attempt as actively executing.</summary>
    /// <param name="attemptId">The attempt identifier.</param>
    public static void BeginActiveAttempt(Guid attemptId) => ActiveAttempts[attemptId] = 1;

    /// <summary>Unmarks an in-process purchase attempt after completion or rollback.</summary>
    /// <param name="attemptId">The attempt identifier.</param>
    public static void EndActiveAttempt(Guid attemptId) => ActiveAttempts.TryRemove(attemptId, out _);

    /// <summary>Reconciles stranded <see cref="MarketPendingPurchase"/> records against durable DB proofs.</summary>
    /// <param name="engine">The market engine.</param>
    /// <param name="persistence">Realm persistence provider.</param>
    /// <param name="sharedPersistence">Optional shared persistence provider (<c>hnmo</c>).</param>
    /// <param name="gameConfiguration">Game configuration.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="minAge">Minimum age before reconciling (zero at startup, >0 during live ticks).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of pending purchases resolved.</returns>
    public static async ValueTask<int> ReconcilePendingPurchasesAsync(
        MarketEngine engine,
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        ILogger logger,
        TimeSpan minAge,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(gameConfiguration);

        var now = DateTime.UtcNow;
        var resolved = 0;
        foreach (var pending in engine.ListPendingPurchases())
        {
            if (ActiveAttempts.ContainsKey(pending.AttemptId))
            {
                continue;
            }

            if (minAge > TimeSpan.Zero && now - pending.CreatedAtUtc < minAge)
            {
                continue;
            }

            var didResolve = await engine.ReconcilePendingPurchaseAsync(
                pending.AttemptId,
                async (p, token) =>
                {
                    try
                    {
                        if (p.Currency == MarketCurrency.Zen && string.Equals(p.Source, "game", StringComparison.OrdinalIgnoreCase))
                        {
                            using var realmCtx = persistence.CreateNewPlayerContext(gameConfiguration);
                            return await realmCtx.GetAssetOperationAsync(p.AttemptId, token).ConfigureAwait(false) is not null;
                        }

                        var paymentRef = !string.IsNullOrWhiteSpace(p.PaymentReference)
                            ? p.PaymentReference
                            : $"market-buy:{p.Listing.Id}";
                        if (string.Equals(p.Source, "website", StringComparison.OrdinalIgnoreCase))
                        {
                            // Coins kept in another database are taken in one step with an operation of this season's database, whose
                            // number is the attempt. It decides the outcome, there is no receipt with the payment reference then.
                            using (var operationCtx = persistence.CreateNewPlayerContext(gameConfiguration))
                            {
                                if (await operationCtx.GetAssetOperationAsync(p.AttemptId, token).ConfigureAwait(false) is not null)
                                {
                                    return true;
                                }
                            }

                            using var sharedCtx = SharedPersistenceResolver.Resolve(persistence, sharedPersistence).CreateNewPlayerContext(gameConfiguration);
                            return await sharedCtx.GetCashShopCoinGrantByReferenceAsync(paymentRef, token).ConfigureAwait(false) is not null;
                        }

                        using var localCtx = persistence.CreateNewPlayerContext(gameConfiguration);
                        return await localCtx.GetCashShopCoinGrantByReferenceAsync(paymentRef, token).ConfigureAwait(false) is not null;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Market reconciliation: could not probe payment state for pending purchase {AttemptId} ({ListingId}).", p.AttemptId, p.Listing.Id);
                        return null;
                    }
                },
                pending.Source,
                now,
                enqueueItemDelivery: true,
                enqueueZenPayout: true,
                enqueueCoinPayoutOnCommit: true,
                cancellationToken).ConfigureAwait(false);

            if (didResolve)
            {
                resolved++;
                logger.LogInformation("Market reconciliation: resolved pending purchase {AttemptId} for listing {ListingId}.", pending.AttemptId, pending.Listing.Id);
            }
        }

        return resolved;
    }

    /// <summary>Retries durable seller coin payouts via <see cref="MissionCoinGranter"/> inside a live game context.</summary>
    /// <param name="engine">The market engine.</param>
    /// <param name="gameContext">The live game context.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="sellerLoginFilter">Optional seller login filter (e.g. on player login).</param>
    /// <returns>Number of coin payouts completed.</returns>
    public static async ValueTask<int> ReconcileCoinPayoutsInGameAsync(
        MarketEngine engine,
        IGameContext gameContext,
        ILogger logger,
        string? sellerLoginFilter = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(gameContext);

        var completed = 0;
        var now = DateTime.UtcNow;
        foreach (var payout in engine.PeekPendingCoinPayouts(sellerLoginFilter))
        {
            try
            {
                var grant = new CoinGrant(
                    payout.SellerLogin,
                    payout.CoinType,
                    payout.NetAmount,
                    CashShopBalanceReceipt.Describe(CashShopBalanceReason.MarketSale),
                    payout.GrantReference);
                var result = await MissionCoinGranter.GrantOnceAsync(gameContext, grant, "HNMO Item Market").ConfigureAwait(false);
                if (result is CoinGrantResult.Granted or CoinGrantResult.AlreadyGranted)
                {
                    engine.CompletePendingCoinPayout(payout.Id);
                    completed++;
                    logger.LogInformation("Market: completed owed seller coin payout {PayoutId} ({Amount} {Coin}) for {Seller}.", payout.Id, payout.NetAmount, payout.CoinType, payout.SellerLogin);
                }
                else
                {
                    if (result == CoinGrantResult.Invalid)
                    {
                        logger.LogError("Market: owed seller coin payout {PayoutId} ({Amount} {Coin}) for {Seller} returned Invalid; check the payout record.", payout.Id, payout.NetAmount, payout.CoinType, payout.SellerLogin);
                    }

                    engine.MarkCoinPayoutAttempt(payout.Id, now, result.ToString());
                }
            }
            catch (Exception ex)
            {
                engine.MarkCoinPayoutAttempt(payout.Id, now, ex.Message);
                logger.LogWarning(ex, "Market: retry of owed seller coin payout {PayoutId} for {Seller} failed; will retry.", payout.Id, payout.SellerLogin);
            }
        }

        return completed;
    }

    /// <summary>Retries durable seller coin payouts directly via shared persistence (used on startup before game ticks).</summary>
    /// <param name="engine">The market engine.</param>
    /// <param name="persistence">Realm persistence provider.</param>
    /// <param name="sharedPersistence">Optional shared persistence provider (<c>hnmo</c>).</param>
    /// <param name="gameConfiguration">Game configuration.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of coin payouts completed.</returns>
    public static async ValueTask<int> ReconcileCoinPayoutsAsync(
        MarketEngine engine,
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(gameConfiguration);

        var completed = 0;
        var now = DateTime.UtcNow;
        var resolvedProvider = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);

        foreach (var payout in engine.PeekPendingCoinPayouts())
        {
            if (payout.NetAmount <= 0 || !Enum.IsDefined(payout.CoinType))
            {
                continue;
            }

            try
            {
                using var context = resolvedProvider.CreateNewPlayerContext(gameConfiguration);
                if (await context.GetCashShopCoinGrantByReferenceAsync(payout.GrantReference, cancellationToken).ConfigureAwait(false) is not null)
                {
                    engine.CompletePendingCoinPayout(payout.Id);
                    completed++;
                    continue;
                }

                if (await context.GetAccountIdByLoginNameAsync(payout.SellerLogin, cancellationToken).ConfigureAwait(false) is not { } accountId)
                {
                    engine.MarkCoinPayoutAttempt(payout.Id, now, "AccountNotFound");
                    continue;
                }

                var entry = context.CreateNew<CashShopCoinGrant>();
                entry.AccountId = accountId;
                entry.CoinType = payout.CoinType;
                entry.Amount = payout.NetAmount;
                entry.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.MarketSale);
                entry.Reference = payout.GrantReference;
                entry.GrantedBy = "HNMO Item Market";
                entry.CreatedAt = now;

                if (await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    engine.CompletePendingCoinPayout(payout.Id);
                    completed++;
                    logger.LogInformation("Market startup: completed owed seller coin payout {PayoutId} ({Amount} {Coin}) for {Seller}.", payout.Id, payout.NetAmount, payout.CoinType, payout.SellerLogin);
                }
                else
                {
                    engine.MarkCoinPayoutAttempt(payout.Id, now, "SaveReturnedFalse");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try
                {
                    using var probe = resolvedProvider.CreateNewPlayerContext(gameConfiguration);
                    if (await probe.GetCashShopCoinGrantByReferenceAsync(payout.GrantReference, cancellationToken).ConfigureAwait(false) is not null)
                    {
                        engine.CompletePendingCoinPayout(payout.Id);
                        completed++;
                        continue;
                    }
                }
                catch
                {
                    // Ignore probe failure; keep durable payout record for next retry.
                }

                engine.MarkCoinPayoutAttempt(payout.Id, now, ex.Message);
                logger.LogWarning(ex, "Market startup: owed seller coin payout {PayoutId} for {Seller} failed; will retry.", payout.Id, payout.SellerLogin);
            }
        }

        return completed;
    }
}
