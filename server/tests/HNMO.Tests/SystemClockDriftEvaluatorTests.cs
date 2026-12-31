// <copyright file="SystemClockDriftEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SystemClockDriftEvaluator"/> (<c>HVR-110-CLOCK-DRIFT</c>).
/// </summary>
[TestFixture]
public sealed class SystemClockDriftEvaluatorTests
{
    /// <summary>Verifies ahead/behind drift, boundary thresholds (&lt;30s, 30s..240s, &gt;240s), and EN/VI remediation.</summary>
    [Test]
    public void Evaluate_HandlesAheadBehindAndBoundaryThresholds()
    {
        var refUtc = new DateTimeOffset(2026, 12, 30, 5, 0, 0, TimeSpan.Zero);

        // 1. < 30s -> Healthy (ahead)
        var healthy = SystemClockDriftEvaluator.Evaluate(refUtc.AddSeconds(29.5), refUtc);
        Assert.That(healthy.Severity, Is.EqualTo(ClockDriftSeverity.Healthy));
        Assert.That(healthy.IsOAuthExpiryRisk, Is.False);
        Assert.That(healthy.SignedDriftSeconds, Is.EqualTo(29.5).Within(0.001));

        // 2. Exactly 30s -> Warn (behind)
        var warnLow = SystemClockDriftEvaluator.Evaluate(refUtc.AddSeconds(-30.0), refUtc);
        Assert.That(warnLow.Severity, Is.EqualTo(ClockDriftSeverity.Warn));
        Assert.That(warnLow.IsOAuthExpiryRisk, Is.False);
        Assert.That(warnLow.MessageEn, Does.Contain("behind").And.Contain("w32tm /resync"));
        Assert.That(warnLow.MessageVi, Does.Contain("chạy chậm").And.Contain("timedatectl"));

        // 3. Exactly 240s -> still Warn
        var warnHigh = SystemClockDriftEvaluator.Evaluate(refUtc.AddSeconds(240.0), refUtc);
        Assert.That(warnHigh.Severity, Is.EqualTo(ClockDriftSeverity.Warn));
        Assert.That(warnHigh.IsOAuthExpiryRisk, Is.False);

        // 4. > 240s -> Critical + Google OAuth expired risk
        var critical = SystemClockDriftEvaluator.Evaluate(refUtc.AddSeconds(-241.0), refUtc);
        Assert.That(critical.Severity, Is.EqualTo(ClockDriftSeverity.Critical));
        Assert.That(critical.IsOAuthExpiryRisk, Is.True);
        Assert.That(critical.MessageEn, Does.Contain("Google OAuth expired"));
        Assert.That(critical.MessageVi, Does.Contain("Google OAuth expired"));
        Assert.That(critical.WindowsRemediation, Is.EqualTo("w32tm /resync"));
        Assert.That(critical.LinuxRemediation, Does.Contain("timedatectl"));
    }
}
