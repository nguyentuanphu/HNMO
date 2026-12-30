// <copyright file="PriceBandAndLeaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.Interfaces;

/// <summary>Unit tests for <see cref="PriceBandEvaluator"/> and <see cref="CapabilityLeaseVerifier"/>.</summary>
[TestFixture]
internal sealed class PriceBandAndLeaseTests
{
    /// <summary>Price-band options default to disabled and disable Classic even when enabled.</summary>
    [Test]
    public void PriceBandOptionsSeasonGateMatchesContract()
    {
        var defaults = new PriceBandOptions();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.False);
            Assert.That(defaults.IsEnabledForSeason("s6"), Is.False);
            Assert.That(defaults.IsEnabledForSeason("classic"), Is.False);
        });

        var enabled = new PriceBandOptions(Enabled: true);
        Assert.Multiple(() =>
        {
            Assert.That(enabled.IsEnabledForSeason("s6"), Is.True);
            Assert.That(enabled.IsEnabledForSeason("s9"), Is.True);
            Assert.That(enabled.IsEnabledForSeason("arena"), Is.True);
            Assert.That(enabled.IsEnabledForSeason("classic"), Is.False);
        });
    }

    /// <summary>Verifies exact band boundaries (&lt;85%, 85%, 97%, 125%, 126%, 200%, 201%), fee math, and anomalous flags.</summary>
    /// <param name="proposedPrice">Proposed price relative to median 100.</param>
    /// <param name="expectedBand">Expected band.</param>
    /// <param name="expectedFeeRate">Expected fee fraction.</param>
    /// <param name="expectedAnomalous">Expected anomaly flag.</param>
    [TestCase(84, PriceBand.BelowBand, 0.05, true)]
    [TestCase(85, PriceBand.Normal, 0.02, false)]
    [TestCase(97, PriceBand.Normal, 0.02, false)]
    [TestCase(125, PriceBand.Normal, 0.02, false)]
    [TestCase(126, PriceBand.Elevated, 0.08, true)]
    [TestCase(200, PriceBand.Elevated, 0.08, true)]
    [TestCase(201, PriceBand.Spike, 0.15, true)]
    public void PriceBandBoundariesClassifyCorrectly(long proposedPrice, PriceBand expectedBand, double expectedFeeRate, bool expectedAnomalous)
    {
        var evaluator = new PriceBandEvaluator();
        var options = new PriceBandOptions(Enabled: true, MinimumSamples: 5, WindowSize: 10);
        long[] history = [100, 100, 100, 100, 100];

        var result = evaluator.Evaluate(proposedPrice, history, options);
        var expectedFee = (long)decimal.Round(proposedPrice * (decimal)expectedFeeRate, 0, MidpointRounding.AwayFromZero);

        Assert.Multiple(() =>
        {
            Assert.That(result.Band, Is.EqualTo(expectedBand));
            Assert.That(result.MedianPrice, Is.EqualTo(100m));
            Assert.That(result.FeeRate, Is.EqualTo((decimal)expectedFeeRate));
            Assert.That(result.FeeAmount, Is.EqualTo(expectedFee));
            Assert.That(result.NetAmount, Is.EqualTo(proposedPrice - expectedFee));
            Assert.That(result.IsAnomalous, Is.EqualTo(expectedAnomalous));
        });
    }

    /// <summary>Verifies odd and even median calculation, non-positive sample filtering, window cap, and insufficient history.</summary>
    [Test]
    public void PriceBandMedianWindowAndFilteringWork()
    {
        var evaluator = new PriceBandEvaluator();
        var options = new PriceBandOptions(Enabled: true, MinimumSamples: 4, WindowSize: 4);

        // Even median over latest 4 positive samples [100, 120, 140, 200] -> (120+140)/2 = 130 (older 9999 and non-positive values ignored).
        var even = evaluator.Evaluate(130, [9999, -50, 0, 100, 140, 0, 120, 200], options);
        Assert.Multiple(() =>
        {
            Assert.That(even.MedianPrice, Is.EqualTo(130m));
            Assert.That(even.Band, Is.EqualTo(PriceBand.Normal));
            Assert.That(even.Ratio, Is.EqualTo(1m));
        });

        // Odd median over [10, 20, 50] -> 20.
        var odd = evaluator.Evaluate(20, [10, 50, 20], new PriceBandOptions(Enabled: true, MinimumSamples: 3, WindowSize: 10));
        Assert.That(odd.MedianPrice, Is.EqualTo(20m));

        // Fewer than MinimumSamples -> InsufficientHistory.
        var insufficient = evaluator.Evaluate(500, [100, 200, 0], options);
        Assert.Multiple(() =>
        {
            Assert.That(insufficient.Band, Is.EqualTo(PriceBand.InsufficientHistory));
            Assert.That(insufficient.MedianPrice, Is.EqualTo(0m));
            Assert.That(insufficient.IsAnomalous, Is.False);
            Assert.That(insufficient.FeeAmount + insufficient.NetAmount, Is.EqualTo(500));
        });

        // Overflow-safe large prices.
        var maxEval = evaluator.Evaluate(long.MaxValue, [long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue], options);
        Assert.Multiple(() =>
        {
            Assert.That(maxEval.Band, Is.EqualTo(PriceBand.Normal));
            Assert.That(maxEval.FeeAmount + maxEval.NetAmount, Is.EqualTo(long.MaxValue));
        });
    }

    /// <summary>Verifies valid lease, invalid signature, expired lease, replayed nonce, host mismatch, disallowed realm, and nonce pruning.</summary>
    [Test]
    public void CapabilityLeaseVerifierEnforcesAllChecks()
    {
        var now = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var validSig = new byte[] { 1, 2, 3, 4 };
        var verifier = new CapabilityLeaseVerifier(
            (payload, sig) => sig.Span.SequenceEqual(validSig),
            clock,
            maximumTrackedNonces: 3);

        byte[] BuildPayload(string hostId, string[] realms, DateTimeOffset exp, string nonce, string planTier = "pro")
            => JsonSerializer.SerializeToUtf8Bytes(new { hostId, allowedRealms = realms, planTier, expUtc = exp, nonce });

        var goodPayload = BuildPayload("host-a", ["s6", "s9"], now.AddMinutes(5), "nonce-1");

        // Invalid format (empty signature / malformed JSON).
        Assert.That(verifier.Verify(goodPayload, [], "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.InvalidFormat));
        Assert.That(verifier.Verify("{bad"u8, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.InvalidFormat));

        // Invalid signature.
        Assert.That(verifier.Verify(goodPayload, new byte[] { 9, 9 }, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.InvalidSignature));

        // Expired lease.
        var expiredPayload = BuildPayload("host-a", ["s6"], now, "nonce-exp");
        Assert.That(verifier.Verify(expiredPayload, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Expired));

        // Host mismatch (ordinal).
        Assert.That(verifier.Verify(goodPayload, validSig, "HOST-A", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.HostMismatch));

        // Disallowed realm.
        Assert.That(verifier.Verify(goodPayload, validSig, "host-a", "classic").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.RealmNotAllowed));

        // Valid lease (case-insensitive realm match) on S9.
        var ok = verifier.Verify(goodPayload, validSig, "host-a", "S9");
        Assert.Multiple(() =>
        {
            Assert.That(ok.Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Valid));
            Assert.That(ok.Claims?.PlanTier, Is.EqualTo("pro"));
        });

        // Re-verifying the same active lease across seasons (S6 after S9) is accepted.
        Assert.That(verifier.Verify(goodPayload, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Valid));

        // Re-verifying the exact same active lease on the same realm (case-insensitive) is accepted.
        Assert.That(verifier.Verify(goodPayload, validSig, "host-a", "s9").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Valid));

        // Different lease reusing the same (host, realm, nonce) is rejected as ReplayedNonce.
        var differentLeaseSameNonce = BuildPayload("host-a", ["s6", "s9"], now.AddMinutes(5), "nonce-1", planTier: "enterprise");
        Assert.That(verifier.Verify(differentLeaseSameNonce, validSig, "host-a", "s9").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.ReplayedNonce));

        // Fill remaining slot (cap 3: (host-a,S9,nonce-1), (host-a,s6,nonce-1), (host-a,s6,nonce-2)); 4th entry rejected fail-closed until expiry prunes them.
        var payload2 = BuildPayload("host-a", ["s6"], now.AddMinutes(5), "nonce-2");
        var payload3 = BuildPayload("host-a", ["s6"], now.AddMinutes(10), "nonce-3");
        Assert.That(verifier.Verify(payload2, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Valid));
        Assert.That(verifier.Verify(payload3, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.ReplayedNonce));

        // Advance past expiry of nonce-1 and nonce-2 -> pruned, nonce-3 now accepted.
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.That(verifier.Verify(payload3, validSig, "host-a", "s6").Status, Is.EqualTo(CapabilityLeaseVerificationStatus.Valid));
    }

    private sealed class FixedTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }
}
