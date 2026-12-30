// <copyright file="PublicEndpointReachabilityEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="PublicEndpointReachabilityEvaluator"/> (<c>HVR-110-REACHABILITY-CHECK</c>).
/// </summary>
[TestFixture]
public sealed class PublicEndpointReachabilityEvaluatorTests
{
    /// <summary>Verifies all 6 failure classes + healthy pass with tailored EN/VI fixes.</summary>
    [Test]
    public void Evaluate_CoversHealthyAndAll6FailureClasses()
    {
        // 1. Healthy 200 + WSS
        var ok = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.CloudflareTunnel, 200, true, true, true));
        Assert.That(ok.IsReachable, Is.True);
        Assert.That(ok.Kind, Is.EqualTo(ReachabilityOutcomeKind.Healthy200));

        // 2. 502 Bad Gateway
        var r502 = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.CloudflareTunnel, 502, true, true, false));
        Assert.That(r502.IsReachable, Is.False);
        Assert.That(r502.Kind, Is.EqualTo(ReachabilityOutcomeKind.BadGateway502));
        Assert.That(r502.FixEn, Does.Contain("502"));
        Assert.That(r502.FixVi, Does.Contain("502"));

        // 3. 522 Connection Timed Out
        var r522 = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.DirectVps, 522, true, true, false));
        Assert.That(r522.IsReachable, Is.False);
        Assert.That(r522.Kind, Is.EqualTo(ReachabilityOutcomeKind.ConnectionTimedOut522));
        Assert.That(r522.FixEn, Does.Contain("522"));

        // 4. TLS mismatch
        var tls = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.DirectVps, 200, false, true, true));
        Assert.That(tls.IsReachable, Is.False);
        Assert.That(tls.Kind, Is.EqualTo(ReachabilityOutcomeKind.TlsMismatch));

        // 5. WSS upgrade blocked
        var wss = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.DirectVps, 200, true, true, false));
        Assert.That(wss.IsReachable, Is.False);
        Assert.That(wss.Kind, Is.EqualTo(ReachabilityOutcomeKind.WssUpgradeBlocked));

        // 6. DNS NXDOMAIN
        var dns = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.CloudflareTunnel, null, true, false, false));
        Assert.That(dns.IsReachable, Is.False);
        Assert.That(dns.Kind, Is.EqualTo(ReachabilityOutcomeKind.DnsNxDomain));

        // 7. Other HTTP error (e.g., 503)
        var other = PublicEndpointReachabilityEvaluator.Evaluate(
            new EndpointProbeSnapshot(HostExposureMode.Lan, 503, true, true, false, "maintenance"));
        Assert.That(other.IsReachable, Is.False);
        Assert.That(other.Kind, Is.EqualTo(ReachabilityOutcomeKind.OtherError));
    }
}
