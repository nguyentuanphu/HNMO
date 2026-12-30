// <copyright file="Batch49CashShopUpgradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework;

/// <summary>Tests for legacy upgrade Cash Shop package enablement planning and SQL generation.</summary>
[TestFixture]
internal sealed class Batch49CashShopUpgradeTests
{
    /// <summary>When all packages are disabled (IsForSale = false), none are auto-enabled so an intentional all-off Cash Shop is preserved.</summary>
    [Test]
    public void SelectPackagesToEnable_AllOffCatalog_ReturnsEmptyAndPreservesAllPackagesOff()
    {
        var validSingle = Row(1, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var validBundle = Row(2, isForSale: false, isBundle: true, price: 250, productCount: 2, allValid: true, hasValidSingle: true);
        var hostDisabled = Row(3, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var emptyPkg = Row(4, isForSale: false, isBundle: false, price: 0, productCount: 0, allValid: false, hasValidSingle: false);

        var allRows = new[] { validSingle, validBundle, hostDisabled, emptyPkg };

        Assert.Multiple(() =>
        {
            Assert.That(LegacyDatabaseUpgrade.SelectPackagesToEnable(allRows), Is.Empty);
            Assert.That(LegacyDatabaseUpgrade.SelectPackagesToEnable(allRows, new HashSet<int> { 3 }), Is.Empty);
            Assert.That(allRows.All(r => !r.IsForSale), Is.True);
        });
    }

    /// <summary>An empty package list returns no packages to enable.</summary>
    [Test]
    public void SelectPackagesToEnable_EmptyCatalog_ReturnsEmpty()
        => Assert.That(LegacyDatabaseUpgrade.SelectPackagesToEnable([]), Is.Empty);

    /// <summary>When at least one package is already enabled, disabled packages are treated as host-curated and left untouched.</summary>
    [Test]
    public void SelectPackagesToEnable_CuratedCatalog_PreservesExplicitlyDisabledPackages()
    {
        var alreadyOn = Row(1, isForSale: true, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var deliberatelyOff = Row(2, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);

        var result = LegacyDatabaseUpgrade.SelectPackagesToEnable([alreadyOn, deliberatelyOff]);
        Assert.That(result, Is.Empty);
    }

    /// <summary>Enable SQL updates only off-sale rows in config."CashShopPackage".</summary>
    [Test]
    public void BuildCashShopPackageEnableSql_TargetsOnlyOffSaleRows()
    {
        var sql = LegacyDatabaseUpgrade.BuildCashShopPackageEnableSql();
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("config.\"CashShopPackage\""));
            Assert.That(sql, Does.Contain("\"IsForSale\" = true"));
            Assert.That(sql, Does.Contain("\"IsForSale\" = false"));
            Assert.That(sql, Does.Contain("ANY(@ids)"));
        });
    }

    private static CashShopPackageUpgradeRow Row(
        int sequence,
        bool isForSale,
        bool isBundle,
        int price,
        int productCount,
        bool allValid,
        bool hasValidSingle)
        => new(Guid.NewGuid(), sequence, isForSale, isBundle, price, productCount, allValid, hasValidSingle);
}
