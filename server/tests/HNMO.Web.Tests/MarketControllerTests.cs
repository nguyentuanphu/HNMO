// <copyright file="MarketControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;

/// <summary>
/// Integration tests for <see cref="WebsiteMarketController"/>: public feed, disabled gate,
/// atomic coin purchase, insufficient balance rollback, and seller cancel.
/// </summary>
[TestFixture]
public class MarketControllerTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated state directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-mkt-web-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Public catalog shows active listings and atomic website buy transfers coins & escrow delivery once.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PublicGetAndAtomicCoinBuyFlow()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var marketCfg = new MarketConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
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

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var seller = acctCtx.CreateNew<Account>();
            seller.LoginName = "seller";
            seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");

            var buyer = acctCtx.CreateNew<Account>();
            buyer.LoginName = "buyer";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
            buyer.WCoinC = 300;
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var store = MarketStore.Open(marketCfg.FileName);
        var engine = new MarketEngine(marketCfg, store, enabled: true);
        engine.CreateListing("seller", "SellerChar", new MarketItemSnapshot { Group = 12, Number = 15, NameEn = "Jewel of Chaos", NameVi = "Ngọc Hỗn Nguyên" }, MarketCurrency.WCoinC, 500, DateTime.UtcNow, out var expensive);
        engine.CreateListing("seller", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var affordable);

        var controller = new WebsiteMarketController(persistence, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // Public feed shows 2 listings
        var pubResult = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(pubResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("listings").GetArrayLength(), Is.EqualTo(2));
        }

        // Without the market's one-off access fee paid, the website refuses and nothing is bought.
        var noAccess = await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", affordable!.Id)).ConfigureAwait(false);
        Assert.That(noAccess, Is.TypeOf<ObjectResult>());
        Assert.That(((ObjectResult)noAccess).StatusCode, Is.EqualTo(403));
        Assert.That(JsonSerializer.Serialize(((ObjectResult)noAccess).Value), Does.Contain("\"access\""));
        Assert.That(store.Read(d => d.Listings.Any(l => l.Id == affordable.Id)), Is.True);
        engine.GrantAccess("buyer", seller: false);
        Assert.That(engine.HasBuyerAccess("BUYER"), Is.True, "login names are matched without case");
        Assert.That(engine.HasAccess("buyer"), Is.False, "the buyer access doesn't allow selling");

        // Buying expensive listing (500 > 300 WCoinC) fails & restores listing
        var insufResult = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", expensive!.Id)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(insufResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("InsufficientFunds"));
            Assert.That(store.Read(d => d.Listings.Any(l => l.Id == expensive.Id)), Is.True);
        }

        // Buying affordable listing (200 WCoinC) succeeds once and queues delivery + seller grant
        var okResult = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", affordable!.Id)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(okResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("Bought"));
            Assert.That(doc.RootElement.GetProperty("coins").GetProperty("wCoinC").GetInt32(), Is.EqualTo(100));
            Assert.That(store.Read(d => d.PendingDeliveries.Count(x => x.RecipientLogin == "buyer")), Is.EqualTo(1));
        }

        // Second buy of same listing refuses ("sold")
        var secondResult = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", affordable.Id)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(secondResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo("sold"));
        }

        // While the buyer plays (the login server can't hold the account), the website refuses: a purchase in the
        // game could spend the same coins at the same moment (audit 1.5). Nothing is bought, the listing stays.
        engine.CreateListing("seller", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 14, NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh" }, MarketCurrency.WCoinC, 50, DateTime.UtcNow, out var whilePlaying);
        var playing = new Mock<ILoginServer>();
        playing.Setup(l => l.TryReserveAccountAsync("buyer", It.IsAny<int>())).ReturnsAsync(false);
        var guarded = new WebsiteMarketController(persistence, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, playing.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var refused = await guarded.BuyAsync(new MarketActionRequest("buyer", "pass123", whilePlaying!.Id)).ConfigureAwait(false);
        Assert.That(refused, Is.TypeOf<ConflictObjectResult>());
        Assert.That(store.Read(d => d.Listings.Any(l => l.Id == whilePlaying.Id)), Is.True);
        playing.Verify(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    /// <summary>
    /// The coins of the account are read once the account is held for the purchase. What was spent while the request
    /// waited for that is still spent, and a purchase which the rest doesn't cover is refused.
    /// </summary>
    /// <param name="spentMeanwhile">The coins which are spent while the request waits.</param>
    /// <param name="result">The expected result.</param>
    /// <param name="coinsLeft">The coins which are left in the end.</param>
    /// <returns>Async task.</returns>
    [TestCase(50, "Bought", 50)]
    [TestCase(200, "InsufficientFunds", 100)]
    public async Task CoinsSpentWhileThePurchaseWaitsStaySpentAsync(int spentMeanwhile, string result, int coinsLeft)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);
        var marketCfg = new MarketConfiguration { FileName = Path.Combine(this._tempDir, "wait.json"), AllowWebsite = true };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false, gameConfig))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var buyer = acctCtx.CreateNew<Account>();
            buyer.LoginName = "waiting";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
            buyer.WCoinC = 300;
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var engine = new MarketEngine(marketCfg, MarketStore.Open(marketCfg.FileName), enabled: true);
        engine.CreateListing("seller", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);
        engine.GrantAccess("waiting", seller: false);

        // The contexts of the memory share their objects, so the reads are counted instead: one of them has to come after the account is held.
        var isHeld = false;
        var readsWhileHeld = 0;
        var counted = new Mock<IPersistenceContextProvider>();
        counted.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns((GameConfiguration c) =>
        {
            readsWhileHeld += isHeld ? 1 : 0;
            return persistence.CreateNewPlayerContext(c);
        });
        counted.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>())).Returns((Type t, bool b, GameConfiguration? c) => persistence.CreateNewTypedContext(t, b, c));
        counted.Setup(p => p.CreateNewContext()).Returns(() => persistence.CreateNewContext());
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync([]);
        loginServer.Setup(l => l.TryReserveAccountAsync("waiting", It.IsAny<int>())).Returns(async () =>
        {
            using var other = persistence.CreateNewPlayerContext(gameConfig);
            var account = await other.GetAccountByLoginNameAsync("waiting").ConfigureAwait(false);
            account!.WCoinC -= spentMeanwhile;
            await other.SaveChangesAsync().ConfigureAwait(false);
            isHeld = true;
            return true;
        });

        var controller = new WebsiteMarketController(counted.Object, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance, loginServer.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var answer = (ContentResult)await controller.BuyAsync(new MarketActionRequest("waiting", "pass123", listing!.Id)).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(answer.Content!);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo(result));
            Assert.That(doc.RootElement.GetProperty("coins").GetProperty("wCoinC").GetInt32(), Is.EqualTo(coinsLeft));
            Assert.That(readsWhileHeld, Is.GreaterThan(0), "the account is read again once it's held");
        });
    }

    /// <summary>
    /// K3: a listed item bound since it was listed is not sold on the website, as in game: the buy is refused before
    /// any debit, the buyer keeps the coins, the seller gets no grant, the listing is gone and the item goes to the
    /// seller's claim list. The same item free is sold. Before, the website skipped the check.
    /// </summary>
    /// <param name="bound">Whether the item is bound after it was listed.</param>
    /// <returns>Async task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundListedItemIsNotSoldOnTheWebsiteAsync(bool bound)
    {
        GiftItemRegistry.ResetForTests();
        try
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new GameConfiguration();
            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.Setup(s => s.Servers).Returns([]);
            var marketCfg = new MarketConfiguration { FileName = Path.Combine(this._tempDir, "hnmo-state.json"), FeePercent = 10, AllowWebsite = true, AllowWCoinC = true };
            using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
            {
                var row = plugCtx.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(MarketPlugIn).GUID;
                row.IsActive = true;
                row.SetConfiguration(marketCfg, null);
                await plugCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
            {
                var seller = acctCtx.CreateNew<Account>();
                seller.LoginName = "seller";
                seller.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
                var buyer = acctCtx.CreateNew<Account>();
                buyer.LoginName = "buyer";
                buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
                buyer.WCoinC = 300;
                await acctCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var store = MarketStore.Open(marketCfg.FileName);
            var engine = new MarketEngine(marketCfg, store, enabled: true);
            var serial = Guid.NewGuid();
            engine.CreateListing("seller", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện", Serial = serial, HeldByLogin = "seller" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);
            engine.GrantAccess("buyer", seller: false);
            if (bound)
            {
                GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            }

            var controller = new WebsiteMarketController(persistence, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var result = (ContentResult)await controller.BuyAsync(new MarketActionRequest("buyer", "pass123", listing!.Id)).ConfigureAwait(false);

            using var doc = JsonDocument.Parse(result.Content!);
            Assert.That(doc.RootElement.GetProperty("result").GetString(), Is.EqualTo(bound ? "ItemBound" : "Bought"));
            Assert.That(doc.RootElement.GetProperty("coins").GetProperty("wCoinC").GetInt32(), Is.EqualTo(bound ? 300 : 100), "the buyer pays only for a free item");
            Assert.That(store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.False);
            Assert.That(store.Read(d => d.PendingDeliveries.Count(x => x.RecipientLogin == (bound ? "seller" : "buyer"))), Is.EqualTo(1));
            using var check = persistence.CreateNewPlayerContext(gameConfig);
            var sellerGrants = (await check.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).Count(g => g.Reference == $"market:{listing.Id}");
            Assert.That(sellerGrants, Is.EqualTo(bound ? 0 : 1), "the seller is paid only for a free item");
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>Account endpoint projects bounded newest-first (max 50) actor/counterparty history without exposing other logins or third parties.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task AccountEndpointProjectsBoundedPerAccountHistoryNewestFirstWithoutCounterpartyLeakAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var marketCfg = new MarketConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            MaxAuditEntries = 200,
        };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(MarketPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(marketCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var buyer = acctCtx.CreateNew<Account>();
            buyer.LoginName = "buyer1";
            buyer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var store = MarketStore.Open(marketCfg.FileName);
        var engine = new MarketEngine(marketCfg, store, enabled: true);
        var baseTime = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        store.Mutate(d =>
        {
            // Seed 55 buyer1 rows (mix of actor and counterparty), plus third-party rows that must be excluded.
            for (var i = 0; i < 55; i++)
            {
                var asCounterparty = i % 2 == 0;
                d.AuditLog.Insert(0, new MarketAuditEntry
                {
                    AtUtc = baseTime.AddMinutes(i),
                    Action = asCounterparty ? "Buy" : "List",
                    ActorLogin = asCounterparty ? "secretSeller" : "buyer1",
                    CounterpartyLogin = asCounterparty ? "buyer1" : "secretBuyer",
                    ListingId = $"l-{i}",
                    ItemName = $"Item {i}",
                    Currency = "Zen",
                    GrossAmount = 1000 + i,
                    FeeAmount = 50,
                    NetAmount = 950 + i,
                    Source = "game",
                });
            }

            d.AuditLog.Insert(0, new MarketAuditEntry
            {
                AtUtc = baseTime.AddMinutes(99),
                Action = "Buy",
                ActorLogin = "otherA",
                CounterpartyLogin = "otherB",
                ListingId = "l-other",
                ItemName = "Secret Other Item",
                Currency = "WCoinC",
                GrossAmount = 999,
                Source = "website",
            });
            return (true, true);
        });

        var controller = new WebsiteMarketController(persistence, configSource.Object, serverProvider.Object, NullLogger<WebsiteMarketController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var publicResult = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
        Assert.That(publicResult.Content, Does.Not.Contain("Secret Other Item").And.Not.Contain("secretSeller"));

        var result = (ContentResult)await controller.AccountAsync(new MarketAccountRequest("buyer1", "pass123")).ConfigureAwait(false);
        var raw = result.Content!;
        Assert.That(raw, Does.Not.Contain("secretSeller").And.Not.Contain("secretBuyer").And.Not.Contain("otherA").And.Not.Contain("otherB").And.Not.Contain("Secret Other Item"));

        using var doc = JsonDocument.Parse(raw);
        var history = doc.RootElement.GetProperty("state").GetProperty("history");
        Assert.That(history.GetArrayLength(), Is.EqualTo(50));
        Assert.That(history[0].GetProperty("listingId").GetString(), Is.EqualTo("l-54"));
        Assert.That(history[0].GetProperty("role").GetString(), Is.EqualTo("counterparty"));
        Assert.That(history[49].GetProperty("listingId").GetString(), Is.EqualTo("l-5"));
    }
}
