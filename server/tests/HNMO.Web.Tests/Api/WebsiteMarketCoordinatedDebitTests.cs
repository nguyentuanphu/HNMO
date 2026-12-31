// <copyright file="WebsiteMarketCoordinatedDebitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests verifying <see cref="WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync"/>
/// commits atomically, enforces idempotency, and rolls back cleanly on refusal or simulated failures.
/// </summary>
[TestFixture]
public class WebsiteMarketCoordinatedDebitTests
{
    /// <summary>Verifies successful debit commits canonically and repeat calls are idempotent without double-debiting.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CoordinatedDebitCommitsOnceAndIsIdempotentAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var account = await SeedBuyerAsync(persistence, config, "buyer1", wCoinC: 1000).ConfigureAwait(false);
        var store = new FakeCoordinatedStore(new SharedAccount("buyer1", "h", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(1000, 0, 0)));
        var listing = new MarketListing { Id = "lst-100", SellerLogin = "seller1", Currency = MarketCurrency.WCoinC, Price = 300 };

        using var context = persistence.CreateNewPlayerContext(config);
        var attemptId = Guid.NewGuid();
        var first = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None, attemptId).ConfigureAwait(false);
        var second = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None, attemptId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(SharedCoinCommitOutcome.Committed));
            Assert.That(second, Is.EqualTo(SharedCoinCommitOutcome.AlreadyCommitted));
            Assert.That(store.Account.Coins.WCoinC, Is.EqualTo(700));
            Assert.That(account.WCoinC, Is.EqualTo(700));
            Assert.That(store.PendingPreparedCount, Is.EqualTo(0));
        });
    }

    /// <summary>Verifies a new purchase attempt after a refund generates a fresh operation ID and debits again instead of returning AlreadyCommitted.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CoordinatedDebitWithNewAttemptDebitsAgainAfterRefundAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var account = await SeedBuyerAsync(persistence, config, "buyer5", wCoinC: 1000).ConfigureAwait(false);
        var store = new FakeCoordinatedStore(new SharedAccount("buyer5", "h", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(1000, 0, 0)));
        var listing = new MarketListing { Id = "lst-500", SellerLogin = "seller1", Currency = MarketCurrency.WCoinC, Price = 300 };

        using var context = persistence.CreateNewPlayerContext(config);
        var first = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None).ConfigureAwait(false);
        // Simulate refund + restored listing retry (default attemptId generates a fresh GUID).
        store.Account = store.Account with { Coins = new CoinBalances(1000, 0, 0) };
        account.WCoinC = 1000;
        var retry = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(SharedCoinCommitOutcome.Committed));
            Assert.That(retry, Is.EqualTo(SharedCoinCommitOutcome.Committed));
            Assert.That(store.Account.Coins.WCoinC, Is.EqualTo(700));
            Assert.That(account.WCoinC, Is.EqualTo(700));
            Assert.That(store.PendingPreparedCount, Is.EqualTo(0));
        });
    }

    /// <summary>Verifies insufficient canonical balance returns <see cref="SharedCoinCommitOutcome.Refused"/> with zero partial state.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CoordinatedDebitRefusesInsufficientFundsCleanlyAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var account = await SeedBuyerAsync(persistence, config, "buyer2", wCoinC: 100).ConfigureAwait(false);
        var store = new FakeCoordinatedStore(new SharedAccount("buyer2", "h", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(100, 0, 0)));
        var listing = new MarketListing { Id = "lst-200", SellerLogin = "seller1", Currency = MarketCurrency.WCoinC, Price = 500 };

        using var context = persistence.CreateNewPlayerContext(config);
        var outcome = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
            Assert.That(store.Account.Coins.WCoinC, Is.EqualTo(100));
            Assert.That(account.WCoinC, Is.EqualTo(100));
            Assert.That(store.PendingPreparedCount, Is.EqualTo(0));
        });
    }

    /// <summary>Verifies a simulated local commit failure rolls back the prepared canonical debit cleanly.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CoordinatedDebitRollsBackCanonicalOnLocalCommitFailureAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var account = await SeedBuyerAsync(persistence, config, "buyer3", wCoinC: 800).ConfigureAwait(false);
        var store = new FakeCoordinatedStore(new SharedAccount("buyer3", "h", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(800, 0, 0)));
        var listing = new MarketListing { Id = "lst-300", SellerLogin = "seller1", Currency = MarketCurrency.WCoinC, Price = 250 };

        var failingContext = new Mock<IPlayerContext>();
        failingContext
            .Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated local DB crash"));

        var outcome = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store, persistence, config, failingContext.Object, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
            Assert.That(store.Account.Coins.WCoinC, Is.EqualTo(800));
            Assert.That(account.WCoinC, Is.EqualTo(800));
            Assert.That(store.PendingPreparedCount, Is.EqualTo(0));
            Assert.That(store.RollbackCount, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies a canonical outage during prepare returns <see cref="SharedCoinCommitOutcome.Uncertain"/> without mutating local balance.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CoordinatedDebitReturnsUncertainOnPrepareFailureAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var account = await SeedBuyerAsync(persistence, config, "buyer4", wCoinC: 800).ConfigureAwait(false);
        var store = new Mock<ICoordinatedSharedCoinStore>();
        store.Setup(s => s.BeginPreparedCoinChangeAsync(It.IsAny<string>(), It.IsAny<CoinBalances>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("canonical DB offline"));

        using var context = persistence.CreateNewPlayerContext(config);
        var listing = new MarketListing { Id = "lst-400", SellerLogin = "seller1", Currency = MarketCurrency.WCoinC, Price = 250 };
        var outcome = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
            store.Object, persistence, config, context, account, listing, CashShopCoinType.WCoinC, null, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(SharedCoinCommitOutcome.Uncertain));
            Assert.That(account.WCoinC, Is.EqualTo(800));
        });
    }

    /// <summary>Verifies <see cref="WebsiteMarketController.BuyAsync"/> keeps a listing reserved (never returning it to sale) when coordinated debit returns <see cref="SharedCoinCommitOutcome.Uncertain"/>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BuyKeepsListingReservedWhenCoordinatedDebitIsUncertainAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-mkt-uncertain-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var previousStore = SharedAccountStore.Current;
        try
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new GameConfiguration();
            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.Setup(s => s.Servers).Returns([]);

            var marketCfg = new MarketConfiguration
            {
                FileName = Path.Combine(tempDir, "hnmo-state.json"),
                FeePercent = 10,
                AllowWebsite = true,
                AllowWCoinC = true,
            };
            using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
            {
                var row = plugCtx.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(MarketPlugIn).GUID;
                row.IsActive = true;
                row.SetConfiguration(marketCfg, null);
                await plugCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var sharedPersistence = new InMemoryPersistenceContextProvider();
            var passwordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
            using (var sharedCtx = sharedPersistence.CreateNewPlayerContext(gameConfig))
            {
                var sharedBuyer = sharedCtx.CreateNew<Account>();
                sharedBuyer.LoginName = "buyeru";
                sharedBuyer.PasswordHash = passwordHash;
                sharedBuyer.State = AccountState.Normal;
                sharedBuyer.WCoinC = 1000;
                await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
            {
                var seller = acctCtx.CreateNew<Account>();
                seller.LoginName = "selleru";
                seller.PasswordHash = passwordHash;

                var buyer = acctCtx.CreateNew<Account>();
                buyer.LoginName = "buyeru";
                buyer.PasswordHash = passwordHash;
                buyer.State = AccountState.Normal;
                buyer.WCoinC = 1000;
                await acctCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var marketStore = MarketStore.Open(marketCfg.FileName);
            var engine = new MarketEngine(marketCfg, marketStore, enabled: true);
            engine.CreateListing("selleru", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngoc Uoc Nguyen" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);
            engine.GrantAccess("buyeru", seller: false);

            var uncertainStore = new Mock<ICoordinatedSharedCoinStore>();
            var uncertainSharedProvider = uncertainStore.As<ISharedPersistenceContextProvider>();
            uncertainSharedProvider.SetupGet(s => s.IsSeparateDatabase).Returns(true);
            uncertainSharedProvider.Setup(s => s.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
                .Returns((GameConfiguration cfg) => sharedPersistence.CreateNewPlayerContext(cfg));
            uncertainSharedProvider.Setup(s => s.CreateSharedPlayerContext(It.IsAny<GameConfiguration?>()))
                .Returns((GameConfiguration? cfg) => sharedPersistence.CreateNewPlayerContext(cfg!));
            uncertainStore
                .Setup(s => s.FindAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string login, CancellationToken _) => string.Equals(login, "buyeru", StringComparison.OrdinalIgnoreCase)
                    ? new SharedAccount("buyeru", passwordHash, string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(1000, 0, 0))
                    : null);
            uncertainStore
                .Setup(s => s.ApplyPendingGrantsAsync(It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new SharedCoinGrantApplyResult(new CoinBalances(1000, 0, 0), default, 0));
            uncertainStore
                .Setup(s => s.BeginPreparedCoinChangeAsync(It.IsAny<string>(), It.IsAny<CoinBalances>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("canonical DB connection lost"));
            SharedAccountStore.Current = uncertainStore.Object;

            var controller = new WebsiteMarketController(persistence, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var actionResult = await controller.BuyAsync(new MarketActionRequest("buyeru", "pass123", listing!.Id)).ConfigureAwait(false);
            var content = (ContentResult)actionResult;
            using var doc = JsonDocument.Parse(content.Content!);
            using var checkCtx = persistence.CreateNewPlayerContext(gameConfig);
            var buyerAfter = await checkCtx.GetAccountByLoginNameAsync("buyeru").ConfigureAwait(false);

            var pending = engine.ListPendingPurchases();
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("PaymentPending"));
                Assert.That(marketStore.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.False);
                Assert.That(buyerAfter!.WCoinC, Is.EqualTo(1000));
                Assert.That(pending, Has.Count.EqualTo(1));
                Assert.That(pending[0].AttemptId, Is.Not.EqualTo(Guid.Empty));
                Assert.That(pending[0].BuyerLogin, Is.EqualTo("buyeru"));
                Assert.That(pending[0].Listing.Id, Is.EqualTo(listing.Id));
                Assert.That(pending[0].Currency, Is.EqualTo(MarketCurrency.WCoinC));
                Assert.That(pending[0].Price, Is.EqualTo(200));
            });

            Assert.That(engine.ResolvePendingPurchase(pending[0].AttemptId, commitPurchase: false, "reconcile", DateTime.UtcNow), Is.True);
            Assert.That(marketStore.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.True);
            Assert.That(engine.ListPendingPurchases(), Is.Empty);
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// A purchase which stopped between the debit and the delivery: when the coins were taken, the reconciler gives the item to
    /// the buyer and owes the seller the coins; when they weren't, the listing is for sale again.
    /// </summary>
    /// <param name="coinsTaken">Whether the coins were taken before the stop.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ReconcilerFindsTheOutcomeOfACoordinatedDebitAsync(bool coinsTaken)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-mkt-reconcile-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var previousStore = SharedAccountStore.Current;
        try
        {
            SharedAccountStore.Current = null;
            var persistence = new InMemoryPersistenceContextProvider();
            var config = new GameConfiguration();
            var account = await SeedBuyerAsync(persistence, config, "buyer6", wCoinC: 1000).ConfigureAwait(false);
            var store = new FakeCoordinatedStore(new SharedAccount("buyer6", "h", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(1000, 0, 0)));
            var marketCfg = new MarketConfiguration { FileName = Path.Combine(tempDir, "hnmo-state.json"), FeePercent = 10, AllowWCoinC = true };
            var engine = new MarketEngine(marketCfg, MarketStore.Open(marketCfg.FileName), enabled: true);
            engine.CreateListing("seller6", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngoc Uoc Nguyen" }, MarketCurrency.WCoinC, 300, DateTime.UtcNow, out var listing);
            var attemptId = Guid.NewGuid();
            var (claim, _) = engine.TryClaimAndRecordPendingPurchase(attemptId, "buyer6", listing!.Id, "website", DateTime.UtcNow);
            if (coinsTaken)
            {
                using var context = persistence.CreateNewPlayerContext(config);
                var outcome = await WebsiteMarketController.ExecuteCoordinatedBuyerDebitAsync(
                    store, persistence, config, context, account, claim.Listing!, CashShopCoinType.WCoinC, null, CancellationToken.None, attemptId).ConfigureAwait(false);
                Assert.That(outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
            }

            var resolved = await MarketReconciler.ReconcilePendingPurchasesAsync(engine, persistence, null, config, NullLogger.Instance, TimeSpan.Zero).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(resolved, Is.EqualTo(1));
                Assert.That(engine.ListPendingPurchases(), Is.Empty);
                Assert.That(store.Account.Coins.WCoinC, Is.EqualTo(coinsTaken ? 700 : 1000));
                Assert.That(engine.PeekDeliveries("buyer6"), Has.Count.EqualTo(coinsTaken ? 1 : 0));
                Assert.That(engine.PeekPendingCoinPayouts("seller6").Select(p => p.NetAmount), Is.EqualTo(coinsTaken ? new[] { 270 } : Array.Empty<int>()));
                Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.EqualTo(!coinsTaken));
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task<Account> SeedBuyerAsync(InMemoryPersistenceContextProvider persistence, GameConfiguration config, string login, int wCoinC)
    {
        using var setup = persistence.CreateNewPlayerContext(config);
        var account = setup.CreateNew<Account>();
        account.LoginName = login;
        account.PasswordHash = "hash";
        account.State = AccountState.Normal;
        account.WCoinC = wCoinC;
        await setup.SaveChangesAsync().ConfigureAwait(false);
        return account;
    }

    private sealed class FakeCoordinatedStore(SharedAccount initial) : ICoordinatedSharedCoinStore
    {
        private readonly Dictionary<string, CoinBalances> _prepared = new(StringComparer.Ordinal);

        public SharedAccount Account { get; set; } = initial;

        public int PendingPreparedCount => this._prepared.Count;

        public int RollbackCount { get; private set; }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedAccount?>(
                string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase) ? this.Account : null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CoinBalances?>(null);

        public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
            string loginName, string hostDay, CashShopCoinType coinType, int amount, DateTime nowUtc, string? grantedBy, string? reason, string? realm = null, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedDailyOutboxResult?>(null);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<PreparedCoinTransaction?>(null);
            }

            var before = this.Account.Coins;
            var after = new CoinBalances(before.WCoinC + change.WCoinC, before.WCoinP + change.WCoinP, before.GoblinPoints + change.GoblinPoints);
            if (after.WCoinC < 0 || after.WCoinP < 0 || after.GoblinPoints < 0)
            {
                return ValueTask.FromResult<PreparedCoinTransaction?>(null);
            }

            this._prepared[gid] = after;
            return ValueTask.FromResult<PreparedCoinTransaction?>(new PreparedCoinTransaction(gid, before, after, NoopLock.Instance));
        }

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this._prepared.Remove(gid, out var after))
            {
                this.Account = this.Account with { Coins = after };
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this._prepared.Remove(gid))
            {
                this.RollbackCount++;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<string>>(this._prepared.Keys.ToList());

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(NoopLock.Instance);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(NoopLock.Instance);

        private sealed class NoopLock : IAsyncDisposable
        {
            public static readonly NoopLock Instance = new();

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
