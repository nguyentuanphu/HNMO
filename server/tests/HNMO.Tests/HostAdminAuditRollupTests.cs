// <copyright file="HostAdminAuditRollupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostAdminAuditRollup"/> (<c>HVR-110-ADMIN-AUDIT-ROLLUP</c>).
/// </summary>
[TestFixture]
public sealed class HostAdminAuditRollupTests
{
    /// <summary>Verifies normal activity, failed-login burst flag, and secret/PII redaction.</summary>
    [Test]
    public void Summarize_HandlesNormalActivityBurstFlagAndRedactsSecrets()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 4, 0, 0, TimeSpan.Zero);

        // 1. Normal activity -> no anomaly
        var normal = HostAdminAuditRollup.Summarize(new[]
        {
            new HostAdminAuditEvent(t0, HostAdminActionKind.ConfigSave, "Saved realm s6-main"),
            new HostAdminAuditEvent(t0.AddMinutes(5), HostAdminActionKind.UndoRestore, "Restored previous preset"),
            new HostAdminAuditEvent(t0.AddMinutes(10), HostAdminActionKind.FailedAdminLogin, "1 typo"),
        });
        Assert.That(normal.HasAnomaly, Is.False);
        Assert.That(normal.HasFailedLoginBurst, Is.False);
        Assert.That(normal.ConfigSaves, Is.EqualTo(1));
        Assert.That(normal.UndoRestores, Is.EqualTo(1));
        Assert.That(normal.DigestEn, Does.Contain("Normal activity"));
        Assert.That(normal.DigestVi, Does.Contain("Hoạt động bình thường"));

        // 2. Failed-login burst + secret/PII scrubbing
        var burstEvents = new List<HostAdminAuditEvent>
        {
            new(t0, HostAdminActionKind.FailedAdminLogin, "login failed from 203.0.113.42 for admin@example.com password=MySecret123 token=tok_abc"),
            new(t0.AddMinutes(1), HostAdminActionKind.FailedAdminLogin, "retry 2"),
            new(t0.AddMinutes(2), HostAdminActionKind.FailedAdminLogin, "retry 3"),
            new(t0.AddMinutes(3), HostAdminActionKind.FailedAdminLogin, "retry 4"),
            new(t0.AddMinutes(4), HostAdminActionKind.FailedAdminLogin, "retry 5"),
            new(t0.AddMinutes(4), HostAdminActionKind.IpLockout, "locked 203.0.113.42"),
        };
        var burst = HostAdminAuditRollup.Summarize(burstEvents);
        Assert.That(burst.HasAnomaly, Is.True);
        Assert.That(burst.HasFailedLoginBurst, Is.True);
        Assert.That(burst.IpLockouts, Is.EqualTo(1));
        Assert.That(burst.AnomaliesEn.Count, Is.EqualTo(2));
        Assert.That(burst.AnomaliesVi.Count, Is.EqualTo(2));
        Assert.That(burst.DigestEn, Does.Contain("Anomaly detected"));
        Assert.That(burst.DigestVi, Does.Contain("Phát hiện bất thường"));
        Assert.That(burst.RedactedHighlights.Any(h => h.Contains("MySecret123") || h.Contains("tok_abc") || h.Contains("203.0.113.42") || h.Contains("admin@example.com")), Is.False);
    }
}
