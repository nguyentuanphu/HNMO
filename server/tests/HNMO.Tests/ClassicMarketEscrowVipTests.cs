// <copyright file="ClassicMarketEscrowVipTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.Vip;
using NUnit.Framework;

/// <summary>
/// Unit tests for N131: Market, Escrow, and VIP Classic 0.97d opt-in switches (default OFF, unchanged on other realms).
/// </summary>
[TestFixture]
public sealed class ClassicMarketEscrowVipTests
{
    /// <summary>Classic 0.97d defaults to OFF for Market, Escrow, and VIP.</summary>
    [Test]
    public void ClassicDefaults_AreOff_AndOtherRealmsAreUnchanged()
    {
        var market = new MarketConfiguration();
        var escrow = new EscrowConfiguration { Enabled = true };
        var vip = new VipConfiguration { Enabled = true };

        Assert.Multiple(() =>
        {
            Assert.That(market.ClassicOptIn, Is.False);
            Assert.That(market.IsActiveForRealm(isClassic: true), Is.False);
            Assert.That(market.IsActiveForRealm(isClassic: false), Is.True);

            Assert.That(escrow.ClassicOptIn, Is.False);
            Assert.That(escrow.IsActiveForRealm(isClassic: true), Is.False);
            Assert.That(escrow.IsActiveForRealm(isClassic: false), Is.True);

            Assert.That(vip.ClassicOptIn, Is.False);
            Assert.That(vip.IsActiveForRealm(isClassic: true), Is.False);
            Assert.That(vip.IsActiveForRealm(isClassic: false), Is.True);
        });
    }

    /// <summary>Enabling ClassicOptIn allows each feature on Classic while keeping disabled Escrow/VIP off.</summary>
    [Test]
    public void ClassicOptInOn_AllowsEachFeature_WhenFeatureItselfIsEnabled()
    {
        var marketOn = new MarketConfiguration { ClassicOptIn = true };
        var escrowOff = new EscrowConfiguration { Enabled = false, ClassicOptIn = true };
        var escrowOn = new EscrowConfiguration { Enabled = true, ClassicOptIn = true };
        var vipOff = new VipConfiguration { Enabled = false, ClassicOptIn = true };
        var vipOn = new VipConfiguration { Enabled = true, ClassicOptIn = true };

        Assert.Multiple(() =>
        {
            Assert.That(marketOn.IsActiveForRealm(isClassic: true), Is.True);
            Assert.That(escrowOff.IsActiveForRealm(isClassic: true), Is.False);
            Assert.That(escrowOn.IsActiveForRealm(isClassic: true), Is.True);
            Assert.That(vipOff.IsActiveForRealm(isClassic: true), Is.False);
            Assert.That(vipOn.IsActiveForRealm(isClassic: true), Is.True);
        });
    }

    /// <summary>VIP explicitly reports benefits unavailable in Classic 0.97d.</summary>
    [Test]
    public void VipUnavailableBenefitsInClassic_NamesCashShopAndLaterSeasonFeatures()
    {
        var unavailable = VipConfiguration.GetUnavailableBenefitsInClassic();
        Assert.That(unavailable, Does.Contain("VipLevel.DailyCoins"));
        Assert.That(unavailable, Does.Contain("ResetVipOptions.CoinsDiscountPercent"));
        Assert.That(unavailable, Does.Contain("ResetVipOptions.AppliesToRelife"));
        Assert.That(unavailable, Does.Contain("MultiVaultConfiguration.VipExtraVaults"));
        Assert.That(unavailable, Does.Contain("MuHelperConfiguration.VipMinLevel"));
    }

