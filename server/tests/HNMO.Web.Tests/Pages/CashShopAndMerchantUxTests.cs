// <copyright file="CashShopAndMerchantUxTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Linq;
using HNMO.Persistence.BasicModel;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Unit tests for Cash Shop diagnostic badges, 1-click Enable All Ready Packages, and Merchant Shop
/// 8x15 slot-overlap / bounds inspection and auto-place (<c>feat/110-w5-as-cashshop-and-merchant-ux</c>).
/// </summary>
[TestFixture]
public sealed class CashShopAndMerchantUxTests
{
    /// <summary>Verifies CashShopCatalogCheck.GetDiagnosticBadges classifies missing ItemDefinition, inactive delivery, host-hidden, and ready packages.</summary>
    [Test]
    public void CashShopDiagnosticBadgesClassifyPackageStates()
    {
        var activeItem = new ItemDefinition { Group = 14, Number = 13, IsActive = true, Name = "Jewel of Bless" };
        var inactiveItem = new ItemDefinition { Group = 14, Number = 14, IsActive = false, Name = "Disabled Jewel" };

        var missingItemPkg = new CashShopPackage
        {
            PackageSequence = 1,
            IsForSale = false,
            Products = { new CashShopProduct { PriceSequence = 1, Quantity = 1, Price = 10, ItemDefinition = null } },
        };
        var inactiveDeliveryPkg = new CashShopPackage
        {
            PackageSequence = 2,
            IsForSale = true,
            Products = { new CashShopProduct { PriceSequence = 1, Quantity = 1, Price = 10, ItemDefinition = inactiveItem } },
        };
        var hostHiddenReadyPkg = new CashShopPackage
        {
            PackageSequence = 3,
            IsForSale = false,
            Products = { new CashShopProduct { PriceSequence = 1, Quantity = 1, Price = 10, ItemDefinition = activeItem } },
        };
        var liveReadyPkg = new CashShopPackage
        {
            PackageSequence = 4,
            IsForSale = true,
            Products = { new CashShopProduct { PriceSequence = 1, Quantity = 1, Price = 10, ItemDefinition = activeItem } },
        };

        Assert.Multiple(() =>
        {
            Assert.That(CashShopCatalogCheck.GetDiagnosticBadges(missingItemPkg, false).Select(b => b.Key), Is.EqualTo(new[] { "missing-item", "host-hidden" }));
            Assert.That(CashShopCatalogCheck.GetDiagnosticBadges(inactiveDeliveryPkg, false).Select(b => b.Key), Is.EqualTo(new[] { "inactive-delivery" }));
            Assert.That(CashShopCatalogCheck.GetDiagnosticBadges(hostHiddenReadyPkg, false).Select(b => b.Key), Is.EqualTo(new[] { "host-hidden" }));
            Assert.That(CashShopCatalogCheck.GetDiagnosticBadges(liveReadyPkg, false).Select(b => b.Key), Is.EqualTo(new[] { "ready" }));
        });
    }

    /// <summary>Verifies ShopDraft.InspectSlotIssues detects 8x15 bounds and overlaps, and AutoPlaceAll resolves them with Undo support.</summary>
    [Test]
    public void ShopDraftDetectsBoundsAndOverlapAndAutoPlacesInto8x15Grid()
    {
        var sword = new ItemDefinition { Group = 0, Number = 0, Width = 2, Height = 3, IsActive = true, Name = "Kris" };
        var armor = new ItemDefinition { Group = 8, Number = 0, Width = 2, Height = 2, IsActive = true, Name = "Bronze Armor" };
        var helm = new ItemDefinition { Group = 7, Number = 0, Width = 2, Height = 2, IsActive = true, Name = "Bronze Helm" };

        var storage = new ItemStorage();
        // Overlapping pair at slot 0, plus out-of-bounds 2x3 sword at slot 7 (col 7 + width 2 > 8)
        storage.Items.Add(new Item { Definition = armor, ItemSlot = 0, Durability = 100 });
        storage.Items.Add(new Item { Definition = helm, ItemSlot = 0, Durability = 100 });
        storage.Items.Add(new Item { Definition = sword, ItemSlot = 7, Durability = 100 });

        var draft = new ShopDraft(storage);
        var issues = draft.InspectSlotIssues();

        Assert.Multiple(() =>
        {
            Assert.That(draft.IsValid(), Is.False);
            Assert.That(issues.OutOfBounds, Contains.Item("Kris"));
            Assert.That(issues.Overlapping, Contains.Item("Bronze Helm"));
        });

        var moved = draft.AutoPlaceAll();
        var afterIssues = draft.InspectSlotIssues();

        Assert.Multiple(() =>
        {
            Assert.That(moved, Is.GreaterThanOrEqualTo(2));
            Assert.That(draft.IsValid(), Is.True);
            Assert.That(afterIssues.OutOfBounds, Is.Empty);
            Assert.That(afterIssues.Overlapping, Is.Empty);
            Assert.That(draft.CanUndo, Is.True);
        });
    }

    /// <summary>R27: Items that do not fit in 8x15 are moved outside (no overlap) and reported via unplacedCount with Undo support.</summary>
    [Test]
    public void ShopDraftAutoPlaceAll_ReportsOverflowItemsWithoutOverlappingPlacedItems()
    {
        // 8x15 = 120 cells; 16 items of 2x4 (8 cells each = 128 cells) -> 15 fit (3 rows of 4? 8/2=4 across, 15/4=3 rows = 12 items of 2x4 fit = 96 cells; 13th+ overflow).
        var bigArmor = new ItemDefinition { Group = 8, Number = 1, Width = 2, Height = 4, IsActive = true, Name = "Dragon Armor" };
        var storage = new ItemStorage();
        for (var i = 0; i < 14; i++)
        {
            storage.Items.Add(new Item { Definition = bigArmor, ItemSlot = 0, Durability = 100 });
        }

        var draft = new ShopDraft(storage);
        var moved = draft.AutoPlaceAll(out var unplaced);
        var issues = draft.InspectSlotIssues();

        Assert.Multiple(() =>
        {
            Assert.That(moved, Is.GreaterThan(0));
            Assert.That(unplaced, Is.EqualTo(2));
            Assert.That(issues.Overlapping, Is.Empty, "Overflow items must not lie on top of placed items.");
            Assert.That(issues.OutOfBounds, Has.Count.EqualTo(2));
            Assert.That(draft.IsValid(), Is.False);
            Assert.That(draft.CanUndo, Is.True);
        });
    }
}
