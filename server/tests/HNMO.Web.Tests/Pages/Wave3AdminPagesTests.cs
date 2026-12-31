// <copyright file="Wave3AdminPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using Bunit;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Unit and component tests for <see cref="CrossHostArenaOptInService"/>, <see cref="CrossHostArenaOptIn"/>,
/// <see cref="CustomServerBrandingService"/>, and <see cref="CustomBrandingEditor"/> (<c>1.1.0</c> Wave 3).
/// </summary>
[TestFixture]
public sealed class Wave3AdminPagesTests
{
    private string _tempDir = null!;
    private string _crossHostPath = null!;
    private string _brandingPath = null!;

    /// <summary>Creates isolated temporary paths per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-wave3-admin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._crossHostPath = Path.Combine(this._tempDir, "cross-host-arena-opt-in.json");
        this._brandingPath = Path.Combine(this._tempDir, "custom-server-branding.json");
    }

    /// <summary>Cleans up temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Cross-Host Arena Opt-In is hidden fail-closed when Hub switch is OFF, and blocked when Google is unlinked.</summary>
    [Test]
    public void CrossHostArenaIsHiddenWhenHubOffAndBlockedWhenGoogleUnlinked()
    {
        var hubOff = new CrossHostArenaOptInService(this._crossHostPath, () => false, () => true);
        Assert.That(hubOff.TrySaveOptIn(true, true, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(hubOff);
            var cut = ctx.Render<CrossHostArenaOptIn>();
            Assert.That(cut.FindAll("#cross-host-arena-page"), Is.Empty);
        }

        var unlinked = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => false);
        Assert.That(unlinked.TrySaveOptIn(true, true, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(unlinked);
            var cut = ctx.Render<CrossHostArenaOptIn>();
            Assert.That(cut.Find("#cross-host-google-required"), Is.Not.Null);
            Assert.That(cut.FindAll("#cross-host-disclaimer-box"), Is.Empty);
        }
    }

    /// <summary>Cross-Host Arena requires 3-point disclaimer checkbox consent and persists version and UTC timestamp.</summary>
    [Test]
    public void CrossHostArenaRequiresDisclaimerConsentAndPersistsVersionAndTimestamp()
    {
        var stamp = new DateTimeOffset(2026, 12, 30, 5, 45, 0, TimeSpan.Zero);
        var service = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => stamp);

        Assert.That(service.TrySaveOptIn(optIn: true, disclaimerAccepted: false, out var err, isVi: false), Is.False);
        Assert.That(err, Does.Contain("3-point"));

        Assert.That(service.TrySaveOptIn(optIn: true, disclaimerAccepted: true, out var okErr, isVi: true), Is.True);
        Assert.That(okErr, Is.Null);

        var reloaded = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true, () => stamp);
        var state = reloaded.LoadState();
        Assert.Multiple(() =>
        {
            Assert.That(state.OptedIn, Is.True);
            Assert.That(state.DisclaimerAccepted, Is.True);
            Assert.That(state.DisclaimerVersion, Is.EqualTo(CrossHostArenaOptInService.HostDisclaimerVersion));
            Assert.That(state.DisclaimerAcceptedAtUtc, Is.EqualTo(stamp));
        });

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(reloaded);
            var cut = ctx.Render<CrossHostArenaOptIn>();
            Assert.That(cut.Find("#cross-host-consent-stamp").TextContent, Does.Contain(CrossHostArenaOptInService.HostDisclaimerVersion));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>Custom Server Branding Editor shows locked preview when Referral Milestone 1 is inactive and unlocks when active.</summary>
    [Test]
    public void CustomBrandingShowsLockedPreviewWhenLockedAndSavesWhenMilestone1Unlocked()
    {
        var lockedService = new CustomServerBrandingService(this._brandingPath, () => false);
        Assert.That(lockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings { GameName = "Saigon MU" }, out _), Is.False);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(lockedService);
            var cut = ctx.Render<CustomBrandingEditor>();
            Assert.That(cut.Find("#custom-branding-locked-preview"), Is.Not.Null);
            Assert.That(cut.Find("#custom-brand-save-btn").HasAttribute("disabled"), Is.True);
        }

        var now = new DateTimeOffset(2026, 12, 30, 5, 45, 0, TimeSpan.Zero);
        var validPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [CustomServerBrandingService.ReferralMilestone1FeatureId],
            DisabledFeatures: [],
            Revision: 12,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");

        Assert.That(CustomServerBrandingService.IsMilestone1Unlocked(validPolicy, now), Is.True);

        var unlockedService = new CustomServerBrandingService(this._brandingPath, () => CustomServerBrandingService.IsMilestone1Unlocked(validPolicy, now), () => now);
        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "Saigon MU",
            LogoUrl = "http://insecure.example/logo.png",
        }, out _), Is.False);

        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "Saigon MU",
            LogoUrl = "https://cdn.example.com/logo.png",
            IconUrl = "/images/icon.png",
            BackgroundUrl = "https://cdn.example.com/bg.webp",
        }, out var err), Is.True);
        Assert.That(err, Is.Null);

        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton(unlockedService);
            var cut = ctx.Render<CustomBrandingEditor>();
            Assert.That(cut.FindAll("#custom-branding-locked-preview"), Is.Empty);
            Assert.That(cut.Find("#custom-brand-save-btn").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("#custom-brand-game-name").GetAttribute("value"), Is.EqualTo("Saigon MU"));

            // Dirty-form guard & Discard/Restore reset
            cut.Find("#custom-brand-game-name").Change("Temp Unsaved MU");
            Assert.That(cut.Find("#custom-brand-dirty-badge"), Is.Not.Null);
            cut.Find("#custom-brand-discard-btn").Click();
            Assert.That(cut.FindAll("#custom-brand-dirty-badge"), Is.Empty);
            Assert.That(cut.Find("#custom-brand-game-name").GetAttribute("value"), Is.EqualTo("Saigon MU"));
        }

        // Rejects XSS/HTML chars in GameName
        Assert.That(unlockedService.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
        {
            GameName = "<script>alert(1)</script>",
        }, out _), Is.False);
    }

    /// <summary>Verifies dirty-form tracking and Discard/Restore on CrossHostArenaOptIn.</summary>
    [Test]
    public void CrossHostArenaDirtyFormGuardAndDiscardRestoreWork()
    {
        var service = new CrossHostArenaOptInService(this._crossHostPath, () => true, () => true);
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(service);

        var cut = ctx.Render<CrossHostArenaOptIn>();
        Assert.That(cut.FindAll("#cross-host-dirty-badge"), Is.Empty);

        cut.Find("#cross-host-disclaimer-check").Change(true);
        Assert.That(cut.Find("#cross-host-dirty-badge"), Is.Not.Null);

        cut.Find("#cross-host-discard-btn").Click();
        Assert.That(cut.FindAll("#cross-host-dirty-badge"), Is.Empty);
    }

    /// <summary>Verifies saved CustomServerBrandingSettings flow into HostBrandResolver when Milestone 1 is unlocked.</summary>
    [Test]
    public async Task CustomBrandingFlowsIntoHostBrandResolverWhenMilestone1Unlocked()
    {
        var now = DateTimeOffset.UtcNow;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-custom-brand-flow-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var prevStateFile = HNMO.GameLogic.DeveloperHub.StateFile;
        try
        {
            HNMO.GameLogic.DeveloperHub.StateFile = Path.Combine(tempDir, "developer-hub.json");
            var brandingPath = Path.Combine(tempDir, "custom-server-branding.json");
            var unlockedPolicy = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [HostBrandResolver.WhiteLabelFeatureId, CustomServerBrandingService.ReferralMilestone1FeatureId],
                DisabledFeatures: [],
                Revision: 12,
                IssuedAt: now.AddHours(-1),
                ExpiresAt: now.AddHours(2),
                Message: "valid");

            var service = new CustomServerBrandingService(brandingPath, () => CustomServerBrandingService.IsMilestone1Unlocked(unlockedPolicy, now), () => now);
            Assert.That(service.TrySave(new CustomServerBrandingService.CustomServerBrandingSettings
            {
                GameName = "Hanoi Classic MU",
                LogoUrl = "https://cdn.example.com/hanoi-logo.png",
                IconUrl = "https://cdn.example.com/hanoi-icon.png",
                BackgroundUrl = "https://cdn.example.com/hanoi-bg.jpg",
            }, out _), Is.True);

            var gateUnlocked = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gateUnlocked.SetupGet(g => g.CurrentPolicy).Returns(unlockedPolicy);
            gateUnlocked.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);

            var snap = await HostBrandResolver.LoadAsync(null, null, null, gateUnlocked.Object);
            Assert.That(snap.EffectiveName, Is.EqualTo("Hanoi Classic MU"));
            Assert.That(snap.WebsiteLogoUrl, Is.EqualTo("https://cdn.example.com/hanoi-logo.png"));
            Assert.That(snap.IconUrl, Is.EqualTo("https://cdn.example.com/hanoi-icon.png"));
            Assert.That(snap.BackgroundUrl, Is.EqualTo("https://cdn.example.com/hanoi-bg.jpg"));

            var lockedPolicy = unlockedPolicy with { EnabledFeatures = [HostBrandResolver.WhiteLabelFeatureId] };
            var gateLocked = new Moq.Mock<HNMO.GameLogic.IHubFeatureGate>();
            gateLocked.SetupGet(g => g.CurrentPolicy).Returns(lockedPolicy);
            gateLocked.Setup(g => g.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId)).Returns(true);

            var lockedSnap = await HostBrandResolver.LoadAsync(null, null, null, gateLocked.Object);
            Assert.That(lockedSnap.EffectiveName, Is.Not.EqualTo("Hanoi Classic MU"));
            Assert.That(lockedSnap.WebsiteLogoUrl, Is.Empty);
            Assert.That(lockedSnap.IconUrl, Is.Empty);
            Assert.That(lockedSnap.BackgroundUrl, Is.Empty);
        }
        finally
        {
            HNMO.GameLogic.DeveloperHub.StateFile = prevStateFile;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
