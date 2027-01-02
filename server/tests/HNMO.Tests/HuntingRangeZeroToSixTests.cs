// <copyright file="HuntingRangeZeroToSixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Unit tests for the one-time 1.1.0 MU Helper hunting range 0 -> 6 upgrade and marker guard.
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
    public async Task EnsureAppliedAsync_WritesMarkerAfterSuccess_AndSkipsSecondRunAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-hr-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var markerPath = HuntingRangeZeroToSixMigration.ResolveMarkerPath(tempDir, "season6", "hnmo_s6");
            var blobs = new byte[]?[]
            {
                MakeBlob(0, 3),
                MakeBlob(3, 4),
                null,
                new byte[10],
            };

            var runs = 0;
            var first = await HuntingRangeZeroToSixMigration.EnsureAppliedAsync(
                _ =>
                {
                    runs++;
                    var count = blobs.Count(b => MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(b));
                    return Task.FromResult(count);
                },
                markerPath);

            Assert.That(runs, Is.EqualTo(1));
            Assert.That(first, Is.EqualTo(1));
            Assert.That(File.Exists(markerPath), Is.True);
            Assert.That(blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(6));
            Assert.That((blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] >> 4) & 0x0F, Is.EqualTo(3));
            Assert.That(blobs[1]![MuHelperBlobCodec.RangeFlagsOffset] & 0x0F, Is.EqualTo(3));

            // Second start with marker present changes nothing and skips update delegate.
            blobs[0]![MuHelperBlobCodec.RangeFlagsOffset] = 0;
            var second = await HuntingRangeZeroToSixMigration.EnsureAppliedAsync(
                _ =>
                {
                    runs++;
                    return Task.FromResult(blobs.Count(b => MuHelperBlobCodec.TryUpgradeHuntingRangeZeroToSix(b)));
                },
                markerPath);

            Assert.That(runs, Is.EqualTo(1));
            Assert.That(second, Is.EqualTo(0));
            Assert.That(blobs[0]![MuHelperBlobCodec.RangeFlagsOffset], Is.EqualTo(0));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void EnsureAppliedAsync_DoesNotWriteMarkerWhenUpdateFails()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-hr-fail-" + Guid.NewGuid().ToString("N"));
        try
        {
            var markerPath = HuntingRangeZeroToSixMigration.ResolveMarkerPath(tempDir, "season6", "hnmo_s6");

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await HuntingRangeZeroToSixMigration.EnsureAppliedAsync(
                    _ => throw new InvalidOperationException("simulated DB failure"),
                    markerPath));

            Assert.That(File.Exists(markerPath), Is.False);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
