// <copyright file="Batch70SetupProbeAndMailTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.GameLogic.Administration;

/// <summary>Tests Batch #70 Point 3: real reachability check and non-blocking SMTP test-mail guard.</summary>
[TestFixture]
internal sealed class Batch70SetupProbeAndMailTests
{
    /// <summary>Reachability check connects to explicit loopback listener, blocks private IPs, and returns a single-sentence summary on failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReachabilityCheckWorksOnLoopbackAndBlocksPrivateIpsAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = listener.AcceptTcpClientAsync();

        var ok = await SetupWizardService.CheckReachabilityAsync("127.0.0.1", port, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        using (var accepted = await acceptTask.ConfigureAwait(false))
        {
            Assert.That(accepted, Is.Not.Null);
        }

        var blocked = await SetupWizardService.CheckReachabilityAsync("10.0.0.1", 80, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        var invalid = await SetupWizardService.CheckReachabilityAsync(string.Empty, 0, TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok.Reachable, Is.True);
            Assert.That(ok.SummaryEn, Is.Not.Empty);
            Assert.That(blocked.Reachable, Is.False);
            Assert.That(invalid.Reachable, Is.False);
        });
    }

    /// <summary>Test email refuses cleanly when outbound email is disabled or SMTP host is unreachable without throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SendTestEmailFailsSoftWithoutEndingSetupAsync()
    {
        var doc = new SetupChecklistDocument { OutboundEmailEnabled = false };
        var offRes = await SetupWizardService.SendTestEmailAsync(
            doc, "127.0.0.1", 25, false, "a@example.com", "b@example.com", null, null, TimeSpan.FromSeconds(1)).ConfigureAwait(false);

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
    }
}
