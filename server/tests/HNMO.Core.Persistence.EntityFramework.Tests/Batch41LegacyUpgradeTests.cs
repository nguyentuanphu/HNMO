// <copyright file="Batch41LegacyUpgradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

/// <summary>Non-PostgreSQL unit tests for <see cref="LegacyDatabaseUpgrade"/> classification, DDL, and JSON snapshot parsing.</summary>
[TestFixture]
public class Batch41LegacyUpgradeTests
{
    /// <summary>Classify distinguishes empty, baseline, supported 1.0.9 final migration (exact or prefixed), and unknown schemas.</summary>
    [Test]
    public void ClassifyRecognizesBaselineLegacy109EmptyAndUnknown()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LegacyDatabaseUpgrade.Classify([]), Is.EqualTo(MigrationHistoryKind.Empty));
            Assert.That(LegacyDatabaseUpgrade.Classify(["   "]), Is.EqualTo(MigrationHistoryKind.Empty));
            Assert.That(LegacyDatabaseUpgrade.Classify([LegacyDatabaseUpgrade.BaselineMigrationId]), Is.EqualTo(MigrationHistoryKind.Baseline));
            Assert.That(LegacyDatabaseUpgrade.Classify(["20261225070000"]), Is.EqualTo(MigrationHistoryKind.Legacy109));
            Assert.That(LegacyDatabaseUpgrade.Classify(["20261224000000_Old", "20261225070000_FinalLegacy"]), Is.EqualTo(MigrationHistoryKind.Legacy109));
            Assert.That(LegacyDatabaseUpgrade.IsSupportedLegacy109History(["20261225070000_FinalLegacy"]), Is.True);
            Assert.That(LegacyDatabaseUpgrade.Classify(["20261225070000_FinalLegacy", LegacyDatabaseUpgrade.BaselineMigrationId]), Is.EqualTo(MigrationHistoryKind.Baseline));
            Assert.That(LegacyDatabaseUpgrade.IsSupportedLegacy109History(["20261225070000_FinalLegacy", LegacyDatabaseUpgrade.BaselineMigrationId]), Is.False);
            Assert.That(LegacyDatabaseUpgrade.Classify(["20250101000000_OlderSchema"]), Is.EqualTo(MigrationHistoryKind.Unknown));
            Assert.That(LegacyDatabaseUpgrade.IsSupportedLegacy109History(["20250101000000_OlderSchema"]), Is.False);
        });
    }

    /// <summary>Generated DDL adds all five nullable CashShopStorageItem snapshot columns with exact GameBaseline PostgreSQL types.</summary>
    [Test]
    public void SchemaUpgradeSqlMatchesGameBaselineTypes()
    {
        var sql = LegacyDatabaseUpgrade.BuildSchemaUpgradeSql();
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("ALTER TABLE data.\"CashShopStorageItem\""));
            Assert.That(sql, Does.Contain("ADD COLUMN IF NOT EXISTS \"ItemGroup\" smallint NULL"));
            Assert.That(sql, Does.Contain("ADD COLUMN IF NOT EXISTS \"ItemNumber\" smallint NULL"));
            Assert.That(sql, Does.Contain("ADD COLUMN IF NOT EXISTS \"ItemLevel\" smallint NULL"));
            Assert.That(sql, Does.Contain("ADD COLUMN IF NOT EXISTS \"Quantity\" integer NULL"));
            Assert.That(sql, Does.Contain("ADD COLUMN IF NOT EXISTS \"Duration\" interval NULL"));
        });
    }

    /// <summary>TryParseLegacyGiftSnapshot extracts valid verified 1.0.9 payloads and rejects plain text or malformed JSON.</summary>
    [Test]
    public void TryParseLegacyGiftSnapshotHandlesValidAliasesAndRejectsNonSnapshots()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();
        var ok1 = LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(
            id1,
            $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{id1}}}","itemGroup":14,"itemNumber":13,"itemLevel":0,"quantity":5,"durationSeconds":3600,"message":"Enjoy!"}""",
            out var s1);
        var ok2 = LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(
            id2,
            $$$"""{"kind":"cash-shop-bought-product-v1","storageItemId":"{{{id2}}}","group":"13","number":"77","level":"2","count":"3","duration":"01:30:00"}""",
            out var s2);
        var ok3 = LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(
            id3,
            $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{id3}}}","itemGroup":12,"itemNumber":15,"giftMessage":"Happy birthday"}""",
            out var s3);

        Assert.Multiple(() =>
        {
            Assert.That(ok1, Is.True);
            Assert.That((s1.ItemGroup, s1.ItemNumber, s1.ItemLevel, s1.Quantity, s1.Duration), Is.EqualTo(((short?)14, (short?)13, (short?)0, (int?)5, (TimeSpan?)TimeSpan.FromHours(1))));

            Assert.That(ok2, Is.True);
            Assert.That((s2.ItemGroup, s2.ItemNumber, s2.ItemLevel, s2.Quantity, s2.Duration), Is.EqualTo(((short?)13, (short?)77, (short?)2, (int?)3, (TimeSpan?)TimeSpan.FromMinutes(90))));

            Assert.That(ok3, Is.True);
            Assert.That((s3.ItemGroup, s3.ItemNumber, s3.ItemLevel, s3.Quantity, s3.Duration), Is.EqualTo(((short?)12, (short?)15, (short?)0, (int?)1, (TimeSpan?)TimeSpan.Zero)));

            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(id1, "Hello friend!", out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(id1, "{\"note\":\"not a snapshot\"}", out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(id1, "{bad json", out _), Is.False);
            Assert.That(LegacyDatabaseUpgrade.TryParseLegacyGiftSnapshot(id1, null, out _), Is.False);
        });
    }
}
