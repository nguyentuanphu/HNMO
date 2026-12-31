// <copyright file="UpdateChannelPolicyEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="UpdateChannelPolicyEvaluator"/> (<c>HVR-110-CANARY-CHANNEL-CLIENT</c>).
/// </summary>
[TestFixture]
public sealed class UpdateChannelPolicyEvaluatorTests
{
    private static readonly string ValidSha = new('a', 64);

    /// <summary>Verifies Stable/Canary selection, unsigned/downgrade refusal, rollback override, and clean Canary opt-out.</summary>
    [Test]
    public void Evaluate_CoversChannelSelectionUnsignedDowngradeAndCanaryOptOut()
    {
        // 1. Unsigned pack refused
        var unsignedRes = UpdateChannelPolicyEvaluator.Evaluate(new UpdateChannelEvaluationInput(
            UpdateChannel.Stable,
            "1.0.9",
            new HubReleaseManifestEntry("1.1.0", UpdateChannel.Stable, ValidSha, false)));
        Assert.That(unsignedRes.ShouldApplyUpdate, Is.False);
        Assert.That(unsignedRes.RejectionReasonEn, Does.Contain("unsigned"));

        // 2. Canary opt-in accepts signed Canary build
        var canaryRes = UpdateChannelPolicyEvaluator.Evaluate(new UpdateChannelEvaluationInput(
            UpdateChannel.Canary,
            "1.0.9",
            new HubReleaseManifestEntry("1.1.0-canary.1", UpdateChannel.Canary, ValidSha, true)));
        Assert.That(canaryRes.ShouldApplyUpdate, Is.True);
        Assert.That(canaryRes.StatusMessageVi, Does.Contain("Đang dùng kênh thử nghiệm (Canary)"));

        // 3. Canary opt-out back to Stable refuses lower Stable build cleanly without corrupting state, then accepts next Stable >= current
        var optOutWait = UpdateChannelPolicyEvaluator.Evaluate(new UpdateChannelEvaluationInput(
            UpdateChannel.Stable,
            "1.1.0",
            new HubReleaseManifestEntry("1.0.9", UpdateChannel.Stable, ValidSha, true)));
        Assert.That(optOutWait.ShouldApplyUpdate, Is.False);
        Assert.That(optOutWait.WaitingForNextStableOnOptOut, Is.True);
        Assert.That(optOutWait.StatusMessageEn, Does.Contain("Pinned to Stable"));

        var optOutUpgrade = UpdateChannelPolicyEvaluator.Evaluate(new UpdateChannelEvaluationInput(
            UpdateChannel.Stable,
            "1.1.0",
            new HubReleaseManifestEntry("1.1.1", UpdateChannel.Stable, ValidSha, true)));
        Assert.That(optOutUpgrade.ShouldApplyUpdate, Is.True);

        // 4. Explicit rollback allows downgrade
        var rollback = UpdateChannelPolicyEvaluator.Evaluate(new UpdateChannelEvaluationInput(
            UpdateChannel.Stable,
            "1.1.0",
            new HubReleaseManifestEntry("1.0.9", UpdateChannel.Stable, ValidSha, true),
            AllowExplicitRollback: true));
        Assert.That(rollback.ShouldApplyUpdate, Is.True);
    }
}
