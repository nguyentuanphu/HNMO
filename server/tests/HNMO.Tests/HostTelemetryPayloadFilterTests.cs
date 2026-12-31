// <copyright file="HostTelemetryPayloadFilterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Collections.Generic;
using System.Text;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostTelemetryPayloadFilter"/> (<c>HVR-110-TELEMETRY-OPTIN</c>).
/// </summary>
[TestFixture]
public sealed class HostTelemetryPayloadFilterTests
{
    /// <summary>Verifies opt-out drop, PII/secret scrubbing, non-negative clamping, and &lt;= 8 KB truncation.</summary>
    [Test]
    public void Filter_EnforcesOptInStripsPiiClampsCountersAndCapsAt8Kb()
    {
        // 1. Opt-out drops immediately
        var optedOut = HostTelemetryPayloadFilter.Filter(false, "1.1.0", new Dictionary<string, double> { ["realms"] = 4 }, null);
        Assert.That(optedOut.ShouldSend, Is.False);
        Assert.That(optedOut.PayloadJson, Is.Null);

        // 2. PII keys stripped, values scrubbed, NaN/negative clamped to 0
        var counters = new Dictionary<string, double>
        {
            ["activeRealms"] = 4,
            ["negativeMetric"] = -12,
            ["nanMetric"] = double.NaN,
            ["playerCountSecret"] = 99,
        };
        var attrs = new Dictionary<string, string>
        {
            ["playerName"] = "DarkKnight01",
            ["accountEmail"] = "owner@example.com",
            ["note"] = "Host=10.0.0.5;Password=SecretPass!1;user@example.com",
        };

        var scrubbed = HostTelemetryPayloadFilter.Filter(true, "1.1.0", counters, attrs);
        Assert.That(scrubbed.ShouldSend, Is.True);
        Assert.That(scrubbed.PayloadJson, Does.Contain("\"activeRealms\":4"));
        Assert.That(scrubbed.PayloadJson, Does.Contain("\"negativeMetric\":0"));
        Assert.That(scrubbed.PayloadJson, Does.Contain("\"nanMetric\":0"));
        Assert.That(scrubbed.PayloadJson, Does.Not.Contain("DarkKnight01"));
        Assert.That(scrubbed.PayloadJson, Does.Not.Contain("owner@example.com"));
        Assert.That(scrubbed.PayloadJson, Does.Not.Contain("SecretPass!1"));
        Assert.That(scrubbed.PayloadJson, Does.Not.Contain("10.0.0.5"));

        // 3. Oversized payload truncated to <= 8192 bytes
        var hugeAttrs = new Dictionary<string, string>();
        for (var i = 0; i < 100; i++)
        {
            hugeAttrs[$"k{i:D3}"] = new string('a', 200);
        }

        var capped = HostTelemetryPayloadFilter.Filter(true, "1.1.0", counters, hugeAttrs);
        Assert.That(capped.ShouldSend, Is.True);
        Assert.That(capped.WasTruncated, Is.True);
        Assert.That(capped.PayloadByteCount, Is.LessThanOrEqualTo(HostTelemetryPayloadFilter.MaxPayloadBytes));
        Assert.That(Encoding.UTF8.GetByteCount(capped.PayloadJson!), Is.LessThanOrEqualTo(HostTelemetryPayloadFilter.MaxPayloadBytes));
    }
}
