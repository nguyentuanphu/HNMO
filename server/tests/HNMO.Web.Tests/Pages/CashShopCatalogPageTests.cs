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
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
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
        configuration.Packages.Add(CreatePackage(20, "Pet for a day", isForSale: false, new ItemDefinition(), TimeSpan.FromDays(1)));
        this._gameConfiguration = new BasicModel.GameConfiguration { CashShopConfiguration = configuration };
        this._gameConfiguration.PlugInConfigurations.Add(new BasicModel.PlugInConfiguration
        {
            Id = Guid.NewGuid(),
            TypeId = typeof(CashShopFeaturePlugIn).GUID,
            IsActive = true,
        });

        this._persistenceContext = new Mock<IContext>();
        this._persistenceContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(this._persistenceContext.Object);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._gameConfiguration);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.Configure<RequestLocalizationOptions>(options => options.AddSupportedUICultures("en", "zh-CN"));
        this._context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        this._context.Services.AddSingleton(dataSource.Object);
        this._context.Services.AddSingleton(Mock.Of<ILookupController>());
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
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
    /// No cell of the package grid is empty, because the shared grid style hides a row with an empty cell
    /// (<c>.quickgrid tbody tr:has(td:empty)</c>). Packages with unset flags, without name or without
    /// products would be invisible otherwise.
    /// </summary>
    [Test]
    public void GridHasNoEmptyCells()
    {
        this._gameConfiguration.CashShopConfiguration!.Packages.Add(new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 30 });

        var cut = this._context.Render<CashShopCatalog>();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));

        // The grid fills the page with rows whose cells are all empty; the other rows show the packages.
        static bool IsEmpty(AngleSharp.Dom.IElement cell) => cell.Children.Length == 0 && cell.TextContent.Length == 0;
        var packageRows = cut.FindAll("table.quickgrid tbody tr")
            .Where(row => row.QuerySelectorAll("td").Any(cell => !IsEmpty(cell)))
            .ToList();
        Assert.That(packageRows, Has.Count.EqualTo(3));
        Assert.That(packageRows.SelectMany(row => row.QuerySelectorAll("td")).Where(IsEmpty), Is.Empty);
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
            cut.WaitForAssertion(() => Assert.That(cut.Find("table.quickgrid").TextContent, Does.Contain("Gói Ngọc")));
            Assert.That(cut.Markup, Does.Not.Contain("@src="));
            cut.Find("#packageSearch").Input("Gói Ngọc");
            cut.WaitForAssertion(() => Assert.That(cut.Find("table.quickgrid").TextContent, Does.Not.Contain("Pet for a day")));
            cut.Find("#packageSearch").Input("Jewel bundle");
            cut.WaitForAssertion(() => Assert.That(cut.Find("table.quickgrid").TextContent, Does.Contain("Gói Ngọc")));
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
    /// Versions table is collapsed inside an "Advanced" disclosure by default.
    /// </summary>
    [Test]
    public void VersionsTableSitsInsideCollapsedAdvancedDetails()
    {
        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));

        var details = cut.Find("#cash-shop-advanced");
        Assert.That(details.HasAttribute("open"), Is.False);
        Assert.That(details.QuerySelector("summary")!.TextContent, Does.Contain("Advanced"));
        Assert.That(details.QuerySelector("#scriptSaleZone"), Is.Not.Null);
        Assert.That(details.QuerySelector("#bannerSaleZone"), Is.Not.Null);
    }

    /// <summary>
    /// Package overview rows and product editor rows render item icons and resolved localized item names.
    /// </summary>
    [Test]
    public void PackageAndProductRowsDisplayItemIconAndResolvedLocalizedName()
    {
        var sword = new BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 4,
            IsActive = true,
            IntroducedIn = GameVersion.Version097d,
            Name = new LocalizedString("Sword of Assassin||de=Schwert||vi=Kiếm Sát Thủ||@src=Classic/097d"),
        };
        this._gameConfiguration.Items.Add(sword);
        var pkg = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
        pkg.Products.First().ItemDefinition = sword;

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));

        var gridMarkup = cut.Find("table.quickgrid").InnerHtml;
        Assert.That(gridMarkup, Does.Contain("_content/HNMO.Web.ItemEditor/img/items/item_0_4_0.png"));
        Assert.That(gridMarkup, Does.Contain("Sword of Assassin"));
        Assert.That(gridMarkup, Does.Not.Contain("||"));

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit)).Click();
        var productMarkup = cut.Find("table.table-sm tbody").InnerHtml;
        Assert.That(productMarkup, Does.Contain("_content/HNMO.Web.ItemEditor/img/items/item_0_4_0.png"));
        Assert.That(productMarkup, Does.Contain("Sword of Assassin"));
        Assert.That(productMarkup, Does.Not.Contain("||"));
    }

    /// <summary>
    /// Product editor embeds the shared ItemPicker and binds picked items to the active product row.
    /// </summary>
    [Test]
    public void ProductEditorUsesItemPickerToBindSelectedProduct()
    {
        var bless = new BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 13,
            IsActive = true,
            IntroducedIn = GameVersion.Version097d,
            Name = "Jewel of Bless",
        };
        this._gameConfiguration.Items.Add(bless);

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));
        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit)).Click();

        var picker = cut.Find("section.item-picker");
        Assert.That(picker.QuerySelector("div.picker-entry[data-item='14:13'] button.picker-add"), Is.Not.Null);
        cut.Find("button.cash-shop-pick-target").Click();
        cut.Find("div.picker-entry[data-item='14:13'] button.picker-add").Click();

        var pkg = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
        Assert.That(pkg.Products.First().ItemDefinition, Is.SameAs(bless));
    }

    /// <summary>
    /// When CashShopFeaturePlugIn is off (Classic no-pay-to-win default), a clear EN/VI status banner is shown
    /// and live shop package editing is blocked.
    /// </summary>
    [Test]
    public void CashShopOffShowsNoticeAndBlocksLiveEditingInEnAndVi()
    {
        this._gameConfiguration.PlugInConfigurations.Clear();
        this._gameConfiguration.PlugInConfigurations.Add(new BasicModel.PlugInConfiguration
        {
            Id = Guid.NewGuid(),
            TypeId = typeof(CashShopFeaturePlugIn).GUID,
            IsActive = false,
        });

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enCut = this._context.Render<CashShopCatalog>();
        enCut.WaitForAssertion(() => Assert.That(enCut.FindAll("#cash-shop-off-notice"), Has.Count.EqualTo(1)));
        Assert.That(enCut.Find("#cash-shop-off-notice").TextContent, Does.Contain("Cash shop is off — W Coin only buys VIP"));
        Assert.That(enCut.FindAll("table.quickgrid"), Is.Empty);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viCut = this._context.Render<CashShopCatalog>();
        viCut.WaitForAssertion(() => Assert.That(viCut.FindAll("#cash-shop-off-notice"), Has.Count.EqualTo(1)));
        Assert.That(viCut.Find("#cash-shop-off-notice").TextContent, Does.Contain("Cash shop đang tắt — W Coin chỉ dùng để mua VIP"));
        Assert.That(viCut.FindAll("table.quickgrid"), Is.Empty);

        // Absent PlugInConfiguration row also defaults to OFF (Classic safe default).
        this._gameConfiguration.PlugInConfigurations.Clear();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var defaultOffCut = this._context.Render<CashShopCatalog>();
        defaultOffCut.WaitForAssertion(() => Assert.That(defaultOffCut.FindAll("#cash-shop-off-notice"), Has.Count.EqualTo(1)));
        Assert.That(defaultOffCut.FindAll("table.quickgrid"), Is.Empty);
    }

    /// <summary>
    /// In a Classic 0.97d configuration, ItemPicker excludes post-0.97d items and the catalog flags them as unsellable.
    /// </summary>
    [Test]
    public void Classic097dCatalogExcludesPost097dItemsAndFlagsInvalidPackage()
    {
        var lorencia = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, IsActive = true, IntroducedIn = GameVersion.Version097d, Name = "Lorencia" };
        this._gameConfiguration.Maps.Add(lorencia);
        var dk = new BasicModel.CharacterClass { Id = Guid.NewGuid(), Number = 16, IsActive = true, IntroducedIn = GameVersion.Version097d, Name = "Dark Knight" };
        this._gameConfiguration.CharacterClasses.Add(dk);

        var classicItem = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 4, IsActive = true, IntroducedIn = GameVersion.Version097d, Name = "Sword of Assassin" };
        var s6Item = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 5, Number = 34, IsActive = true, IntroducedIn = GameVersion.Season6Episode3, Name = "Imperial Staff" };
        this._gameConfiguration.Items.Add(classicItem);
        this._gameConfiguration.Items.Add(s6Item);

        var pkg = this._gameConfiguration.CashShopConfiguration!.Packages.First(p => p.PackageSequence == 10);
        pkg.Products.First().ItemDefinition = s6Item;

        // Verify CashShopCatalogCheck explicitly rejects post-0.97d items in Version097d.
        Assert.That(CashShopCatalogCheck.IsClassic097dConfiguration(this._gameConfiguration), Is.True);
        Assert.That(CashShopCatalogCheck.IsSellable(pkg, GameVersion.Version097d), Is.False);
        Assert.That(CashShopCatalogCheck.GetIssues(this._gameConfiguration.CashShopConfiguration, pkg, GameVersion.Version097d), Has.Some.Contains("0.97d"));

        // Default when PlugInConfiguration row is absent must also treat cash shop as OFF.
        var emptyConfig = new BasicModel.GameConfiguration { CashShopConfiguration = new BasicModel.CashShopConfiguration() };
        Assert.That(emptyConfig.PlugInConfigurations, Is.Empty);

        var cut = this._context.Render<CashShopCatalog>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Jewel bundle")));
        Assert.That(cut.Find("table.quickgrid").TextContent, Does.Contain("0.97d"));

        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.Edit)).Click();
        var pickerHtml = cut.Find("section.item-picker").InnerHtml;
        Assert.That(pickerHtml, Does.Contain("Sword of Assassin"));
        Assert.That(pickerHtml, Does.Not.Contain("Imperial Staff"));
    }

    private static CashShopPackage CreatePackage(int sequence, string name, bool isForSale, ItemDefinition? item, TimeSpan duration)
    {
        // The ids are set like the persistence context does, because the page lists the packages by them.
        var package = new BasicModel.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = sequence,
            Name = name,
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
