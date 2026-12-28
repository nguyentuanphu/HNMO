// <copyright file="CashShopPriceStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.CashShop;
using NUnit.Framework;

/// <summary>Tests for <see cref="CashShopPriceState"/> and <see cref="CashShopShownCatalog"/>.</summary>
[TestFixture]
public sealed class CashShopPriceStateTests
{
    [Test]
    public void CatalogIgnoresNameAndSaleFlagsButDetectsPriceAndContentChanges()
    {
        var sword = new ItemDefinition { Group = 0, Number = 1, Name = "Sword" };
        var shield = new ItemDefinition { Group = 6, Number = 1, Name = "Shield" };
        var config = CreateConfig(packageSeq: 10, price: 100, coinType: 0, item: sword, itemLevel: 0, quantity: 1, durationTicks: 0);
        var shown = new CashShopShownCatalog(config);

        var sameWithNameChange = CreateConfig(packageSeq: 10, price: 100, coinType: 0, item: sword, itemLevel: 0, quantity: 1, durationTicks: 0);
        sameWithNameChange.Packages.First().Name = "Renamed";

        var changedPrice = CreateConfig(packageSeq: 10, price: 150, coinType: 0, item: sword, itemLevel: 0, quantity: 1, durationTicks: 0);
        var changedItem = CreateConfig(packageSeq: 10, price: 100, coinType: 0, item: shield, itemLevel: 0, quantity: 1, durationTicks: 0);
        var changedCoin = CreateConfig(packageSeq: 10, price: 100, coinType: 1, item: sword, itemLevel: 0, quantity: 1, durationTicks: 0);
        var missingPackage = CreateConfig(packageSeq: 99, price: 100, coinType: 0, item: sword, itemLevel: 0, quantity: 1, durationTicks: 0);

        Assert.Multiple(() =>
        {
            Assert.That(shown.IsUnchanged(sameWithNameChange.Packages.First()), Is.True);
            Assert.That(shown.IsSameAs(new CashShopShownCatalog(sameWithNameChange)), Is.True);
            Assert.That(shown.IsUnchanged(changedPrice.Packages.First()), Is.False);
            Assert.That(shown.IsUnchanged(changedItem.Packages.First()), Is.False);
            Assert.That(shown.IsUnchanged(changedCoin.Packages.First()), Is.False);
            Assert.That(shown.IsUnchanged(missingPackage.Packages.First()), Is.False);
        });
    }

    [Test]
    public void PriceStateCapsInFlightListsAndConfirmsOrderedLists()
    {
        var sword = new ItemDefinition { Group = 0, Number = 1, Name = "Sword" };
        var initial = CreateConfig(10, 100, 0, sword, 0, 1, 0);
        var state = new CashShopPriceState(initial);
        Assert.That(state.ShowsServerPrices, Is.False);

        Assert.That(state.TryBeginList(CreateConfig(10, 110, 0, sword, 0, 1, 0), out var n1), Is.True);
        Assert.That(state.TryBeginList(CreateConfig(10, 120, 0, sword, 0, 1, 0), out var n2), Is.True);
        Assert.That(state.TryBeginList(CreateConfig(10, 130, 0, sword, 0, 1, 0), out var n3), Is.True);
        Assert.That(state.TryBeginList(CreateConfig(10, 140, 0, sword, 0, 1, 0), out var n4), Is.True);
        Assert.That(state.TryBeginList(CreateConfig(10, 150, 0, sword, 0, 1, 0), out _), Is.False);
        Assert.That(new[] { n1, n2, n3, n4 }, Is.EqualTo(new uint[] { 1, 2, 3, 4 }));

        state.Confirm(999);
        Assert.That(state.ShowsServerPrices, Is.False);

        state.Confirm(n2);
        Assert.That(state.ShowsServerPrices, Is.True);
        Assert.That(state.IsUnchanged(CreateConfig(10, 120, 0, sword, 0, 1, 0).Packages.First()), Is.True);
        Assert.That(state.IsUnchanged(CreateConfig(10, 100, 0, sword, 0, 1, 0).Packages.First()), Is.False);

        state.Confirm(n4);
        Assert.That(state.TryBeginList(CreateConfig(10, 140, 0, sword, 0, 1, 0), out _), Is.False);
        Assert.That(state.TryBeginList(CreateConfig(10, 150, 0, sword, 0, 1, 0), out var n5), Is.True);
        Assert.That(n5, Is.EqualTo(5u));
    }

    private static CashShopConfiguration CreateConfig(int packageSeq, int price, int coinType, ItemDefinition item, byte itemLevel, int quantity, long durationTicks)
    {
        var config = new Persistence.BasicModel.CashShopConfiguration();
        var package = new Persistence.BasicModel.CashShopPackage
        {
            PackageSequence = packageSeq,
            Price = price,
            CoinType = (CashShopCoinType)coinType,
            IsBundle = true,
            Name = "Pack",
        };
        package.Products.Add(new Persistence.BasicModel.CashShopProduct
        {
            PriceSequence = 1,
            ProductSequence = 1,
            Price = price,
            ItemDefinition = item,
            ItemLevel = itemLevel,
            Quantity = quantity,
            Duration = TimeSpan.FromTicks(durationTicks),
        });
        config.Packages.Add(package);
        return config;
    }
}
