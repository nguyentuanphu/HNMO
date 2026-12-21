// <copyright file="MarketAndGiftCodeSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Web integration tests for 1.0.9 money safety: DI <see cref="BankTopUpService"/> on shared <c>hnmo</c>,
/// <see cref="MarketStartupReconciliationService"/>, durable seller coin payout retry in
/// <see cref="WebsiteMarketController"/>, and <see cref="WebsiteGiftCodesController"/> shared persistence.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category("MoneyAudit")]
public sealed class MarketAndGiftCodeSafetyTests
{
    private string _dir = string.Empty;

    /// <summary>Creates an isolated state directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Path.Combine(Path.GetTempPath(), $"hnmo-m-web-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._dir);
    }

    /// <summary>Cleans up the temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._dir))
        {
            Directory.Delete(this._dir, recursive: true);
        }
    }

    /// <summary>M6: <see cref="BankTopUps"/> injects DI <see cref="BankTopUpService"/> so manual Confirm credits shared <c>hnmo</c> DB on secondary realms.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BankTopUpsDiServiceCreditsSharedDatabaseOnSecondaryRealmAsync()
    {
        var injectProp = typeof(BankTopUps).GetProperty("Service", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(injectProp?.GetCustomAttribute<InjectAttribute>(), Is.Not.Null, "BankTopUps must inject BankTopUpService via DI.");

        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);

        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            sharedCtx.CreateNew<Account>().LoginName = "s9buyer";
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPersistenceContextProvider>(realmDb);
        services.AddSingleton<ISharedPersistenceContextProvider>(sharedAdapter);
        services.AddSingleton(configSource.Object);
        services.AddSingleton<PlugInManager>(new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null));
        services.AddAdminReadOperations();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<BankTopUpService>();
        var store = BankTopUpPendingStore.Open(Path.Combine(this._dir, "hnmo-state.json"));
        var scopedWithStore = new BankTopUpService(
            scope.ServiceProvider.GetRequiredService<CashShopCoinService>(),
            NullLogger<BankTopUpService>.Instance,
            store);
        Assert.That(service, Is.Not.Null);

        var cfg = new BankTopUpConfiguration
        {
            Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }],
            VndPerCoin = 100,
            MinimumVnd = 10_000,
            TransferPrefix = "HNMO",
        };
        var (createRes, pending) = await scopedWithStore.CreatePendingAsync("s9buyer", 50_000, "970436", "0123456789", cfg, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        Assert.That(createRes, Is.EqualTo(BankTopUpCreateResult.Created));

        var confirmRes = await scopedWithStore.ConfirmPendingAsync(pending!.Id, cfg, "host").ConfigureAwait(false);
        Assert.That(confirmRes, Is.EqualTo(BankTopUpResult.Credited));

        using var checkShared = sharedDb.CreateNewPlayerContext(gameConfig);
        var sharedAcct = await checkShared.GetAccountByLoginNameAsync("s9buyer").ConfigureAwait(false);
        var sharedGrants = await checkShared.GetPendingCashShopCoinGrantsAsync(sharedAcct!.GetId()).ConfigureAwait(false);
        Assert.That(sharedGrants.Select(g => g.Amount), Is.EqualTo(new[] { 500 }));

        using var checkRealm = realmDb.CreateNewPlayerContext(gameConfig);
        Assert.That(await checkRealm.GetAccountByLoginNameAsync("s9buyer").ConfigureAwait(false), Is.Null);
    }

    /// <summary>M2 + M3: Startup hosted service reconciles committed and uncommitted <see cref="MarketPendingPurchase"/> records and retries owed seller coin payouts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketStartupReconciliationServiceResolvesStrandedPurchasesAndCoinPayoutsAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);
        var gameConfig = new GameConfiguration();
        var stateFile = Path.Combine(this._dir, "hnmo-state.json");

        var marketCfg = new MarketConfiguration
        {
            FileName = stateFile,
            FeePercent = 10,
            AllowWebsite = true,
            AllowWCoinC = true,
            AllowZen = true,
        };
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        Guid buyerSharedId;
        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var seller = sharedCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            var buyer = sharedCtx.CreateNew<Account>();
            buyer.LoginName = "buyer";
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
            buyerSharedId = buyer.GetId();
        }

        var store = MarketStore.Open(stateFile);
        var engine = new MarketEngine(marketCfg, store, enabled: true);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var committedListing);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 14, NameEn = "Soul", NameVi = "Tâm Linh" }, MarketCurrency.WCoinC, 300, DateTime.UtcNow, out var abortedListing);

        var committedAttempt = Guid.NewGuid();
        var abortedAttempt = Guid.NewGuid();
        var (committedClaim, committedPending) = engine.TryClaimAndRecordPendingPurchase(committedAttempt, "buyer", committedListing!.Id, "website", DateTime.UtcNow);
        var (abortedClaim, _) = engine.TryClaimAndRecordPendingPurchase(abortedAttempt, "buyer", abortedListing!.Id, "website", DateTime.UtcNow);
        Assert.That(committedClaim.Result, Is.EqualTo(MarketClaimResult.Claimed));
        Assert.That(abortedClaim.Result, Is.EqualTo(MarketClaimResult.Claimed));

        // Simulate crash AFTER buyer payment committed in shared DB for committedListing, and BEFORE payment for abortedListing.
        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var receipt = sharedCtx.CreateNew<CashShopCoinGrant>();
            receipt.AccountId = buyerSharedId;
            receipt.CoinType = CashShopCoinType.WCoinC;
            receipt.Amount = -200;
            receipt.Reference = committedPending!.PaymentReference;
            receipt.CreatedAt = DateTime.UtcNow;
            receipt.AppliedAt = DateTime.UtcNow;
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPersistenceContextProvider>(realmDb);
        services.AddSingleton<ISharedPersistenceContextProvider>(sharedAdapter);
        services.AddSingleton(configSource.Object);
        services.AddSingleton<PlugInManager>(new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null));
        services.AddAdminReadOperations();

        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().OfType<MarketStartupReconciliationService>().Single();
        await hosted.StartAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(engine.ListPendingPurchases(), Is.Empty);
        Assert.That(store.Read(d => d.PendingDeliveries.Count(x => x.RecipientLogin == "buyer" && x.ListingId == committedListing.Id)), Is.EqualTo(1));
        Assert.That(store.Read(d => d.Listings.Any(l => l.Id == abortedListing.Id)), Is.True, "Uncommitted purchase must restore listing to market.");
        Assert.That(engine.PeekPendingCoinPayouts(), Is.Empty, "Owed seller coin payout must be completed on startup.");

        using (var checkShared = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var sellerGrant = await checkShared.GetCashShopCoinGrantByReferenceAsync($"market:{committedListing.Id}").ConfigureAwait(false);
            Assert.That(sellerGrant, Is.Not.Null);
            Assert.That(sellerGrant!.Amount, Is.EqualTo(180));
        }
    }

    /// <summary>M2: Queued seller coin payout retries on website account check without losing seller earnings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteMarketControllerRetriesQueuedSellerCoinPayoutAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);
        var gameConfig = new GameConfiguration();
        var stateFile = Path.Combine(this._dir, "hnmo-state.json");

        var marketCfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowWebsite = true, AllowWCoinC = true };
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var seller = sharedCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var realmCtx = realmDb.CreateNewPlayerContext(gameConfig))
        {
            var sellerRealm = realmCtx.CreateNew<Account>();
            sellerRealm.LoginName = "seller";
            sellerRealm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var engine = new MarketEngine(marketCfg, MarketStore.Open(stateFile), enabled: true);
        engine.RecordPendingCoinPayout("list99", "seller", CashShopCoinType.WCoinC, 450, DateTime.UtcNow, "transient failure");

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var controller = new WebsiteMarketController(realmDb, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, null, sharedAdapter)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = (ContentResult)await controller.AccountAsync(new MarketAccountRequest("seller", "pass123")).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(result.Content!);
        Assert.That(doc.RootElement.GetProperty("coins").GetProperty("wCoinC").GetInt32(), Is.EqualTo(450));
        Assert.That(engine.PeekPendingCoinPayouts(), Is.Empty);
    }

    /// <summary>M4: <see cref="WebsiteGiftCodesController"/> routes gift code coins to shared <c>hnmo</c> DB via <see cref="SharedPersistenceResolver"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteGiftCodesControllerGrantsCoinsToSharedDatabaseAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);
        var gameConfig = new GameConfiguration();
        var giftFile = Path.Combine(this._dir, "gift-state.json");

        var giftStore = GiftCodeStore.Open(giftFile);
        lock (giftStore.Lock)
        {
            giftStore.Data.Codes.Add(new GiftCodeDefinition
            {
                Id = "s9code",
                Code = "SHARED50",
                Reward = new GiftCodeReward { Coins = 75, CoinType = CashShopCoinType.WCoinC },
            });
            giftStore.CodesChanged();
        }

        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(GiftCodesPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = JsonSerializer.Serialize(new GiftCodesConfiguration { FileName = giftFile });
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var acct = sharedCtx.CreateNew<Account>();
            acct.LoginName = "ann";
            acct.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var realmCtx = realmDb.CreateNewPlayerContext(gameConfig))
        {
            var acct = realmCtx.CreateNew<Account>();
            acct.LoginName = "ann";
            acct.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
            var ch = realmCtx.CreateNew<Character>();
            ch.Name = "AnnS9";
            acct.Characters.Add(ch);
            await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var controller = new WebsiteGiftCodesController(realmDb, configSource.Object, NullLogger<WebsiteGiftCodesController>.Instance, sharedAdapter)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var response = (ContentResult)await controller.RedeemAsync(new GiftCodeRedeemRequest("ann", "secret", "AnnS9", "SHARED50")).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(response.Content!);
        Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("Ok"));

        using var checkShared = sharedDb.CreateNewPlayerContext(gameConfig);
        var sharedGrant = await checkShared.GetCashShopCoinGrantByReferenceAsync("giftcode:s9code:a:ann").ConfigureAwait(false);
        Assert.That(sharedGrant, Is.Not.Null);
        Assert.That(sharedGrant!.Amount, Is.EqualTo(75));

        using var checkRealm = realmDb.CreateNewPlayerContext(gameConfig);
        Assert.That(await checkRealm.GetCashShopCoinGrantByReferenceAsync("giftcode:s9code:a:ann").ConfigureAwait(false), Is.Null);
    }

    /// <summary>Audit 1: Startup reconciliation ignores malformed MarketPlugIn JSON instead of throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketStartupReconciliationServiceToleratesMalformedMarketConfigJsonAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = "{not-valid-json";
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var service = new MarketStartupReconciliationService(NullLogger<MarketStartupReconciliationService>.Instance, realmDb, configSource.Object);

        Assert.DoesNotThrowAsync(async () => await service.StartAsync(CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>Fix 3: When the realm-mirror save throws AFTER the shared coin debit committed, <see cref="WebsiteMarketController.BuyAsync"/> keeps the pending purchase and does NOT restore the listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteMarketControllerDoesNotRestoreListingAfterSharedDebitCommittedAndMirrorSaveThrowsAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);
        var gameConfig = new GameConfiguration();
        var stateFile = Path.Combine(this._dir, "hnmo-state-fix3.json");

        var marketCfg = new MarketConfiguration
        {
            FileName = stateFile,
            FeePercent = 10,
            AllowWebsite = true,
            AllowWCoinC = true,
            AccessFee = 0,
            BuyerAccessFee = 0,
        };
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var buyer = sharedCtx.CreateNew<Account>();
            buyer.LoginName = "buyer";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyer.WCoinC = 500;
            var seller = sharedCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var realmCtx = realmDb.CreateNewPlayerContext(gameConfig))
        {
            var buyerRealm = realmCtx.CreateNew<Account>();
            buyerRealm.LoginName = "buyer";
            buyerRealm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyerRealm.WCoinC = 500;
            var sellerRealm = realmCtx.CreateNew<Account>();
            sellerRealm.LoginName = "seller";
            sellerRealm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var engine = new MarketEngine(marketCfg, MarketStore.Open(stateFile), enabled: true);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);

        // Fail realmDb.SaveChangesAsync (mirror save at line 326) ONLY AFTER sharedDb.SaveChangesAsync committed buyer debit.
        var failRealmSave = false;
        var failingRealm = FailingSaveProviderProxy.Wrap(realmDb, () => failRealmSave);
        var notifyingShared = new NotifyingSharedPersistenceProvider(sharedDb, () => failRealmSave = true);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var controller = new WebsiteMarketController(failingRealm, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, null, notifyingShared)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        Assert.ThrowsAsync<InvalidOperationException>(async () => await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", listing!.Id)).ConfigureAwait(false));

        using (var checkShared = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var buyerAfter = await checkShared.GetAccountByLoginNameAsync("buyer").ConfigureAwait(false);
            Assert.That(buyerAfter!.WCoinC, Is.EqualTo(300));
        }

        Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == listing!.Id)), Is.False, "Listing must NOT be restored after buyer debit committed.");
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(1), "PendingPurchase must stay for reconciler recovery.");

        // Reconciler recovers from DB receipt proof without double-debiting or relisting.
        engine.Store.Mutate(d =>
        {
            d.PendingPurchases.Single().CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5);
            return (true, true);
        });
        await MarketReconciler.ReconcilePendingPurchasesAsync(engine, realmDb, sharedAdapter, gameConfig, NullLogger.Instance, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        Assert.That(engine.ListPendingPurchases(), Is.Empty);
        Assert.That(engine.PeekDeliveries("buyer"), Has.Count.EqualTo(1));
    }

    /// <summary>PR #766 review #3: When <c>coinContext.SaveChangesAsync</c> throws a non-conflict exception (even with no receipt found), <see cref="WebsiteMarketController.BuyAsync"/> returns <c>PaymentPending</c> and retains <c>PendingPurchase</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteMarketControllerKeepsPendingPurchaseOnUncertainCoinSaveExceptionAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var stateFile = Path.Combine(this._dir, "hnmo-state-uncertain.json");
        var marketCfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowWebsite = true, AllowWCoinC = true, AccessFee = 0, BuyerAccessFee = 0 };
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var buyer = sharedCtx.CreateNew<Account>();
            buyer.LoginName = "buyer";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyer.WCoinC = 500;
            var seller = sharedCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var realmCtx = realmDb.CreateNewPlayerContext(gameConfig))
        {
            var buyerRealm = realmCtx.CreateNew<Account>();
            buyerRealm.LoginName = "buyer";
            buyerRealm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyerRealm.WCoinC = 500;
            await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var engine = new MarketEngine(marketCfg, MarketStore.Open(stateFile), enabled: true);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);

        var throwingShared = new FailingSharedPersistenceProvider(sharedDb, () => true);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var controller = new WebsiteMarketController(realmDb, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, null, throwingShared)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", listing!.Id)).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(result.Content!);
        Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("PaymentPending"));
        Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.False, "Listing must NOT be restored on uncertain save exception.");
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(1), "PendingPurchase must stay for deferred reconciliation.");
    }

    /// <summary>PR #766 review #8: <see cref="WebsiteMarketController.BuyAsync"/> leaves excess pending grants unapplied instead of throwing <see cref="OverflowException"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteMarketControllerAppliesFittingPendingGrantsWithoutOverflowAsync()
    {
        var realmDb = new InMemoryPersistenceContextProvider();
        var sharedDb = new InMemoryPersistenceContextProvider();
        var sharedAdapter = new TestSharedPersistenceProvider(sharedDb);
        var gameConfig = new GameConfiguration();
        var stateFile = Path.Combine(this._dir, "hnmo-state-overflow.json");
        var marketCfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowWebsite = true, AllowWCoinC = true, AccessFee = 0, BuyerAccessFee = 0 };
        using (var plugCtx = realmDb.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        Guid buyerId;
        using (var sharedCtx = sharedDb.CreateNewPlayerContext(gameConfig))
        {
            var buyer = sharedCtx.CreateNew<Account>();
            buyer.LoginName = "buyer";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyer.WCoinC = int.MaxValue - 50;
            buyerId = buyer.GetId();
            var seller = sharedCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            var overflowGrant = sharedCtx.CreateNew<CashShopCoinGrant>();
            overflowGrant.AccountId = buyerId;
            overflowGrant.CoinType = CashShopCoinType.WCoinC;
            overflowGrant.Amount = 100;
            overflowGrant.CreatedAt = DateTime.UtcNow;
            overflowGrant.Reference = "overflow-grant-1";
            overflowGrant.Reason = "Overflow test";
            await sharedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var realmCtx = realmDb.CreateNewPlayerContext(gameConfig))
        {
            var buyerRealm = realmCtx.CreateNew<Account>();
            buyerRealm.LoginName = "buyer";
            buyerRealm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            buyerRealm.WCoinC = int.MaxValue - 50;
            await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var engine = new MarketEngine(marketCfg, MarketStore.Open(stateFile), enabled: true);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var controller = new WebsiteMarketController(realmDb, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, null, sharedAdapter)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", listing!.Id)).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(result.Content!);
        Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("Bought"));

        using var checkShared = sharedDb.CreateNewPlayerContext(gameConfig);
        var buyerAfter = await checkShared.GetAccountByLoginNameAsync("buyer").ConfigureAwait(false);
        Assert.That(buyerAfter!.WCoinC, Is.EqualTo(int.MaxValue - 250));
        var stillPending = await checkShared.GetPendingCashShopCoinGrantsAsync(buyerAfter.GetId()).ConfigureAwait(false);
        Assert.That(stillPending.Select(g => g.Amount), Is.EqualTo(new[] { 100 }));
    }

    private sealed class FailingSharedPersistenceProvider(InMemoryPersistenceContextProvider inner, Func<bool> shouldThrow) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => FailingSavePlayerContextProxy.Wrap(inner.CreateNewPlayerContext(gameConfiguration), shouldThrow);
    }

    private sealed class TestSharedPersistenceProvider(InMemoryPersistenceContextProvider inner) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);
    }

    private sealed class NotifyingSharedPersistenceProvider(InMemoryPersistenceContextProvider inner, Action onSaved) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => FailingSavePlayerContextProxy.WrapCallback(inner.CreateNewPlayerContext(gameConfiguration), onSaved);
    }

    /// <summary>Proxy wrapping an <see cref="IPersistenceContextProvider"/> so player context saves throw.</summary>
    public class FailingSaveProviderProxy : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private Func<bool> _shouldThrow = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, Func<bool> shouldThrow)
        {
            var proxy = Create<IPersistenceContextProvider, FailingSaveProviderProxy>();
            var self = (FailingSaveProviderProxy)(object)proxy;
            self._inner = inner;
            self._shouldThrow = shouldThrow;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            try
            {
                var result = targetMethod!.Invoke(this._inner, args);
                if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerCtx)
                {
                    return FailingSavePlayerContextProxy.Wrap(playerCtx, this._shouldThrow);
                }

                return result;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }

    /// <summary>Proxy wrapping an <see cref="IPlayerContext"/> so <see cref="IContext.SaveChangesAsync"/> throws or signals completion.</summary>
    public class FailingSavePlayerContextProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<bool>? _shouldThrow;
        private Action? _onSaved;

        /// <summary>Wraps <paramref name="inner"/> to throw when <paramref name="shouldThrow"/> returns true.</summary>
        public static IPlayerContext Wrap(IPlayerContext inner, Func<bool> shouldThrow)
        {
            var proxy = Create<IPlayerContext, FailingSavePlayerContextProxy>();
            var self = (FailingSavePlayerContextProxy)(object)proxy;
            self._inner = inner;
            self._shouldThrow = shouldThrow;
            return proxy;
        }

        /// <summary>Wraps <paramref name="inner"/> to invoke <paramref name="onSaved"/> after a successful save.</summary>
        public static IPlayerContext WrapCallback(IPlayerContext inner, Action onSaved)
        {
            var proxy = Create<IPlayerContext, FailingSavePlayerContextProxy>();
            var self = (FailingSavePlayerContextProxy)(object)proxy;
            self._inner = inner;
            self._onSaved = onSaved;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync) && this._shouldThrow?.Invoke() == true)
            {
                throw new InvalidOperationException("Simulated realm mirror save failure");
            }

            try
            {
                var result = targetMethod!.Invoke(this._inner, args);
                if (targetMethod.Name == nameof(IContext.SaveChangesAsync) && this._onSaved is { } callback && result is ValueTask<bool> saveTask)
                {
                    return NotifyAfterSaveAsync(saveTask, callback);
                }

                return result;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }

        private static async ValueTask<bool> NotifyAfterSaveAsync(ValueTask<bool> saveTask, Action callback)
        {
            var saved = await saveTask.ConfigureAwait(false);
            if (saved)
            {
                callback();
            }

            return saved;
        }
    }
}
