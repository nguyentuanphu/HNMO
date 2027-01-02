// <copyright file="HuntingRangeZeroToSixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Reflection;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NUnit.Framework;

/// <summary>
/// Unit tests for the one-time 1.1.0 MU Helper hunting range 0 -> 6 upgrade and its EF Core data migration.
/// </summary>
[TestFixture]
public class HuntingRangeZeroToSixTests
{
    private static byte[] MakeBlob(int huntingRange, int obtainRange, byte fillByte = 0x5A)
    {
        var blob = new byte[MuHelperBlobCodec.BlobLength];
        Array.Fill(blob, fillByte);
        blob[MuHelperBlobCodec.RangeFlagsOffset] = (byte)((huntingRange & 0x0F) | ((obtainRange & 0x0F) << 4));
        return blob;
    }

    [Test]
    public void TryUpgrade_FlipsZeroToSix_PreservesPickupRangeAndAllOtherBytes()
    {
        var original = MakeBlob(huntingRange: 0, obtainRange: 5, fillByte: 0x3C);
        var blob = (byte[])original.Clone();

        var changed = MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(blob);

        Assert.That(changed, Is.True);
        Assert.That(blob[MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(6));
        Assert.That((blob[MuHelperBlobCodec.RangeFlagsOffset] >> 4) & 0x0F, Is.EqualTo(5));

        for (var i = 0; i < blob.Length; i++)
        {
            if (i == MuHelperBlobCodec.RangeFlagsOffset)
            {
                continue;
            }

            Assert.That(blob[i], Is.EqualTo(original[i]), $"Byte {i} should be unchanged.");
        }
    }

    [Test]
    public void TryUpgrade_LeavesNonZeroHuntingRangesUntouched()
    {
        for (var range = 1; range <= 6; range++)
        {
            var original = MakeBlob(huntingRange: range, obtainRange: 7);
            var blob = (byte[])original.Clone();

            var changed = MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(blob);

            Assert.That(changed, Is.False);
            Assert.That(blob, Is.EqualTo(original));
        }
    }

    [Test]
    public void TryUpgrade_IgnoresNullAndShortBlobs()
    {
        Assert.That(MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(null), Is.False);

        var shortBlob = new byte[MuHelperBlobCodec.BlobLength - 1];
        Assert.That(MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(shortBlob), Is.False);
        Assert.That(shortBlob[MuHelperBlobCodec.RangeFlagsOffset], Is.EqualTo(0));
    }

    [Test]
    public void SanitizeBlob_PreserveDisallowedHuntingRange_KeepsSavedWish()
    {
        var config = new MuHelperConfiguration
        {
            Enabled = true,
            HuntingRangeMode = UltimateFeatureMode.Off,
            ObtainRangeMode = UltimateFeatureMode.Free,
        };

        var raw = MakeBlob(huntingRange: 6, obtainRange: 4);

        var clamped = MuHelperBlobCodec.SanitizeBlob(raw, config, vipLevel: 0, vipFeatureAllowed: false, preserveDisallowedHuntingRange: false);
        Assert.That(clamped[MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(0));

        var preserved = MuHelperBlobCodec.SanitizeBlob(raw, config, vipLevel: 0, vipFeatureAllowed: false, preserveDisallowedHuntingRange: true);
        Assert.That(preserved[MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(6));
        Assert.That((preserved[MuHelperBlobCodec.RangeFlagsOffset] >> 4) & 0x0F, Is.EqualTo(4));
    }

    [Test]
    public void EfMigration_IsRegisteredOnEntityDataContext_AndContainsExactByteUpdate()
    {
        var type = typeof(UpgradeMuHelperHuntingRangeZeroToSix);
        var dbContextAttr = type.GetCustomAttribute<DbContextAttribute>();
        var migrationAttr = type.GetCustomAttribute<MigrationAttribute>();

        Assert.Multiple(() =>
        {
            Assert.That(dbContextAttr?.ContextType, Is.EqualTo(typeof(EntityDataContext)));
            Assert.That(migrationAttr?.Id, Is.EqualTo("20270103013000_UpgradeMuHelperHuntingRangeZeroToSix"));
        });

        var migration = new UpgradeMuHelperHuntingRangeZeroToSix();
        Assert.That(migration.UpOperations, Has.Count.EqualTo(1));
        Assert.That(migration.DownOperations, Is.Empty);

        var sql = migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Single().Sql;
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("UPDATE data.\"Character\""));
            Assert.That(sql, Does.Contain("set_byte(\"MuHelperConfiguration\", 2, (get_byte(\"MuHelperConfiguration\", 2) & 240) | 6)"));
            Assert.That(sql, Does.Contain("octet_length(\"MuHelperConfiguration\") >= 257"));
            Assert.That(sql, Does.Contain("(get_byte(\"MuHelperConfiguration\", 2) & 15) = 0"));
        });
    }
}
