// <copyright file="RealmCrashRecoveryPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="RealmCrashRecoveryPolicy"/> (<c>HVR-110-CRASH-RECOVERY</c>).
/// </summary>
[TestFixture]
public sealed class RealmCrashRecoveryPolicyTests
{
    /// <summary>Verifies exponential backoff (5s -&gt; 15s -&gt; 60s), crash-loop circuit breaker at 5 crashes in 10 min, manual reset, and window expiry.</summary>
    [Test]
    public void RecordCrash_EnforcesBackoffTripsCircuitBreakerAndResetsCleanly()
    {
        var policy = new RealmCrashRecoveryPolicy("s6");
        var t0 = new DateTimeOffset(2026, 12, 30, 1, 0, 0, TimeSpan.Zero);

        var d1 = policy.RecordCrash(t0);
        Assert.That(d1.ShouldRestart, Is.True);
        Assert.That(d1.IsCircuitOpen, Is.False);
        Assert.That(d1.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(5)));

        var d2 = policy.RecordCrash(t0.AddSeconds(10));
        Assert.That(d2.ShouldRestart, Is.True);
        Assert.That(d2.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(15)));

        var d3 = policy.RecordCrash(t0.AddSeconds(30));
        Assert.That(d3.ShouldRestart, Is.True);
        Assert.That(d3.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(60)));

        var d4 = policy.RecordCrash(t0.AddMinutes(2));
        Assert.That(d4.ShouldRestart, Is.True);
        Assert.That(d4.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(60)));

        // 5th crash inside 10 min trips circuit breaker
        var d5 = policy.RecordCrash(t0.AddMinutes(5));
        Assert.That(d5.ShouldRestart, Is.False);
        Assert.That(d5.IsCircuitOpen, Is.True);
        Assert.That(policy.IsCircuitOpen, Is.True);
        Assert.That(d5.AlertEn, Does.Contain("crash loop"));
        Assert.That(d5.AlertVi, Does.Contain("lỗi lặp"));

        // Manual reset clears breaker and restarts backoff at 5s
        policy.Reset();
        Assert.That(policy.IsCircuitOpen, Is.False);
        var afterReset = policy.RecordCrash(t0.AddMinutes(6));
        Assert.That(afterReset.ShouldRestart, Is.True);
        Assert.That(afterReset.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(5)));

        // Crashes older than 10 minutes are pruned
        var afterCooldown = policy.RecordCrash(t0.AddMinutes(20));
        Assert.That(afterCooldown.RecentCrashCount, Is.EqualTo(1));
        Assert.That(afterCooldown.RestartDelay, Is.EqualTo(TimeSpan.FromSeconds(5)));
    }
}
