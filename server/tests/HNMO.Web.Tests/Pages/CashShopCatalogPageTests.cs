// <copyright file="CashShopCatalogPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.ItemPicker;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="CashShopCatalog"/> page and the <see cref="CashShopCatalogCheck"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CashShopCatalogPageTests
{
    private BunitContext _context = null!;

    private Mock<IContext> _persistenceContext = null!;

    private Mock<IToastService> _toastService = null!;

    private BasicModel.GameConfiguration _gameConfiguration = null!;

    private CultureInfo _previousUiCulture = null!;

    /// <summary>
    /// Sets up the test context with a catalog of two packages.
    /// </summary>
    [SetUp]
    public void Setup()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var configuration = new BasicModel.CashShopConfiguration { ScriptSaleZone = 512, ScriptYear = 2012, ScriptYearId = 84 };
        configuration.Packages.Add(CreatePackage(10, "Jewel bundle", isForSale: true, new ItemDefinition(), TimeSpan.Zero));
        configuration.Packages.Add(CreatePackage(20, "Pet for a day", isForSale: false, new ItemDefinition { Durability = 5 }, TimeSpan.FromDays(1)));
        this._gameConfiguration = new BasicModel.GameConfiguration { CashShopConfiguration = configuration };
        this._gameConfiguration.PlugInConfigurations.Add(new BasicModel.PlugInConfiguration
        {
            Id = Guid.NewGuid(),
            TypeId = typeof(CashShopFeaturePlugIn).GUID,
            IsActive = true,
        });

        this._persistenceContext = new Mock<IContext>();
        this._persistenceContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        this._persistenceContext.Setup(c => c.CreateNew<CashShopPackage>()).Returns(() => new BasicModel.CashShopPackage { Id = Guid.NewGuid() });
        this._persistenceContext.Setup(c => c.CreateNew<CashShopProduct>()).Returns(() => new BasicModel.CashShopProduct { Id = Guid.NewGuid(), Quantity = 1 });
        this._persistenceContext.Setup(c => c.DeleteAsync(It.IsAny<object>())).ReturnsAsync(true);
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(this._persistenceContext.Object);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._gameConfiguration);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.Configure<RequestLocalizationOptions>(options => options.AddSupportedUICultures("en", "zh-CN"));
        this._context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        this._context.Services.AddSingleton(dataSource.Object);
        this._toastService = new Mock<IToastService>();
        this._context.Services.AddSingleton(Mock.Of<ILookupController>());
        this._context.Services.AddSingleton(this._toastService.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<CashShopCatalog>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        // The season's switch has its own tests (EveryAdminPageHelpTests, e2e cash-shop-switch.spec.ts).
        this._context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.CashShopSwitch>();
    }

    /// <summary>
    /// Restores the culture and disposes the test context.
    /// </summary>
    [TearDown]
    public void Teardown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>
    /// The list shows the packages, and why a package can't be sold.
    /// </summary>
    [Test]
    public void ListShowsPackagesAndIssues()
    {
        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));
        Assert.That(cut.Markup, Does.Contain("Pet for a day"));
        Assert.That(cut.Markup, Does.Contain(string.Format(Resources.CashShopIssueTimeLimited, 21)));
    }

    /// <summary>
    /// Every package card renders visibly inside the card grid without empty hidden elements, including packages
    /// with unset flags, no name, or no products.
    /// </summary>
    [Test]
    public void CardGridRendersIncompletePackagesClearly()
    {
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 30 });

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));

        var cards = cut.FindAll("#cashshop-card-grid .cashshop-card");
        Assert.That(cards, Has.Count.EqualTo(3));
        Assert.That(cards.All(card => !string.IsNullOrWhiteSpace(card.TextContent)), Is.True);
    }

    /// <summary>
    /// A package is edited and saved.
    /// </summary>
    [Test]
    public void EditAndSavePackage()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit)).Click();
        cut.Find("#isForSale").Change(false);
        cut.Find("form").Submit();

        var package = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
        Assert.That(package.IsForSale, Is.False);
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// All filtered packages go on sale after one question. A package outside the filter and one which couldn't be delivered stay off.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PutsAllFilteredPackagesOnSaleAsync()
    {
        var packages = this._gameConfiguration.CashShopConfiguration!.Packages;
        packages.Add(CreatePackage(30, "Pet food", isForSale: false, new ItemDefinition(), TimeSpan.Zero));
        packages.Add(CreatePackage(40, "Pet house", isForSale: false, new ItemDefinition(), TimeSpan.Zero));
        packages.Add(CreatePackage(50, "Horn", isForSale: false, new ItemDefinition(), TimeSpan.Zero));
        packages.Add(CreatePackage(60, "Pet without item", isForSale: false, null, TimeSpan.Zero));
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#packageSearch").Count == 1);
        await cut.Find("#packageSearch").InputAsync("pet").ConfigureAwait(true);

        Assert.That(cut.Find("#cashshop-put-on-sale").TextContent, Does.Contain("(2)"));
        await cut.Find("#cashshop-put-on-sale").ClickAsync().ConfigureAwait(true);
        Assert.That(cut.Find("#cashshop-sale-question").TextContent, Does.Contain("Put 2 packages on sale and save?").And.Contain("2 more stay off"));
        Assert.That(packages.Count(p => p.IsForSale), Is.EqualTo(1), "nothing changes before the answer");

        await cut.Find("#cashshop-sale-confirm").ClickAsync().ConfigureAwait(true);

        Assert.That(packages.Where(p => p.IsForSale).Select(p => p.PackageSequence), Is.EquivalentTo(new[] { 10, 30, 40 }));
        Assert.That(cut.FindAll("#cashshop-sale-question"), Is.Empty);
        Assert.That(cut.Find("#cashshop-put-on-sale").HasAttribute("disabled"), Is.True);
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// "Cancel" and another filter close the question without a change; "yes" takes the filtered packages off sale.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TakesAllFilteredPackagesOffSaleAsync()
    {
        var packages = this._gameConfiguration.CashShopConfiguration!.Packages;
        packages.Add(CreatePackage(30, "Pet food", isForSale: true, new ItemDefinition(), TimeSpan.Zero));
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#cashshop-take-off-sale").Count == 1);

        await cut.Find("#cashshop-take-off-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-sale-cancel").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-take-off-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#packageSearch").InputAsync("food").ConfigureAwait(true);
        Assert.That(cut.FindAll("#cashshop-sale-question"), Is.Empty, "the question was about other packages");
        Assert.That(packages.Count(p => p.IsForSale), Is.EqualTo(2));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        await cut.Find("#cashshop-take-off-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-sale-confirm").ClickAsync().ConfigureAwait(true);

        Assert.That(packages.Where(p => p.IsForSale).Select(p => p.PackageSequence), Is.EqualTo(new[] { 10 }));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// When the save fails, the packages are as before, so that the next save doesn't bring the change after all.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AFailedSaveKeepsTheSaleOfAllPackagesAsync()
    {
        this._persistenceContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("no database"));
        var packages = this._gameConfiguration.CashShopConfiguration!.Packages;
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#cashshop-take-off-sale").Count == 1);

        await cut.Find("#cashshop-take-off-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-sale-confirm").ClickAsync().ConfigureAwait(true);

        Assert.That(packages.Where(p => p.IsForSale).Select(p => p.PackageSequence), Is.EqualTo(new[] { 10 }));
        this._toastService.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once);
        this._toastService.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Never);
    }

    /// <summary>
    /// The check finds the problems of a package, and decides whether it can be sold.
    /// </summary>
    [Test]
    public void CheckFindsIssues()
    {
        var configuration = new BasicModel.CashShopConfiguration();
        var options = CreatePackage(1, "Options", isForSale: true, new ItemDefinition(), TimeSpan.Zero);
        var missingItem = new BasicModel.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 12 };
        options.Products.Add(missingItem);
        var duplicate = CreatePackage(1, "Duplicate", isForSale: true, null, TimeSpan.Zero);
        var empty = new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 2, IsForSale = true };
        configuration.Packages.Add(options);
        configuration.Packages.Add(duplicate);
        configuration.Packages.Add(empty);

        Assert.That(CashShopCatalogCheck.IsSellable(options), Is.True, "one deliverable price option is enough");
        Assert.That(CashShopCatalogCheck.GetIssues(configuration, options), Is.EquivalentTo(new[]
        {
            string.Format(Resources.CashShopIssueDuplicatePackageSequence, 1),
            string.Format(Resources.CashShopIssueMissingItem, 12),
        }));

        options.IsBundle = true;
        Assert.That(CashShopCatalogCheck.IsSellable(options), Is.False, "a bundle needs all products");
        Assert.That(CashShopCatalogCheck.IsSellable(empty), Is.False);
        Assert.That(CashShopCatalogCheck.GetIssues(configuration, empty), Is.EqualTo(new[] { Resources.CashShopIssueNoProducts }));
    }

    /// <summary>
    /// A negative price makes a package or price option unsellable, because it would add coins to the buyer,
    /// and it's reported like a quantity below 1.
    /// </summary>
    [Test]
    public void CheckFindsNegativePricesAndInvalidQuantities()
    {
        var configuration = new BasicModel.CashShopConfiguration();
        var options = CreatePackage(1, "Options", isForSale: true, new ItemDefinition(), TimeSpan.Zero);
        var option = options.Products.Single();
        option.Price = -1;
        option.Quantity = 0;
        var bundle = CreatePackage(2, "Bundle", isForSale: true, new ItemDefinition(), TimeSpan.Zero);
        bundle.IsBundle = true;
        bundle.Price = -1;
        configuration.Packages.Add(options);
        configuration.Packages.Add(bundle);

        Assert.That(CashShopCatalogCheck.IsSellable(options), Is.False);
        Assert.That(CashShopCatalogCheck.IsSellable(bundle), Is.False);
        Assert.That(CashShopCatalogCheck.GetIssues(configuration, options), Is.EquivalentTo(new[]
        {
            string.Format(Resources.CashShopIssueNegativePrice, option.PriceSequence),
            string.Format(Resources.CashShopIssueInvalidQuantity, option.PriceSequence),
        }));
        Assert.That(CashShopCatalogCheck.GetIssues(configuration, bundle), Is.EqualTo(new[] { Resources.CashShopIssueNegativeBundlePrice }));
    }

    /// <summary>
    /// The list and search use the UI language, and editing a translation preserves the source and neutral name.
    /// </summary>
    [Test]
    public void LocalizedNamesAreDisplayedSearchedAndEdited()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            var vietnamese = CultureInfo.GetCultureInfo("vi");
            var chinese = CultureInfo.GetCultureInfo("zh-CN");
            CultureInfo.CurrentUICulture = vietnamese;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
            var package = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
            package.Name = new LocalizedString("Jewel bundle").WithTranslation(vietnamese, "Gói Ngọc").WithTranslation(chinese, "宝石礼包").WithSourceKey("Test/JewelBundle");
            package.Products.First().ItemDefinition!.Name = new LocalizedString("Jewel").WithTranslation(vietnamese, "Ngọc").WithTranslation(chinese, "宝石").WithSourceKey("Test/Jewel");
            var cut = this._context.Render<CashShopCatalog>();
            cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Contain("Gói Ngọc")));
            Assert.That(cut.Markup, Does.Not.Contain("@src="));
            cut.Find("#packageSearch").Input("Gói Ngọc");
            cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Not.Contain("Pet for a day")));
            cut.Find("#packageSearch").Input("Jewel bundle");
            cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Contain("Gói Ngọc")));
            cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit)).Click();
            Assert.That(cut.Find("#Name").GetAttribute("value"), Is.EqualTo("Jewel bundle"));
            Assert.That(cut.Find("#Name_vi").GetAttribute("value"), Is.EqualTo("Gói Ngọc"));
            Assert.That(cut.FindAll("#Name_zh-CN"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("@src="));
            cut.Find("#Name_vi").Change("Gói Ngọc Tùy Chỉnh");
            cut.Find("form").Submit();
            Assert.That(package.Name.ValueInNeutralLanguage, Is.EqualTo("Jewel bundle"));
            Assert.That(package.Name.GetOwnTranslation(vietnamese), Is.EqualTo("Gói Ngọc Tùy Chỉnh"));
            Assert.That(package.Name.GetOwnTranslation(chinese), Is.EqualTo("宝石礼包"));
            Assert.That(package.Name.SourceKey, Is.EqualTo("Test/JewelBundle"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>
    /// When the cash shop switch is off, an EN/VI locked notice is rendered instead of an editable shop grid.
    /// </summary>
    /// <param name="cultureName">The UI culture.</param>
    /// <param name="expectedText">The expected locked message.</param>
    /// <returns>The test task.</returns>
    [TestCase("en", "Cash shop is off — W Coin only buys VIP; editable shop grid is locked")]
    [TestCase("vi", "Cash shop đang tắt — W Coin chỉ dùng mua VIP; lưới chỉnh sửa cửa hàng đã khóa")]
    public async Task ShopOffRendersLockedCardInEnglishAndVietnameseAsync(string cultureName, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        await this.RegisterCashShopPlugInAsync(active: false).ConfigureAwait(true);

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-locked-card").TextContent, Does.Contain(expectedText)));
        Assert.That(cut.FindAll("#cashshop-card-grid"), Is.Empty);
        Assert.That(cut.FindAll("#cashshop-add-package"), Is.Empty);
        Assert.That(cut.FindComponents<ItemPicker>(), Is.Empty);
    }

    /// <summary>
    /// When Season 6.3 is active, the full item catalog is shown, S6 items are valid, and no Classic 0.97d filter notice appears.
    /// </summary>
    [Test]
    public void SeasonSixShowsFullCatalogAndNoClassicFilter()
    {
        this._context.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        var panda = CreateItem(13, 80, "Pet Panda", "Thú Nuôi Gấu Trúc", GameVersion.Season6Episode3);
        this._gameConfiguration.Items.Add(bless);
        this._gameConfiguration.Items.Add(panda);
        var pandaPackage = CreatePackage(50, "Panda Pack", isForSale: true, panda, TimeSpan.Zero);
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(pandaPackage);

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Contain("Panda Pack")));
        Assert.That(cut.FindAll("#cashshop-classic-filter-notice"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Bộ lọc Classic 0.97d"));
        Assert.That(CashShopCatalogCheck.GetIssues(this._gameConfiguration.CashShopConfiguration!, pandaPackage), Is.Empty);

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit) && b.GetAttribute("data-package-seq") == "50").Click();
        var picker = cut.FindComponent<ItemPicker>();
        Assert.That(picker.Markup, Does.Contain("Jewel of Bless"));
        Assert.That(picker.Markup, Does.Contain("Pet Panda"));
    }

    /// <summary>
    /// When Classic 0.97d is selected and active, 0.97d-or-earlier and custom Unknown-version items stay allowed
    /// in ItemPicker while S6/S9 items remain excluded and flagged by validation.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Classic097dEnablesFilterAndRestrictsItemPickerAndValidationAsync()
    {
        this._context.Services.AddSingleton(new AdminPanelSeason("classic"));
        await this.RegisterCashShopPlugInAsync(active: true).ConfigureAwait(true);

        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        var kriss = CreateItem(0, 0, "Kris", "Kiếm Kris", GameVersion.Version095d);
        var unknown = CreateItem(14, 99, "Mystery Coin", "Đồng Xu Bí Ẩn", GameVersion.Unknown);
        var panda = CreateItem(13, 80, "Pet Panda", "Thú Nuôi Gấu Trúc", GameVersion.Season6Episode3);
        var s4Item = CreateItem(12, 60, "Seed Sphere", "Ngọc Nguyên Tố", GameVersion.Season4Episode1);
        this._gameConfiguration.Items.Add(bless);
        this._gameConfiguration.Items.Add(kriss);
        this._gameConfiguration.Items.Add(unknown);
        this._gameConfiguration.Items.Add(panda);
        this._gameConfiguration.Items.Add(s4Item);

        var pandaPackage = CreatePackage(50, "Panda Pack", isForSale: true, panda, TimeSpan.Zero);
        var customPackage = CreatePackage(60, "Mystery Pack", isForSale: true, unknown, TimeSpan.Zero);
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(pandaPackage);
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(customPackage);

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-classic-filter-notice"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("[data-package-seq='50'] .cashshop-issues").TextContent, Does.Contain("0.97d"));
        Assert.That(cut.FindAll("[data-package-seq='60'] .cashshop-issues"), Is.Empty);

        cut.Find("button[data-package-seq='50'].cashshop-edit-btn").Click();
        var picker = cut.FindComponent<ItemPicker>();
        Assert.That(picker.Markup, Does.Contain("Jewel of Bless"));
        Assert.That(picker.Markup, Does.Contain("Kris"));
        Assert.That(picker.Markup, Does.Contain("Mystery Coin"));
        Assert.That(picker.Markup, Does.Not.Contain("Pet Panda"));
        Assert.That(picker.Markup, Does.Not.Contain("Seed Sphere"));
    }

    /// <summary>
    /// Card grid shows category tabs, item icons, coin types, and collapses protocol numbers under an Advanced details section.
    /// </summary>
    [Test]
    public void CardGridShowsCategoryTabsIconsCoinTypesAndCollapsedAdvancedDetails()
    {
        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        var bundle = CreatePackage(30, new LocalizedString("Starter Bundle").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Gói Tân Thủ"), true, bless, TimeSpan.Zero);
        bundle.IsBundle = true;
        bundle.Price = 250;
        bundle.CoinType = CashShopCoinType.GoblinPoints;
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(bundle);

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-category-tabs [role='tab']"), Has.Count.GreaterThanOrEqualTo(4)));
        var card = cut.Find("[data-package-seq='30']");
        var picture = card.QuerySelector(".game-picture");
        Assert.That(picture?.GetAttribute("style"), Does.Contain("width:84px"));
        Assert.That(picture?.QuerySelector(".game-picture__cell")?.GetAttribute("style"), Does.Contain("img/items/item_14_13_0.png"), "the drawing without its empty edges");
        Assert.That(card.TextContent, Does.Contain("Goblin"));
        Assert.That(card.TextContent, Does.Contain("Starter Bundle"));

        var details = cut.Find("details#cashshop-advanced-protocol");
        Assert.That(details.HasAttribute("open"), Is.False);
        Assert.That(details.QuerySelector("#scriptSaleZone"), Is.Not.Null);
        Assert.That(details.QuerySelector("#bannerYearId"), Is.Not.Null);

        cut.Find("#cashshop-tab-bundles").Click();
        Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Contain("Starter Bundle"));
    }

    /// <summary>
    /// Deleting a package or product requires clicking an inline confirmation prompt before removal.
    /// </summary>
    [Test]
    public void DeleteRequiresInlineConfirmationPrompt()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        cut.Find("[data-package-seq='10'] .cashshop-delete-btn").Click();
        Assert.That(this._gameConfiguration.CashShopConfiguration!.Packages, Has.Count.EqualTo(2));
        cut.Find("[data-package-seq='10'] .cashshop-delete-cancel").Click();
        Assert.That(cut.FindAll("[data-package-seq='10'] .cashshop-delete-confirm"), Is.Empty);
        Assert.That(this._gameConfiguration.CashShopConfiguration!.Packages, Has.Count.EqualTo(2));

        cut.Find("[data-package-seq='10'] .cashshop-delete-btn").Click();
        cut.Find("[data-package-seq='10'] .cashshop-delete-confirm").Click();
        Assert.That(this._gameConfiguration.CashShopConfiguration!.Packages, Has.Count.EqualTo(1));
        this._persistenceContext.Verify(c => c.DeleteAsync(It.IsAny<object>()), Times.AtLeastOnce);
    }

    /// <summary>
    /// Adding an item via the shared ItemPicker inside a package appends a product with the chosen item definition,
    /// and the page offers nothing which changes the number of a saved package.
    /// </summary>
    [Test]
    public void ItemPickerAddsProductToPackageAndNumbersStay()
    {
        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        this._gameConfiguration.Items.Add(bless);

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        Assert.That(cut.FindAll(".cashshop-move-earlier, .cashshop-move-later, [data-drag-kind]"), Is.Empty);
        cut.Find("[data-package-seq='20'] .cashshop-edit-btn").Click();
        Assert.That(cut.Find("#packageSequence").HasAttribute("disabled"), Is.True);
        var picker = cut.FindComponent<ItemPicker>();
        picker.Find(".picker-add").Click();
        var pkg = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.Name.ValueInNeutralLanguage == "Pet for a day");
        Assert.That(pkg.Products.Any(p => p.ItemDefinition == bless), Is.True);
        Assert.That(pkg.PackageSequence, Is.EqualTo(20));
        Assert.That(cut.Markup, Does.Not.Contain("save/"));
    }

    /// <summary>
    /// Product delete inline confirmation, Classic item filtering checks,
    /// and persisted CashShop schema serialization work cleanly without data migration changes.
    /// </summary>
    [Test]
    public void DeleteConfirmationClassicCheckAndSchemaRoundTripWork()
    {
        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        var panda = CreateItem(13, 80, "Pet Panda", "Thú Nuôi Gấu Trúc", GameVersion.Season6Episode3);
        this._gameConfiguration.Items.Add(bless);
        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(HnmoSeasonInstance.Classic), Is.True);
        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(HnmoSeasonInstance.SeasonSix), Is.False);
        Assert.That(CashShopCatalogCheck.IsAllowedInClassic097d(bless), Is.True);
        Assert.That(CashShopCatalogCheck.IsAllowedInClassic097d(panda), Is.False);

        var config = this._gameConfiguration.CashShopConfiguration!;
        var pandaPkg = CreatePackage(30, "Panda Pack", isForSale: true, panda, TimeSpan.Zero);
        config.Packages.Add(pandaPkg);

        Assert.That(CashShopCatalogCheck.IsSellable(pandaPkg, classicOnly: false), Is.True);
        Assert.That(CashShopCatalogCheck.IsSellable(pandaPkg, classicOnly: true), Is.False);
        Assert.That(CashShopCatalogCheck.GetIssues(config, pandaPkg, classicOnly: true), Has.Some.Contains("0.97d"));

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(3)));
        Assert.That(cut.Markup, Does.Not.Contain("||"));
        Assert.That(cut.Markup, Does.Not.Contain("@src="));

        var thirdPkg = config.Packages.First(p => p.PackageSequence == 30);

        // Add a second product inside a package, test product inline delete confirm, and verify schema fields serialize cleanly.
        cut.Find("[data-package-seq='30'] .cashshop-edit-btn").Click();
        cut.FindComponent<ItemPicker>().Find(".picker-add").Click();
        Assert.That(thirdPkg.Products, Has.Count.EqualTo(2));

        cut.Find(".cashshop-product-delete-btn").Click();
        Assert.That(thirdPkg.Products, Has.Count.EqualTo(2));
        cut.Find(".cashshop-product-delete-confirm").Click();
        Assert.That(thirdPkg.Products, Has.Count.EqualTo(1));

        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            config.ScriptSaleZone,
            config.ScriptYear,
            config.ScriptYearId,
            config.BannerSaleZone,
            config.BannerYear,
            config.BannerYearId,
            Packages = config.Packages.Select(p => new { p.PackageSequence, p.Price, p.CoinType, p.IsForSale, p.IsGiftable, p.IsBundle, Count = p.Products.Count }),
        });
        Assert.That(json, Does.Contain("\"ScriptSaleZone\":512"));
        Assert.That(json, Does.Contain("\"PackageSequence\":10"));
    }

    /// <summary>
    /// A new package doesn't get the number of a deleted one. A number which is typed twice blocks the save, with
    /// a text in the language of the page.
    /// </summary>
    /// <param name="language">The language of the page.</param>
    /// <param name="expectedText">A part of the expected message.</param>
    [TestCase("en", "Package number 10 is used twice")]
    [TestCase("vi", "Số gói 10 bị dùng hai lần")]
    public void NumbersAreNeitherReusedNorSavedTwice(string language, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var packages = this._gameConfiguration.CashShopConfiguration!.Packages;
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        cut.Find("[data-package-seq='20'] .cashshop-delete-btn").Click();
        cut.Find("[data-package-seq='20'] .cashshop-delete-confirm").Click();
        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.CashShopAddPackage)).Click();

        var added = packages.Single(p => p.PackageSequence != 10);
        Assert.That(added.PackageSequence, Is.GreaterThan(21));

        cut.Find("#packageSequence").Change("10");
        cut.Find("form").Submit();
        Assert.That(cut.Find("#cashshop-save-error").TextContent, Does.Contain(expectedText));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("#packageSequence").Change("30");
        cut.Find("form").Submit();
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(cut.Find("#packageSequence").HasAttribute("disabled"), Is.True, "a saved number is fixed");
    }

    /// <summary>
    /// Saving a package or catalog with any negative bundle or product price is blocked with an explicit error.
    /// </summary>
    [Test]
    public void NegativePriceBlocksSaveWithValidationError()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        cut.Find("#isBundle").Change(true);
        cut.Find("#packagePrice").Change("-5");
        cut.Find("form").Submit();

        Assert.That(cut.Find("#cashshop-save-error").TextContent, Is.Not.Empty);
        this._toastService.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once);
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("#packagePrice").Change("0");
        cut.Find("#isBundle").Change(false);
        cut.Find("#cashshop-products-list .cashshop-product-price").Change("-10");
        cut.Find("form").Submit();

        Assert.That(cut.Find("#cashshop-save-error").TextContent, Is.Not.Empty);
        this._toastService.Verify(t => t.ShowError(It.IsAny<string>()), Times.Exactly(2));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("#cashshop-products-list .cashshop-product-price").Change("250");
        cut.Find("form").Submit();

        Assert.That(cut.FindAll("#cashshop-save-error"), Is.Empty);
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Saving from one selected package still blocks persisting a negative price entered on another package in the same catalog.
    /// </summary>
    [Test]
    public void NegativePriceOnAnotherPackageBlocksSaveFromSelectedPackage()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        cut.Find("#isBundle").Change(true);
        cut.Find("#packagePrice").Change("-5");

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Back)).Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-package-seq='20'] .cashshop-edit-btn"), Has.Count.EqualTo(1)));

        cut.Find("[data-package-seq='20'] .cashshop-edit-btn").Click();
        cut.Find("form").Submit();

        Assert.That(cut.Find("#cashshop-save-error").TextContent, Does.Contain("Package 10"));
        this._toastService.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("Package 10", StringComparison.Ordinal))), Times.Once);
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Back)).Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-package-seq='10'] .cashshop-edit-btn"), Has.Count.EqualTo(1)));

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        cut.Find("#packagePrice").Change("0");
        cut.Find("#isBundle").Change(false);
        cut.Find("#cashshop-products-list .cashshop-product-price").Change("-10");

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Back)).Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-package-seq='20'] .cashshop-edit-btn"), Has.Count.EqualTo(1)));

        cut.Find("[data-package-seq='20'] .cashshop-edit-btn").Click();
        cut.Find("form").Submit();

        Assert.That(cut.Find("#cashshop-save-error").TextContent, Does.Contain("Package 10").IgnoreCase);
        this._toastService.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("Package 10", StringComparison.OrdinalIgnoreCase))), Times.Exactly(2));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Product duration hours clamp negative, extreme, and overflowing inputs safely without throwing.
    /// </summary>
    [Test]
    public void SetDurationHoursClampsNegativeExtremeAndOverflowInputs()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-card-grid .cashshop-card"), Has.Count.EqualTo(2)));

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        var product = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10).Products.Single();

        void ChangeDuration(string raw)
        {
            cut.Find("#cashshop-products-list .cashshop-product-duration").Change(raw);
        }

        ChangeDuration("-25");
        Assert.That(product.Duration, Is.EqualTo(TimeSpan.Zero));

        ChangeDuration("48");
        Assert.That(product.Duration, Is.EqualTo(TimeSpan.FromHours(48)));

        Assert.DoesNotThrow(() => ChangeDuration(int.MaxValue.ToString(CultureInfo.InvariantCulture)));
        Assert.That(product.Duration, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromHours(876_000)));

        Assert.DoesNotThrow(() => ChangeDuration("99999999999999999999999999"));
        Assert.That(product.Duration, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromHours(876_000)));

        Assert.DoesNotThrow(() => ChangeDuration("-99999999999999999999999999"));
        Assert.That(product.Duration, Is.EqualTo(TimeSpan.Zero));
    }

    /// <summary>
    /// Every button rendered in both card-grid overview (including pagination and inline delete prompts) and
    /// package editor views exposes a non-empty title attribute for EveryAdminPageHelpTests.
    /// </summary>
    [Test]
    public void AllEditorButtonsHaveTitleHints()
    {
        for (var seq = 30; seq <= 210; seq += 10)
        {
            this._gameConfiguration.CashShopConfiguration!.Packages.Add(
                CreatePackage(seq, $"Pack {seq}", isForSale: true, new ItemDefinition(), TimeSpan.Zero));
        }

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#cashshop-pagination"), Has.Count.EqualTo(1)));

        static void AssertAllButtonsHaveTitle(IRenderedComponent<CashShopCatalog> rendered, string phase)
        {
            var untitled = rendered.FindAll("button")
                .Where(b => string.IsNullOrWhiteSpace(b.GetAttribute("title")))
                .Select(b => b.OuterHtml)
                .ToList();
            Assert.That(untitled, Is.Empty, $"{phase} button(s) missing title: {string.Join(" | ", untitled)}");
        }

        AssertAllButtonsHaveTitle(cut, "card-grid");

        cut.Find("[data-package-seq='10'] .cashshop-delete-btn").Click();
        AssertAllButtonsHaveTitle(cut, "card-grid-delete-confirm");
        cut.Find("[data-package-seq='10'] .cashshop-delete-cancel").Click();

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        AssertAllButtonsHaveTitle(cut, "package-editor");

        cut.Find(".cashshop-product-delete-btn").Click();
        cut.Find(".cashshop-delete-btn").Click();
        AssertAllButtonsHaveTitle(cut, "package-editor-delete-confirm");
    }

    /// <summary>
    /// Unsupported UI cultures (such as de or zh-CN) fall back strictly to English rather than rendering hidden translations.
    /// </summary>
    /// <param name="cultureName">An unsupported UI culture name.</param>
    [TestCase("de")]
    [TestCase("zh-CN")]
    public void UnsupportedUiCulturesFallbackToEnglishWithoutLeakingHiddenTranslations(string cultureName)
    {
        var sword = CreateItem(0, 4, "Sword of Assassin", "Kiếm Sát Thủ", GameVersion.Version097d);
        sword.Name = sword.Name
            .WithTranslation(CultureInfo.GetCultureInfo("de"), "Schwert des Assassinen")
            .WithTranslation(CultureInfo.GetCultureInfo("zh-CN"), "刺客之剑");
        this._gameConfiguration.Items.Add(sword);

        var package = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
        package.Name = new LocalizedString("Jewel bundle")
            .WithTranslation(CultureInfo.GetCultureInfo("vi"), "Gói Ngọc")
            .WithTranslation(CultureInfo.GetCultureInfo("de"), "Juwelenpaket")
            .WithTranslation(CultureInfo.GetCultureInfo("zh-CN"), "宝石礼包");
        package.Products.Single().ItemDefinition = sword;

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#cashshop-card-grid").TextContent, Does.Contain("Jewel bundle")));

        Assert.That(cut.Markup, Does.Not.Contain("Juwelenpaket").And.Not.Contain("宝石礼包"));

        cut.Find("[data-package-seq='10'] .cashshop-edit-btn").Click();
        Assert.That(cut.Markup, Does.Contain("Sword of Assassin"));
        Assert.That(cut.Markup, Does.Not.Contain("Schwert des Assassinen").And.Not.Contain("刺客之剑"));
    }

    /// <summary>
    /// Every package says in one sentence what a player pays, gets and for how long; for a single price, several price
    /// options and a bundle, and the sentence of the opened package follows the edited values.
    /// </summary>
    /// <param name="cultureName">The UI culture.</param>
    /// <param name="single">The sentence of a package with one price.</param>
    /// <param name="options">The sentence of a package with two price options.</param>
    /// <param name="bundle">The sentence of a bundle.</param>
    /// <param name="edited">The sentence of the first package after its price is changed.</param>
    /// <returns>The test task.</returns>
    [TestCase(
        "en",
        "The player pays 100 {0} and gets 1 × Jewel of Bless, with no time limit.",
        "The player chooses one of 2: 1 × Jewel of Bless for 100 {0}, with no time limit; 10 × Jewel of Bless +2 for 900 {0}, usable for 3 days.",
        "The player pays 250 {0} and gets 1 × Jewel of Bless and 1 × Kris, with no time limit.",
        "The player pays 777 {0} and gets 1 × Jewel of Bless, with no time limit.")]
    [TestCase(
        "vi",
        "Người chơi trả 100 {0} và nhận 1 × Ngọc Ước Nguyện, không giới hạn thời gian.",
        "Người chơi chọn 1 trong 2: 1 × Ngọc Ước Nguyện giá 100 {0}, không giới hạn thời gian; 10 × Ngọc Ước Nguyện +2 giá 900 {0}, dùng trong 3 ngày.",
        "Người chơi trả 250 {0} và nhận 1 × Ngọc Ước Nguyện và 1 × Kiếm Kris, không giới hạn thời gian.",
        "Người chơi trả 777 {0} và nhận 1 × Ngọc Ước Nguyện, không giới hạn thời gian.")]
    public async Task SentenceTellsPriceContentAndTimeAsync(string cultureName, string single, string options, string bundle, string edited)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        var bless = CreateItem(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện", GameVersion.Version097d);
        var kris = CreateItem(0, 0, "Kris", "Kiếm Kris", GameVersion.Version095d);
        var packages = this._gameConfiguration.CashShopConfiguration!.Packages;
        packages.Add(CreatePackage(30, "Single", isForSale: true, bless, TimeSpan.Zero));
        var optionPackage = CreatePackage(40, "Options", isForSale: true, bless, TimeSpan.Zero);
        optionPackage.Products.Add(new BasicModel.CashShopProduct { Id = Guid.NewGuid(), ProductSequence = 41, PriceSequence = 42, Price = 900, Quantity = 10, ItemLevel = 2, ItemDefinition = bless, Duration = TimeSpan.FromDays(3) });
        packages.Add(optionPackage);
        var bundlePackage = CreatePackage(50, "Bundle", isForSale: true, bless, TimeSpan.Zero);
        bundlePackage.IsBundle = true;
        bundlePackage.Price = 250;
        bundlePackage.Products.Add(new BasicModel.CashShopProduct { Id = Guid.NewGuid(), ProductSequence = 51, PriceSequence = 52, Quantity = 1, ItemDefinition = kris });
        packages.Add(bundlePackage);
        var coin = CashShopCoinCaption.Get(CashShopCoinType.WCoinC);

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#cashshop-card-grid .cashshop-card").Count == 5);

        Assert.That(cut.Find("article[data-package-seq='30']").TextContent, Does.Contain(string.Format(single, coin)));
        Assert.That(cut.Find("article[data-package-seq='40']").TextContent, Does.Contain(string.Format(options, coin)));
        Assert.That(cut.Find("article[data-package-seq='50']").TextContent, Does.Contain(string.Format(bundle, coin)));

        // A click on the line itself opens the package, too.
        await cut.Find("article[data-package-seq='30'] .edit-row__text").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-products-list .cashshop-product-price").ChangeAsync("777").ConfigureAwait(true);
        Assert.That(cut.Find("#cashshop-sentence").TextContent, Does.Contain(string.Format(edited, coin)));
    }

    /// <summary>
    /// Neither the list nor an opened package uses a table, and all fields of an entry are there without another click.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ListAndOpenedPackageHaveNoTablesAsync()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#cashshop-card-grid .cashshop-card").Count == 2);
        Assert.That(cut.FindAll("table"), Is.Empty);
        foreach (var id in new[] { "scriptSaleZone", "scriptYear", "scriptYearId", "bannerSaleZone", "bannerYear", "bannerYearId" })
        {
            Assert.That(cut.FindAll($"input#{id}"), Has.Count.EqualTo(1), id);
        }

        await cut.Find("[data-package-seq='10'] .cashshop-edit-btn").ClickAsync().ConfigureAwait(true);

        // The preview shows the table of the website; the fields of the host aren't in one.
        Assert.That(cut.FindAll("table:not(.pp-table)"), Is.Empty);
        Assert.That(cut.FindAll("#cashshop-products-list .cashshop-product-fields input[type='number']"), Has.Count.EqualTo(6));
        foreach (var id in new[] { "packageSequence", "coinType", "packagePrice", "isForSale", "isGiftable", "isBundle" })
        {
            Assert.That(cut.FindAll($"#{id}"), Has.Count.EqualTo(1), id);
        }
    }

    /// <summary>
    /// Saving one changed price keeps every other value of the whole catalog, and nothing is created or deleted.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SavingOneChangedPriceKeepsTheRestAsync()
    {
        var configuration = this._gameConfiguration.CashShopConfiguration!;
        var package = configuration.Packages.First(p => p.PackageSequence == 10);
        var product = package.Products.Single();
        package.IsGiftable = true;
        package.Price = 5;
        product.ItemLevel = 7;
        product.Quantity = 3;

        List<object?> Snapshot() =>
        [
            configuration.ScriptSaleZone, configuration.ScriptYear, configuration.ScriptYearId,
            configuration.BannerSaleZone, configuration.BannerYear, configuration.BannerYearId,
            .. configuration.Packages.SelectMany(p => new object?[] { p.PackageSequence, p.Name.Value, p.Price, p.CoinType, p.IsForSale, p.IsGiftable, p.IsBundle }),
            .. configuration.Packages.SelectMany(p => p.Products).SelectMany(p => new object?[] { p.ProductSequence, p.PriceSequence, p == product ? null : p.Price, p.ItemDefinition, p.ItemLevel, p.Quantity, p.Duration }),
        ];

        var before = Snapshot();
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForState(() => cut.FindAll("#cashshop-card-grid .cashshop-card").Count == 2);
        await cut.Find("[data-package-seq='10'] .cashshop-edit-btn").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-products-list .cashshop-product-price").ChangeAsync("250").ConfigureAwait(true);
        await cut.Find("form").SubmitAsync().ConfigureAwait(true);

        Assert.That(product.Price, Is.EqualTo(250));
        Assert.That(Snapshot(), Is.EqualTo(before));
        this._persistenceContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        this._persistenceContext.Verify(c => c.DeleteAsync(It.IsAny<object>()), Times.Never);
        this._persistenceContext.Verify(c => c.CreateNew<CashShopProduct>(), Times.Never);
    }

    private async Task RegisterCashShopPlugInAsync(bool active)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var plugin = setup.CreateNew<PlugInConfiguration>();
        plugin.TypeId = typeof(CashShopFeaturePlugIn).GUID;
        plugin.IsActive = active;
        await setup.SaveChangesAsync().ConfigureAwait(false);
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
    }

    private static ItemDefinition CreateItem(byte group, short number, string nameEn, string nameVi, GameVersion introducedIn) =>
        new BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = group,
            Number = number,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
            IntroducedIn = introducedIn,
            Name = new LocalizedString(nameEn).WithTranslation(CultureInfo.GetCultureInfo("vi"), nameVi),
        };

    private static CashShopPackage CreatePackage(int sequence, LocalizedString name, bool isForSale, ItemDefinition? item, TimeSpan duration) =>
        CreatePackage(sequence, name.ValueInNeutralLanguage, isForSale, item, duration, name);

    private static CashShopPackage CreatePackage(int sequence, string name, bool isForSale, ItemDefinition? item, TimeSpan duration, LocalizedString? localizedName = null)
    {
        // The ids are set like the persistence context does, because the page lists the packages by them.
        var package = new BasicModel.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = sequence,
            Name = localizedName ?? name,
            IsForSale = isForSale,
            CoinType = CashShopCoinType.WCoinC,
        };
        package.Products.Add(new BasicModel.CashShopProduct
        {
            Id = Guid.NewGuid(),
            ProductSequence = sequence,
            PriceSequence = sequence + 1,
            Price = 100,
            ItemDefinition = item,
            Duration = duration,
        });
        return package;
    }
}
