// <copyright file="WebsiteAuctionAndCommandMoneyPathTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Exercises <see cref="WebsiteAuctionController"/> (<c>/api/website/auction</c>) together with
/// <see cref="AuctionChatCommandPlugIn"/> (<c>/auction</c>) and <see cref="ItemAuctionPlugIn"/>
/// across the money path: new bids/outbid refunds, withdrawal, and expiry/settlement while the page is read.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteAuctionAndCommandMoneyPathTests
{
    private static readonly byte BagSlot = InventoryConstants.EquippableSlotsCount;

    /// <summary>
    /// Verifies that placing a bid and outbidding via <c>/auction</c> updates the public page feed immediately,
    /// deducts bidder Zen, never leaks bidder identity, and refunds the outbid bidder on <c>/auction claim</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NewBidAndOutbidUpdatesPageAndRefundsOutbidBidderWhilePageIsReadAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var env = await CreateEnvironmentAsync().ConfigureAwait(false);
            await using var _ = env.GameContext;

            var seller = await env.CreatePlayerAsync("seller_login", "SellerChar", zen: 10_000, withBless: true).ConfigureAwait(false);
            var bidder1 = await env.CreatePlayerAsync("bidder1_login", "BidderOne", zen: 5_000, withBless: false).ConfigureAwait(false);
            var bidder2 = await env.CreatePlayerAsync("bidder2_login", "BidderTwo", zen: 5_000, withBless: false).ConfigureAwait(false);

            await env.Command.HandleCommandAsync(seller, $"/auction sell {BagSlot} zen 1000 1").ConfigureAwait(false);
            var activeList = await env.Store.ListActiveAuctionsAsync().ConfigureAwait(false);
            Assert.That(activeList, Has.Count.EqualTo(1), $"Messages: {string.Join(" | ", ((TestAuctionPlayer)seller).Messages)}; Money={seller.Money}");
            var auction = activeList.Single();

            using (var doc0 = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                var items = doc0.RootElement.GetProperty("auctions");
                Assert.That(items.GetArrayLength(), Is.EqualTo(1));
                Assert.That(items[0].GetProperty("startPrice").GetInt32(), Is.EqualTo(1000));
                Assert.That(items[0].GetProperty("currentBid").GetInt32(), Is.EqualTo(0));
                Assert.That(items[0].GetProperty("bidCount").GetInt32(), Is.EqualTo(0));
            }

            var bidder1Initial = bidder1.Money;
            await env.Command.HandleCommandAsync(bidder1, $"/auction bid {auction.Id} 1000").ConfigureAwait(false);
            Assert.That(bidder1.Money, Is.EqualTo(bidder1Initial - 1_000));

            using (var doc1 = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                var json1 = doc1.RootElement.GetRawText();
                Assert.That(json1, Does.Not.Contain("bidder1_login"));
                Assert.That(json1, Does.Not.Contain("BidderOne"));
                var first = doc1.RootElement.GetProperty("auctions")[0];
                Assert.That(first.GetProperty("currentBid").GetInt32(), Is.EqualTo(1000));
                Assert.That(first.GetProperty("bidCount").GetInt32(), Is.EqualTo(1));
            }

            var bidder2Initial = bidder2.Money;
            await env.Command.HandleCommandAsync(bidder2, $"/auction bid {auction.Id} 1200").ConfigureAwait(false);
            Assert.That(bidder2.Money, Is.EqualTo(bidder2Initial - 1_200));

            using (var doc2 = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                var first = doc2.RootElement.GetProperty("auctions")[0];
                Assert.That(first.GetProperty("currentBid").GetInt32(), Is.EqualTo(1200));
                Assert.That(first.GetProperty("bidCount").GetInt32(), Is.EqualTo(2));
            }

            await env.Command.HandleCommandAsync(bidder1, "/auction claim").ConfigureAwait(false);
            Assert.That(bidder1.Money, Is.EqualTo(bidder1Initial));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>
    /// Verifies that withdrawing an unbid auction via <c>/auction cancel</c> removes it from the page immediately
    /// and returns the item to the seller, while cancelling after a bid is refused and keeps the auction visible.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithdrawnAuctionDisappearsFromPageAndReturnsItemToSellerAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var env = await CreateEnvironmentAsync().ConfigureAwait(false);
            await using var _ = env.GameContext;

            var seller = await env.CreatePlayerAsync("withdraw_seller", "WithdrawChar", zen: 1_000, withBless: true).ConfigureAwait(false);
            var bidder = await env.CreatePlayerAsync("withdraw_bidder", "BidChar", zen: 5_000, withBless: false).ConfigureAwait(false);

            await env.Command.HandleCommandAsync(seller, $"/auction sell {BagSlot} zen 1000 1").ConfigureAwait(false);
            var firstAuction = (await env.Store.ListActiveAuctionsAsync().ConfigureAwait(false)).Single();
            Assert.That(seller.Inventory!.GetItem(BagSlot), Is.Null);

            using (var beforeCancel = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                Assert.That(beforeCancel.RootElement.GetProperty("auctions").GetArrayLength(), Is.EqualTo(1));
            }

            await env.Command.HandleCommandAsync(seller, $"/auction cancel {firstAuction.Id}").ConfigureAwait(false);

            using (var afterCancel = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                Assert.That(afterCancel.RootElement.GetProperty("auctions").GetArrayLength(), Is.EqualTo(0));
            }

            await env.Command.HandleCommandAsync(seller, "/auction claim").ConfigureAwait(false);
            Assert.That(seller.Inventory.GetItem(BagSlot), Is.Not.Null);

            // Re-list and place a bid: cancel must now be refused and auction stays live on the page.
            await env.Command.HandleCommandAsync(seller, $"/auction sell {BagSlot} zen 1000 1").ConfigureAwait(false);
            var secondAuction = (await env.Store.ListActiveAuctionsAsync().ConfigureAwait(false)).Single();
            var bidderInitial = bidder.Money;
            await env.Command.HandleCommandAsync(bidder, $"/auction bid {secondAuction.Id} 1000").ConfigureAwait(false);
            await env.Command.HandleCommandAsync(seller, $"/auction cancel {secondAuction.Id}").ConfigureAwait(false);

            using var afterRefusedCancel = await ReadPageAsync(env.Controller).ConfigureAwait(false);
            var listed = afterRefusedCancel.RootElement.GetProperty("auctions");
            Assert.That(listed.GetArrayLength(), Is.EqualTo(1));
            Assert.That(listed[0].GetProperty("currentBid").GetInt32(), Is.EqualTo(1000));
            Assert.That(bidder.Money, Is.EqualTo(bidderInitial - 1_000));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>
    /// Verifies that once an auction reaches its end time while the page is read, the page hides it immediately,
    /// and settling pays the seller net proceeds (minus 10% fee) while delivering the item to the winner.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EndedAuctionDisappearsFromPageAndSettlesItemAndNetPayoutAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now, kindSwitches: null, hostSwitches: null));
        try
        {
            var env = await CreateEnvironmentAsync().ConfigureAwait(false);
            await using var _ = env.GameContext;

            var seller = await env.CreatePlayerAsync("end_seller", "EndSeller", zen: 1_000, withBless: true).ConfigureAwait(false);
            var buyer = await env.CreatePlayerAsync("end_buyer", "EndBuyer", zen: 5_000, withBless: false).ConfigureAwait(false);

            await env.Command.HandleCommandAsync(seller, $"/auction sell {BagSlot} zen 1000 1").ConfigureAwait(false);
            var activeList = await env.Store.ListActiveAuctionsAsync().ConfigureAwait(false);
            Assert.That(activeList, Has.Count.EqualTo(1), $"Messages: {string.Join(" | ", ((TestAuctionPlayer)seller).Messages)}; Money={seller.Money}");
            var auction = activeList.Single();
            var buyerInitial = buyer.Money;
            await env.Command.HandleCommandAsync(buyer, $"/auction bid {auction.Id} 1000").ConfigureAwait(false);
            Assert.That(buyer.Money, Is.EqualTo(buyerInitial - 1_000));

            using (var beforeEnd = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                Assert.That(beforeEnd.RootElement.GetProperty("auctions").GetArrayLength(), Is.EqualTo(1));
            }

            env.Clock.Advance(TimeSpan.FromHours(2));

            using (var afterExpiry = await ReadPageAsync(env.Controller).ConfigureAwait(false))
            {
                Assert.That(afterExpiry.RootElement.GetProperty("auctions").GetArrayLength(), Is.EqualTo(0));
            }

            var sellerBeforeClaim = seller.Money;
            await env.PlugIn.ExecuteTaskAsync(env.GameContext).ConfigureAwait(false);
            await env.Command.HandleCommandAsync(buyer, "/auction claim").ConfigureAwait(false);
            await env.Command.HandleCommandAsync(seller, "/auction claim").ConfigureAwait(false);

            Assert.That(buyer.Inventory!.GetItem(BagSlot), Is.Not.Null);
            Assert.That(seller.Money, Is.EqualTo(sellerBeforeClaim + 900));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    private static async Task<JsonDocument> ReadPageAsync(WebsiteAuctionController controller)
    {
        var result = await controller.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        return JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
    }

    private static async Task<AuctionTestEnvironment> CreateEnvironmentAsync()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var store = new InMemoryAuctionStore();
        var provider = new InMemoryPersistenceContextProvider();

        HNMO.DataModel.Configuration.GameConfiguration config;
        using (var ctx = provider.CreateNewContext())
        {
            config = ctx.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
            config.MaximumInventoryMoney = 2_000_000_000;
            var map = ctx.CreateNew<HNMO.DataModel.Configuration.GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            map.SafezoneMap = map;
            config.Maps.Add(map);

            var cls = ctx.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
            cls.Number = 0;
            cls.Name = "Dark Knight";
            config.CharacterClasses.Add(cls);

            var jewel = ctx.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Name = new LocalizedString("Jewel of Bless");
            jewel.Width = 1;
            jewel.Height = 1;
            config.Items.Add(jewel);

            var sitePlugInCfg = ctx.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
            sitePlugInCfg.TypeId = typeof(WebsitePlugIn).GUID;
            sitePlugInCfg.IsActive = true;
            sitePlugInCfg.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { AuctionEnabled = true });
            config.PlugInConfigurations.Add(sitePlugInCfg);

            var auctionPlugInCfg = ctx.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
            auctionPlugInCfg.TypeId = typeof(ItemAuctionPlugIn).GUID;
            auctionPlugInCfg.IsActive = true;
            auctionPlugInCfg.CustomConfiguration = JsonSerializer.Serialize(new AuctionConfiguration
            {
                ShowSellerOnWebsite = true,
                SafeZoneOnly = false,
                FeePercent = 10,
                MinBidStepAbsolute = 100,
                MinBidStepPercent = 5,
                GremoryExpiryDays = 7,
            });
            config.PlugInConfigurations.Add(auctionPlugInCfg);

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new ItemAuctionPlugIn
        {
            Configuration = new AuctionConfiguration
            {
                ShowSellerOnWebsite = true,
                SafeZoneOnly = false,
                FeePercent = 10,
                MinBidStepAbsolute = 100,
                MinBidStepPercent = 5,
                GremoryExpiryDays = 7,
            },
            StoreOverride = store,
            TimeProvider = clock,
        };
        var command = new AuctionChatCommandPlugIn();

        var plugInManager = new PlugInManager(config.PlugInConfigurations, NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        plugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(command);

        var mapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var serverDef = new HNMO.Persistence.BasicModel.GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = config,
            ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 20 },
        };
        var gameContext = new GameServerContext(
            serverDef,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            provider,
            mapInit,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInit.PlugInManager = plugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var activePlugIn = gameContext.FeaturePlugIns.GetPlugIn<ItemAuctionPlugIn>();
        Assert.That(activePlugIn, Is.Not.Null);
        activePlugIn!.StoreOverride = store;
        activePlugIn.TimeProvider = clock;
        activePlugIn.Configuration = plugIn.Configuration;

        var controller = new WebsiteAuctionController(provider, store, () => clock.GetUtcNow().UtcDateTime)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        return new AuctionTestEnvironment(clock, store, provider, config, gameContext, activePlugIn, command, controller);
    }

    private sealed class TestClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now = this._now.Add(delta);
    }

    private sealed class AuctionTestEnvironment(
        TestClock clock,
        InMemoryAuctionStore store,
        InMemoryPersistenceContextProvider provider,
        HNMO.DataModel.Configuration.GameConfiguration config,
        GameServerContext gameContext,
        ItemAuctionPlugIn plugIn,
        AuctionChatCommandPlugIn command,
        WebsiteAuctionController controller)
    {
        public TestClock Clock { get; } = clock;

        public InMemoryAuctionStore Store { get; } = store;

        public GameServerContext GameContext { get; } = gameContext;

        public ItemAuctionPlugIn PlugIn { get; } = plugIn;

        public AuctionChatCommandPlugIn Command { get; } = command;

        public WebsiteAuctionController Controller { get; } = controller;

        public async Task<Player> CreatePlayerAsync(string login, string charName, int zen, bool withBless)
        {
            var player = new TestAuctionPlayer(this.GameContext);
            using var ctx = provider.CreateNewPlayerContext(config);
            var account = ctx.CreateNew<Account>();
            account.LoginName = login;
            var character = ctx.CreateNew<Character>();
            character.Name = charName;
            character.CharacterClass = config.CharacterClasses.First();
            character.CurrentMap = config.Maps.First();
            character.Inventory = ctx.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            var loadedAccount = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
            player.Account = loadedAccount;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.SetSelectedCharacterAsync(loadedAccount.Characters.First()).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
            player.IsAlive = true;
            Assert.That(player.TryAddMoney(zen), Is.True);

            if (withBless)
            {
                var item = player.PersistenceContext.CreateNew<Item>();
                item.Definition = config.Items.First(i => i.Group == 14 && i.Number == 13);
                item.ItemSlot = BagSlot;
                await player.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false);
            }

            return player;
        }
    }

    private sealed class TestAuctionPlayer(IGameContext gameContext) : Player(gameContext)
    {
        public List<string> Messages { get; } = [];

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
        {
            var container = new Mock<ICustomPlugInContainer<IViewPlugIn>>();
            var showMsg = new Mock<IShowMessagePlugIn>();
            showMsg.Setup(m => m.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
                .Callback<string, MessageType>((msg, _) => this.Messages.Add(msg))
                .Returns(ValueTask.CompletedTask);
            container.Setup(c => c.GetPlugIn<IShowMessagePlugIn>()).Returns(showMsg.Object);
            return container.Object;
        }
    }
}
