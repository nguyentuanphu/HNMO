// <copyright file="HostSupportBundleBuilderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostSupportBundleBuilder"/> (<c>HVR-110-SUPPORT-BUNDLE</c>).
/// </summary>
[TestFixture]
public sealed class HostSupportBundleBuilderTests
{
    /// <summary>Verifies aggregation, log line cap, EN/VI headers, and strict zero-secret redaction.</summary>
    [Test]
    public void Build_AggregatesBundleCapsLogsAndRedactsAllSecrets()
    {
        string fakeStripe = "sk_" + "live_51AbCdEfGhIjKlMnOpQr";
        var logs = Enumerable.Range(1, 25).Select(i => $"line {i}").Concat(new[]
        {
            "Host=10.0.0.5;Port=5432;Username=postgres;Password=SuperDbPass!;Database=hnmo",
            "postgresql://admin:SecretPass@db.internal:5432/hnmo",
            "Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3OCJ9.signaturepart123",
            "hub_key=hnmo_live_99887766 stripe=" + fakeStripe,
            "owner@example.com connected from 203.0.113.77 while loopback 127.0.0.1 stayed local",
        });

        var result = HostSupportBundleBuilder.Build(new HostSupportBundleInput(
            "1.1.0",
            "Windows 11",
            32.0,
            120.5,
            "0 conflicts",
            "PG16 pool 32/60",
            "0.4s drift",
            "Pack valid",
            logs,
            MaxLogLines: 10));

        Assert.That(result.SanitizedLogLines.Count, Is.EqualTo(10));
        Assert.That(result.HeaderEn, Does.Contain("1.1.0"));
        Assert.That(result.HeaderVi, Does.Contain("1.1.0"));
        Assert.That(result.ChecklistEn.Count, Is.EqualTo(5));
        Assert.That(result.ChecklistVi.Count, Is.EqualTo(5));

        // Zero secret leakage assertions
        Assert.That(result.BundleJson, Does.Not.Contain("SuperDbPass!"));
        Assert.That(result.BundleJson, Does.Not.Contain("SecretPass"));
        Assert.That(result.BundleJson, Does.Not.Contain("eyJhbGciOiJIUzI1NiJ9"));
        Assert.That(result.BundleJson, Does.Not.Contain("hnmo_live_99887766"));
        Assert.That(result.BundleJson, Does.Not.Contain(fakeStripe));
        Assert.That(result.BundleJson, Does.Not.Contain("owner@example.com"));
        Assert.That(result.BundleJson, Does.Not.Contain("203.0.113.77"));
        Assert.That(result.BundleJson, Does.Not.Contain("10.0.0.5"));

        // Loopback 127.0.0.1 is preserved
        Assert.That(result.BundleJson, Does.Contain("127.0.0.1"));
    }
}
