// <copyright file="AdminGoogleAuthClockSkewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.Reflection;
using HNMO.Web.AdminPanel.Auth;

/// <summary>Verifies the 300-second clock skew tolerance and EN/VI clock-skew guidance.</summary>
[TestFixture]
public sealed class AdminGoogleAuthClockSkewTests
{
    /// <summary>Verifies 300s clock skew tolerance and EN/VI expired/iat_future messages.</summary>
    [Test]
    public void ClockSkewToleranceIs300SecondsAndLocalizedMessagesMentionClockCheck()
    {
        var field = typeof(AdminGoogleAuthService).GetField("ClockSkewTolerance", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(field, Is.Not.Null);
        var tolerance = (TimeSpan)field!.GetValue(null)!;
        Assert.That(tolerance, Is.EqualTo(TimeSpan.FromSeconds(300)));

        Assert.That(AdminGoogleAuthService.MapVerificationFailureReasonCode("hub_claim_iat_future"), Is.EqualTo("expired"));

        var en = AdminGoogleAuthService.GetLocalizedHubErrorMessage("google-verify-failed", isVi: false, "expired");
        var vi = AdminGoogleAuthService.GetLocalizedHubErrorMessage("google-verify-failed", isVi: true, "expired");
        Assert.That(en, Does.Contain("PC clock").And.Contain("5 min"));
        Assert.That(vi, Does.Contain("đồng hồ").And.Contain("5 phút"));
    }
}
