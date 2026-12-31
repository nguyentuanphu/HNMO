// <copyright file="HostCustomBrandingPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostCustomBrandingPolicy"/> (<c>HVR-110-W3-CUSTOM-BRANDING</c>).
/// </summary>
[TestFixture]
public sealed class HostCustomBrandingPolicyTests
{
    /// <summary>Verifies Milestone 1 unlock gate, safe-path/size/HTTPS validation, and default HNMO branding fallback.</summary>
    [Test]
    public void Evaluate_EnforcesMilestone1UnlockSafeAssetsAndDefaultFallback()
    {
        var custom = new HostCustomBrandingConfig(
            Enabled: true,
            GameName: "Dragon MU",
            LogoAsset: "https://cdn.dragonmu.example/logo.png",
            LogoBytes: 120_000,
            IconAsset: "branding/icon.ico",
            IconBytes: 32_000,
            LauncherBackgroundAsset: "https://cdn.dragonmu.example/bg.webp",
            LauncherBackgroundBytes: 500_000,
            WebBackgroundAsset: "branding/web-bg.jpg",
            WebBackgroundBytes: 400_000);

        // 1. Locked without Hub Referral Milestone 1 -> falls back cleanly to default HNMO branding
        var locked = HostCustomBrandingPolicy.Evaluate(custom, hubReferralMilestone1Unlocked: false);
        Assert.That(locked.IsValid, Is.False);
        Assert.That(locked.UsingCustomBranding, Is.False);
        Assert.That(locked.EffectiveGameName, Is.EqualTo(HostCustomBrandingPolicy.DefaultGameName));

        // 2. Unlocked with valid HTTPS / relative assets -> applies custom branding
        var unlocked = HostCustomBrandingPolicy.Evaluate(custom, hubReferralMilestone1Unlocked: true);
        Assert.That(unlocked.IsValid, Is.True);
        Assert.That(unlocked.UsingCustomBranding, Is.True);
        Assert.That(unlocked.EffectiveGameName, Is.EqualTo("Dragon MU"));

        // 3. Rejects traversal, raw IP, HTTP, and oversized assets, falling back to default branding
        var unsafeCfg = new HostCustomBrandingConfig(
            Enabled: true,
            GameName: "Bad MU",
            LogoAsset: "../secret/logo.png",
            LogoBytes: 1000,
            IconAsset: "http://127.0.0.1/icon.ico",
            IconBytes: 1000,
            LauncherBackgroundAsset: "branding/huge.png",
            LauncherBackgroundBytes: 10 * 1024 * 1024,
            WebBackgroundAsset: null,
            WebBackgroundBytes: null);
        var rejected = HostCustomBrandingPolicy.Evaluate(unsafeCfg, hubReferralMilestone1Unlocked: true);
        Assert.That(rejected.IsValid, Is.False);
        Assert.That(rejected.UsingCustomBranding, Is.False);
        Assert.That(rejected.EffectiveGameName, Is.EqualTo(HostCustomBrandingPolicy.DefaultGameName));
    }
}
