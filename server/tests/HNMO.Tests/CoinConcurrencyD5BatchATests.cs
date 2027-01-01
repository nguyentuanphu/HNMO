// <copyright file="CoinConcurrencyD5BatchATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit tests for 1.0.9 Task D5 Batch A coin concurrency hardening.
/// </summary>
[TestFixture]
public class CoinConcurrencyD5BatchATests
{
    /// <summary>
    /// Verifies the PostgreSQL relative SQL statements use bigint arithmetic, parameterized inputs,
    /// and strict <c>0..2147483647</c> guards.
    /// </summary>
    [Test]
    public void PlayerContextSqlUsesBigIntBoundsAndParameters()
    {
        var sql = PlayerContext.AdjustAccountCoinsSql;
        Assert.That(sql, Does.Contain("UPDATE data.\"Account\""));
        Assert.That(sql, Does.Contain("(\"WCoinC\"::bigint + @c)::int"));
        Assert.That(sql, Does.Contain("(\"WCoinP\"::bigint + @p)::int"));
        Assert.That(sql, Does.Contain("(\"GoblinPoints\"::bigint + @g)::int"));
        Assert.That(sql, Does.Contain("WHERE \"Id\" = @id"));
        Assert.That(sql, Does.Contain("(\"WCoinC\"::bigint + @c) BETWEEN 0 AND 2147483647"));
        Assert.That(sql, Does.Contain("(\"WCoinP\"::bigint + @p) BETWEEN 0 AND 2147483647"));
        Assert.That(sql, Does.Contain("(\"GoblinPoints\"::bigint + @g) BETWEEN 0 AND 2147483647"));
        Assert.That(sql, Does.Contain("RETURNING \"WCoinC\", \"WCoinP\", \"GoblinPoints\""));

        var selectSql = PlayerContext.SelectAccountCoinsSql;
        Assert.That(selectSql, Does.Contain("SELECT \"WCoinC\", \"WCoinP\", \"GoblinPoints\""));
        Assert.That(selectSql, Does.Contain("FROM data.\"Account\""));
        Assert.That(selectSql, Does.Contain("WHERE \"Id\" = @id"));
        Assert.That(selectSql, Does.Contain("BETWEEN 0 AND 2147483647"));
    }

    /// <summary>
    /// Verifies concurrent debits and credits via <see cref="IPlayerContext.TryAdjustAccountCoinsAsync"/>
    /// never lose updates or go negative on <see cref="PlayerInMemoryContext"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TryAdjustAccountCoinsAsyncHandlesConcurrentUpdatesAtomicallyAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var accountId = await CreateStoredAccountAsync(provider, wCoinC: 100, wCoinP: 50, goblinPoints: 0).ConfigureAwait(false);

        const int debitCount = 40;
        const int creditCount = 20;
        var debitTasks = Enumerable.Range(0, debitCount).Select(_ => Task.Run(async () =>
        {
            using var ctx = provider.CreateNewPlayerContext(new GameConfiguration());
            return await ctx.TryAdjustAccountCoinsAsync(accountId, deltaC: -5, deltaP: 0, deltaG: 0).ConfigureAwait(false);
        }));
        var creditTasks = Enumerable.Range(0, creditCount).Select(_ => Task.Run(async () =>
        {
            using var ctx = provider.CreateNewPlayerContext(new GameConfiguration());
            return await ctx.TryAdjustAccountCoinsAsync(accountId, deltaC: 3, deltaP: 0, deltaG: 2).ConfigureAwait(false);
        }));

        var results = await Task.WhenAll(debitTasks.Concat(creditTasks)).ConfigureAwait(false);
        var debitResults = results.Take(debitCount).ToList();
        var creditResults = results.Skip(debitCount).ToList();
        var acceptedDebits = debitResults.Count(r => r.HasValue);
        Assert.That(creditResults.All(r => r.HasValue), Is.True);

