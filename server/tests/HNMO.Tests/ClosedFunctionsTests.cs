// <copyright file="ClosedFunctionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Integrity;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// When a host's rules hold the shop, the market, escrow or the bank top-ups back, nothing new begins there, but what
/// players have in it can be reached, and only by them.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClosedFunctionsTests
{
    private static readonly string[] Closing = ["payments-vip:bank-topups", "payments-vip:cashshop", "payments-vip:market", "payments-vip:escrow"];
    private string _folder = null!;

    /// <summary>A folder of its own for the stores.</summary>
    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-closing-").FullName;

    /// <summary>Takes the rules away.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        Directory.Delete(this._folder, true);
    }

    /// <summary>The four functions are closing, not off: their plug-ins stay, except those which only give new coins.</summary>
    [Test]
    public void OnlyTheEndingStays()
    {
        var gate = HubFeatureGate.Default;
        var stays = new[] { typeof(CashShopFeaturePlugIn), typeof(MarketPlugIn), typeof(EscrowContractsPlugIn) };
        var stops = new[] { typeof(BankTopUpPlugIn), typeof(GoblinPointsForPlayTimePlugIn), typeof(PlayerShopCurrenciesFeaturePlugIn) };
        Assert.That(Closing.Any(gate.IsFeatureClosing), Is.False, "nothing is held back yet");
        Assert.That(stays.Concat(stops).All(t => gate.IsPlugInAllowed(t.GUID)), Is.True);

        Lock();
        Assert.Multiple(() =>
        {
            Assert.That(Closing.All(gate.IsFeatureClosing), Is.True);
            Assert.That(Closing.Any(gate.IsFeatureAllowed), Is.False, "the host's pages stay locked");
            Assert.That(stays.All(t => gate.IsPlugInAllowed(t.GUID)), Is.True, "the ways back stay");
            Assert.That(stops.Any(t => gate.IsPlugInAllowed(t.GUID)), Is.False, "new coins and new offers don't");
            Assert.That(gate.IsFeatureClosing("payments-vip:vip"), Is.False);
            Assert.That(gate.IsFeatureClosing("payments-vip:lucky-number"), Is.False);
        });
    }

    /// <summary>A player with nothing in a function doesn't see it; who still has something keeps the button.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OnlyWhoHasSomethingSeesItAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "owner" };
        var game = player.GameContext;
        game.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        game.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new MarketPlugIn { Configuration = new MarketConfiguration { FileName = Path.Combine(this._folder, "market.json") } });
        game.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new EscrowContractsPlugIn { Configuration = new EscrowConfiguration { Enabled = true, FileName = Path.Combine(this._folder, "escrow.json") } });
        Assert.That(await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false), Is.Empty, "nothing is hidden while nothing is locked");

        Lock();
        Assert.That(await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false), Is.EquivalentTo(new[] { "cashShop", "market", "escrow" }));
        using (var state = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(game, await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false))))
        {
            Assert.That(state.RootElement.GetProperty("cashShop").GetBoolean(), Is.False);
            Assert.That(state.RootElement.GetProperty("windowsOff").EnumerateArray().Select(n => n.GetString()), Is.SupersetOf(new[] { "market", "escrow" }).And.Not.Contain("cashShop"));
        }

        player.Account.WCoinP = 1;
        MarketPlugIn.Get(game)!.GetEngine().CreateListing("OWNER", "Seller", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Jewel of Bless" }, MarketCurrency.Zen, 500, DateTime.UtcNow, out _);
        EscrowContractsPlugIn.Get(game)!.GetEngine().Store.Mutate(d =>
        {
            d.OwedDeliveries.Add(new EscrowOwedDelivery { DeliveryId = "d1", RecipientLogin = "Owner", ContractId = "c1", Zen = 5 });
            return (true, true);
        });
        Assert.That(await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false), Is.Empty);
        using (var state = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(game, await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false))))
        {
            Assert.That(state.RootElement.GetProperty("cashShop").GetBoolean(), Is.True);
        }
    }

    /// <summary>Quests and play time give no coins while the shop is closing; the payout of a sale still does.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NoNewCoinsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, true);
        Assert.That(MissionCoinGranter.CoinRewardsAllowed(player.GameContext), Is.True);
        Lock();
        Assert.That(MissionCoinGranter.CoinRewardsAllowed(player.GameContext), Is.False);
        Assert.That(CashShopFeaturePlugIn.GetSettings(player.GameContext), Is.Not.Null, "coins which are there can be spent");
    }

    /// <summary>
    /// On the website exactly these actions go on: payment notices, the look at one's own things and taking them back. An
    /// action which is added later is closed, until somebody decides otherwise here.
    /// </summary>
    /// <param name="controller">The controller.</param>
    /// <param name="open">The names of its open actions.</param>
    /// <returns>A task.</returns>
    [TestCase(typeof(TopUpController), new[] { "StatusAsync", "CassoAsync", "SepayAsync" })]
    [TestCase(typeof(WebsiteMarketController), new[] { "AccountAsync", "CancelAsync" })]
    [TestCase(typeof(WebsiteEscrowController), new[] { "AccountAsync", "CancelAsync", "DirectWebhookAsync", "DirectReceiptAsync", "ExportTradeCreditCsvAsync" })]
    public async Task TheWebsiteTakesNothingNewAsync(Type controller, string[] open)
    {
        Lock();
        var filter = controller.GetCustomAttribute<RequiresHubFeatureAttribute>()!;
        var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any()).ToList();
        var passed = new List<string>();
        foreach (var action in actions)
        {
            var descriptor = new ActionDescriptor { EndpointMetadata = action.GetCustomAttributes().Cast<object>().ToList() };
            var context = new ActionExecutingContext(new ActionContext(new Microsoft.AspNetCore.Http.DefaultHttpContext(), new RouteData(), descriptor), [], new Dictionary<string, object?>(), new object());
            await filter.OnActionExecutionAsync(context, () =>
            {
                passed.Add(action.Name);
                return Task.FromResult(new ActionExecutedContext(context, [], context.Controller));
            }).ConfigureAwait(false);
        }

        Assert.That(passed, Is.EquivalentTo(open));
    }

    /// <summary>The auction follows its own rule, in every season.</summary>
    [Test]
    public void TheAuctionCloses()
    {
        Assert.That(ItemAuctionPlugIn.IsClosing, Is.False);
        Lock();
        Assert.That(ItemAuctionPlugIn.IsClosing, Is.True);
        Assert.That(HubFeatureGate.Default.IsPlugInAllowed(typeof(ItemAuctionPlugIn).GUID), Is.True, "running auctions end and are paid out");
    }

    private static void Lock() => HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
}
