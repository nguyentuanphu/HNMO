// <copyright file="HostOverviewServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// The Host page's pure parts: the addresses and the list of problems.
/// </summary>
[TestFixture]
public sealed class HostOverviewServiceTests
{
    /// <summary>The addresses follow the host settings; an empty admin path means off.</summary>
    [Test]
    public void BuildsTheAddresses()
    {
        var settings = new HostSettings { PublicAddress = " play.example.com ", GameAddress = " public ", GameAddressRefreshSeconds = 120, WebPort = 8080, AdminPort = 8095 };

        var on = HostAddresses.From(settings, "/admin-abc/", advertisedIp: " 198.51.100.42 ");
        var off = HostAddresses.From(settings, string.Empty);

        Assert.That(on.PlayUrl, Is.EqualTo("http://play.example.com:8080/"));
        Assert.That(on.AdminUrl, Is.EqualTo("http://127.0.0.1:8095/"));
        Assert.That(on.AdminPathUrl, Is.EqualTo("http://play.example.com:8080/admin-abc/"));
        Assert.That(on.AdminPathIsLocalOnly, Is.False);
        Assert.That(on.GameAddress, Is.EqualTo("public"));
        Assert.That(on.GameAddressRefreshSeconds, Is.EqualTo(120));
        Assert.That(on.AdvertisedIp, Is.EqualTo("198.51.100.42"));
        Assert.That(off.AdminPathUrl, Is.Null);
        Assert.That(HostAddresses.From(new HostSettings(), "x").AdminPathIsLocalOnly, Is.True, "localhost");
    }

    /// <summary>Closed ports, a folder without a seat, a bad licence and unacknowledged crashes are problems.</summary>
    [Test]
    public void ListsWhatNeedsAttention()
    {
        var overview = new HostOverview(
            false,
            false,
            [new HostSeasonState("s6", true, false), new HostSeasonState("s9", true, false), new HostSeasonState("arena", false, false)],
            0,
            TimeSpan.Zero,
            HostAddresses.From(new HostSettings(), null),
            new LicenseStatusInfo(10, "bad signature", "m", "license.hnmo", true),
            new FolderSeatStatus(true, false, 1, "m", ["other"]),
            "1.0.1",
            null,
            []);
        var crashes = new[]
        {
            new CrashIncident { OccurredAtUtc = DateTimeOffset.UtcNow, OccurredAtSydney = "29/11/2026 10:00", ExitCode = 7, Acknowledged = false },
            new CrashIncident { OccurredAtUtc = DateTimeOffset.UtcNow, ExitCode = 8, Acknowledged = true },
        };

        var problems = HostOverviewService.Problems(overview, crashes);

        Assert.That(problems.Select(p => p.Link), Is.EqualTo(new[] { "server-logs?tab=files", "servers", "servers", "seasons", "server-plan", "server-plan", "crash-watch" }));
        Assert.That(problems.Last().TextEn, Does.Contain("exit code 7"));
        Assert.That(HostOverviewService.Problems(overview with { DatabaseUp = true, ConnectServerUp = true, Seasons = [], FolderSeat = FolderSeatStatus.Off, Licence = overview.Licence with { Exists = false } }, []), Is.Empty);
    }

    /// <summary>A database that listens on 127.0.0.1 only (the packaged one) is running when the host name is "localhost".</summary>
    [Test]
    public async Task LocalhostFindsAListenerOnIpv4Only()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Assert.That(await HostOverviewService.ProbeAsync("localhost", port, CancellationToken.None), Is.True);
        Assert.That(await HostOverviewService.ProbeAsync("127.0.0.1", port, CancellationToken.None), Is.True);

        listener.Stop();
        Assert.That(await HostOverviewService.ProbeAsync("localhost", port, CancellationToken.None), Is.False, "nothing listens any more");
    }
}
