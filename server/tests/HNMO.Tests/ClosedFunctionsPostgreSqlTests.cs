// <copyright file="ClosedFunctionsPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// What players have in a function which this host may not use any more: items, Zen and coins read back from PostgreSQL
/// (needs <c>HNMO_TEST_POSTGRES</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ClosedFunctionsPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private static readonly byte Slot = InventoryConstants.EquippableSlotsCount;
    private string _folder = null!;

    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-closing-pg-").FullName;

    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        this.Configuration.CashShopConfiguration = null;
        Directory.Delete(this._folder, true);
    }

    /// <summary>The market: no new listing, no purchase and no access fee, and the seller gets the listed item back.</summary>
    [Test]
    public async Task AListedItemGoesBackToItsSellerAsync()
    {
        var market = new MarketPlugIn { Configuration = new MarketConfiguration { FileName = Path.Combine(this._folder, "market.json"), AccessFee = 0, BuyerAccessFee = 0, ListingZenFee = 0, SafeZoneOnly = false } };
        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var buyer = await this.LoadAsync("test2").ConfigureAwait(false);
        (seller.Account!.RegistrationDate, buyer.Account!.RegistrationDate) = (DateTime.UtcNow.AddYears(-1), DateTime.UtcNow.AddYears(-1));
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);
        await market.ListItemAsync(seller, Slot, MarketCurrency.Zen, 1000).ConfigureAwait(false);
        var listing = market.GetEngine().Store.Read(d => d.Listings.Single());
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney, 1)), "one item is listed, one is in the bag");

        Lock();
        await market.ListItemAsync(seller, Slot, MarketCurrency.Zen, 1000).ConfigureAwait(false);
        await market.BuyAsync(buyer, listing.Id).ConfigureAwait(false);
        Assert.That(market.GetEngine().Store.Read(d => d.Listings.Count), Is.EqualTo(1), "neither a second listing nor a sale");
        market.Configuration.BuyerAccessFee = 5;
        buyer.Account.WCoinC = 10;
        await market.PayAccessAsync(buyer, seller: false).ConfigureAwait(false);
        Assert.That(buyer.Account.WCoinC, Is.EqualTo(10), "no fee for a closed market");
        await buyer.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test2").ConfigureAwait(false), Is.EqualTo((StartMoney, 0)));

        await market.CancelAsync(seller, listing.Id).ConfigureAwait(false);
        await seller.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney, 2)), "both items are the seller's");
    }

    /// <summary>The auction: no new one and no new bid, but the running one ends with the item for the bidder and the Zen for the seller.</summary>
    [Test]
    public async Task ARunningAuctionIsPaidOutAsync()
    {
        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        await ExecuteAsync(this.DatabaseConnection, "TRUNCATE TABLE hnmo.item_auction_bids, hnmo.item_auction_deliveries, hnmo.item_auction_payouts, hnmo.item_auctions").ConfigureAwait(false);
        var plugIn = new ItemAuctionPlugIn { StoreOverride = store, Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 10, GremoryExpiryDays = 7 } };
        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var buyer = await this.LoadAsync("test2").ConfigureAwait(false);
        var late = await this.LoadAsync("test0").ConfigureAwait(false);
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);
        Assert.That(await plugIn.CreateAuctionAsync(seller, Slot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);
        var auction = (await store.ListActiveAuctionsAsync().ConfigureAwait(false)).Single();
        Assert.That(await plugIn.PlaceBidAsync(buyer, auction.Id, 1000).ConfigureAwait(false), Is.True);
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);

        Lock();
        Assert.That(await plugIn.CreateAuctionAsync(seller, Slot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.PlaceBidAsync(late, auction.Id, 5000).ConfigureAwait(false), Is.False);
        await late.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test0").ConfigureAwait(false), Is.EqualTo((StartMoney, 0)));

        plugIn.TimeProvider = new Later(TimeSpan.FromDays(1));
        await plugIn.ExecuteTaskAsync((GameContext)seller.GameContext).ConfigureAwait(false);
        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        await plugIn.ClaimAsync(seller).ConfigureAwait(false);
        await buyer.SaveProgressAsync().ConfigureAwait(false);
        await seller.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test2").ConfigureAwait(false), Is.EqualTo((StartMoney - 1000, 1)), "the bidder has the item");
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney + 900, 1)), "the seller has the Zen, and the item which was refused");
        Assert.That(await store.HasOpenExposureForAccountAsync("test1").ConfigureAwait(false), Is.False);
    }

    /// <summary>Escrow: no new contract and nobody accepts one, but the seller takes the goods back.</summary>
    [Test]
    public async Task AnOpenContractCanBeCancelledAsync()
    {
        var plugIn = new EscrowContractsPlugIn { Configuration = new EscrowConfiguration { Enabled = true, FileName = Path.Combine(this._folder, "escrow.json"), MinAccountAgeDays = 0, RequireSecondPassword = false, MinFee = 0, FeePercent = 0 } };
        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var buyer = await this.LoadAsync("test2").ConfigureAwait(false);
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);
        const string create = """{"slots":[12],"escrowedZen":0,"priceAmount":1000,"priceCurrency":"Zen","deadlineHours":24,"confirmHighValue":true}""";
        await plugIn.HandlePacketAsync(seller, 1, create).ConfigureAwait(false);
        var contract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single());
        await this.AddItemAsync(seller, Slot).ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney, 1)));

        Lock();
        await plugIn.HandlePacketAsync(seller, 1, create).ConfigureAwait(false);
        Assert.That(plugIn.GetEngine().Store.Read(d => d.Contracts.Count), Is.EqualTo(1));
        await plugIn.HandlePacketAsync(buyer, 2, JsonSerializer.Serialize(new { contractId = contract.ContractId, clientRequestId = Guid.NewGuid().ToString("N") })).ConfigureAwait(false);
        await buyer.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(plugIn.GetEngine().Store.Read(d => d.Contracts.Single().Status), Is.EqualTo(EscrowContractStatus.Open));
        Assert.That(await this.ReadAsync("test2").ConfigureAwait(false), Is.EqualTo((StartMoney, 0)));

        await plugIn.HandlePacketAsync(seller, 3, JsonSerializer.Serialize(new { contractId = contract.ContractId })).ConfigureAwait(false);
        await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
        await seller.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney, 2)), "both items are the seller's");
        Assert.That(plugIn.HasSomethingFor("test1"), Is.False, "then its button goes too");
    }

    /// <summary>The shop: coins which a player has buy an item, and the bought item is taken out of the shop's storage.</summary>
    [Test]
    public async Task OwnedCoinsAreSpentAsync()
    {
        using var catalogContext = this.ContextProvider.CreateNewContext(this.Configuration);
        var product = catalogContext.CreateNew<CashShopProduct>();
        (product.ProductSequence, product.PriceSequence, product.Price, product.Quantity) = (1, 11, 50, 1);
        product.ItemDefinition = this.Configuration.Items.First(i => i is { Group: 14, Number: 13 });
        var package = catalogContext.CreateNew<CashShopPackage>();
        (package.PackageSequence, package.CoinType, package.IsForSale) = (100, CashShopCoinType.WCoinC, true);
        package.Products.Add(product);
        var catalog = catalogContext.CreateNew<CashShopConfiguration>();
        catalog.Packages.Add(package);
        this.Configuration.CashShopConfiguration = catalog;

        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 120;
        await player.SaveProgressAsync().ConfigureAwait(false);

        Lock();
        var actions = new CashShopActions();
        await actions.OpenAsync(player).ConfigureAwait(false);
        await actions.BuyAsync(player, 100, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(await this.CoinsAsync("test1").ConfigureAwait(false), Is.EqualTo(70));
        var stored = (await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account.GetId()).ConfigureAwait(false)).ToList();
        Assert.That(stored, Has.Count.EqualTo(1));

        await actions.UseStorageItemAsync(player, 0, 11).ConfigureAwait(false);
        await player.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.ReadAsync("test1").ConfigureAwait(false), Is.EqualTo((StartMoney, 1)), "the bought item is in the bag");
    }

    /// <summary>The bank: a transfer for an order from before the lock is still paid out as coins, once; there is no new order.</summary>
    [Test]
    public async Task APaymentWhichWasSentIsCreditedAsync()
    {
        const string token = "fake-casso-token-for-tests";
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var config = new BankTopUpConfiguration
        {
            Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }],
            VndPerCoin = 100,
            MinimumVnd = 10_000,
            TransferPrefix = "HNMO",
            CassoSecureToken = protector.Protect(token, WebhookSecretProtection.BankTopUpCassoContext),
        };
        var row = new PlugInConfiguration { TypeId = typeof(BankTopUpPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(config) };
        var rows = new Mock<IContext>();
        rows.Setup(c => c.GetAsync<PlugInConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync((IEnumerable<PlugInConfiguration>)[row]);
        var settings = new Mock<IPersistenceContextProvider>();
        settings.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>())).Returns(rows.Object);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this.Configuration);
        var service = new BankTopUpService(new CashShopCoinService(this.ContextProvider, source.Object), NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(Path.Combine(this._folder, HnmoStateStore.StateFileName)));
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton<IWebhookSecretProtector>(protector).BuildServiceProvider() };
        http.Request.Headers["secure-token"] = token;
        using var controller = new TopUpController(settings.Object, service, NullLogger<TopUpController>.Instance) { ControllerContext = new ControllerContext { HttpContext = http } };
        var before = await this.GrantedAsync("test2").ConfigureAwait(false);
        var (_, order) = await service.CreatePendingAsync("test2", 50_000, "970436", "0123456789", config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);

        Lock();
        var body = JsonDocument.Parse($$"""{"error":0,"data":[{"id":7001,"tid":"FTCLOSING1","description":"{{order!.Code}}","amount":50000}]}""").RootElement;
        Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.TypeOf<OkObjectResult>(), "sent twice");
        Assert.That(await this.GrantedAsync("test2").ConfigureAwait(false) - before, Is.EqualTo(500));

        var info = JsonSerializer.SerializeToElement(((JsonResult)await controller.InfoAsync().ConfigureAwait(false)).Value);
        Assert.That(info.GetProperty("enabled").GetBoolean(), Is.False);
        var another = JsonDocument.Parse("""{"account":"test2","amount":50000,"bin":"970436","number":"0123456789","ticket":"fedcba9876543210fedcba9876543210"}""").RootElement;
        Assert.That(await controller.PendingAsync(another).ConfigureAwait(false), Is.TypeOf<BadRequestObjectResult>());

        http.Request.Headers["secure-token"] = "wrong";
        Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.TypeOf<UnauthorizedObjectResult>(), "the key is still checked");
    }

    /// <summary>VIP: the bonuses which a player paid for run on to their end date while VIP is locked, and end then.</summary>
    [Test]
    public async Task PaidVipBonusesRunToTheirEndAsync()
    {
        foreach (var attribute in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
        {
            Assert.That(this.Configuration.Attributes.Any(a => a.Id == attribute.Id), Is.True, attribute.Designation);
        }

        var buyer = await this.LoadAsync("test1").ConfigureAwait(false);
        var (experience, zen) = (buyer.Attributes![Stats.BonusExperienceRate], buyer.Attributes[Stats.MoneyAmountRate]);
        buyer.Account!.WCoinC = 1000;
        var now = VipWallet.TruncateToMicrosecond(DateTime.UtcNow);
        var wallet = new VipWallet(new VipConfiguration { Enabled = true }, VipStateStore.CreateInMemory(), this.Configuration, NullLogger.Instance);
        var bought = await wallet.PurchaseAsync(buyer.PersistenceContext, buyer.Account, Guid.NewGuid(), 1, 7, now, () => buyer.SaveOwnContextAsync()).ConfigureAwait(false);
        Assert.That(bought.Status, Is.EqualTo("Applied"));

        Lock();
        Assert.That(HubFeatureGate.Default.IsPlugInAllowed(typeof(VipPlugIn).GUID), Is.False, "VIP itself is locked");
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.IsVip], Is.EqualTo(1));
        Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(experience + 0.05f).Within(0.0001f));
        Assert.That(player.Attributes[Stats.MoneyAmountRate], Is.EqualTo(zen + 0.05f).Within(0.0001f));

        Assert.That(BonusAfter(player.Account!, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(5)), Is.EqualTo((1f, 0.05f, 0.05f)), "just before the end");
        Assert.That(BonusAfter(player.Account!, TimeSpan.FromDays(7) + TimeSpan.FromMinutes(5)), Is.EqualTo((0f, 0f, 0f)), "after the end");

        static (float Vip, float Experience, float Zen) BonusAfter(Account account, TimeSpan time)
        {
            var attributes = new AttributeSystem([], [], []);
            using var bonuses = new AccountAttributeGrantPowerUps(new Later(time));
            bonuses.Apply(account, attributes);
            return (attributes[Stats.IsVip], attributes[Stats.BonusExperienceRate], attributes[Stats.MoneyAmountRate]);
        }
    }

    /// <summary>
    /// No way to new coins is left: an event reward of Season 9 and a leftovers exchange give their Zen without the coins, a
    /// gift code too, and a new account has no welcome coins. The coins of a code used before the lock are paid, once.
    /// </summary>
    [Test]
    public async Task NoNewCoinsAreWrittenAsync()
    {
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        var game = player.GameContext;
        game.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        var events = new SeasonNineEventsPlugIn { Configuration = new SeasonNineEventsConfiguration { Enabled = true, FileName = Path.Combine(this._folder, "s9.json") } };
        var jewel = this.Configuration.Items.First(i => i is { Group: 14, Number: 13 });
        var offer = new LeftoverExchangeOffer { Id = "x", NameEn = "x", NameVi = "x", InputGroup = 14, InputNumber = 13, InputCount = 1, RewardCoins = 40, RewardCoinType = CashShopCoinType.WCoinC, RewardZen = 30 };
        var leftovers = new CombiningLeftoversPlugIn { Configuration = new CombiningLeftoversConfiguration { FileName = Path.Combine(this._folder, "leftovers.json"), Recipes = [], ExchangeOffers = [offer] } };
        var codes = new GiftCodesPlugIn { Configuration = new GiftCodesConfiguration { FileName = Path.Combine(this._folder, "codes.json") } };
        codes.GetEngine().Store.Data.Codes.AddRange(
        [
            new GiftCodeDefinition { Id = "a", Code = "BEFORE", Reward = new GiftCodeReward { Coins = 7 } },
            new GiftCodeDefinition { Id = "b", Code = "DURING", Reward = new GiftCodeReward { Coins = 9, Zen = 500 } },
        ]);
        codes.GetEngine().Store.CodesChanged();
        var who = new GiftCodeRedeemer("test1", player.SelectedCharacter!.Id.ToString(), player.SelectedCharacter.Name, 1, 0, 0);

        // Without the lock each of them gives its coins, so the zeros below mean something.
        var start = await this.GrantedAsync("test1").ConfigureAwait(false);
        await RewardAsync("before").ConfigureAwait(false);
        Assert.That(await this.GrantedAsync("test1").ConfigureAwait(false) - start, Is.EqualTo(100 + 40));
        var waiting = codes.GetEngine().Redeem("before", who, DateTime.UtcNow, "game").Coins!;
        await player.SaveProgressAsync().ConfigureAwait(false);
        var (granted, money) = (await this.GrantedAsync("test1").ConfigureAwait(false), (await this.ReadAsync("test1").ConfigureAwait(false)).Money);

        Lock();
        await RewardAsync("during").ConfigureAwait(false);
        Assert.That(codes.GetEngine().Redeem("during", who, DateTime.UtcNow, "game").Coins, Is.Null);
        await codes.DeliverAsync(player).ConfigureAwait(false);
        await player.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await this.GrantedAsync("test1").ConfigureAwait(false), Is.EqualTo(granted), "no new coins");
        Assert.That((await this.ReadAsync("test1").ConfigureAwait(false)).Money, Is.EqualTo(money + 20 + 30 + 500), "the Zen is there");

        Assert.That(await codes.GiveCoinsAsync(game, waiting).ConfigureAwait(false), Is.EqualTo(GiftCodeCoinsResult.Given));
        Assert.That(await codes.GiveCoinsAsync(game, waiting).ConfigureAwait(false), Is.EqualTo(GiftCodeCoinsResult.AlreadyGiven));
        Assert.That(await this.GrantedAsync("test1").ConfigureAwait(false) - granted, Is.EqualTo(7), "owed from before the lock");

        Assert.That(await this.WelcomeAsync("closednew").ConfigureAwait(false), Is.Zero);
        HostFeatureSource.Use(null);
        Assert.That(await this.WelcomeAsync("opennew").ConfigureAwait(false), Is.EqualTo(1000));

        async Task RewardAsync(string name)
        {
            await events.DeliverRewardAsync(game, player, "test1", player.SelectedCharacter!.Name, 20, 100, CashShopCoinType.WCoinC, -1, 0, 0, 0, "test", "thử", events.Configuration!, $"s9-{name}-{Guid.NewGuid():N}").ConfigureAwait(false);
            var item = player.PersistenceContext.CreateNew<Item>();
            (item.Definition, item.Durability) = (jewel, 1);
            Assert.That(await player.Inventory!.AddItemAsync(Slot, item).ConfigureAwait(false), Is.True);
            await leftovers.ExchangeAsync(player, "x").ConfigureAwait(false);
        }
    }

    private static void Lock() => HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));

    private async Task AddItemAsync(Player player, byte slot)
    {
        var item = this.CreateItemWithOption(player);
        item.ItemSlot = slot;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>What a fresh context (a restart) reads of a character: the Zen and the number of items.</summary>
    private async Task<(int Money, int Items)> ReadAsync(string login)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var inventory = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First().Inventory!;
        return (inventory.Money, inventory.Items.Count);
    }

    private async Task<int> CoinsAsync(string login)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.WCoinC;
    }

    private async Task<int> GrantedAsync(string login)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var id = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).Where(g => g.AccountId == id).Sum(g => g.Amount);
    }

    /// <summary>Makes an account as the website does and reads its welcome coins back.</summary>
    private async Task<int> WelcomeAsync(string login)
    {
        var before = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var path = Path.Combine(this._folder, "hnmo-settings.json");
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, path);
        await File.WriteAllTextAsync(path, """{"WelcomeCoins":1000,"WelcomeCoinType":"WCoinC"}""").ConfigureAwait(false);
        try
        {
            using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.RegistrationDate) = (login, "x", DateTime.UtcNow);
            await WelcomeCoins.AddToNewAccountAsync(context, account).ConfigureAwait(false);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, before);
        }

        return await this.GrantedAsync(login).ConfigureAwait(false);
    }

    private sealed class Later(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + by;
    }
}
