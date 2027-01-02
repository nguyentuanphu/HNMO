// <copyright file="Batch96Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.MuHelper;

/// <summary>Tests Batch #96: MuHelperBlobCodec and MuHelperFeaturePolicy.</summary>
[TestFixture]
internal sealed class Batch96Tests
{
    /// <summary>MuHelperBlobCodec round-trips valid payloads and rejects oversized, truncated, bad-magic, or wrong-version inputs.</summary>
    [Test]
    public void MuHelperBlobCodecRoundTripsAndRejectsInvalid()
    {
        var original = new byte[] { 1, 2, 3, 4, 255, 0, 42 };
        var encoded = MuHelperBlobCodec.Encode(original);
        Assert.Multiple(() =>
        {
            Assert.That(MuHelperBlobCodec.TryDecode(encoded, out var decoded), Is.True);
            Assert.That(decoded, Is.EqualTo(original));
        });

        // Empty payload is valid.
        var emptyEncoded = MuHelperBlobCodec.Encode([]);
        Assert.Multiple(() =>
        {
            Assert.That(MuHelperBlobCodec.TryDecode(emptyEncoded, out var emptyDecoded), Is.True);
            Assert.That(emptyDecoded, Is.Empty);
        });

        // Oversized encode throws.
        Assert.Throws<ArgumentOutOfRangeException>(() => MuHelperBlobCodec.Encode(new byte[MuHelperBlobCodec.MaxPayloadBytes + 1]));

        // Bad magic, bad version, truncated header, truncated payload all fail cleanly.
        var badMagic = (byte[])encoded.Clone();
        badMagic[0] = (byte)'X';
        var badVersion = (byte[])encoded.Clone();
        badVersion[2] = 99;
        var truncatedPayload = encoded[..^1];
        Assert.Multiple(() =>
        {
            Assert.That(MuHelperBlobCodec.TryDecode([], out _), Is.False);
            Assert.That(MuHelperBlobCodec.TryDecode(badMagic, out _), Is.False);
            Assert.That(MuHelperBlobCodec.TryDecode(badVersion, out _), Is.False);
            Assert.That(MuHelperBlobCodec.TryDecode(truncatedPayload, out _), Is.False);
        });
    }

    /// <summary>MuHelperFeaturePolicy enforces Disabled, Free, Vip, HigherVip, global enable, and host switch gates.</summary>
    [TestCase(AutoPlayFeatureMode.Disabled, 0, true, false)]
    [TestCase(AutoPlayFeatureMode.Disabled, 5, true, false)]
    [TestCase(AutoPlayFeatureMode.Free, 0, true, true)]
    [TestCase(AutoPlayFeatureMode.Free, 0, false, false)]
    [TestCase(AutoPlayFeatureMode.Vip, 0, true, false)]
    [TestCase(AutoPlayFeatureMode.Vip, 1, true, true)]
    [TestCase(AutoPlayFeatureMode.HigherVip, 1, true, false)]
    [TestCase(AutoPlayFeatureMode.HigherVip, 2, true, true)]
    public void MuHelperFeaturePolicyEnforcesModesAndVipTiers(AutoPlayFeatureMode mode, int vip, bool enabled, bool expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(MuHelperFeaturePolicy.IsAllowed(mode, vip, enabled), Is.EqualTo(expected));
            Assert.That(MuHelperFeaturePolicy.IsAllowed(mode, hostAllowed: false, vip, enabled), Is.False);
            Assert.That(MuHelperFeaturePolicy.IsAllowed(mode, hostAllowed: true, vip, enabled), Is.EqualTo(expected));
        });
    }

    /// <summary>UltimateAutoPlayConfiguration.Clamp bounds hunting range and daily limit minutes.</summary>
    [Test]
    public void UltimateAutoPlayConfigurationClampsValues()
    {
        var raw = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AllowAutoReset = true,
            AllowReturnSummary = false,
            HuntingRange = 99,
            DailyLimitMinutes = -5,
        };
        var clamped = raw.Clamp();
        Assert.Multiple(() =>
        {
            Assert.That(clamped.Enabled, Is.True);
            Assert.That(clamped.AllowAutoReset, Is.True);
            Assert.That(clamped.AllowReturnSummary, Is.False);
            Assert.That(clamped.HuntingRange, Is.EqualTo(UltimateAutoPlayConfiguration.MaxHuntingRange));
            Assert.That(clamped.DailyLimitMinutes, Is.Zero);
        });
    }
}
