// <copyright file="WebsiteMarketController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Item Market website and authenticated account endpoints:
/// public browse (<c>GET /api/website/market</c>), account market view/coins (<c>POST /api/website/market/account</c>),
/// atomic website purchase (<c>POST /api/website/market/buy</c>), and seller cancel (<c>POST /api/website/market/cancel</c>).
/// </summary>
[ApiController]
[Route("api/website/market")]
[RequiresHubFeature("payments-vip:market", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteMarketController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    IServerProvider serverProvider,
    ILogger<WebsiteMarketController> logger,
    ILoginServer? loginServer = null,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> PurchaseGates = new(StringComparer.Ordinal);

    private readonly CashShopCoinService _coinService = new(persistence, gameConfigurationSource, sharedPersistence);

    /// <summary>Gets the public item market listings and rules.</summary>
    /// <returns>Plain-ASCII JSON.</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        var cancellationToken = this.HttpContext.RequestAborted;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.Content("{\"v\":1,\"enabled\":false}", "application/json");
        }

        if (MarketPlugIn.IsClosing || !HNMO.GameLogic.PlugIns.ClassicOptInMigration.IsAllowedForRealm(engine.Configuration, HNMO.GameLogic.PlugIns.ClassicRules.Active))
        {
            return this.Content("{\"v\":1,\"enabled\":false,\"isClosing\":true,\"listings\":[]}", "application/json");
        }

        engine.ExpireDueListings(DateTime.UtcNow);
        return this.Content(MarketStateWriter.WritePublic(engine, DateTime.UtcNow), "application/json");
    }

    /// <summary>Gets an account's market listings, escrow items, pending Zen, and coin balances.</summary>
    /// <param name="request">Credentials.</param>
    /// <returns>Market state plus coin balances.</returns>
    [HttpPost("account")]
    [OpenWhileClosing]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> AccountAsync([FromBody] MarketAccountRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        engine.ExpireDueListings(DateTime.UtcNow);
        if (engine.PeekPendingCoinPayouts(account.LoginName).Count > 0)
        {
            await MarketReconciler.ReconcileCoinPayoutsAsync(engine, persistence, sharedPersistence, configuration, logger, cancellationToken).ConfigureAwait(false);
        }

        var coins = await this.GetEffectiveCoinsAsync(context, account, cancellationToken).ConfigureAwait(false);
        var stateJson = MarketStateWriter.WriteAccountState(engine, account.LoginName, bagItems: null, DateTime.UtcNow);
        return this.Content($"{{\"v\":1,\"state\":{stateJson},\"coins\":{{\"wCoinC\":{coins.WCoinC},\"wCoinP\":{coins.WCoinP},\"goblinPoints\":{coins.GoblinPoints}}}}}", "application/json");
    }

    /// <summary>Atomically purchases a coin listing from the website into the buyer's escrow delivery queue.</summary>
    /// <param name="request">Credentials and listing identifier.</param>
    /// <returns>Updated account state and result.</returns>
    [HttpPost("buy")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> BuyAsync([FromBody] MarketActionRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        if (MarketPlugIn.IsClosing || !HNMO.GameLogic.PlugIns.ClassicOptInMigration.IsAllowedForRealm(engine.Configuration, HNMO.GameLogic.PlugIns.ClassicRules.Active))
        {
            return this.StatusCode(403, new { error = "closing" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        if (string.IsNullOrWhiteSpace(request.ListingId))
        {
            return this.BadRequest(new { error = "listing" });
        }

        if (TestModeSpeedController.Default.HasUsedSpeedUp(account.LoginName))
        {
            return this.StatusCode(403, new { error = "test_speed" });
        }

        // The market's one-off access fee is paid in the game (Shift+T).
        if (!engine.HasBuyerAccess(account.LoginName))
        {
            return this.StatusCode(403, new { error = "access", fee = engine.Configuration.BuyerAccessFee, coin = engine.Configuration.AccessFeeCoinType.ToString() });
        }

        // One purchase of an account at a time: two requests at once would both see the same balance and
        // both get their item, while the second debit finds nothing left to take.
        var gate = PurchaseGates.GetOrAdd(account.LoginName.ToUpperInvariant(), static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        // While the account plays, a purchase in the game could spend the same coins at the same moment (audit 1.5):
        // the account is held at the login server for the purchase, as the VIP and gift box pages do. Playing, the
        // player buys in the game (Shift+T).
        var reservation = System.Security.Cryptography.RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        var reserved = false;
        try
        {
            if (loginServer is not null)
            {
                if (await loginServer.GetSnapshotAsync().ConfigureAwait(false) is { } preSnapshot
                    && preSnapshot.ContainsKey(account.LoginName))
                {
                    return this.Conflict(new { error = "online" });
                }

                reserved = await loginServer.TryReserveAccountAsync(account.LoginName, reservation).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
                if (!reserved)
                {
                    return this.Conflict(new { error = "online" });
                }

                if (await loginServer.GetSnapshotAsync().ConfigureAwait(false) is { } postSnapshot
                    && postSnapshot.ContainsKey(account.LoginName))
                {
                    return this.Conflict(new { error = "online" });
                }
            }

            if (await this.FindOnlinePlayerAsync(account.LoginName).ConfigureAwait(false) is not null)
            {
                return this.Conflict(new { error = "online" });
            }

            // The account was read before the wait: another purchase or a game session may have changed its coins since then.
            using var owned = persistence.CreateNewPlayerContext(configuration);
            if (await this.AuthenticateAsync(owned, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } current)
            {
                return this.Unauthorized(new { error = "login" });
            }

            return await this.BuyLockedAsync(engine, configuration, owned, current, request.ListingId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (reserved)
            {
                await loginServer!.ReleaseAccountReservationAsync(account.LoginName, reservation).ConfigureAwait(false);
            }

            gate.Release();
        }
    }

    private async Task<IActionResult> BuyLockedAsync(MarketEngine engine, GameConfiguration configuration, IPlayerContext context, Account account, string listingId, CancellationToken cancellationToken)
    {
        var attemptId = Guid.NewGuid();
        MarketReconciler.BeginActiveAttempt(attemptId);
        try
        {
            var (claim, pendingPurchase) = engine.TryClaimAndRecordPendingPurchase(attemptId, account.LoginName, listingId, "website", DateTime.UtcNow);
            if (claim.Result != MarketClaimResult.Claimed || claim.Listing is null || pendingPurchase is null)
            {
                var err = claim.Result == MarketClaimResult.CannotBuyOwnListing ? "own" : "sold";
                return await this.ActionResponseAsync(engine, context, account, err, null, null, cancellationToken).ConfigureAwait(false);
            }

            var listing = claim.Listing;
            var finalized = false;
            var keepPendingForReconciliation = false;
            try
            {
                // K3: an item bound while it was listed is not sold, as in game: checked before any debit. The listing is
                // taken down and the item goes back to the seller's claim list; nobody is charged.
                if (await HNMO.GameLogic.PlugIns.HeldItems.IsBoundNowAsync(context, listing.Item.StorageId, listing.Item.Serial).ConfigureAwait(false))
                {
                    engine.RestoreClaimedListing(listing);
                    engine.CancelListing(listing.SellerLogin, listing.Id, isAdmin: true, "bound", DateTime.UtcNow);
                    finalized = true;
                    logger.LogWarning("Item Market (website): listing {ListingId} holds an item bound since it was listed; it is returned to {Seller}.", listing.Id, listing.SellerLogin);
                    return await this.ActionResponseAsync(
                        engine,
                        context,
                        account,
                        "ItemBound",
                        "This item is bound now and can't be sold; it was returned to its seller.",
                        "Vật phẩm này đã bị khóa nên không bán được; đã trả lại người bán.",
                        cancellationToken).ConfigureAwait(false);
                }

                if (listing.Currency == MarketCurrency.Zen)
                {
                    return await this.ActionResponseAsync(
                        engine,
                        context,
                        account,
                        "zenGameOnly",
                        "Zen listings must be bought in-game (Shift+T).",
                        "Vật phẩm bán bằng Zen chỉ có thể mua trong game (Shift+T).",
                        cancellationToken).ConfigureAwait(false);
                }

                var coinType = ToCoinType(listing.Currency);
                var now = DateTime.UtcNow;
                var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
                var useSharedCoins = SharedPersistenceResolver.IsSeparateProvider(persistence, shared);
                if (useSharedCoins)
                {
                    await WebsiteSharedAccountAuth.ApplyPendingSharedCoinsToRealmAsync(persistence, sharedPersistence, configuration, account, now, cancellationToken).ConfigureAwait(false);
                }

                if (useSharedCoins && SharedAccountStore.Current is ICoordinatedSharedCoinStore coordinatedStore)
                {
                    // The coins of all seasons are in another database: taken there and here in one step. The reconciler finds
                    // the outcome by the attempt, so the listing stays reserved until it's known.
                    keepPendingForReconciliation = true;
                    var outcome = await ExecuteCoordinatedBuyerDebitAsync(
                        coordinatedStore,
                        persistence,
                        configuration,
                        context,
                        account,
                        listing,
                        coinType,
                        logger,
                        cancellationToken,
                        attemptId).ConfigureAwait(false);
                    if (outcome == SharedCoinCommitOutcome.Uncertain)
                    {
                        logger.LogError("Item Market (website): coin debit outcome uncertain for {ListingId} (attempt {AttemptId}); keeping pending purchase for deferred reconciliation.", listing.Id, attemptId);
                        return await this.ActionResponseAsync(
                            engine,
                            context,
                            account,
                            "PaymentPending",
                            "Could not confirm payment outcome; it will reconcile automatically.",
                            "Chưa xác nhận được giao dịch; hệ thống sẽ tự đối soát lại.",
                            cancellationToken).ConfigureAwait(false);
                    }

                    if (outcome is not (SharedCoinCommitOutcome.Committed or SharedCoinCommitOutcome.AlreadyCommitted or SharedCoinCommitOutcome.CanonicalCommitDeferred))
                    {
                        keepPendingForReconciliation = false;
                        var (errorCode, messageEn, messageVi) = outcome == SharedCoinCommitOutcome.Refused
                            ? ("InsufficientFunds", $"Not enough {listing.Currency} ({listing.Price:N0} needed).", $"Không đủ {listing.Currency} (cần {listing.Price:N0}).")
                            : ("PaymentFailed", "Could not deduct coins; purchase rolled back.", "Không thể trừ coin; giao dịch đã hoàn tác.");
                        return await this.ActionResponseAsync(engine, context, account, errorCode, messageEn, messageVi, cancellationToken).ConfigureAwait(false);
                    }

                    await this.PaySellerOrQueueAsync(engine, claim, listing, coinType, now).ConfigureAwait(false);
                    return await this.FinishPurchaseAsync(engine, context, account, claim, listing, now, () => finalized = true, cancellationToken).ConfigureAwait(false);
                }

                IPlayerContext coinContext = context;
                IPlayerContext? ownedSharedContext = null;
                Account coinAccount = account;
                if (useSharedCoins)
                {
                    ownedSharedContext = shared.CreateNewPlayerContext(configuration);
                    coinContext = ownedSharedContext;
                    coinAccount = await ownedSharedContext.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false) ?? account;
                }

                try
                {
                    var pending = (await coinContext.GetPendingCashShopCoinGrantsAsync(coinAccount.GetId(), cancellationToken).ConfigureAwait(false))
                        .Where(g => g.CoinType == coinType)
                        .ToList();
                    var baseBalance = GetAccountCoins(coinAccount, coinType);
                    var available = Math.Max(0L, baseBalance + pending.Sum(g => (long)g.Amount));

                    if (available < listing.Price)
                    {
                        return await this.ActionResponseAsync(
                            engine,
                            context,
                            account,
                            "InsufficientFunds",
                            $"Not enough {listing.Currency} ({listing.Price:N0} needed).",
                            $"Không đủ {listing.Currency} (cần {listing.Price:N0}).",
                            cancellationToken).ConfigureAwait(false);
                    }

                    // Apply only grants that fit in int without overflowing int.MaxValue; leave any excess pending.
                    var runningBalance = (long)baseBalance;
                    var appliedGrants = new List<CashShopCoinGrant>(pending.Count);
                    foreach (var p in pending)
                    {
                        if (p.Amount > 0 && runningBalance + p.Amount > int.MaxValue)
                        {
                            continue;
                        }

                        runningBalance += p.Amount;
                        appliedGrants.Add(p);
                    }

                    var netAfterDebit = runningBalance - listing.Price;
                    if (netAfterDebit is < 0 or > int.MaxValue)
                    {
                        return await this.ActionResponseAsync(
                            engine,
                            context,
                            account,
                            "BalanceOverflow",
                            $"Cannot deduct {listing.Price:N0} {listing.Currency} right now because pending grants exceed the balance cap.",
                            $"Không thể trừ {listing.Price:N0} {listing.Currency} lúc này do phần coin chờ vượt giới hạn số dư.",
                            cancellationToken).ConfigureAwait(false);
                    }

                    var newBalance = (int)netAfterDebit;
                    SetAccountCoins(coinAccount, coinType, newBalance);
                    foreach (var p in appliedGrants)
                    {
                        p.AppliedAt = now;
                    }

                    var receipt = coinContext.CreateNew<CashShopCoinGrant>();
                    receipt.AccountId = coinAccount.GetId();
                    receipt.CoinType = coinType;
                    receipt.Amount = -listing.Price;
                    receipt.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.MarketPurchase);
                    receipt.Reference = pendingPurchase.PaymentReference;
                    receipt.GrantedBy = "HNMO Item Market";
                    receipt.CreatedAt = now;
                    receipt.AppliedAt = now;

                    bool saved;
                    var uncertain = false;
                    // Keep PendingPurchase until coin debit is proven absent; never restore the listing after commit,
                    // on an unknown save exception (never trust a single immediate negative probe), or if subsequent steps throw.
                    keepPendingForReconciliation = true;
                    try
                    {
                        saved = await coinContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (PersistenceConflictException ex)
                    {
                        logger.LogWarning(ex, "Item Market (website): persistence conflict saving coin debit for {ListingId}.", listing.Id);
                        saved = false;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(ex, "Item Market (website): coin debit save outcome uncertain for {ListingId} (receipt {Reference}); keeping pending purchase for deferred reconciliation.", listing.Id, pendingPurchase.PaymentReference);
                        saved = false;
                        uncertain = true;
                    }

                    if (uncertain)
                    {
                        keepPendingForReconciliation = true;
                        return await this.ActionResponseAsync(
                            engine,
                            context,
                            account,
                            "PaymentPending",
                            "Could not confirm payment outcome; it will reconcile automatically.",
                            "Chưa xác nhận được giao dịch; hệ thống sẽ tự đối soát lại.",
                            cancellationToken).ConfigureAwait(false);
                    }

                    if (!saved)
                    {
                        keepPendingForReconciliation = false;
                        return await this.ActionResponseAsync(
                            engine,
                            context,
                            account,
                            "PaymentFailed",
                            "Could not deduct coins; purchase rolled back.",
                            "Không thể trừ coin; giao dịch đã hoàn tác.",
                            cancellationToken).ConfigureAwait(false);
                    }

                    if (useSharedCoins)
                    {
                        SetAccountCoins(account, coinType, newBalance);
                        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    await this.PaySellerOrQueueAsync(engine, claim, listing, coinType, now).ConfigureAwait(false);
                }
                finally
                {
                    ownedSharedContext?.Dispose();
                }

                return await this.FinishPurchaseAsync(engine, context, account, claim, listing, now, () => finalized = true, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (!finalized && !keepPendingForReconciliation)
                {
                    engine.RestoreClaimedListing(listing);
                }
            }
        }
        finally
        {
            MarketReconciler.EndActiveAttempt(attemptId);
        }
    }

    /// <summary>Hands the item of a paid purchase to the buyer's claim list and answers the website.</summary>
    private async Task<IActionResult> FinishPurchaseAsync(MarketEngine engine, IPlayerContext context, Account account, MarketBuyClaim claim, MarketListing listing, DateTime now, Action finalized, CancellationToken cancellationToken)
    {
        engine.FinalizePurchase(
            account.LoginName,
            claim,
            "website",
            now,
            enqueueItemDelivery: true,
            enqueueZenPayout: false);
        finalized();

        logger.LogInformation("Item Market (website): {Buyer} bought {Item} ({ListingId}) from {Seller} for {Price} {Currency}.", account.LoginName, listing.Item.NameEn, listing.Id, listing.SellerLogin, listing.Price, listing.Currency);

        await this.RefreshOnlinePlayersAsync(account.LoginName, listing.SellerLogin).ConfigureAwait(false);
        return await this.ActionResponseAsync(
            engine,
            context,
            account,
            "Bought",
            $"Bought {listing.Item.NameEn}! Claim it in-game via Market (Shift+T).",
            $"Đã mua {listing.Item.NameVi}! Vào game bấm Chợ (Shift+T) để nhận.",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pays the seller of a purchase whose coins are taken. When that fails, the payout is kept in the market's file
    /// and tried again, so the buyer gets the item and the seller the coins, both once.
    /// </summary>
    private async ValueTask PaySellerOrQueueAsync(MarketEngine engine, MarketBuyClaim claim, MarketListing listing, CashShopCoinType coinType, DateTime now)
    {
        if (claim.NetAmount > 0)
        {
            var sellerPaid = false;
            string? sellerError = null;
            try
            {
                var (sellerStatus, _) = await this._coinService.GrantAsync(
                    listing.SellerLogin,
                    coinType,
                    claim.NetAmount,
                    CashShopBalanceReceipt.Describe(CashShopBalanceReason.MarketSale),
                    $"market:{listing.Id}",
                    "HNMO Item Market",
                    CancellationToken.None).ConfigureAwait(false);
                sellerPaid = sellerStatus is CashShopCoinGrantStatus.Created or CashShopCoinGrantStatus.AlreadyGranted;
                if (!sellerPaid)
                {
                    sellerError = sellerStatus.ToString();
                }
            }
            catch (Exception ex)
            {
                sellerError = ex.Message;
                logger.LogError(ex, "Item Market (website): immediate seller payout for {Seller} (listing {ListingId}) failed; queuing durable retry.", listing.SellerLogin, listing.Id);
            }

            if (!sellerPaid)
            {
                engine.RecordPendingCoinPayout(listing.Id, listing.SellerLogin, coinType, claim.NetAmount, now, sellerError);
            }
        }
    }

    private static int GetAccountCoins(Account account, CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => account.WCoinC,
        CashShopCoinType.WCoinP => account.WCoinP,
        _ => account.GoblinPoints,
    };

    private static void SetAccountCoins(Account account, CashShopCoinType coinType, int value)
    {
        switch (coinType)
        {
            case CashShopCoinType.WCoinC:
                account.WCoinC = value;
                break;
            case CashShopCoinType.WCoinP:
                account.WCoinP = value;
                break;
            default:
                account.GoblinPoints = value;
                break;
        }
    }

    /// <summary>Cancels a seller's listing from the website and moves the item to escrow delivery.</summary>
    /// <param name="request">Credentials and listing identifier.</param>
    /// <returns>Updated account state and result.</returns>
    [HttpPost("cancel")]
    [OpenWhileClosing]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> CancelAsync([FromBody] MarketActionRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        if (string.IsNullOrWhiteSpace(request.ListingId))
        {
            return this.BadRequest(new { error = "listing" });
        }

        if (!engine.CancelListing(account.LoginName, request.ListingId, isAdmin: false, "website", DateTime.UtcNow))
        {
            return await this.ActionResponseAsync(
                engine,
                context,
                account,
                "CancelFailed",
                "Listing not found or no longer active.",
                "Không tìm thấy tin đăng.",
                cancellationToken).ConfigureAwait(false);
        }

        logger.LogInformation("Item Market (website): {Seller} canceled listing {ListingId}.", account.LoginName, request.ListingId);
        await this.RefreshOnlinePlayersAsync(account.LoginName, null).ConfigureAwait(false);
        return await this.ActionResponseAsync(
            engine,
            context,
            account,
            "Canceled",
            "Listing canceled. Claim your item in-game via Market (Shift+T).",
            "Đã hủy tin đăng. Vào game bấm Chợ (Shift+T) để nhận lại đồ.",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Debits the buyer through <see cref="SharedCoinCoordinator.ExecuteAsync"/> with a unique per-attempt operation ID
    /// and durable <see cref="AssetOperation"/> receipt so split-DB crashes never leave partial debits and retries after
    /// a refund never reuse a previously committed receipt.
    /// </summary>
    /// <param name="coordinatedStore">The coordinated canonical shared coin store.</param>
    /// <param name="realmPersistence">The realm persistence provider used for verification contexts.</param>
    /// <param name="configuration">The realm game configuration.</param>
    /// <param name="localContext">The local realm player context.</param>
    /// <param name="account">The local mirrored buyer account.</param>
    /// <param name="listing">The claimed market listing.</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="opLogger">Optional logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="attemptId">Optional unique per-attempt identifier (defaults to a fresh <see cref="Guid"/>).</param>
    /// <returns>The coordinator commit outcome.</returns>
    internal static async ValueTask<SharedCoinCommitOutcome> ExecuteCoordinatedBuyerDebitAsync(
        ICoordinatedSharedCoinStore coordinatedStore,
        IPersistenceContextProvider realmPersistence,
        GameConfiguration configuration,
        IPlayerContext localContext,
        Account account,
        MarketListing listing,
        CashShopCoinType coinType,
        ILogger? opLogger,
        CancellationToken cancellationToken,
        Guid? attemptId = null)
    {
        var realm = SharedCoinRealm.Current;
        var debitDelta = coinType switch
        {
            CashShopCoinType.WCoinC => new CoinBalances(-listing.Price, 0, 0),
            CashShopCoinType.WCoinP => new CoinBalances(0, -listing.Price, 0),
            _ => new CoinBalances(0, 0, -listing.Price),
        };
        var operationId = attemptId is { } id && id != Guid.Empty ? id : Guid.NewGuid();
        var payload = $"{realm}|market-buy|{listing.Id}|{account.LoginName}|{debitDelta.WCoinC},{debitDelta.WCoinP},{debitDelta.GoblinPoints}|{operationId:N}";
        var hashBytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload));
        var payloadHash = Convert.ToHexStringLower(hashBytes);

        try
        {
            var result = await SharedCoinCoordinator.ExecuteAsync(
                coordinatedStore,
                localContext,
                () => realmPersistence.CreateNewPlayerContext(configuration),
                account,
                operationId,
                debitDelta,
                "market-buy",
                "website",
                payloadHash,
                realm,
                opLogger,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.Outcome;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            opLogger?.LogError(ex, "Item Market (website): coordinated buyer debit failed for {Login} ({ListingId}).", account.LoginName, listing.Id);
            return SharedCoinCommitOutcome.Uncertain;
        }
    }

    private static CashShopCoinType ToCoinType(MarketCurrency currency) => currency switch
    {
        MarketCurrency.WCoinC => CashShopCoinType.WCoinC,
        MarketCurrency.WCoinP => CashShopCoinType.WCoinP,
        _ => CashShopCoinType.GoblinPoints,
    };

    private ValueTask<Account?> AuthenticateAsync(IPlayerContext context, GameConfiguration configuration, string? loginName, string? password, CancellationToken cancellationToken)
        => WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, context, configuration, loginName, password, cancellationToken);

    private async Task<IActionResult> ActionResponseAsync(
        MarketEngine engine,
        IPlayerContext context,
        Account account,
        string result,
        string? messageEn,
        string? messageVi,
        CancellationToken cancellationToken)
    {
        var coins = await this.GetEffectiveCoinsAsync(context, account, cancellationToken).ConfigureAwait(false);
        var stateJson = MarketStateWriter.WriteAccountState(engine, account.LoginName, bagItems: null, DateTime.UtcNow, result, messageEn, messageVi);
        return this.Content($"{{\"v\":1,\"result\":\"{result}\",\"state\":{stateJson},\"coins\":{{\"wCoinC\":{coins.WCoinC},\"wCoinP\":{coins.WCoinP},\"goblinPoints\":{coins.GoblinPoints}}}}}", "application/json");
    }

    private async Task<(int WCoinC, int WCoinP, int GoblinPoints)> GetEffectiveCoinsAsync(
        IPlayerContext context,
        Account account,
        CancellationToken cancellationToken)
    {
        var live = await this.FindOnlinePlayerAsync(account.LoginName).ConfigureAwait(false);
        IPlayerContext coinContext = context;
        IPlayerContext? ownedShared = null;
        Account? sharedAccount = null;
        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        if (SharedPersistenceResolver.IsSeparateProvider(persistence, shared))
        {
            var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            ownedShared = shared.CreateNewPlayerContext(configuration);
            coinContext = ownedShared;
            sharedAccount = await ownedShared.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var effectiveAccount = sharedAccount ?? account;
            var baseC = live?.Account?.WCoinC ?? effectiveAccount.WCoinC;
            var baseP = live?.Account?.WCoinP ?? effectiveAccount.WCoinP;
            var baseG = live?.Account?.GoblinPoints ?? effectiveAccount.GoblinPoints;

            var pending = await coinContext.GetPendingCashShopCoinGrantsAsync(effectiveAccount.GetId(), cancellationToken).ConfigureAwait(false);
            var c = Math.Max(0L, baseC + pending.Where(g => g.CoinType == CashShopCoinType.WCoinC).Sum(g => (long)g.Amount));
            var p = Math.Max(0L, baseP + pending.Where(g => g.CoinType == CashShopCoinType.WCoinP).Sum(g => (long)g.Amount));
            var g = Math.Max(0L, baseG + pending.Where(g => g.CoinType == CashShopCoinType.GoblinPoints).Sum(g => (long)g.Amount));
            return ((int)Math.Min(int.MaxValue, c), (int)Math.Min(int.MaxValue, p), (int)Math.Min(int.MaxValue, g));
        }
        finally
        {
            ownedShared?.Dispose();
        }
    }

    private async Task<Player?> FindOnlinePlayerAsync(string login)
    {
        foreach (var ctx in serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).Distinct())
        {
            var players = await ctx.GetPlayersAsync().ConfigureAwait(false);
            var hit = players.FirstOrDefault(p => string.Equals(p.Account?.LoginName, login, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    private async Task RefreshOnlinePlayersAsync(string buyerLogin, string? sellerLogin)
    {
        foreach (var ctx in serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).Distinct())
        {
            var plugIn = MarketPlugIn.Get(ctx);
            var players = await ctx.GetPlayersAsync().ConfigureAwait(false);
            foreach (var p in players)
            {
                var name = p.Account?.LoginName;
                if (name is null)
                {
                    continue;
                }

                if (string.Equals(name, buyerLogin, StringComparison.OrdinalIgnoreCase)
                    || (sellerLogin is not null && string.Equals(name, sellerLogin, StringComparison.OrdinalIgnoreCase)))
                {
                    await p.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
                    if (plugIn is not null)
                    {
                        await plugIn.SendStateAsync(p, requested: false).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private async Task<MarketEngine?> EngineAsync(CancellationToken cancellationToken)
    {
        var configuration = await PlugInSettings.ReadActiveOrClosingAsync<MarketConfiguration>(persistence, typeof(MarketPlugIn), () => new MarketConfiguration(), cancellationToken).ConfigureAwait(false);
        return configuration is null
            ? null
            : new MarketEngine(configuration, MarketStore.Open(configuration.FileName), enabled: true);
    }
}
