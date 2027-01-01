// <copyright file="Batch70SetupProbeAndMailTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Net;
using HNMO.GameLogic.Administration;

/// <summary>Tests Batch #70 Point 3 &amp; finish items 1–2: strict public-only address guard for probes and SMTP test mail.</summary>
[TestFixture]
internal sealed class Batch70SetupProbeAndMailTests
{
    /// <summary>Public-only guard refuses loopback, private, link-local, reserved, and IPv6 notations while allowing public addresses.</summary>
    /// <param name="ip">Candidate IP string.</param>
    /// <param name="expectedAllowed">Expected result.</param>
    [TestCase("127.0.0.1", false)]
    [TestCase("127.255.255.254", false)]
    [TestCase("0.0.0.0", false)]
    [TestCase("10.0.0.1", false)]
    [TestCase("100.64.0.1", false)]
    [TestCase("169.254.169.254", false)]
    [TestCase("172.16.0.1", false)]
    [TestCase("172.31.255.255", false)]
    [TestCase("192.0.0.1", false)]
    [TestCase("192.0.2.1", false)]
    [TestCase("192.168.1.1", false)]
    [TestCase("198.18.0.1", false)]
    [TestCase("198.51.100.1", false)]
    [TestCase("203.0.113.1", false)]
    [TestCase("224.0.0.1", false)]
    [TestCase("255.255.255.255", false)]
    [TestCase("::", false)]
    [TestCase("::1", false)]
    [TestCase("::ffff:127.0.0.1", false)]
    [TestCase("::ffff:10.0.0.1", false)]
    [TestCase("::ffff:169.254.169.254", false)]
    [TestCase("::127.0.0.1", false)]
    [TestCase("::10.0.0.1", false)]
    [TestCase("64:ff9b::127.0.0.1", false)]
    [TestCase("64:ff9b:1::1", false)]
    [TestCase("2002:7f00:0001::", false)]
    [TestCase("2002:0a00:0001::", false)]
    [TestCase("2001:db8::1", false)]
    [TestCase("2001::1", false)]
    [TestCase("fc00::1", false)]
    [TestCase("fd12:3456:789a::1", false)]
    [TestCase("fe80::1", false)]
    [TestCase("fec0::1", false)]
    [TestCase("ff02::1", false)]
    [TestCase("8.8.8.8", true)]
    [TestCase("1.1.1.1", true)]
    [TestCase("2001:4860:4860::8888", true)]
    [TestCase("::ffff:8.8.8.8", true)]
    public void IsProbeAddressAllowedAllowsOnlyPublicAddresses(string ip, bool expectedAllowed)
    {
        Assert.That(SetupWizardService.IsProbeAddressAllowed(IPAddress.Parse(ip)), Is.EqualTo(expectedAllowed));
    }

    /// <summary>Reachability check refuses loopback, localhost, and legacy IPv4 notations as well as private IPs.</summary>
    /// <param name="host">Candidate host notation.</param>
    /// <returns>The task.</returns>
    [TestCase("127.0.0.1")]
    [TestCase("127.1")]
    [TestCase("2130706433")]
    [TestCase("0x7f000001")]
    [TestCase("0177.0.0.1")]
    [TestCase("localhost")]
    [TestCase("localhost.")]
    [TestCase("sub.localhost")]
    [TestCase("printer.local")]
    [TestCase("::1")]
    [TestCase("[::1]")]
    [TestCase("::ffff:7f00:1")]
    [TestCase("10.0.0.1")]
    [TestCase("192.168.1.1")]
    [TestCase("169.254.169.254")]
    [TestCase("fe80::1")]
    [TestCase("fd00::1")]
    [TestCase("")]
    public async Task ReachabilityCheckBlocksNonPublicNotationsAsync(string host)
    {
        var result = await SetupWizardService.CheckReachabilityAsync(host, 80, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Reachable, Is.False);
            Assert.That(result.SummaryEn, Is.Not.Empty);
            Assert.That(result.SummaryVi, Is.Not.Empty);
        });
    }

    /// <summary>Test email refuses cleanly when outbound email is disabled, invalid, or targeting any non-public address/notation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SendTestEmailUsesSamePublicAddressGuardAndFailsSoftAsync()
    {
        var doc = new SetupChecklistDocument { OutboundEmailEnabled = false };
        var offRes = await SetupWizardService.SendTestEmailAsync(
            doc, "8.8.8.8", 25, false, "a@example.com", "b@example.com", null, null, TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        doc.OutboundEmailEnabled = true;
        var badInput = await SetupWizardService.SendTestEmailAsync(
            doc, string.Empty, 0, false, "bad", "bad", null, null, TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(offRes.Sent, Is.False);
            Assert.That(offRes.SummaryEn, Is.Not.Empty);
            Assert.That(badInput.Sent, Is.False);
            Assert.That(badInput.SummaryEn, Is.Not.Empty);
        });

        string[] blockedHosts =
        [
            "127.0.0.1",
            "127.1",
            "2130706433",
            "0x7f000001",
            "0177.0.0.1",
            "localhost",
            "localhost.",
            "10.0.0.1",
            "192.168.1.1",
            "169.254.169.254",
            "::1",
            "[::1]",
            "::ffff:127.0.0.1",
            "fe80::1",
            "fd00::1",
            "2002:7f00:0001::",
        ];

        foreach (var host in blockedHosts)
        {
            var res = await SetupWizardService.SendTestEmailAsync(
                doc, host, 25, false, "a@example.com", "b@example.com", null, null, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(res.Sent, Is.False, $"Expected SMTP test mail to block host '{host}'.");
                Assert.That(res.SummaryEn, Does.Contain("blocked").Or.Contain("not a valid"), $"Unexpected EN message for '{host}': {res.SummaryEn}");
                Assert.That(res.SummaryVi, Is.Not.Empty);
            });
        }
    }
}
