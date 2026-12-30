// <copyright file="CrossHostVenueBootstrapValidatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="CrossHostVenueBootstrapValidator"/> (<c>HVR-110-VENUE-MODE-BOOTSTRAP</c>).
/// </summary>
[TestFixture]
public sealed class CrossHostVenueBootstrapValidatorTests
{
    private static readonly string ValidPubKeyBase64 = new string('A', 43) + "=";

    /// <summary>Verifies default-off fail-closed, private-key rejection, isolated DB check, and equalized vs capped_open clamping.</summary>
    [Test]
    public void Validate_EnforcesDefaultOffRejectsPrivateKeysAndClampsStats()
    {
        // 1. Default-off gate refuses venue startup
        var offResult = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            CrossHostVenueGateConfig.CreateDefaultOff(),
            ValidPubKeyBase64,
            IsIsolatedArenaDb: true,
            "equalized",
            null));
        Assert.That(offResult.CanStartVenue, Is.False);

        // 2. Private key material explicitly rejected
        var openGate = new CrossHostVenueGateConfig(true, "pilot", true, true, true);
        string fakePrivPem = "-----BEGIN " + "PRIVATE KEY-----MC4CAQAwBQYDK2VwBCIEIA==";
        var privRejected = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            openGate,
            fakePrivPem,
            IsIsolatedArenaDb: true,
            "equalized",
            null));
        Assert.That(privRejected.CanStartVenue, Is.False);
        Assert.That(privRejected.ErrorsEn, Has.Some.Contains("private key"));

        // 3. Non-isolated DB rejected
        var nonIsolated = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            openGate,
            ValidPubKeyBase64,
            IsIsolatedArenaDb: false,
            "equalized",
            null));
        Assert.That(nonIsolated.CanStartVenue, Is.False);

        // 4. Valid equalized + capped_open clamping
        var eq = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            openGate,
            ValidPubKeyBase64,
            IsIsolatedArenaDb: true,
            "equalized",
            null));
        Assert.That(eq.CanStartVenue, Is.True);
        Assert.That(CrossHostVenueBootstrapValidator.NormalizeStatsForVenue(50000, "equalized"), Is.EqualTo(CrossHostVenueBootstrapValidator.EqualizedNormalizedTotalStats));

        var capped = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            openGate,
            ValidPubKeyBase64,
            IsIsolatedArenaDb: true,
            "capped_open",
            CappedOpenMaxTotalStats: 12000));
        Assert.That(capped.CanStartVenue, Is.True);
        Assert.That(capped.EffectiveMaxConcurrentVenuePlayers, Is.EqualTo(CrossHostVenueBootstrapValidator.DefaultMaxConcurrentVenuePlayers));

        // 5. Anti-spam maxConcurrentVenuePlayers capacity cap (2..500)
        var invalidCap = CrossHostVenueBootstrapValidator.Validate(new CrossHostVenueBootstrapConfig(
            openGate,
            ValidPubKeyBase64,
            IsIsolatedArenaDb: true,
            "equalized",
            null,
            MaxConcurrentVenuePlayers: 0));
        Assert.That(invalidCap.CanStartVenue, Is.False);
        Assert.That(invalidCap.ErrorsEn, Has.Some.Contains("maxConcurrentVenuePlayers"));

        Assert.That(CrossHostVenueBootstrapValidator.IsVenueAtCapacity(49, 50), Is.False);
        Assert.That(CrossHostVenueBootstrapValidator.IsVenueAtCapacity(50, 50), Is.True);
        Assert.That(capped.EffectiveMaxTotalStats, Is.EqualTo(12000));
        Assert.That(CrossHostVenueBootstrapValidator.NormalizeStatsForVenue(50000, "capped_open", 12000), Is.EqualTo(12000));
        Assert.That(CrossHostVenueBootstrapValidator.NormalizeStatsForVenue(5000, "capped_open", 12000), Is.EqualTo(5000));
    }
}
