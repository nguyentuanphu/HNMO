// <copyright file="Batch49CashShopFilterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that hidden/off-sale, duplicate, negative-price, and undeliverable Cash Shop packages are filtered from client-facing views.</summary>
[TestFixture]
internal sealed class Batch49CashShopFilterTests : ActionTestBase
{
    /// <summary>GetVisiblePackages keeps only sellable, unique, deliverable packages in exact catalog order.</summary>
    [Test]
    public void GetVisiblePackages_FiltersHiddenInvalidAndDuplicatePackagesInOrder()
    {
        var active = this.CreateItem(14, 1, isActive: true);
        var inactive = this.CreateItem(14, 2, isActive: false);

        var firstVisible = CreatePackage(10, isForSale: true, isBundle: false, price: 0, Product(1, active, 100));
        var hiddenOffSale = CreatePackage(20, isForSale: false, isBundle: false, price: 0, Product(1, active, 100));
        var emptyPkg = CreatePackage(30, isForSale: true, isBundle: false, price: 0);
        var inactivePkg = CreatePackage(40, isForSale: true, isBundle: false, price: 0, Product(1, inactive, 100));
        var negativeSingle = CreatePackage(50, isForSale: true, isBundle: false, price: 0, Product(1, active, -1));
        var negativeBundle = CreatePackage(60, isForSale: true, isBundle: true, price: -5, Product(1, active, 100));
        var mixedBundle = CreatePackage(70, isForSale: true, isBundle: true, price: 250, Product(1, active, 100), Product(2, inactive, 100));
        var dupA = CreatePackage(80, isForSale: true, isBundle: false, price: 0, Product(1, active, 100));
        var dupB = CreatePackage(80, isForSale: true, isBundle: false, price: 0, Product(2, active, 200));
        var secondVisible = CreatePackage(90, isForSale: true, isBundle: true, price: 300, Product(1, active, 150), Product(2, active, 200));
        var mixedSingle = CreatePackage(100, isForSale: true, isBundle: false, price: 0, Product(1, inactive, 50), Product(2, active, 120));

        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration
        {
            Id = Guid.NewGuid(),
            Packages = { firstVisible, hiddenOffSale, emptyPkg, inactivePkg, negativeSingle, negativeBundle, mixedBundle, dupA, dupB, secondVisible, mixedSingle },
        };

        var visible = CashShopActions.GetVisiblePackages(this.World);
        Assert.That(visible.Select(p => p.PackageSequence), Is.EqualTo(new[] { 10, 90, 100 }));
    }

    /// <summary>OpenAsync and ConfirmShownPrices exclude hidden/off-sale and undeliverable options while preserving visible prices.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenAndConfirmShownPrices_ExcludesHiddenAndUndeliverableEntries()
    {
        var active = this.CreateItem(14, 10, isActive: true);
        var inactive = this.CreateItem(14, 11, isActive: false);

        var visibleSingle = CreatePackage(1, isForSale: true, isBundle: false, price: 0, Product(10, active, 250));
        var hiddenOffSale = CreatePackage(2, isForSale: false, isBundle: false, price: 0, Product(20, active, 100));
        var visibleBundle = CreatePackage(3, isForSale: true, isBundle: true, price: 500, Product(30, active, 300), Product(31, active, 300));
        var mixedSingle = CreatePackage(4, isForSale: true, isBundle: false, price: 0, Product(40, inactive, 99), Product(41, active, 150));

        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration
        {
            Id = Guid.NewGuid(),
            Packages = { visibleSingle, hiddenOffSale, visibleBundle, mixedSingle },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new CashShopFeaturePlugIn { Configuration = new() });

        await this.Player.MoveAsync(new(2, 2)).ConfigureAwait(false);
        var actions = new CashShopActions();
        await actions.OpenAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(CashShopActions.GetShownPrice(this.Player, 1, 0), Is.EqualTo(250));
            Assert.That(CashShopActions.GetShownPrice(this.Player, 1, 10), Is.EqualTo(250));
            Assert.That(CashShopActions.GetShownPrice(this.Player, 2, 20), Is.Null);
            Assert.That(CashShopActions.GetShownPrice(this.Player, 3, 0), Is.EqualTo(500));
            Assert.That(CashShopActions.GetShownPrice(this.Player, 3, 30), Is.EqualTo(500));
            Assert.That(CashShopActions.GetShownPrice(this.Player, 4, 40), Is.Null);
            Assert.That(CashShopActions.GetShownPrice(this.Player, 4, 41), Is.EqualTo(150));

            Assert.That(actions.ConfirmShownPrices(this.Player, [(2, 20, 100), (4, 40, 99)]), Is.Zero);
            Assert.That(actions.ConfirmShownPrices(this.Player, [(1, 10, 250), (3, 0, 500), (4, 41, 150)]), Is.EqualTo(3));
        });
    }

    private static Model.CashShopPackage CreatePackage(int sequence, bool isForSale, bool isBundle, int price, params Model.CashShopProduct[] products)
    {
        var pkg = new Model.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = sequence,
            IsForSale = isForSale,
            IsBundle = isBundle,
            Price = price,
            CoinType = CashShopCoinType.WCoinC,
        };
        foreach (var product in products)
        {
            pkg.Products.Add(product);
        }

        return pkg;
    }

    private static Model.CashShopProduct Product(int priceSequence, Model.ItemDefinition? definition, int price)
        => new()
        {
            Id = Guid.NewGuid(),
            ProductSequence = priceSequence,
            PriceSequence = priceSequence,
            ItemDefinition = definition,
            Price = price,
            Quantity = 1,
        };

    private Model.ItemDefinition CreateItem(byte group, short number, bool isActive)
    {
        var def = this.Kind();
        def.Group = group;
        def.Number = number;
        def.IsActive = isActive;
        this.World.Configuration.Items.Add(def);
        return def;
    }
}
