// <copyright file="ShopPackagePreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.CashShop;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>Tests of the <see cref="ShopPackagePreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class ShopPackagePreviewTests
{
    /// <summary>Each product stands in the list with its own price, in the player's language.</summary>
    [Test]
    public void ShowsTheProductsInBothLanguages()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreatePackage(CreateProduct(1500, 2)));

        Assert.That(cut.FindAll("#shop-package-preview-hidden"), Is.Empty);
        Assert.That(Cells(cut), Is.EqualTo(new[] { "Sword +3", "2", "1500 W Coin (C)", "No time limit" }));
        cut.Find("#shop-package-preview-vi").Change(true);
        Assert.That(Cells(cut), Is.EqualTo(new[] { "Kiếm +3", "2", "1500 W Coin (C)", "Không giới hạn thời gian" }));
        PreviewHarness.AssertHarmless(cut);
    }

    /// <summary>The price of the package counts for a bundle.</summary>
    [Test]
    public void ABundleHasOnePrice()
    {
        using var harness = new PreviewHarness();
        var package = CreatePackage(CreateProduct(1, 1), CreateProduct(2, 1));
        (package.IsBundle, package.Price) = (true, 300);
        var cut = Render(harness, package);
        Assert.That(cut.FindAll("tbody tr"), Has.Count.EqualTo(2));
        Assert.That(Cells(cut)[2], Is.EqualTo("300 W Coin (C) (Whole bundle price)"));
    }

    /// <summary>A package which isn't for sale still shows how it would look.</summary>
    [Test]
    public void APackageWhichIsNotForSaleIsHidden()
    {
        using var harness = new PreviewHarness();
        var package = CreatePackage(CreateProduct(10, 1));
        package.IsForSale = false;
        var cut = Render(harness, package);
        Assert.That(cut.Find("#shop-package-preview-hidden").TextContent, Does.Contain("isn't for sale"));
        Assert.That(cut.FindAll("tbody tr"), Has.Count.EqualTo(1));
    }

    /// <summary>What can't be sold is left out; a bundle with such an item isn't shown at all.</summary>
    [Test]
    public void ItemsWhichCanNotBeSoldAreLeftOut()
    {
        using var harness = new PreviewHarness();
        var timed = CreateProduct(10, 1);
        timed.Duration = TimeSpan.FromDays(7);
        Assert.That(Render(harness, CreatePackage(CreateProduct(10, 1), timed)).FindAll("tbody tr"), Has.Count.EqualTo(2), "an item can be sold for a time");

        // A stack of pieces can't have an end.
        timed.ItemDefinition!.Durability = 5;
        var package = CreatePackage(CreateProduct(10, 1), timed);
        var cut = Render(harness, package);
        Assert.That(cut.FindAll("tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#shop-package-preview-left-out").TextContent, Does.Contain("1 more"));

        package.IsBundle = true;
        cut = Render(harness, package);
        Assert.That(cut.Find("#shop-package-preview-hidden").TextContent, Does.Contain("at least one of its items"));
        Assert.That(cut.FindAll("#shop-package-preview-view"), Is.Empty);

        Assert.That(Render(harness, CreatePackage()).Find("#shop-package-preview-hidden").TextContent, Does.Contain("no item in it"));
        Assert.That(Render(harness, CreatePackage(CreateProduct(-1, 1))).Find("#shop-package-preview-hidden").TextContent, Does.Contain("below zero"));
    }

    /// <summary>Classic sells only items which it knows; the other seasons sell the newer ones, too.</summary>
    /// <param name="season">The season.</param>
    /// <param name="isShown">Whether the item is in the list.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, true)]
    [TestCase(HnmoSeasonInstance.SeasonNine, true)]
    [TestCase(HnmoSeasonInstance.Arena, true)]
    [TestCase(HnmoSeasonInstance.Classic, false)]
    public void NewerItemsAreNotInClassic(string season, bool isShown)
    {
        using var harness = new PreviewHarness(season: season);
        var product = CreateProduct(10, 1);
        product.ItemDefinition!.IntroducedIn = (GameVersion)((int)GameVersion.Version097d + 1);
        var cut = Render(harness, CreatePackage(product));
        Assert.That(cut.FindAll("tbody tr"), Has.Count.EqualTo(isShown ? 1 : 0));
        Assert.That(cut.FindAll("#shop-package-preview-hidden"), Has.Count.EqualTo(isShown ? 0 : 1));
    }

    /// <summary>The name of an item is only text.</summary>
    [Test]
    public void NamesStayText()
    {
        using var harness = new PreviewHarness();
        var product = CreateProduct(10, 1);
        product.ItemDefinition!.Name = PreviewHarness.Script;
        var cut = Render(harness, CreatePackage(product));
        PreviewHarness.AssertHarmless(cut);
        Assert.That(Cells(cut)[0], Is.EqualTo(PreviewHarness.Script + " +3"));
    }

    private static List<string> Cells(IRenderedComponent<ShopPackagePreview> cut) =>
        cut.Find("tbody tr").QuerySelectorAll("td").Select(cell => cell.TextContent.Trim()).ToList();

    private static CashShopProduct CreateProduct(int price, int quantity) => new BasicModel.CashShopProduct
    {
        Id = Guid.NewGuid(),
        Price = price,
        Quantity = quantity,
        ItemLevel = 3,
        ItemDefinition = new ItemDefinition { Group = 0, Number = 1, Name = "Sword||vi=Kiếm" },
    };

    private static CashShopPackage CreatePackage(params CashShopProduct[] products)
    {
        var package = new BasicModel.CashShopPackage { Id = Guid.NewGuid(), Name = "Package", IsForSale = true, CoinType = CashShopCoinType.WCoinC };
        foreach (var product in products)
        {
            package.Products.Add(product);
        }

        return package;
    }

    private static IRenderedComponent<ShopPackagePreview> Render(PreviewHarness harness, CashShopPackage package) =>
        harness.Context.Render<ShopPackagePreview>(p => p.Add(c => c.Package, package));
}
