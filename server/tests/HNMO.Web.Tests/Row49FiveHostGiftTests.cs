// <copyright file="Row49FiveHostGiftTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Regression tests for Row 49: the 5-host referral gift on the host side.</summary>
[TestFixture]
public class Row49FiveHostGiftTests
{
    private static HostReferralCardState BuildState(int qualifiedHosts, bool enabled = true)
        => new(
            SchemaVersion: 1,
            MasterSwitch: new ReferralMasterSwitch(HostReferralValidator.FeatureId, "referral", DefaultEnabled: false, Enabled: enabled, FailClosedWhenPolicyInvalid: true, Revision: 1),
            ReferralCode: "HNMO1234",
            QualifiedHostsCount: qualifiedHosts,
            MonthlyQualificationsRemaining: 5,
            Milestones:
            [
                new("tier_1_brand_and_hd", 1, "brand_hd_host", new("Brand & HD", "Thương hiệu & HD"), ["custom-branding"]),
                new("tier_3_engagement_early_access", 3, "engagement_pioneer", new("Engagement", "Tương tác"), ["engagement:daily-quests-pass"]),
                new("tier_5_ai_transmog_scale", 5, "ai_scale_host", new("AI GM + Transmog", "AI GM + Transmog"), ["hub-pro-ai-gm-assistant", "cosmetic-transmog-wardrobe", "free-cap-25-players-2-seasons"], RaisedFreePlayerCap: 25, RaisedFreeSeasonCap: 2),
                new("tier_10_partner", 10, "partner", new("Partner", "Đối tác"), ["featured-listing"]),
            ],
            Invariants: new ReferralProgramInvariants(
                NoCashPayouts: true,
                NoPricingInContract: true,
                EnforceFeatureGates: true,
                NoRegularPolling: true,
                ClassicAutoPlayRemainsLockedOff: true,
                ZeroGitHubLinksInUi: true));

    /// <summary>Verifies the 5-host gift stays locked below 5 qualified hosts or when Hub switch is OFF.</summary>
    [Test]
    public void GetUnlockedFiveHostGift_FailsClosedWhenBelowFiveOrDisabled()
    {
        Assert.That(HostReferralValidator.GetUnlockedFiveHostGift(BuildState(4)), Is.Null);
        Assert.That(HostReferralValidator.GetUnlockedFiveHostGift(BuildState(5, enabled: false)), Is.Null);
        Assert.That(HostReferralValidator.GetUnlockedFiveHostGift(null), Is.Null);
    }

    /// <summary>Verifies the 5-host gift unlocks at 5 qualified hosts with raised 25-player / 2-season caps.</summary>
    [Test]
    public void GetUnlockedFiveHostGift_UnlocksAtFiveWithRaisedCaps()
    {
        var gift = HostReferralValidator.GetUnlockedFiveHostGift(BuildState(5));
        Assert.That(gift, Is.Not.Null);
        Assert.That(gift!.RequiredQualifiedHosts, Is.EqualTo(5));
        Assert.That(gift.RaisedFreePlayerCap, Is.EqualTo(25));
        Assert.That(gift.RaisedFreeSeasonCap, Is.EqualTo(2));
        Assert.That(gift.Unlocks, Does.Contain("hub-pro-ai-gm-assistant"));
        Assert.That(gift.Unlocks, Does.Contain("cosmetic-transmog-wardrobe"));
    }
}
