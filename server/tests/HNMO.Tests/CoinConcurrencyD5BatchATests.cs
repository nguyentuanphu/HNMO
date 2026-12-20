// <copyright file="CoinConcurrencyD5BatchATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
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
