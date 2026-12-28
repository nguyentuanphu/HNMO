// <copyright file="Coverage136To150Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 141, 147, and 150 in <see cref="HNMO.Tests"/>.
/// </summary>
[TestFixture]
public sealed class Coverage136To150Tests
{
    /// <summary>Row 141: <see cref="OwnerOnlyFilePermissions.RestrictDirectory"/> restricts existing directories and reports missing paths.</summary>
    [Test]
    public void RestrictDirectoryHandlesExistingAndMissingDirectories()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-cov-141-");
        try
        {
            Exception? captured = null;
            OwnerOnlyFilePermissions.RestrictDirectory(dir.FullName, ex => captured = ex);
            Assert.That(captured, Is.Null);

            var missing = Path.Combine(dir.FullName, "does-not-exist");
            OwnerOnlyFilePermissions.RestrictDirectory(missing, ex => captured = ex);
            Assert.That(captured, Is.Not.Null);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>Row 147: <see cref="CashShopBoughtProduct.GetProduct"/> prefers stored snapshot over catalog and falls back to catalog.</summary>
    [Test]
    public void CashShopBoughtProductGetProductResolvesSnapshotAndCatalogFallback()
    {
        var itemDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" };
        var product = new HNMO.Persistence.BasicModel.CashShopProduct
        {
            ProductSequence = 10,
            PriceSequence = 20,
            Price = 50,
            ItemDefinition = itemDef,
            ItemLevel = 2,
            Quantity = 3,
            Duration = TimeSpan.FromHours(1),
        };
        var config = new HNMO.Persistence.BasicModel.GameConfiguration();
        config.Items.Add(itemDef);

        var storage = new CashShopStorageItem
        {
            Id = Guid.NewGuid(),
            ProductSequence = 10,
            PriceSequence = 20,
            GiftMessage = "Enjoy!",
        };
        CashShopBoughtProduct.Attach(storage, product);

        var resolved = CashShopBoughtProduct.GetProduct(storage, config);
        Assert.That(resolved, Is.Not.Null);
        Assert.That(resolved!.Price, Is.EqualTo(50));
        Assert.That(resolved.ItemLevel, Is.EqualTo(2));
        Assert.That(resolved.Quantity, Is.EqualTo(3));

        // Legacy storage item without snapshot falls back to catalog.
        var catalogProduct = new HNMO.Persistence.BasicModel.CashShopProduct { ProductSequence = 11, PriceSequence = 21, Price = 99, ItemDefinition = itemDef };
        var package = new HNMO.Persistence.BasicModel.CashShopPackage();
        package.Products.Add(catalogProduct);
        config.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration();
        config.CashShopConfiguration.Packages.Add(package);
        var legacyStorage = new CashShopStorageItem { Id = Guid.NewGuid(), ProductSequence = 11, PriceSequence = 21 };
        var fallback = CashShopBoughtProduct.GetProduct(legacyStorage, config);
        Assert.That(fallback, Is.SameAs(catalogProduct));
    }

    /// <summary>Row 150: <see cref="InMemoryAuctionStore.CreateAuctionAsync"/> validates input, serial uniqueness, and per-account limit.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InMemoryAuctionStoreCreateAuctionEnforcesValidationDuplicateAndLimitAsync()
    {
        var store = new InMemoryAuctionStore();
        var now = DateTime.UtcNow;
        var serial = Guid.NewGuid();

        static AuctionRecord Make(string id, string seller, Guid storageId, Guid itemSerial, int price, DateTime created, DateTime ends)
            => new()
            {
                Id = id,
                SellerLogin = seller,
                SellerCharacter = seller + "Char",
                Item = new AuctionItemDto { StorageId = storageId, Serial = itemSerial, Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                Currency = AuctionCurrency.Zen,
                StartPrice = price,
                CreatedAtUtc = created,
                EndsAtUtc = ends,
                Status = AuctionStatus.Active,
            };

        Assert.That(
            await store.CreateAuctionAsync(Make("a0", "s1", Guid.NewGuid(), serial, 0, now, now.AddHours(1)), 2).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.InvalidInput));

        Assert.That(
            await store.CreateAuctionAsync(Make("a1", "s1", Guid.Empty, serial, 100, now, now.AddHours(1)), 2).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.InvalidItem));

        Assert.That(
            await store.CreateAuctionAsync(Make("a2", "s1", Guid.NewGuid(), serial, 100, now, now.AddHours(1)), 2).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.Success));

        Assert.That(
            await store.CreateAuctionAsync(Make("a3", "s2", Guid.NewGuid(), serial, 100, now, now.AddHours(1)), 2).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.DuplicateSerial));

        Assert.That(
            await store.CreateAuctionAsync(Make("a4", "s1", Guid.NewGuid(), Guid.NewGuid(), 100, now, now.AddHours(1)), 1).ConfigureAwait(false),
            Is.EqualTo(AuctionCreateStatus.LimitReached));
    }
}
