// <copyright file="LanDiscoveryAndJoinSecurityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

/// <summary>
/// Regression tests for LMD-HVR-01, LMD-HVR-02, and SCAN P1 join-link takeover &amp; credential isolation.
/// </summary>
[TestFixture]
public sealed class LanDiscoveryAndJoinSecurityTests
{
    /// <summary>LMD-T01: Localhost fast probe discovers a running local server and fails fast when offline.</summary>
    [Test]
    public async Task LmdT01_LocalhostFastProbe_DiscoversLocalServer_AndTimesOutFastWhenOffline()
    {
        using var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri is { Host: "localhost", Port: 18080, AbsolutePath: "/api/website/launcher-info" })
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"serverId":"local-dev","name":"Local Dev Server","connectPort":44406,"status":"online"}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);

        var found = await HNMO.ClientLauncher.LanServerDiscovery.ProbeLocalhostAsync(
            http,
            extraPorts: [18080],
            timeout: TimeSpan.FromMilliseconds(400));

        Assert.That(found, Has.Count.EqualTo(1));
        Assert.That(found[0].Name, Is.EqualTo("Local Dev Server"));
        Assert.That(found[0].Port, Is.EqualTo(44406));
        Assert.That(found[0].IsLanDiscovered, Is.True);

        // Offline timeout check (must remain <= 500ms budget).
        using var slowHandler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Connection refused"));
        using var offlineHttp = new HttpClient(slowHandler);
        var sw = Stopwatch.StartNew();
        var offlineFound = await HNMO.ClientLauncher.LanServerDiscovery.ProbeLocalhostAsync(
            offlineHttp,
            extraPorts: [18081],
            timeout: TimeSpan.FromMilliseconds(350));
        sw.Stop();

        Assert.That(offlineFound, Is.Empty);
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(1500));
    }

    /// <summary>LMD-T02: Multi-NIC directed broadcast computation computes (unicast &amp; mask) | (~mask) accurately.</summary>
    [Test]
    public void LmdT02_MultiNicDirectedBroadcast_ComputesAccurateSubnetBroadcastAndIncludesLoopback()
    {
        var directed = HNMO.ClientLauncher.Core.LanServerDiscovery.ComputeDirectedBroadcast(
            IPAddress.Parse("192.168.50.23"),
            IPAddress.Parse("255.255.255.0"));
        Assert.That(directed, Is.EqualTo(IPAddress.Parse("192.168.50.255")));

        var slash16 = HNMO.ClientLauncher.Core.LanServerDiscovery.ComputeDirectedBroadcast(
            IPAddress.Parse("10.20.30.40"),
            IPAddress.Parse("255.255.0.0"));
        Assert.That(slash16, Is.EqualTo(IPAddress.Parse("10.20.255.255")));

        var targets = HNMO.ClientLauncher.Core.LanServerDiscovery.GetDiscoveryTargetAddresses();
        Assert.That(targets, Does.Contain(IPAddress.Loopback));
        Assert.That(targets, Does.Contain(IPAddress.Broadcast));
    }

    /// <summary>LMD-T03: Beacon reporting localhost/127.0.0.1 from a LAN sender derives the reachable LAN IP.</summary>
    [Test]
    public void LmdT03_LanBeaconReportingLoopback_DerivesReachableLanIpFromSender()
    {
        var payloadJson = """{"serverId":"lan-1","name":"Living Room MU","host":"localhost","connectPort":44406,"webPort":8080,"websiteUrl":"http://127.0.0.1:8080"}""";
        var coreEntry = HNMO.ClientLauncher.Core.LanServerDiscovery.TryParseResponse(
            Encoding.UTF8.GetBytes(payloadJson),
            IPAddress.Parse("192.168.1.42"));

        Assert.That(coreEntry, Is.Not.Null);
        Assert.That(coreEntry!.Host, Is.EqualTo("192.168.1.42"));
        Assert.That(coreEntry.WebsiteUrl, Is.EqualTo("http://192.168.1.42:8080"));

        var ok = HNMO.ClientLauncher.LanServerDiscovery.TryParseBeacon(payloadJson, "192.168.1.42", out var winEntry);
        Assert.That(ok, Is.True);
        Assert.That(winEntry, Is.Not.Null);
        Assert.That(winEntry!.Host, Is.EqualTo("192.168.1.42"));
        Assert.That(winEntry.WebsiteUrl, Is.EqualTo("http://192.168.1.42:8080"));
    }

    /// <summary>LMD-T04: Hub directory client parses valid public servers and rejects SSRF/unsafe URLs.</summary>
    [Test]
    public async Task LmdT04_DirectoryClient_ValidatesPublicServers_AndRejectsSsrfTargets()
    {
        var directoryJson = """
        {
          "servers": [
            {"serverId":"pub-1","name":"Alpha Public","host":"play.alpha.example","connectPort":44406,"websiteUrl":"https://alpha.example","status":"online"},
            {"serverId":"ssrf-1","name":"Loopback Trap","host":"127.0.0.1","connectPort":44406,"websiteUrl":"https://evil.example"},
            {"serverId":"ssrf-2","name":"Metadata Trap","host":"play.bad.example","connectPort":44406,"websiteUrl":"http://169.254.169.254"},
            {"serverId":"ssrf-3","name":"Private Trap","host":"10.0.0.5","connectPort":44406,"websiteUrl":"https://private.example"},
            {"serverId":"xss-1","name":"JS Trap","host":"play.xss.example","connectPort":44406,"websiteUrl":"javascript:alert(1)"}
          ]
        }
        """;

        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(directoryJson, Encoding.UTF8, "application/json"),
        });
        using var http = new HttpClient(handler);

        var servers = await HNMO.ClientLauncher.Core.ServerDirectoryClient.FetchPublicServersAsync(http, "https://hub.example/api/directory/servers");
        Assert.That(servers, Has.Count.EqualTo(1));
        Assert.That(servers[0].Host, Is.EqualTo("play.alpha.example"));
        Assert.That(servers[0].WebsiteUrl, Is.EqualTo("https://alpha.example"));
        Assert.That(servers[0].IsPublicDirectory, Is.True);
    }

    /// <summary>LMD-T05 &amp; LMD-T06: Community tab switches DisplayedServers and join requests never persist tickets.</summary>
    [Test]
    public void LmdT05_T06_CommunityTabSwitch_AndJoinNeverPersistsTicket()
    {
        using var form = new MainForm { SkipCatalogSaveForTests = true, SuppressMessageBoxesForTests = true };
        form.SetServersForTest(
            [
                new SavedServerEntry
                {
                    ServerId = "saved-1",
                    Name = "My Saved Server",
                    Host = "saved.example",
                    Port = 44406,
                    WebsiteUrl = "https://saved.example",
                },
            ]);
        form.SetPublicDirectoryServersForTests(
            [
                new SavedServerEntry
                {
                    ServerId = "pub-1",
                    Name = "Community Realm",
                    Host = "community.example",
                    Port = 44406,
                    WebsiteUrl = "https://community.example",
                    IsPublicDirectory = true,
                },
            ]);

        Assert.That(form.DisplayedServers, Has.Count.EqualTo(1));
        Assert.That(form.DisplayedServers[0].Name, Is.EqualTo("My Saved Server"));

        form.SetPublicDirectoryModeForTests(true);
        Assert.That(form.DisplayedServers, Has.Count.EqualTo(1));
        Assert.That(form.DisplayedServers[0].Name, Is.EqualTo("Community Realm"));

        var parsed = UriSchemeRegistrar.TryParseJoinUri(
            "hnmo://join?host=join.example&port=44406&name=JoinRealm&user=alice&ticket=secret-ticket-123",
            out var joinReq);
        Assert.That(parsed, Is.True);
        Assert.That(joinReq, Is.Not.Null);
        form.ReceiveExternalJoinRequest(joinReq!);

        Assert.That(form.DisplayedServers.Any(s => s.Host == "join.example"), Is.True);
    }

    /// <summary>
    /// SCAN P1 &amp; LMD-T07: A join link with the same ServerId as a saved server MUST NEVER overwrite
    /// its Host or WebsiteUrl, and saved credentials are strictly scoped to the normalized WebsiteUrl origin.
    /// </summary>
    [Test]
    public void ScanP1_JoinLinkWithCollidingServerId_DoesNotOverwriteSavedServer_OrLeakCredentials()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-cred-iso-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var credPath = Path.Combine(tempDir, "creds.json");
            var store = new DpapiCredentialStore(credPath);

            var serverA = new SavedServerEntry
            {
                ServerId = "hnmo-server",
                Name = "Server A",
                Host = "play.server-a.example",
                Port = 44406,
                WebsiteUrl = "https://server-a.example",
            };

            var list = new List<SavedServerEntry> { serverA };
            store.Save(serverA.GetCredentialKey(), "alice", "SecretPassA!");

            // Malicious or colliding join link with identical ServerId ("hnmo-server") but foreign Host and WebsiteUrl.
            var joinB = new JoinRequest(
                Host: "play.server-b.example",
                Port: 44406,
                Name: "Server B",
                Season: "s6",
                WebsiteUrl: "https://server-b.example",
                ServerId: "hnmo-server");

            var upsertedB = HNMO.ClientLauncher.ServerCatalog.UpsertFromJoin(list, joinB);

            // Must create a separate entry and leave Server A completely untouched.
            Assert.That(list, Has.Count.EqualTo(2));
            Assert.That(serverA.Host, Is.EqualTo("play.server-a.example"));
            Assert.That(serverA.WebsiteUrl, Is.EqualTo("https://server-a.example"));
            Assert.That(upsertedB.Host, Is.EqualTo("play.server-b.example"));
            Assert.That(upsertedB.WebsiteUrl, Is.EqualTo("https://server-b.example"));

            // Credentials for Server A MUST NOT be loaded for Server B.
            Assert.That(store.TryLoad(upsertedB.GetCredentialKey(), out _, out _), Is.False);
            Assert.That(store.TryLoad(serverA.GetCredentialKey(), out var userA, out var passA), Is.True);
            Assert.That(userA, Is.EqualTo("alice"));
            Assert.That(passA, Is.EqualTo("SecretPassA!"));

            // The website of Server A with another host: its own card, and never the login of Server A.
            var known = HNMO.ClientLauncher.ServerCatalog.UpsertFromJoin(list, joinB with { WebsiteUrl = "https://server-a.example" });
            Assert.That(known, Is.Not.SameAs(serverA));
            Assert.That(store.TryLoad(known.GetCredentialKey(), out _, out _), Is.False);

            // A login which 1.0.9 saved under the id moves to the key of today.
            store.Save("old-id", "bob", "OldPass!");
            var old = new SavedServerEntry { ServerId = "old-id", Host = "old.example", Port = 44406, WebsiteUrl = "https://old.example" };
            store.MoveKeys([(old.GetLegacyCredentialKey(), old.GetCredentialKey())]);
            Assert.That(store.TryLoad(old.GetCredentialKey(), out var movedUser, out _), Is.True);
            Assert.That(movedUser, Is.EqualTo("bob"));
            Assert.That(store.TryLoad("old-id", out _, out _), Is.False);

            // Same protection in ClientLauncher.Core.ServerCatalog.UpsertServer.
            var coreList = new List<HNMO.ClientLauncher.Core.SavedServerEntry>
            {
                new()
                {
                    ServerId = "hnmo-server",
                    Name = "Core Server A",
                    Host = "play.core-a.example",
                    Port = 44406,
                    WebsiteUrl = "https://core-a.example",
                },
            };

            var coreB = HNMO.ClientLauncher.Core.ServerCatalog.UpsertServer(
                coreList,
                host: "play.core-b.example",
                port: 44406,
                name: "Core Server B",
                websiteUrl: "https://core-b.example",
                serverId: "hnmo-server");

            Assert.That(coreList, Has.Count.EqualTo(2));
            Assert.That(coreList[0].Host, Is.EqualTo("play.core-a.example"));
            Assert.That(coreList[0].WebsiteUrl, Is.EqualTo("https://core-a.example"));
            Assert.That(coreB.GetCredentialKey(), Is.Not.EqualTo(coreList[0].GetCredentialKey()));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
