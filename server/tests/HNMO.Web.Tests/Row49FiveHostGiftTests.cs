// <copyright file="Row49FiveHostGiftTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Regression tests for Row 49: separate signed <c>referralPlayers</c> field (max 25) raises only free linked hosts;
/// <c>PlayerLimit</c> remains a lower-only cap so developer computers (<c>1,000,000</c>) without a licence stay at 10.
/// </summary>
[TestFixture]
public class Row49FiveHostGiftTests
{
    /// <summary>Verifies every Row 49 player-limit case through both BoundForHostWithRules and CommunityPlayerLimit.</summary>
    [Test]
    public void ReferralPlayers_EnforcesSeparateCapAndNeverOpensDeveloperLimit()
    {
        var now = DateTimeOffset.UtcNow;
        var linkedNoGift = new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now);
        var linkedFiveHosts = new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            nowUtc: now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), ReferralPlayers: 25));
        var linkedOversized = new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            nowUtc: now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), ReferralPlayers: 999));
        var devWithoutLicence = new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            nowUtc: now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 1_000_000, ReferralPlayers: null));
        var offlineWithGift = new HostFeatureRules(
            isLinked: false,
            noticeEndsUtc: null,
            nowUtc: now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), ReferralPlayers: 25));

        // 4 hosts (no gift) -> 10
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, linkedNoGift), Is.EqualTo(10));
        Assert.That(ServerPlanText.CommunityPlayerLimit(linkedNoGift), Is.EqualTo(10));

        // 5 hosts (referralPlayers = 25) -> 25
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, linkedFiveHosts), Is.EqualTo(25));
        Assert.That(ServerPlanText.CommunityPlayerLimit(linkedFiveHosts), Is.EqualTo(25));

        // Never above 25 even if a policy sends 999
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, linkedOversized), Is.EqualTo(25));
        Assert.That(ServerPlanText.CommunityPlayerLimit(linkedOversized), Is.EqualTo(25));

        // Developer computer without a licence (PlayerLimit = 1,000,000, no referralPlayers) MUST stay at 10!
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, devWithoutLicence), Is.EqualTo(10));
        Assert.That(ServerPlanText.CommunityPlayerLimit(devWithoutLicence), Is.EqualTo(10));

        // Back to 4 hosts (null) -> 10
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, linkedNoGift), Is.EqualTo(10));

        // Missing / expired / changed answer (null rules) -> 10
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, null), Is.EqualTo(10));
        Assert.That(ServerPlanText.CommunityPlayerLimit(null), Is.EqualTo(10));

        // Offline host never raised by referralPlayers (stays at DefaultOfflinePlayerLimit = 3)
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, offlineWithGift), Is.EqualTo(3));

        // Paid plan (hasEntitlement = true) unchanged (including paid plan below 25, e.g. 15!)
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(50, hasEntitlement: true, linkedFiveHosts), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(15, hasEntitlement: true, linkedFiveHosts), Is.EqualTo(15));
        Assert.That(ServerPlanText.CommunityPlayerLimit(linkedFiveHosts, fallback: 15, hasEntitlement: true), Is.EqualTo(15));
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(50, hasEntitlement: true, linkedNoGift), Is.EqualTo(50));

        // Explicit owner lower limit (e.g. 5) must NOT be raised by referralPlayers=25
        var ownerLowered = new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            nowUtc: now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 5, ReferralPlayers: 25));
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, ownerLowered, HNMO.Security.Core.EntitlementReason.NoLicence), Is.EqualTo(5));
        Assert.That(ServerPlanText.CommunityPlayerLimit(ownerLowered), Is.EqualTo(5));

        // PackageChanged (tampered/failed package check) must NOT receive referralPlayers=25
        Assert.That(LicensedPlayerLimit.BoundForHostWithRules(10, hasEntitlement: false, linkedFiveHosts, HNMO.Security.Core.EntitlementReason.PackageChanged), Is.EqualTo(10));
    }
}
