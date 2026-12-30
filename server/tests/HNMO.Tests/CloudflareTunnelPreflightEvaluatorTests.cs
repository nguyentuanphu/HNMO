// <copyright file="CloudflareTunnelPreflightEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="CloudflareTunnelPreflightEvaluator"/> (<c>HVR-110-CLOUDFLARE-TUNNEL-PREFLIGHT</c>).
/// </summary>
[TestFixture]
public sealed class CloudflareTunnelPreflightEvaluatorTests
{
    /// <summary>Verifies clean tunnel pass and all failure classifications with EN/VI remediation.</summary>
    [Test]
    public void Evaluate_CoversCleanPassAndAllFailureModes()
    {
        // 1. Clean tunnel passes
        var ok = CloudflareTunnelPreflightEvaluator.Evaluate(new[]
        {
            new TunnelIngressRule("play.hnmo.au", "http://127.0.0.1:5000", SupportsWebSocket: true),
            new TunnelIngressRule(null, "http_status:404"),
        });
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.FailureKinds, Is.Empty);

        // 2. Missing catch-all 404
        var no404 = CloudflareTunnelPreflightEvaluator.Evaluate(new[]
        {
            new TunnelIngressRule("play.hnmo.au", "http://127.0.0.1:5000", true),
        });
        Assert.That(no404.IsValid, Is.False);
        Assert.That(no404.FailureKinds, Does.Contain(TunnelPreflightFailureKind.MissingCatchAll404));

        // 3. PG port 5432 + wildcard + non-loopback + missing WS
        var bad = CloudflareTunnelPreflightEvaluator.Evaluate(new[]
        {
            new TunnelIngressRule("*", "tcp://10.0.0.5:5432", SupportsWebSocket: false),
            new TunnelIngressRule(null, "http_status:404"),
        });
        Assert.That(bad.IsValid, Is.False);
        Assert.That(bad.FailureKinds, Does.Contain(TunnelPreflightFailureKind.InvalidHostname));
        Assert.That(bad.FailureKinds, Does.Contain(TunnelPreflightFailureKind.PgPortExposed));
        Assert.That(bad.FailureKinds, Does.Contain(TunnelPreflightFailureKind.NonLoopbackOrigin));
        Assert.That(bad.FailureKinds, Does.Contain(TunnelPreflightFailureKind.MissingWebSocketOrigin));
        Assert.That(bad.RemediationEn.Count, Is.EqualTo(bad.FailureKinds.Count));
        Assert.That(bad.RemediationVi.Count, Is.EqualTo(bad.FailureKinds.Count));
    }
}