        using var check = provider.CreateNewPlayerContext(new GameConfiguration());
        var finalBalances = await check.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false);
        Assert.That(finalBalances, Is.Not.Null);
        var expectedC = 100 + (creditCount * 3) - (acceptedDebits * 5);
        Assert.That(finalBalances!.Value.WCoinC, Is.EqualTo(expectedC));
        Assert.That(finalBalances.Value.WCoinC, Is.GreaterThanOrEqualTo(0));
        Assert.That(finalBalances.Value.WCoinP, Is.EqualTo(50));
        Assert.That(finalBalances.Value.GoblinPoints, Is.EqualTo(creditCount * 2));
    }

    /// <summary>
    /// Verifies underflow, <see cref="int.MaxValue"/> overflow, missing account, and zero-delta semantics.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TryAdjustAccountCoinsAsyncEnforcesBoundsAndNoOpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var accountId = await CreateStoredAccountAsync(provider, wCoinC: 10, wCoinP: int.MaxValue - 5, goblinPoints: 0).ConfigureAwait(false);

        using var ctx = provider.CreateNewPlayerContext(new GameConfiguration());

        Assert.That(await ctx.TryAdjustAccountCoinsAsync(Guid.Empty, 1, 0, 0).ConfigureAwait(false), Is.Null);
        Assert.That(await ctx.TryAdjustAccountCoinsAsync(Guid.NewGuid(), 0, 0, 0).ConfigureAwait(false), Is.Null);

        // Underflow on WCoinC must leave WCoinP and GoblinPoints untouched.
        Assert.That(await ctx.TryAdjustAccountCoinsAsync(accountId, -11, -1, 5).ConfigureAwait(false), Is.Null);
        Assert.That(await ctx.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false), Is.EqualTo(new CoinBalances(10, int.MaxValue - 5, 0)));

        // Overflow on WCoinP must leave WCoinC and GoblinPoints untouched.
        Assert.That(await ctx.TryAdjustAccountCoinsAsync(accountId, 1, 6, 5).ConfigureAwait(false), Is.Null);
        Assert.That(await ctx.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false), Is.EqualTo(new CoinBalances(10, int.MaxValue - 5, 0)));

        // Exact boundary fit succeeds.
        var fitted = await ctx.TryAdjustAccountCoinsAsync(accountId, -10, 5, 7).ConfigureAwait(false);
        Assert.That(fitted, Is.EqualTo(new CoinBalances(0, int.MaxValue, 7)));
    }

    /// <summary>
    /// Verifies <see cref="CashShopCoinExtensions.TryAddCashShopCoins"/> and
    /// <see cref="CashShopCoinExtensions.TrySubtractCashShopCoins"/> boundary and invalid-input behavior.
    /// </summary>
    [Test]
    public void CashShopCoinExtensionsEnforceLongBounds()
    {
        var account = new HNMO.Persistence.BasicModel.Account { WCoinC = 10, WCoinP = int.MaxValue - 2, GoblinPoints = 0 };

        Assert.That(account.TryAddCashShopCoins(CashShopCoinType.WCoinC, 0), Is.True);
        Assert.That(account.TryAddCashShopCoins(CashShopCoinType.WCoinC, -1), Is.False);
        Assert.That(account.TryAddCashShopCoins((CashShopCoinType)99, 1), Is.False);
        Assert.That(account.TryAddCashShopCoins(CashShopCoinType.WCoinP, 3), Is.False);
        Assert.That(account.WCoinP, Is.EqualTo(int.MaxValue - 2));
        Assert.That(account.TryAddCashShopCoins(CashShopCoinType.WCoinP, 2), Is.True);
        Assert.That(account.WCoinP, Is.EqualTo(int.MaxValue));

        Assert.That(account.TrySubtractCashShopCoins(CashShopCoinType.WCoinC, 0), Is.True);
        Assert.That(account.TrySubtractCashShopCoins(CashShopCoinType.WCoinC, -1), Is.False);
        Assert.That(account.TrySubtractCashShopCoins((CashShopCoinType)99, 1), Is.False);
        Assert.That(account.TrySubtractCashShopCoins(CashShopCoinType.WCoinC, 11), Is.False);
        Assert.That(account.WCoinC, Is.EqualTo(10));
        Assert.That(account.TrySubtractCashShopCoins(CashShopCoinType.WCoinC, 10), Is.True);
        Assert.That(account.WCoinC, Is.Zero);
    }

    /// <summary>
    /// Verifies <see cref="AccountCoinShopCurrencyExchange"/> credits the seller via a pending ledger grant
    /// without blocking on or overwriting the seller's concurrent unrelated save or spend.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PersonalStoreCoinExchangePreventsCrossContextLostUpdateAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);

        var sellerId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        seller.Account = CreateMockAccount(sellerId, wCoinC: 50);
        buyer.Account = CreateMockAccount(buyerId, wCoinC: 100);

        var exchange = new AccountCoinShopCurrencyExchange();
        var price = new ShopPrice(30, CoinType: CashShopCoinType.WCoinC);
        using var itemContext = gameContext.PersistenceContextProvider.CreateNewTradeContext();
        var purchase = new ShopPurchase(buyer, seller, price, itemContext);

        // Hold the seller's persistence lock across TryPayAsync to prove the buyer never acquires it
        // and never mutates the seller's account directly.
        await seller.RunPersistenceExclusiveAsync(async () =>
        {
            var result = await exchange.TryPayAsync(purchase).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(ShopPaymentResult.Success));
            Assert.That(buyer.Account.WCoinC, Is.EqualTo(70));
            Assert.That(seller.Account.WCoinC, Is.EqualTo(50));

            // Seller concurrently modifies an unrelated field, spends coins, and saves.
            seller.Account.EMail = "seller@example.invalid";
            Assert.That(seller.Account.TrySubtractCashShopCoins(CashShopCoinType.WCoinC, 20), Is.True);
            await seller.SaveProgressAsync().ConfigureAwait(false);
            Assert.That(seller.Account.WCoinC, Is.EqualTo(30));
        }).ConfigureAwait(false);

        await seller.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        Assert.That(seller.Account.WCoinC, Is.EqualTo(60));
        Assert.That(seller.Account.EMail, Is.EqualTo("seller@example.invalid"));
    }

    /// <summary>
    /// Verifies <see cref="EscrowContractsPlugIn"/> refund protection never wraps past <see cref="int.MaxValue"/>
    /// and queues the unapplied overflow refund as a pending ledger grant.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task EscrowRefundOverflowQueuesPendingGrantInsteadOfWrappingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = CreateMockAccount(accountId, wCoinC: int.MaxValue - 5);

        Assert.That(EscrowContractsPlugIn.TryDebitAccountCoins(player, CashShopCoinType.WCoinC, -1, out _), Is.False);
        Assert.That(EscrowContractsPlugIn.TryDebitAccountCoins(player, CashShopCoinType.WCoinC, 100, out var receipt), Is.True);
        Assert.That(player.Account.WCoinC, Is.EqualTo(int.MaxValue - 105));

        // Simulate concurrent credits pushing the balance to int.MaxValue before refund runs.
        player.Account.WCoinC = int.MaxValue;
        await EscrowContractsPlugIn.RefundAccountCoinsAsync(player, CashShopCoinType.WCoinC, 100, receipt).ConfigureAwait(false);

        Assert.That(player.Account.WCoinC, Is.EqualTo(int.MaxValue));
        var pending = await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(accountId).ConfigureAwait(false);
        Assert.That(pending.Single().Amount, Is.EqualTo(100));
        Assert.That(pending.Single().CoinType, Is.EqualTo(CashShopCoinType.WCoinC));
        Assert.That(pending.Single().AppliedAt, Is.Null);
    }

    /// <summary>
    /// Verifies <see cref="GoblinPointsForPlayTimePlugIn"/> persists rewards atomically via
    /// <see cref="IPlayerContext.TryAdjustAccountCoinsAsync"/> for stored accounts and caps at <see cref="int.MaxValue"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoblinPointsForPlayTimePersistsAtomicallyForStoredAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        player.Attributes![Stats.Level] = 10;

        var storedAccount = player.PersistenceContext.CreateNew<Account>();
        storedAccount.GoblinPoints = int.MaxValue - 3;
        var accountId = storedAccount.GetId();
        Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);

        player.Account = storedAccount;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);

        var plugIn = new GoblinPointsForPlayTimePlugIn
        {
            Configuration = new GoblinPointsForPlayTimeConfiguration { Interval = TimeSpan.Zero, Points = 10 },
        };

        await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
        Assert.That(storedAccount.GoblinPoints, Is.EqualTo(int.MaxValue));

        using (var verify = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration))
        {
            var persisted = await verify.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false);
            Assert.That(persisted, Is.EqualTo(new CoinBalances(0, 0, int.MaxValue)));
            var history = await verify.GetCashShopCoinHistoryAsync(accountId, 0, 10).ConfigureAwait(false);
            Assert.That(history.Single().Amount, Is.EqualTo(3));
            Assert.That(CashShopBalanceReceipt.Read(history.Single().Reason)?.Action, Is.EqualTo(nameof(CashShopBalanceReason.PlayTime)));
        }

        // Second tick while already at int.MaxValue must not record a zero-amount grant.
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
        var historyAfter = await player.PersistenceContext.GetCashShopCoinHistoryAsync(accountId, 0, 10).ConfigureAwait(false);
        Assert.That(historyAfter, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies <see cref="ResetApplier.TryTakeCoins"/> aggregates duplicate coin entries using <see cref="long"/>
    /// arithmetic and rejects negative entries without modifying the account.
    /// </summary>
    [Test]
    public void ResetApplierTryTakeCoinsAggregatesDuplicatesSafely()
    {
        var account = new HNMO.Persistence.BasicModel.Account { WCoinC = 100 };
        var duplicatePlan = new ResetPlan();
        duplicatePlan.Coins.Add(new ResetCoinCost(CashShopCoinType.WCoinC, 60));
        duplicatePlan.Coins.Add(new ResetCoinCost(CashShopCoinType.WCoinC, 60));

        Assert.That(ResetApplier.TryTakeCoins(account, duplicatePlan), Is.False);
        Assert.That(account.WCoinC, Is.EqualTo(100));

        var negativePlan = new ResetPlan();
        negativePlan.Coins.Add(new ResetCoinCost(CashShopCoinType.WCoinC, -5));
        Assert.That(ResetApplier.TryTakeCoins(account, negativePlan), Is.False);
        Assert.That(account.WCoinC, Is.EqualTo(100));

        var exactPlan = new ResetPlan();
        exactPlan.Coins.Add(new ResetCoinCost(CashShopCoinType.WCoinC, 40));
        exactPlan.Coins.Add(new ResetCoinCost(CashShopCoinType.WCoinC, 60));
        Assert.That(ResetApplier.TryTakeCoins(account, exactPlan), Is.True);
        Assert.That(account.WCoinC, Is.Zero);
    }

    /// <summary>
    /// H1: verifies <see cref="PlayerContext.TryAdjustAccountCoinsAsync"/> refuses non-zero updates when any
    /// tracked coin property has uncommitted edits, and <see cref="PlayerContext.SyncTrackedAccountCoins"/>
    /// never overwrites modified properties (preventing wiped debits / free VIP grants).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PlayerContextRefusesDirtyCoinEditsAndPreservesModifiedPropertiesAsync()
    {
        using var database = new EntityDataContext();
        using var context = new PlayerContext(database, null!, NullLogger<PlayerContext>.Instance);
        var accountId = Guid.NewGuid();
        var account = new HNMO.Persistence.EntityFramework.Model.Account
        {
            Id = accountId,
            WCoinC = 100,
            WCoinP = 20,
            GoblinPoints = 5,
        };
        database.Add(account);
        database.Entry(account).State = EntityState.Unchanged;

        // Simulate uncommitted VIP debit on WCoinC.
        account.WCoinC = 50;
        database.ChangeTracker.DetectChanges();

        Assert.That(context.HasModifiedAccountCoins(accountId), Is.True);
        Assert.That(await context.TryAdjustAccountCoinsAsync(accountId, 0, 0, 10).ConfigureAwait(false), Is.Null);
        Assert.That(account.WCoinC, Is.EqualTo(50));
        Assert.That(database.Entry(account).Property(a => a.WCoinC).IsModified, Is.True);

        // Defense-in-depth: SyncTrackedAccountCoins must skip modified WCoinC while syncing clean properties.
#if DEBUG
        var debugFail = Assert.Catch(() => context.SyncTrackedAccountCoins(accountId, new CoinBalances(100, 20, 15)));
        Assert.That(debugFail?.Message, Does.Contain("WCoinC"));
        Assert.That(database.Entry(account).Property(a => a.WCoinC).CurrentValue, Is.EqualTo(50));
#else
        context.SyncTrackedAccountCoins(accountId, new CoinBalances(100, 20, 15));
        var entry = database.Entry(account);
        Assert.That(entry.Property(a => a.WCoinC).CurrentValue, Is.EqualTo(50));
        Assert.That(entry.Property(a => a.WCoinC).OriginalValue, Is.EqualTo(100));
        Assert.That(entry.Property(a => a.WCoinC).IsModified, Is.True);
        Assert.That(entry.Property(a => a.GoblinPoints).CurrentValue, Is.EqualTo(15));
        Assert.That(entry.Property(a => a.GoblinPoints).OriginalValue, Is.EqualTo(15));
        Assert.That(entry.Property(a => a.GoblinPoints).IsModified, Is.False);
#endif
    }

    /// <summary>
    /// M1: verifies <see cref="PlayerContext.TryAdjustAccountCoinsAsync"/> and
    /// <see cref="PlayerInMemoryContext.TryAdjustAccountCoinsAsync"/> return <c>null</c> when saves are blocked.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TryAdjustAccountCoinsAsyncRefusesWhenSavesBlockedAsync()
    {
        using var database = new EntityDataContext();
        using var efContext = new PlayerContext(database, null!, NullLogger<PlayerContext>.Instance);
        efContext.BlockSaves();
        Assert.That(await efContext.TryAdjustAccountCoinsAsync(Guid.NewGuid(), 0, 0, 10).ConfigureAwait(false), Is.Null);

        var provider = new InMemoryPersistenceContextProvider();
        var accountId = await CreateStoredAccountAsync(provider, wCoinC: 100, wCoinP: 0, goblinPoints: 0).ConfigureAwait(false);
        using var memContext = provider.CreateNewPlayerContext(new GameConfiguration());
        ((ISaveBlockingContext)memContext).BlockSaves();
        Assert.That(await memContext.TryAdjustAccountCoinsAsync(accountId, 0, 0, 10).ConfigureAwait(false), Is.Null);

        using var verify = provider.CreateNewPlayerContext(new GameConfiguration());
        Assert.That(await verify.TryAdjustAccountCoinsAsync(accountId, 0, 0, 0).ConfigureAwait(false), Is.EqualTo(new CoinBalances(100, 0, 0)));
    }

    /// <summary>
    /// H1 + M1 + M4: verifies <see cref="GoblinPointsForPlayTimePlugIn"/> skips blocked players, defers when
    /// dirty coin edits exist, skips missing accounts without inserting FK-violating grants, clamps stale
    /// in-memory balances to persisted headroom, and logs an error if receipt save returns <c>false</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GoblinPointsForPlayTimeHardeningCoversDirtyMissingHeadroomAndReceiptFailureAsync()
    {
        // 1. Dirty coin edit defers to pending grant without calling SaveProgressAsync or TryAdjustAccountCoinsAsync.
        var dirtyPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        dirtyPlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        dirtyPlayer.Attributes![Stats.Level] = 10;
        var dirtyAccount = dirtyPlayer.PersistenceContext.CreateNew<Account>();
        dirtyAccount.WCoinC = 100;
        Assert.That(await dirtyPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        var dirtyId = dirtyAccount.GetId();
        dirtyAccount.WCoinC = 50; // uncommitted debit
        dirtyPlayer.Account = dirtyAccount;
        await dirtyPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await dirtyPlayer.GameContext.AddPlayerAsync(dirtyPlayer).ConfigureAwait(false);
        var adjustCalled = false;
        var saveCalled = false;
        SaveOutcomeProxy.Install(
            dirtyPlayer,
            hasModifiedCoins: id => id == dirtyId,
            onAdjust: () => adjustCalled = true,
            onSave: () =>
            {
                saveCalled = true;
                return null;
            });
        var plugIn = new GoblinPointsForPlayTimePlugIn { Configuration = new GoblinPointsForPlayTimeConfiguration { Interval = TimeSpan.Zero, Points = 10 } };
        await plugIn.ExecuteTaskAsync((GameContext)dirtyPlayer.GameContext).ConfigureAwait(false);
        Assert.That(adjustCalled, Is.False);
        Assert.That(saveCalled, Is.False);
        Assert.That(dirtyAccount.WCoinC, Is.EqualTo(50));
        // PR #766 review #5: dirty coin edits must return before staging a pending grant on the dirty context.
        var deferredGrants = await dirtyPlayer.PersistenceContext.GetPendingCashShopCoinGrantsAsync(dirtyId).ConfigureAwait(false);
        Assert.That(deferredGrants, Is.Empty);

        // 2. Missing non-empty account ID skips without inserting a FK-violating grant.
        var missingPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        missingPlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        missingPlayer.Attributes![Stats.Level] = 10;
        var missingId = Guid.NewGuid();
        missingPlayer.Account = CreateMockAccount(missingId, wCoinC: 0);
        await missingPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await missingPlayer.GameContext.AddPlayerAsync(missingPlayer).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)missingPlayer.GameContext).ConfigureAwait(false);
        Assert.That(await missingPlayer.PersistenceContext.GetCashShopCoinHistoryAsync(missingId, 0, 10).ConfigureAwait(false), Is.Empty);

        // 3. Stale in-memory GoblinPoints clamped to DB headroom on overflow fallback.
        var stalePlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        stalePlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        stalePlayer.Attributes![Stats.Level] = 10;
        var storedStale = stalePlayer.PersistenceContext.CreateNew<Account>();
        storedStale.GoblinPoints = int.MaxValue - 2;
        var staleId = storedStale.GetId();
        Assert.That(await stalePlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        var staleProxy = CreateMockAccount(staleId, wCoinC: 0);
        staleProxy.GoblinPoints = 0; // stale local view
        stalePlayer.Account = staleProxy;
        await stalePlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await stalePlayer.GameContext.AddPlayerAsync(stalePlayer).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)stalePlayer.GameContext).ConfigureAwait(false);
        var staleHistory = await stalePlayer.PersistenceContext.GetCashShopCoinHistoryAsync(staleId, 0, 10).ConfigureAwait(false);
        Assert.That(staleHistory.Single().Amount, Is.EqualTo(2));

        // 4. SavesDisabled skips entirely without adjusting coins.
        var blockedPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        blockedPlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        blockedPlayer.Attributes![Stats.Level] = 10;
        var blockedAccount = blockedPlayer.PersistenceContext.CreateNew<Account>();
        blockedAccount.GoblinPoints = 0;
        var blockedId = blockedAccount.GetId();
        Assert.That(await blockedPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        blockedPlayer.Account = blockedAccount;
        await blockedPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await blockedPlayer.GameContext.AddPlayerAsync(blockedPlayer).ConfigureAwait(false);
        blockedPlayer.DisableSavesForTests();
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)blockedPlayer.GameContext).ConfigureAwait(false);
        Assert.That(blockedAccount.GoblinPoints, Is.Zero);
        Assert.That(await blockedPlayer.PersistenceContext.GetCashShopCoinHistoryAsync(blockedId, 0, 10).ConfigureAwait(false), Is.Empty);

        // 5. Receipt SaveProgressAsync returning false after successful atomic credit logs an explicit error
        //    and retains a deterministic playtime receipt reference that flushes idempotently on the next tick.
        var receiptFailPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        receiptFailPlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        receiptFailPlayer.Attributes![Stats.Level] = 10;
        var rfAccount = receiptFailPlayer.PersistenceContext.CreateNew<Account>();
        rfAccount.GoblinPoints = 0;
        var rfId = rfAccount.GetId();
        Assert.That(await receiptFailPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        receiptFailPlayer.Account = rfAccount;
        await receiptFailPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await receiptFailPlayer.GameContext.AddPlayerAsync(receiptFailPlayer).ConfigureAwait(false);
        var failReceiptSave = true;
        SaveOutcomeProxy.Install(receiptFailPlayer, onSave: () => failReceiptSave ? ValueTask.FromResult(false) : null);
        var logger = new CapturingLogger();
        SetLogger(receiptFailPlayer, logger);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)receiptFailPlayer.GameContext).ConfigureAwait(false);
        Assert.That(rfAccount.GoblinPoints, Is.EqualTo(10));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains("balance receipt", StringComparison.OrdinalIgnoreCase)), Is.True);
        var firstReceipt = (await receiptFailPlayer.PersistenceContext.GetCashShopCoinHistoryAsync(rfId, 0, 10).ConfigureAwait(false)).Single();
        Assert.That(firstReceipt.Reference, Does.StartWith($"playtime:{rfId:N}:"));
        Assert.That(rfId, Is.Not.EqualTo(Guid.Empty));

        // PR #766 review #6: while pending receipt flush keeps failing, the next tick must NOT call TryAdjustAccountCoinsAsync.
        var adjustWhileFlushFailing = false;
        SaveOutcomeProxy.Install(
            receiptFailPlayer,
            onAdjust: () => adjustWhileFlushFailing = true,
            onSave: () => failReceiptSave ? ValueTask.FromResult(false) : null);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)receiptFailPlayer.GameContext).ConfigureAwait(false);
        Assert.That(adjustWhileFlushFailing, Is.False, "Must not issue further direct credits while pending receipt flush fails.");
        Assert.That(rfAccount.GoblinPoints, Is.EqualTo(10));

        // Next tick flushes the pending receipt idempotently once saves recover.
        failReceiptSave = false;
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)receiptFailPlayer.GameContext).ConfigureAwait(false);
        var flushedHistory = await receiptFailPlayer.PersistenceContext.GetCashShopCoinHistoryAsync(rfId, 0, 10).ConfigureAwait(false);
        Assert.That(flushedHistory.Count(h => h.Reference == firstReceipt.Reference), Is.EqualTo(1));

        // PR #766 review #6: a post-commit exception while saving the receipt still notifies the player.
        var notifyPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        notifyPlayer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        notifyPlayer.Attributes![Stats.Level] = 10;
        var nAccount = notifyPlayer.PersistenceContext.CreateNew<Account>();
        nAccount.GoblinPoints = 0;
        Assert.That(await notifyPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        notifyPlayer.Account = nAccount;
        await notifyPlayer.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await notifyPlayer.GameContext.AddPlayerAsync(notifyPlayer).ConfigureAwait(false);
        var notified = false;
        Mock.Get(notifyPlayer.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<HNMO.Interfaces.MessageType>()))
            .Callback(() => notified = true)
            .Returns(ValueTask.CompletedTask);
        SaveOutcomeProxy.Install(notifyPlayer, onSave: () => throw new InvalidOperationException("Simulated post-commit receipt throw"));
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)notifyPlayer.GameContext).ConfigureAwait(false);
        Assert.That(nAccount.GoblinPoints, Is.EqualTo(10));
        Assert.That(notified, Is.True, "Player must still be notified after atomic credit succeeded even if receipt save threw.");
    }

    /// <summary>
    /// H2: verifies an unknown-outcome exception during personal-store save disconnects the buyer without saving,
    /// keeps the pending sale row, and returns <see cref="ShopPaymentResult.Pending"/> without restoring buyer
    /// coins or queueing a refund grant, while <see cref="PersistenceConflictException"/> rolls back cleanly.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PersonalStoreSaveOutcomeDistinguishesUnknownExceptionFromPreCommitConflictAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var sellerId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        seller.Account = CreateMockAccount(sellerId, wCoinC: 5);
        buyer.Account = CreateMockAccount(buyerId, wCoinC: 100);
        SaveOutcomeProxy.Install(buyer, onSave: () => ValueTask.FromException<bool>(new InvalidOperationException("connection dropped")));

        var exchange = new AccountCoinShopCurrencyExchange();
        var opId = Guid.NewGuid();
        using var itemContext = gameContext.PersistenceContextProvider.CreateNewTradeContext();
        var purchase = new ShopPurchase(buyer, seller, new ShopPrice(30, CoinType: CashShopCoinType.WCoinC), itemContext) { OperationId = opId };

        try
        {
            Assert.That(await exchange.TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Pending));
            Assert.That(buyer.SavesDisabled, Is.True, "unknown commit outcome must disconnect buyer without saving");
            if (buyer.DisconnectWithoutSaveTask is not null)
            {
                await buyer.DisconnectWithoutSaveTask.ConfigureAwait(false);
            }

            Assert.That(PlayerStorePendingSaleStore.ListAll().Any(p => p.OperationId == opId), Is.True, "unknown commit outcome must keep pending sale row");
            Assert.That(buyer.Account.WCoinC, Is.EqualTo(70), "unknown commit outcome must not restore buyer coins");
            var pendingRefunds = await buyer.PersistenceContext.GetPendingCashShopCoinGrantsAsync(buyerId).ConfigureAwait(false);
            Assert.That(pendingRefunds, Is.Empty, "unknown commit outcome must not queue a refund grant");
        }
        finally
        {
            PlayerStorePendingSaleStore.Remove(opId);
        }

        // Pre-commit PersistenceConflictException rolls back buyer coins and removes both grants.
        var seller2 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var seller2Id = Guid.NewGuid();
        seller2.Account = CreateMockAccount(seller2Id, wCoinC: 5);
        var buyer2 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer2Id = Guid.NewGuid();
        buyer2.Account = CreateMockAccount(buyer2Id, wCoinC: 100);
        SaveOutcomeProxy.Install(buyer2, onSave: () => ValueTask.FromException<bool>(new PersistenceConflictException(new InvalidOperationException("conflict"))));
        var conflictPurchase = new ShopPurchase(buyer2, seller2, new ShopPrice(30, CoinType: CashShopCoinType.WCoinC), itemContext);

        Assert.That(await exchange.TryPayAsync(conflictPurchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Failed));
        Assert.That(buyer2.Account.WCoinC, Is.EqualTo(100));
        Assert.That(await buyer2.PersistenceContext.GetCashShopCoinHistoryAsync(buyer2Id, 0, 10).ConfigureAwait(false), Is.Empty);
        Assert.That(await buyer2.PersistenceContext.GetCashShopCoinHistoryAsync(seller2Id, 0, 10).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// H2: verifies an uncertain coordinated save (<c>!saved &amp;&amp; buyer.SavesDisabled</c>) returns
    /// <see cref="ShopPaymentResult.Pending"/> without refunding the buyer or deleting the buyer receipt or seller grant.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PersonalStoreUncertainCoordinatedSaveKeepsReceiptAndSellerGrantAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var sellerId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        seller.Account = CreateMockAccount(sellerId, wCoinC: 5);
        buyer.Account = CreateMockAccount(buyerId, wCoinC: 100);
        SaveOutcomeProxy.Install(buyer, onSave: () =>
        {
            buyer.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });

        var exchange = new AccountCoinShopCurrencyExchange();
        var opId = Guid.NewGuid();
        using var itemContext = gameContext.PersistenceContextProvider.CreateNewTradeContext();
        var purchase = new ShopPurchase(buyer, seller, new ShopPrice(30, CoinType: CashShopCoinType.WCoinC), itemContext) { OperationId = opId };

        var result = await exchange.TryPayAsync(purchase).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(ShopPaymentResult.Pending));
        Assert.That(buyer.Account.WCoinC, Is.EqualTo(70), "uncertain coordinated save must not refund buyer coins");
        Assert.That(await buyer.PersistenceContext.GetPendingCashShopCoinGrantsAsync(buyerId).ConfigureAwait(false), Is.Empty);
        var buyerReceipts = await buyer.PersistenceContext.GetCashShopCoinHistoryAsync(buyerId, 0, 10).ConfigureAwait(false);
        Assert.That(buyerReceipts, Has.Count.EqualTo(1));
        Assert.That(buyerReceipts[0].Amount, Is.EqualTo(-30));
        var sellerGrant = await buyer.PersistenceContext.GetCashShopCoinGrantByReferenceAsync($"playerstore:{opId:N}").ConfigureAwait(false);
        Assert.That(sellerGrant, Is.Not.Null);
        Assert.That(sellerGrant!.Amount, Is.EqualTo(30));
        Assert.That(sellerGrant.AccountId, Is.EqualTo(sellerId));
        var pendingRow = PlayerStorePendingSaleStore.ListAll().SingleOrDefault(p => p.OperationId == opId);
        Assert.That(pendingRow, Is.Not.Null);
        Assert.That(pendingRow!.ReceiptReference, Is.EqualTo($"playerstore-buy:{opId:N}"));
        Assert.That(pendingRow.SellerGrantReference, Is.EqualTo($"playerstore:{opId:N}"));
        PlayerStorePendingSaleStore.Remove(opId);
    }

    /// <summary>
    /// M3 + L5: verifies deterministic <c>playerstore:{opId:N}</c> seller grant references prevent duplicate
    /// payments, self-buy is rejected, and <see cref="AccountCoinShopCurrencyExchange.CheckFunds"/> rejects non-positive prices.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PersonalStoreUsesDeterministicReferenceRejectsSelfBuyAndNonPositivePriceAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var sellerId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        seller.Account = CreateMockAccount(sellerId, wCoinC: 5);
        buyer.Account = CreateMockAccount(buyerId, wCoinC: 100);

        var exchange = new AccountCoinShopCurrencyExchange();
        Assert.That(exchange.CheckFunds(buyer, new ShopPrice(0, CoinType: CashShopCoinType.WCoinC)), Is.EqualTo(ShopPaymentResult.Failed));
        Assert.That(exchange.CheckFunds(buyer, new ShopPrice(-5, CoinType: CashShopCoinType.WCoinC)), Is.EqualTo(ShopPaymentResult.Failed));

        // Self-buy rejected in both exchange and BuyRequestAction.
        using var itemContext = gameContext.PersistenceContextProvider.CreateNewTradeContext();
        Assert.That(await exchange.TryPayAsync(new ShopPurchase(buyer, buyer, new ShopPrice(10, CoinType: CashShopCoinType.WCoinC), itemContext)).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Failed));
        var sameAccountClone = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        sameAccountClone.Account = CreateMockAccount(buyerId, wCoinC: 100);
        Assert.That(await exchange.TryPayAsync(new ShopPurchase(buyer, sameAccountClone, new ShopPrice(10, CoinType: CashShopCoinType.WCoinC), itemContext)).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Failed));
        await new BuyRequestAction().BuyItemAsync(buyer, sameAccountClone, 204).ConfigureAwait(false);
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!).Verify(v => v.ShowResultAsync(sameAccountClone, ItemBuyResult.ItemBlock, null), Times.Once);

        // Deterministic operation ID prevents duplicate seller grants on retry.
        // Hold seller's lock so the background ApplyPendingCashShopCoinGrantsAsync runs after inspection.
        var opId = Guid.NewGuid();
        var purchase = new ShopPurchase(buyer, seller, new ShopPrice(25, CoinType: CashShopCoinType.WCoinC), itemContext) { OperationId = opId };
        await seller.RunPersistenceExclusiveAsync(async () =>
        {
            Assert.That(await exchange.TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Success));
            Assert.That(await exchange.TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Failed));
            Assert.That(buyer.Account.WCoinC, Is.EqualTo(75));
            var grants = await buyer.PersistenceContext.GetPendingCashShopCoinGrantsAsync(sellerId).ConfigureAwait(false);
            Assert.That(grants, Has.Count.EqualTo(1));
            Assert.That(grants[0].Reference, Is.EqualTo($"playerstore:{opId:N}"));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// M2: verifies <see cref="CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins"/> logs an explicit error
    /// when <c>context</c> is <c>null</c> and overflow prevents restoring coins directly.
    /// </summary>
    [Test]
    public void TryRestoreOrQueueCashShopCoinsLogsErrorWhenContextIsNull()
    {
        var account = CreateMockAccount(Guid.NewGuid(), wCoinC: int.MaxValue);
        var logger = new CapturingLogger();

        var restored = CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
            context: null,
            account,
            CashShopCoinType.WCoinC,
            50,
            CashShopBalanceReason.Escrow,
            "test",
            "test-refund",
            logger: logger);

        Assert.That(restored, Is.False);
        Assert.That(account.WCoinC, Is.EqualTo(int.MaxValue));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error), Is.True);
    }

    /// <summary>
    /// L4: verifies <see cref="PlayerInMemoryContext.GetAccountIdByLoginNameAsync"/> fails closed on duplicate
    /// case-insensitive login names.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GetAccountIdByLoginNameAsyncFailsClosedOnDuplicateCaseInsensitiveLoginsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var ctx = provider.CreateNewPlayerContext(new GameConfiguration());
        var first = ctx.CreateNew<Account>();
        first.LoginName = "Hero";
        var second = ctx.CreateNew<Account>();
        second.LoginName = "hero";
        Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);

        Assert.That(await ctx.GetAccountIdByLoginNameAsync("Hero").ConfigureAwait(false), Is.Null);
        Assert.That(await ctx.GetAccountIdByLoginNameAsync("hero").ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// L5: verifies <see cref="EscrowContractsPlugIn.RefundAccountCoinsAsync"/> does not delete the debit
    /// receipt when called with a negative amount.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task EscrowRefundKeepsReceiptWhenAmountIsNegativeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = CreateMockAccount(accountId, wCoinC: 100);
        Assert.That(EscrowContractsPlugIn.TryDebitAccountCoins(player, CashShopCoinType.WCoinC, 25, out var receipt, "Seller"), Is.True);
        Assert.That(receipt, Is.Not.Null);

        await EscrowContractsPlugIn.RefundAccountCoinsAsync(player, CashShopCoinType.WCoinC, -5, receipt, "Seller").ConfigureAwait(false);

        Assert.That(player.Account.WCoinC, Is.EqualTo(75));
        var history = await player.PersistenceContext.GetCashShopCoinHistoryAsync(accountId, 0, 10).ConfigureAwait(false);
        Assert.That(history.Single().Amount, Is.EqualTo(-25));
    }

    /// <summary>
    /// Intercepts player persistence save/coin calls for deterministic fault injection in unit tests.
    /// </summary>
    internal class SaveOutcomeProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<ValueTask<bool>?>? _onSave;
        private Func<Guid, bool>? _hasModifiedCoins;
        private Action? _onAdjust;

        public static void Install(
            Player player,
            Func<ValueTask<bool>?>? onSave = null,
            Func<Guid, bool>? hasModifiedCoins = null,
            Action? onAdjust = null)
        {
            var proxy = Create<IPlayerContext, SaveOutcomeProxy>();
            var handler = (SaveOutcomeProxy)(object)proxy;
            handler._inner = player.PersistenceContext;
            handler._onSave = onSave;
            handler._hasModifiedCoins = hasModifiedCoins;
            handler._onAdjust = onAdjust;
            typeof(Player).GetField($"<{nameof(Player.PersistenceContext)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(player, proxy);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IPlayerContext.HasModifiedAccountCoins) && this._hasModifiedCoins is not null)
            {
                return this._hasModifiedCoins((Guid)args![0]!);
            }

            if (targetMethod.Name == nameof(IPlayerContext.TryAdjustAccountCoinsAsync))
            {
                this._onAdjust?.Invoke();
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync) && this._onSave?.Invoke() is { } result)
            {
                return result;
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
                throw;
            }
        }
    }

    private sealed class CapturingLogger : ILogger<Player>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }

    private static void SetLogger(Player player, ILogger<Player> logger)
        => typeof(Player).GetField($"<{nameof(Player.Logger)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(player, logger);

    private static Account CreateMockAccount(Guid accountId, int wCoinC = 0)
    {
        var mock = new Mock<Account>();
        mock.As<HNMO.Persistence.IIdentifiable>().Setup(a => a.Id).Returns(accountId);
        mock.Setup(a => a.Attributes).Returns(new List<HNMO.AttributeSystem.StatAttribute>());
        mock.Setup(a => a.UnlockedCharacterClasses).Returns(new List<CharacterClass>());
        var account = mock.Object;
        account.WCoinC = wCoinC;
        return account;
    }

    private static async Task<Guid> CreateStoredAccountAsync(InMemoryPersistenceContextProvider provider, int wCoinC, int wCoinP, int goblinPoints)
    {
        using var ctx = provider.CreateNewPlayerContext(new GameConfiguration());
        var account = ctx.CreateNew<Account>();
        account.WCoinC = wCoinC;
        account.WCoinP = wCoinP;
        account.GoblinPoints = goblinPoints;
        Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        return account.GetId();
    }
}
