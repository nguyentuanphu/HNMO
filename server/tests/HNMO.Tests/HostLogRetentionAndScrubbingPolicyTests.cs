// <copyright file="HostLogRetentionAndScrubbingPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostLogRetentionAndScrubbingPolicy"/> (<c>HVR-110-LOG-ROTATION</c>).
/// </summary>
[TestFixture]
public sealed class HostLogRetentionAndScrubbingPolicyTests
{
    /// <summary>Verifies secret scrubbing across DB passwords, JWT, Bearer, Google/Stripe secrets, and PEM keys.</summary>
    [Test]
    public void ScrubLogLine_RedactsAllSensitiveFormats()
    {
        string fakeGoogle = "AIza" + "SyDummyKey1234567890abcdef";
        string fakeOauth = "GOCSPX" + "-DummySecret12345";
        string fakeStripe = "sk_" + "live_1234567890abcdef";
        string fakePem = "-----BEGIN " + "PRIVATE KEY-----MIIEvQIBADANBgkqhkiG9w0BAQ==-----END " + "PRIVATE KEY-----";
        var raw = string.Join(
            " | ",
            "Host=localhost;Password=DbSecret!42;User=hnmo",
            "Authorization: Bearer tok_abc123xyz",
            "jwt=eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c",
            "google=" + fakeGoogle,
            "oauth=" + fakeOauth,
            "stripe=" + fakeStripe,
            fakePem);

        var scrubbed = HostLogRetentionAndScrubbingPolicy.ScrubLogLine(raw);

        Assert.That(scrubbed, Does.Not.Contain("DbSecret!42"));
        Assert.That(scrubbed, Does.Not.Contain("tok_abc123xyz"));
        Assert.That(scrubbed, Does.Not.Contain("SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c"));
        Assert.That(scrubbed, Does.Not.Contain(fakeGoogle));
        Assert.That(scrubbed, Does.Not.Contain(fakeOauth));
        Assert.That(scrubbed, Does.Not.Contain(fakeStripe));
        Assert.That(scrubbed, Does.Not.Contain("MIIEvQIBADANBgkqhkiG9w0BAQ=="));
        Assert.That(scrubbed, Does.Contain("Host=localhost"));
    }

    /// <summary>Verifies active log preservation, per-file rotation trigger, daily expiry, and disk-cap pruning.</summary>
    [Test]
    public void Evaluate_RotatesOversizedActiveLogAndPrunesByAgeAndDiskCap()
    {
        var now = new DateTimeOffset(2026, 12, 30, 1, 0, 0, TimeSpan.Zero);
        var files = new[]
        {
            new HostLogFileDescriptor("server.log", now, 30_000_000, IsActiveLog: true),
            new HostLogFileDescriptor("server-1.log", now.AddDays(-1), 20_000_000, IsActiveLog: false),
            new HostLogFileDescriptor("server-2.log", now.AddDays(-2), 20_000_000, IsActiveLog: false),
            new HostLogFileDescriptor("server-old.log", now.AddDays(-30), 10_000_000, IsActiveLog: false),
        };

        var decision = HostLogRetentionAndScrubbingPolicy.Evaluate(
            files,
            now,
            maxFileBytes: 25_000_000,
            maxDirectoryBytes: 55_000_000,
            maxAgeDays: 14);

        Assert.That(decision.ShouldRotateActiveFile, Is.True);
        Assert.That(decision.KeepFileNames, Is.EqualTo(new[] { "server.log", "server-1.log" }));
        Assert.That(decision.PruneFileNames, Is.EqualTo(new[] { "server-2.log", "server-old.log" }));
        Assert.That(decision.RetainedBytes, Is.EqualTo(50_000_000));
    }
}