    /// <summary>On Classic with VIP off, LiveSessionFacts.GetVipLevel returns 0 even when the account holds Stats.IsVip.</summary>
    [Test]
    public void LiveSessionFacts_GetVipLevel_ReturnsZeroOnClassicWhenOptInIsOff()
    {
        var previous = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = true;
            var account = new HNMO.Persistence.BasicModel.Account { LoginName = "vip-classic-test" };
            account.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.IsVip, 2));

            var vipOff = new VipConfiguration { Enabled = true, ClassicOptIn = false };
            var vipOn = new VipConfiguration { Enabled = true, ClassicOptIn = true };

            Assert.Multiple(() =>
            {
                Assert.That(LiveSessionFacts.GetVipLevel(null, account, account.LoginName, DateTime.UtcNow), Is.EqualTo(0));
                Assert.That(LiveSessionFacts.GetVipLevel(vipOff, account, account.LoginName, DateTime.UtcNow), Is.EqualTo(0));
                Assert.That(LiveSessionFacts.GetVipLevel(vipOn, account, account.LoginName, DateTime.UtcNow), Is.EqualTo(2));
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = previous;
        }
    }

    /// <summary>One-time Classic migration: used before stays on, never used stays off, host turning off later stays off on restart.</summary>
    [Test]
    public void ClassicOptInMigration_RunsOnce_AndNeverOverridesHostAfterwards()
    {
        var marketUsed = new MarketConfiguration();
        var marketUnused = new MarketConfiguration();
        var escrowUsed = new EscrowConfiguration { Enabled = true };
        var vipUsed = new VipConfiguration { Enabled = true };

        Assert.Multiple(() =>
        {
            Assert.That(ClassicOptInMigration.ApplyOnce(marketUsed, isClassic: true, hasActiveUse: true), Is.True);
            Assert.That(marketUsed.ClassicOptIn, Is.True);
            Assert.That(marketUsed.ClassicOptInMigrated, Is.True);

            Assert.That(ClassicOptInMigration.ApplyOnce(marketUnused, isClassic: true, hasActiveUse: false), Is.True);
            Assert.That(marketUnused.ClassicOptIn, Is.False);
            Assert.That(marketUnused.ClassicOptInMigrated, Is.True);

            // Host switches off later: second startup MUST keep it off.
            marketUsed.ClassicOptIn = false;
            Assert.That(ClassicOptInMigration.ApplyOnce(marketUsed, isClassic: true, hasActiveUse: true), Is.False);
            Assert.That(marketUsed.ClassicOptIn, Is.False);

            // Non-Classic is untouched.
            var marketOther = new MarketConfiguration();
            Assert.That(ClassicOptInMigration.ApplyOnce(marketOther, isClassic: false, hasActiveUse: true), Is.False);
            Assert.That(marketOther.ClassicOptInMigrated, Is.False);

            Assert.That(ClassicOptInMigration.ApplyOnce(escrowUsed, isClassic: true, hasActiveUse: true), Is.True);
            Assert.That(escrowUsed.ClassicOptIn, Is.True);

            Assert.That(ClassicOptInMigration.ApplyOnce(vipUsed, isClassic: true, hasActiveUse: true), Is.True);
            Assert.That(vipUsed.ClassicOptIn, Is.True);
        });
    }

    /// <summary>While closing, ClosedForPlayer keeps the Market window visible for players with a listing and hides it for others.</summary>
    [Test]
    public void ClosedForPlayer_HasSomethingIn_KeepsListingOwnerAndExcludesOthers()
    {
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-mkt-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = MarketStore.Open(tempFile);
            store.Mutate(d =>
            {
                d.Listings.Add(new MarketListing
                {
                    Id = "lst-1",
                    SellerLogin = "seller1",
                    Item = new MarketItemSnapshot { NameEn = "Sword", NameVi = "Kiem" },
                    Currency = MarketCurrency.WCoinC,
                    Price = 100,
                    ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
                });
                return (true, true);
            });
            var engine = new MarketEngine(new MarketConfiguration { FileName = tempFile }, store, enabled: true);

            Assert.Multiple(() =>
            {
                Assert.That(HNMO.GameLogic.PlugIns.SeasonNineSystems.ClosedForPlayer.HasSomethingIn(engine, "seller1"), Is.True);
                Assert.That(HNMO.GameLogic.PlugIns.SeasonNineSystems.ClosedForPlayer.HasSomethingIn(engine, "other"), Is.False);
            });
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    /// <summary>When the host saves VIP/Market/Escrow with ClassicOptIn off, ClassicOptInMigrated = true keeps it off on restart even with active use.</summary>
    [Test]
    public void HostSave_WithClassicOptInOff_SetsMigrated_AndStaysOffAfterRestart()
    {
        var vip = new VipConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = true };
        var market = new MarketConfiguration { ClassicOptIn = false, ClassicOptInMigrated = true };
        var escrow = new EscrowConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = true };

        Assert.Multiple(() =>
        {
            Assert.That(ClassicOptInMigration.ApplyOnce(vip, isClassic: true, hasActiveUse: true), Is.False);
            Assert.That(vip.ClassicOptIn, Is.False);

            Assert.That(ClassicOptInMigration.ApplyOnce(market, isClassic: true, hasActiveUse: true), Is.False);
            Assert.That(market.ClassicOptIn, Is.False);

            Assert.That(ClassicOptInMigration.ApplyOnce(escrow, isClassic: true, hasActiveUse: true), Is.False);
            Assert.That(escrow.ClassicOptIn, Is.False);
        });
    }
}
