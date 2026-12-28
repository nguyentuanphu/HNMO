// <copyright file="WebsiteAuctionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>Tests <see cref="WebsiteAuctionController"/> public read-only auction feed.</summary>
[TestFixture]
public sealed class WebsiteAuctionTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Returns <c>shown: false</c> when community pages are disallowed (i471).</summary>
    [Test]
    public async Task ReturnsNotShownWhenCommunityPagesAreGatedAsync()
    {
        var provider = await CreateConfiguredProviderAsync(auctionEnabled: true, plugInActive: true, showSeller: true).ConfigureAwait(false);
        var store = new InMemoryAuctionStore();
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: false, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var controller = CreateController(provider, store);
            var result = await controller.GetAsync().ConfigureAwait(false) as ContentResult;
            Assert.That(result, Is.Not.Null);
            using var doc = JsonDocument.Parse(result!.Content!);
            Assert.That(doc.RootElement.GetProperty("shown").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>Returns <c>enabled: false</c> when the website auction switch or plug-in is off.</summary>
    [Test]
    public async Task ReturnsDisabledWhenWebsiteSwitchOrPlugInIsOffAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var siteOff = await CreateConfiguredProviderAsync(auctionEnabled: false, plugInActive: true, showSeller: false).ConfigureAwait(false);
            var store = new InMemoryAuctionStore();
            var offController = CreateController(siteOff, store);
            var offOk = await offController.GetAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(offOk, Is.Not.Null);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(offOk!.Value)))
            {
                Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("shown").GetBoolean(), Is.True);
            }

            var plugInOff = await CreateConfiguredProviderAsync(auctionEnabled: true, plugInActive: false, showSeller: false).ConfigureAwait(false);
            var plugOffController = CreateController(plugInOff, store);
            var plugOffOk = await plugOffController.GetAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(plugOffOk, Is.Not.Null);
            using var doc2 = JsonDocument.Parse(JsonSerializer.Serialize(plugOffOk!.Value));
            Assert.That(doc2.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>
    /// Publishes active non-expired auctions with item options, icon, bid, end time,
    /// hides seller unless enabled, and never exposes account names or internal ids.
    /// </summary>
    [Test]
    public async Task PublishesActiveAuctionsWithoutAccountsOrIdsAndGuardsSellerAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var store = new InMemoryAuctionStore();

        var activeStorageId = Guid.NewGuid();
        var activeSerial = Guid.NewGuid();
        await store.CreateAuctionAsync(new AuctionRecord
        {
            Id = "auc-secret-id-1",
            SellerLogin = "secretLogin1",
            SellerCharacter = "HeroSeller",
            Currency = AuctionCurrency.WCoinC,
            StartPrice = 500,
            CurrentBid = 1200,
            BidCount = 3,
            HighestBidderLogin = "secretBidder1",
            HighestBidderCharacter = "BidderChar",
            CreatedAtUtc = NowUtc.AddHours(-1),
            EndsAtUtc = NowUtc.AddHours(5),
            Status = AuctionStatus.Active,
            Item = new AuctionItemDto
            {
                Group = 0,
                Number = 19,
                Level = 13,
                Skill = true,
                Luck = true,
                OptionLevel = 4,
                ExcellentOptions = 0x3F,
                NameEn = "Divine Sword of Archangel",
                NameVi = "Kiếm Thiên Sứ",
                StorageId = activeStorageId,
                Serial = activeSerial,
                HeldByAccountId = Guid.NewGuid(),
                HeldByLogin = "secretHolderLogin",
            },
        }, maxPerAccount: 5).ConfigureAwait(false);

        // Expired active record must not be published.
        await store.CreateAuctionAsync(new AuctionRecord
        {
            Id = "auc-expired-id",
            SellerLogin = "expiredLogin",
            SellerCharacter = "ExpiredSeller",
            Currency = AuctionCurrency.Zen,
            StartPrice = 1000,
            CreatedAtUtc = NowUtc.AddHours(-5),
            EndsAtUtc = NowUtc.AddMinutes(-1),
            Status = AuctionStatus.Active,
            Item = new AuctionItemDto
            {
                Group = 14,
                Number = 13,
                NameEn = "Jewel of Bless",
                NameVi = "Ngọc Ước Nguyện",
                StorageId = Guid.NewGuid(),
            },
        }, maxPerAccount: 5).ConfigureAwait(false);

        // 1) Seller hidden by default (ShowSellerOnWebsite = false).
        var hiddenSellerProvider = await CreateConfiguredProviderAsync(auctionEnabled: true, plugInActive: true, showSeller: false).ConfigureAwait(false);
        var hiddenResult = await CreateController(hiddenSellerProvider, store).GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(hiddenResult, Is.Not.Null);
        var hiddenJson = JsonSerializer.Serialize(hiddenResult!.Value);
        Assert.That(hiddenJson, Does.Not.Contain("secretLogin1"));
        Assert.That(hiddenJson, Does.Not.Contain("secretBidder1"));
        Assert.That(hiddenJson, Does.Not.Contain("secretHolderLogin"));
        Assert.That(hiddenJson, Does.Not.Contain("auc-secret-id-1"));
        Assert.That(hiddenJson, Does.Not.Contain(activeStorageId.ToString()));
        Assert.That(hiddenJson, Does.Not.Contain(activeSerial.ToString()));
        Assert.That(hiddenJson, Does.Not.Contain("HeroSeller"));
        Assert.That(hiddenJson, Does.Not.Contain("BidderChar"));

        using (var doc = JsonDocument.Parse(hiddenJson))
        {
            var root = doc.RootElement;
            Assert.That(root.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(root.GetProperty("showSeller").GetBoolean(), Is.False);
            var auctions = root.GetProperty("auctions");
            Assert.That(auctions.GetArrayLength(), Is.EqualTo(1));
            var first = auctions[0];
            Assert.That(first.GetProperty("currency").GetString(), Is.EqualTo("WCoinC"));
            Assert.That(first.GetProperty("currentBid").GetInt32(), Is.EqualTo(1200));
            Assert.That(first.GetProperty("bidCount").GetInt32(), Is.EqualTo(3));
            Assert.That(first.GetProperty("item").GetProperty("icon").GetString(), Is.EqualTo("/item-icons/item_0_19_13.png"));
            Assert.That(first.GetProperty("item").GetProperty("nameVi").GetString(), Is.EqualTo("Kiếm Thiên Sứ"));
        }

        // 2) Seller character name shown when ShowSellerOnWebsite = true (still no login/id).
        var showSellerProvider = await CreateConfiguredProviderAsync(auctionEnabled: true, plugInActive: true, showSeller: true).ConfigureAwait(false);
        var shownResult = await CreateController(showSellerProvider, store).GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(shownResult, Is.Not.Null);
        var shownJson = JsonSerializer.Serialize(shownResult!.Value);
        Assert.That(shownJson, Does.Contain("HeroSeller"));
        Assert.That(shownJson, Does.Not.Contain("secretLogin1"));
        Assert.That(shownJson, Does.Not.Contain("auc-secret-id-1"));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    private static WebsiteAuctionController CreateController(InMemoryPersistenceContextProvider provider, IAuctionStore store)
    {
        var controller = new WebsiteAuctionController(provider, store, () => NowUtc)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return controller;
    }

    private static async Task<InMemoryPersistenceContextProvider> CreateConfiguredProviderAsync(bool auctionEnabled, bool plugInActive, bool showSeller)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfig = context.CreateNew<GameConfiguration>();

        var sitePlugIn = context.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
        sitePlugIn.TypeId = typeof(WebsitePlugIn).GUID;
        sitePlugIn.IsActive = true;
        sitePlugIn.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { AuctionEnabled = auctionEnabled });
        gameConfig.PlugInConfigurations.Add(sitePlugIn);

        var auctionPlugIn = context.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
        auctionPlugIn.TypeId = typeof(ItemAuctionPlugIn).GUID;
        auctionPlugIn.IsActive = plugInActive;
        auctionPlugIn.CustomConfiguration = JsonSerializer.Serialize(new AuctionConfiguration { ShowSellerOnWebsite = showSeller });
        gameConfig.PlugInConfigurations.Add(auctionPlugIn);

        await context.SaveChangesAsync().ConfigureAwait(false);
        return provider;
    }
}
