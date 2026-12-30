// <copyright file="Batch49CashShopUpgradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework;

/// <summary>Tests for legacy upgrade Cash Shop package enablement planning and SQL generation.</summary>
[TestFixture]
internal sealed class Batch49CashShopUpgradeTests
{
    /// <summary>When all packages start off-sale, valid unique packages are enabled while invalid and explicitly disabled ones stay off-sale.</summary>
    [Test]
    public void SelectPackagesToEnable_UnsetUpgrade_EnablesValidAndPreservesInvalidOrExplicitlyDisabled()
    {
        var validSingle = Row(1, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var validBundle = Row(2, isForSale: false, isBundle: true, price: 250, productCount: 2, allValid: true, hasValidSingle: true);
        var hostDisabled = Row(3, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var emptyPkg = Row(4, isForSale: false, isBundle: false, price: 0, productCount: 0, allValid: false, hasValidSingle: false);
        var invalidBundle = Row(5, isForSale: false, isBundle: true, price: 100, productCount: 2, allValid: false, hasValidSingle: true);
        var negativeBundle = Row(6, isForSale: false, isBundle: true, price: -1, productCount: 1, allValid: true, hasValidSingle: true);
        var dupA = Row(7, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var dupB = Row(7, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: true, hasValidSingle: true);
        var invalidSingle = Row(8, isForSale: false, isBundle: false, price: 0, productCount: 1, allValid: false, hasValidSingle: false);

        var allRows = new[] { validSingle, validBundle, hostDisabled, emptyPkg, invalidBundle, negativeBundle, dupA, dupB, invalidSingle };
        var explicitlyDisabled = new HashSet<int> { 3 };

        var firstRun = LegacyDatabaseUpgrade.SelectPackagesToEnable(allRows, explicitlyDisabled);
        Assert.That(firstRun, Is.EqualTo(new[] { validSingle.Id, validBundle.Id }));

        // Re-running after applying the first pass is idempotent and does not re-enable hostDisabled.
        var enabledSet = firstRun.ToHashSet();
        var afterFirstRun = allRows.Select(r => enabledSet.Contains(r.Id) ? r with { IsForSale = true } : r).ToList();
        var secondRun = LegacyDatabaseUpgrade.SelectPackagesToEnable(afterFirstRun, explicitlyDisabled);
        Assert.That(secondRun, Is.Empty);
    }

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
