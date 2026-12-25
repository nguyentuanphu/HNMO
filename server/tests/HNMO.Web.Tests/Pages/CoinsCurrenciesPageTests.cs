// <copyright file="CoinsCurrenciesPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The admin page <see cref="CoinsCurrencies"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CoinsCurrenciesPageTests
{
    private DirectoryInfo _folder = null!;
    private string? _previousPath;

    private string SettingsPath => Path.Combine(this._folder.FullName, "hnmo-settings.json");

    /// <summary>Gives the welcome coins their own settings file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-coins-page-");
        this._previousPath = AdminGiftAuthorityService.HostSettingsPathOverride;
        AdminGiftAuthorityService.HostSettingsPathOverride = this.SettingsPath;
        HostSettingsStore.Save(this.SettingsPath, new HostSettings { HostLoginName = "admin", GiftAutoUnbindDays = 12 });
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        AdminGiftAuthorityService.HostSettingsPathOverride = this._previousPath;
        this._folder.Delete(true);
    }

    /// <summary>Changing the points keeps the rest, also a time which is no full minute, and leaves the other card alone.</summary>
    [Test]
    public void SavingThePointsKeepsEverythingElse()
    {
        using var page = CreatePage("en", out var shop, out _);
        var shopBefore = shop.CustomConfiguration;
        var cut = page.Render<CoinsCurrencies>("#coins-goblin-points-amount");

        cut.Find("#coins-goblin-points-amount").Change("25");

        page.SaveAndCompare(cut, "#coins-save", c => c.Points = 25);
        Assert.That(page.PlugIn.IsActive, Is.True);
        Assert.That(shop.CustomConfiguration, Is.EqualTo(shopBefore));
        Assert.That(shop.IsActive, Is.False);
        Assert.That(HostSettingsStore.TryLoad(this.SettingsPath)!.WelcomeCoins, Is.EqualTo(new HostSettings().WelcomeCoins));
    }

    /// <summary>An item, a coin and the switch of the shop prices are saved; the limits and the other coins stay.</summary>
    [Test]
    public void SavingTheShopPricesKeepsEverythingElse()
    {
        using var page = CreatePage("en", out var shop, out var source);
        var pointsBefore = page.PlugIn.CustomConfiguration;
        var cut = page.Render<CoinsCurrencies>("#coins-player-shop-items");

        page.Choose(cut, "coins-player-shop-items-add", "Jewel of Soul");
        cut.Find("#coins-player-shop-goblin").Change(true);
        cut.Find("#coins-player-shop-on").Change(true);
        page.Save(cut, "#coins-save");

        var saved = shop.GetConfiguration<PlayerShopCurrenciesConfiguration>(new ByDataSourceReferenceHandler(source))!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.PriceItems.Select(item => (item.Group, item.Number)), Is.EqualTo(new[] { ((byte)14, (short)13), ((byte)14, (short)14) }));
            Assert.That((saved.IsWCoinCAllowed, saved.IsWCoinPAllowed, saved.IsGoblinPointsAllowed), Is.EqualTo((false, true, true)));
            Assert.That((saved.MaximumItemAmount, saved.MaximumCoinAmount), Is.EqualTo((500, 2_000_000)));
            Assert.That(shop.IsActive, Is.True);
            Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(pointsBefore));
        });
    }

    /// <summary>An item is added to the prices while the limit and the points are changed elsewhere: all of it is kept.</summary>
    [Test]
    public void WhatWasChangedElsewhereStays()
    {
        using var page = CreatePage("en", out var shop, out var source);
        var cut = page.Render<CoinsCurrencies>("#coins-player-shop-items");
        var elsewhere = shop.GetConfiguration<PlayerShopCurrenciesConfiguration>(new ByDataSourceReferenceHandler(source))!;
        elsewhere.MaximumItemAmount = 321;
        shop.SetConfiguration(elsewhere, new ByDataSourceReferenceHandler(source));
        page.ChangeElsewhere(c => c.Points = 77);

        page.Choose(cut, "coins-player-shop-items-add", "Jewel of Soul");
        page.Save(cut, "#coins-save");

        var saved = shop.GetConfiguration<PlayerShopCurrenciesConfiguration>(new ByDataSourceReferenceHandler(source))!;
        Assert.That(saved.PriceItems.Select(item => item.Number), Is.EqualTo(new[] { 13, 14 }));
        Assert.That((saved.MaximumItemAmount, page.Saved.Points), Is.EqualTo((321, 77)));

        page.ChangeElsewhere(c => c.Points = 78);
        cut.Find("#coins-goblin-points-amount").Change("25");
        page.SaveRefused(cut, "#coins-save", "Goblin Points for play time: Not saved.");
    }

    /// <summary>The save button of the page saves the welcome coins, too, and keeps the other settings of the host.</summary>
    [Test]
    public void ThePageSavesTheWelcomeCoins()
    {
        using var page = CreatePage("en", out _, out _);
        var cut = page.Render<CoinsCurrencies>("#welcome-coins-amount");
        cut.WaitForState(() => !cut.Find("#welcome-coins-amount").HasAttribute("disabled"), TimeSpan.FromSeconds(10));

        cut.Find("#welcome-coins-amount").Change("250");
        page.Save(cut, "#coins-save");

        var settings = HostSettingsStore.TryLoad(this.SettingsPath)!;
        Assert.That((settings.WelcomeCoins, settings.GiftAutoUnbindDays), Is.EqualTo((250, 12)));
    }

    /// <summary>The sentences say what players get, and change with the fields.</summary>
    /// <param name="language">The language.</param>
    /// <param name="points">The sentence about the points.</param>
    /// <param name="shop">The sentence about the shop prices.</param>
    /// <param name="welcome">The sentence about the welcome coins.</param>
    [TestCase(
        "en",
        "Each time a character of level 10 or higher has played for 2 hours without leaving the game, the account gets 50 Goblin Points. Characters which level while the player is offline get them too.",
        "In their own shops, players can ask for Zen, Jewel of Bless or WCoin (P). One price can be at most 500 pieces of an item or 2 million coins.",
        "Every account made from now on gets 250 WCoin (C) once.")]
    [TestCase(
        "vi",
        "Mỗi khi nhân vật từ cấp 10 trở lên chơi đủ 2 giờ mà không thoát game, tài khoản nhận 50 Điểm Goblin. Nhân vật treo máy khi người chơi offline cũng được nhận.",
        "Trong cửa hàng cá nhân, người chơi có thể bán lấy Zen, Jewel of Bless hoặc WCoin (P). Một giá tối đa là 500 vật phẩm hoặc 2 triệu coin.",
        "Mỗi tài khoản tạo từ bây giờ nhận 250 WCoin (C) một lần.")]
    public void TheSentencesExplainTheResult(string language, string points, string shop, string welcome)
    {
        using var page = CreatePage(language, out _, out _);
        var cut = page.Render<CoinsCurrencies>("#coins-goblin-points-interval");
        cut.WaitForState(() => !cut.Find("#welcome-coins-amount").HasAttribute("disabled"), TimeSpan.FromSeconds(10));

        cut.Find("#coins-goblin-points-interval").Change("120");
        cut.Find("#welcome-coins-amount").Change("250");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#coins-goblin-points .event-card__summary").TextContent.Trim(), Is.EqualTo(points));
            Assert.That(cut.Find("#coins-player-shop .event-card__summary").TextContent, Does.Contain(shop));
            Assert.That(cut.Find("#welcome-coins-card .event-card__summary").TextContent.Trim(), Is.EqualTo(welcome));
        });
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, GoblinPointsForPlayTimePlugIn, GoblinPointsForPlayTimeConfiguration> CreatePage(string language, out PlugInConfiguration shop, out IDataSource<GameConfiguration> source)
    {
        var page = new EasyPageHarness<IPeriodicTaskPlugIn, GoblinPointsForPlayTimePlugIn, GoblinPointsForPlayTimeConfiguration>(
            _ => new GoblinPointsForPlayTimeConfiguration { Interval = TimeSpan.FromSeconds(77), Points = 50, MinimumLevel = 10, IncludeOfflineLeveling = true },
            language);

        // The items of the prices are stored as references into the game data.
        var services = page.Context.Services;
        source = (IDataSource<GameConfiguration>)services.Last(service => service.ServiceType == typeof(IDataSource<GameConfiguration>)).ImplementationInstance!;
        Mock.Get(source).Setup(s => s.Get(It.IsAny<Guid>())).Returns((Guid id) => page.Game.Items.OfType<HNMO.Persistence.IIdentifiable>().FirstOrDefault(item => item.Id == id));

        using (var setup = page.Persistence.CreateNewContext(page.Game))
        {
            shop = setup.CreateNew<PlugInConfiguration>();
            shop.TypeId = typeof(PlayerShopCurrenciesFeaturePlugIn).GUID;
            shop.IsActive = false;
            shop.SetConfiguration(
                new PlayerShopCurrenciesConfiguration
                {
                    PriceItems = [page.Game.Items.Single(item => item.Group == 14 && item.Number == 13)],
                    IsWCoinPAllowed = true,
                    MaximumItemAmount = 500,
                    MaximumCoinAmount = 2_000_000,
                },
                new ByDataSourceReferenceHandler(source));
            page.Game.PlugInConfigurations.Add(shop);
            _ = setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        }

        // The page has two plug-ins; the last registration counts.
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, GoblinPointsForPlayTimePlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, PlayerShopCurrenciesFeaturePlugIn>();
        services.AddSingleton(new PluginWriteOperations(page.Persistence, source, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
        return page;
    }
}
