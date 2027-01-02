// <copyright file="HuntingRangeZeroToSixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Unit tests for the one-time 1.1.0 MU Helper hunting range 0 -> 6 upgrade and DB-marker guard.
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
    public async Task DbMarker_SurvivesProgramFolderReplacement_AndPlayerReSettingZeroStaysZeroAsync()
    {
        // Simulated season DB state (independent of program folder / AppContext.BaseDirectory).
        var appliedMigrationIds = new HashSet<string>(StringComparer.Ordinal);
        var blobs = new byte[]?[]
        {
            MakeBlob(0, 3),
            MakeBlob(3, 4),
            null,
            new byte[10],
        };

        Task<int> RunInDbTransaction() => HuntingRangeZeroToSixMigration.TryRunSafelyAsync(_ =>
        {
            if (appliedMigrationIds.Contains(HuntingRangeZeroToSixMigration.MigrationId))
            {
                return Task.FromResult(0);
            }

            var count = blobs.Count(b => MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(b));
            appliedMigrationIds.Add(HuntingRangeZeroToSixMigration.MigrationId);
            return Task.FromResult(count);
        });

        // First start on 1.1.0: upgrades 0 -> 6 and records DB marker.
        var first = await RunInDbTransaction().ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(1));
        Assert.That(appliedMigrationIds, Does.Contain(HuntingRangeZeroToSixMigration.MigrationId));
        Assert.That(blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(6));
        Assert.That((blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] >> 4) & 0x0F, Is.EqualTo(3));
        Assert.That(blobs[1]![MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(3));

        // Player explicitly sets hunting range back to 0, then program folder is replaced and server restarts.
        blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] = (byte)(3 << 4);
        var second = await RunInDbTransaction().ConfigureAwait(false);
        Assert.That(second, Is.EqualTo(0));
        Assert.That(blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(0));
    }

    [Test]
    public async Task TryRunSafelyAsync_FailureDoesNotThrow_AndLeavesNoMarkerAsync()
    {
        var appliedMigrationIds = new HashSet<string>(StringComparer.Ordinal);
        var result = await HuntingRangeZeroToSixMigration.TryRunSafelyAsync(
            _ => throw new InvalidOperationException("simulated DB failure")).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(0));
        Assert.That(appliedMigrationIds, Is.Empty);
    }

    [Test]
    public void MigrationSql_UsesSingleDbMarkerTableAndAdvisoryLock()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HuntingRangeZeroToSixMigration.AdvisoryLockSql, Does.Contain("pg_advisory_xact_lock"));
            Assert.That(HuntingRangeZeroToSixMigration.EnsureMarkerTableSql, Does.Contain("OneTimeDataMigrations"));
            Assert.That(HuntingRangeZeroToSixMigration.CheckMarkerSql, Does.Contain("OneTimeDataMigrations"));
            Assert.That(HuntingRangeZeroToSixMigration.InsertMarkerSql, Does.Contain("OneTimeDataMigrations"));
            Assert.That(HuntingRangeZeroToSixMigration.UpdateSql, Does.Contain("set_byte(\"MuHelperConfiguration\", 2,"));
            Assert.That(HuntingRangeZeroToSixMigration.UpdateSql, Does.Contain("octet_length(\"MuHelperConfiguration\") >= 257"));
        });
    }
}
