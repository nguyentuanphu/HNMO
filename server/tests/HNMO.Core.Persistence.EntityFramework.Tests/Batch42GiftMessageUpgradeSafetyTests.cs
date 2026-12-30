// <copyright file="Batch42GiftMessageUpgradeSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

/// <summary>Non-PostgreSQL unit tests for Batch #42 <c>CashShopStorageItem.GiftMessage</c> upgrade verification and rollback safety.</summary>
[TestFixture]
public class Batch42GiftMessageUpgradeSafetyTests
{
    /// <summary>Accepts only payloads with exact Kind and matching StorageItemId.</summary>
    [Test]
    public void AcceptsOnlyMatchingKindAndStorageItemId()
    {
        var rowId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var valid = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77,"ItemLevel":0,"Quantity":1,"Duration":"00:00:00"}""";
        var missingKind = $$$"""{"StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var wrongKind = $$$"""{"Kind":"user-gift-v1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var wrongKindCase = $$$"""{"Kind":"CASH-SHOP-BOUGHT-PRODUCT-V1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var missingId = """{"Kind":"cash-shop-bought-product-v1","ItemGroup":13,"ItemNumber":77}""";
        var mismatchedId = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{otherId}}}","ItemGroup":13,"ItemNumber":77}""";

        var ok = LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, valid, out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That((snapshot.ItemGroup, snapshot.ItemNumber), Is.EqualTo(((short?)13, (short?)77)));
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(Guid.Empty, valid, out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, missingKind, out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, wrongKind, out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, wrongKindCase, out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, missingId, out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(rowId, mismatchedId, out _), Is.False);
        });
    }

    /// <summary>The generated UPDATE statement writes only the five snapshot columns and preserves GiftMessage untouched for 1.0.9 rollback.</summary>
    [Test]
    public void UpdateSqlPreservesGiftMessage()
    {
        var sql = LegacyDatabaseUpgrade.BuildGiftSnapshotUpdateSql();
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("UPDATE data.\"CashShopStorageItem\""));
            Assert.That(sql, Does.Contain("\"ItemGroup\" = @group"));
            Assert.That(sql, Does.Contain("\"ItemNumber\" = @number"));
            Assert.That(sql, Does.Contain("\"ItemLevel\" = @level"));
            Assert.That(sql, Does.Contain("\"Quantity\" = @quantity"));
            Assert.That(sql, Does.Contain("\"Duration\" = @duration"));
            Assert.That(sql, Does.Not.Contain("GiftMessage"));
        });
    }
}
