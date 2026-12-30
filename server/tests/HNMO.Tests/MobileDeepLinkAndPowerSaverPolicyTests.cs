// <copyright file="MobileDeepLinkAndPowerSaverPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="MobileDeepLinkAndPowerSaverPolicy"/> (<c>1.1.1 / 1.2</c>).
/// </summary>
[TestFixture]
public sealed class MobileDeepLinkAndPowerSaverPolicyTests
{
    /// <summary>Verifies <c>hnmo://</c> deep-link allowlist, HTTPS enforcement, raw-IP/open-redirect/credential rejection, and query stripping.</summary>
    [Test]
    public void ValidateDeepLink_EnforcesAllowlistHttpsAndAntiRedirectGuardrails()
    {
        var allowed = new[] { "hnmo.au" };

        // 1. Valid HTTPS connect deep link strips unrecognized query params
        var ok = MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink(
            "hnmo://connect?host=https://play.hnmo.au/login&realm=s6&junk=123",
            allowed);
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.Route, Is.EqualTo("connect"));
        Assert.That(ok.SanitizedTargetHostUrl, Is.EqualTo("https://play.hnmo.au"));
        Assert.That(ok.RequiresUserBookmarkConfirmation, Is.False);
        Assert.That(ok.KeptQueryParams.ContainsKey("junk"), Is.False);

        // 2. Host outside allowedHostSuffixes requires explicit user confirmation
        var external = MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink(
            "hnmo://connect?host=https://community.example.com",
            allowed);
        Assert.That(external.IsValid, Is.True);
        Assert.That(external.RequiresUserBookmarkConfirmation, Is.True);

        // 3. Reject raw IP, HTTP, embedded credentials, open redirect, and unknown route
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("hnmo://connect?host=https://127.0.0.1:8080").IsValid, Is.False);
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("hnmo://connect?host=http://play.hnmo.au").IsValid, Is.False);
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("hnmo://connect?host=https://user:pass@play.hnmo.au").IsValid, Is.False);
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("hnmo://connect?host=https://play.hnmo.au&redirect=https://evil.test").IsValid, Is.False);
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("hnmo://admin-exec?host=https://play.hnmo.au").IsValid, Is.False);
        Assert.That(MobileDeepLinkAndPowerSaverPolicy.ValidateDeepLink("https://play.hnmo.au").IsValid, Is.False);
    }

    /// <summary>Verifies Classic 0.97d AutoPlay Power Saver stays locked OFF and FPS/dim/unlock bounds are enforced.</summary>
    [Test]
    public void ValidatePowerSaverPolicy_LocksClassicOffAndValidatesBounds()
    {
        var classicBlocked = MobileDeepLinkAndPowerSaverPolicy.ValidatePowerSaverPolicy(
            realmKey: "classic",
            enabled: true);
        Assert.That(classicBlocked.IsValid, Is.False);
        Assert.That(classicBlocked.EffectiveEnabled, Is.False);

        var classicOff = MobileDeepLinkAndPowerSaverPolicy.ValidatePowerSaverPolicy(
            realmKey: "classic",
            enabled: false);
        Assert.That(classicOff.IsValid, Is.True);
        Assert.That(classicOff.EffectiveEnabled, Is.False);

        var s6Valid = MobileDeepLinkAndPowerSaverPolicy.ValidatePowerSaverPolicy(
            realmKey: "s6",
            enabled: true,
            targetFpsCap: 15,
            dimOpacity: 0.85,
            idleAutoEnterSeconds: 180,
            exitGesture: "slide-to-unlock",
            requireUnlockBeforeWorldInput: true);
        Assert.That(s6Valid.IsValid, Is.True);
        Assert.That(s6Valid.EffectiveEnabled, Is.True);
        Assert.That(s6Valid.EffectiveTargetFpsCap, Is.EqualTo(15));

        var badFps = MobileDeepLinkAndPowerSaverPolicy.ValidatePowerSaverPolicy(
            realmKey: "s6",
            enabled: true,
            targetFpsCap: 60);
        Assert.That(badFps.IsValid, Is.False);
    }
}
