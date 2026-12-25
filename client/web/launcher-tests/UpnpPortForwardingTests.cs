// <copyright file="UpnpPortForwardingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Comprehensive fake-gateway unit and integration tests for UPnP IGD v1/v2, NAT-PMP, PCP,
/// fail-closed port allowlisting, CGNAT/double-NAT detection, SSRF guards, hosted lifecycle,
/// and Bridge <c>/api/control/upnp/*</c> endpoints.
/// </summary>
[TestFixture]
public sealed class UpnpPortForwardingTests
{
    private static readonly IPAddress GatewayIp = IPAddress.Parse("192.168.1.1");
    private static readonly IPAddress LocalLanIp = IPAddress.Parse("192.168.1.50");
    private static readonly IPAddress PublicWanIp = IPAddress.Parse("203.0.113.42");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Default off: zero discovery or mapping calls happen until explicitly enabled.</summary>
    [Test]
    public async Task DefaultDisabledMakesZeroGatewayCallsAsync()
    {
        var settings = new HostSettings();
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        using var engine = CreateEngine(settings, _ => { }, () => 8080, () => [], transport);
        using var hosted = new UpnpPortForwardingHostedService(engine, NullLogger<UpnpPortForwardingHostedService>.Instance);

        await hosted.StartAsync(CancellationToken.None);
        var status = await engine.GetStatusAsync();
        var refreshed = await engine.RefreshAsync();
        await hosted.StopAsync(CancellationToken.None);

        Assert.That(status.Enabled, Is.False);
        Assert.That(status.State, Is.EqualTo(UpnpServiceState.Disabled));
        Assert.That(status.ErrorCode, Is.EqualTo(UpnpErrorCodes.Disabled));
        Assert.That(refreshed.State, Is.EqualTo(UpnpServiceState.Disabled));
        Assert.That(transport.DiscoverCalls, Is.EqualTo(0));
        Assert.That(transport.AddCalls, Is.Empty);
        Assert.That(transport.DeleteCalls, Is.Empty);
    }

    /// <summary>
    /// A host without a Google account can't open ports. Ports which are open when the account goes are closed; the saved switch
    /// stays, so that they open again after the next sign-in.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PortsNeedTheLinkedAccountAndTheSwitchStaysSavedAsync()
    {
        var settings = new HostSettings();
        var isLinked = false;
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        using var engine = new UpnpPortForwardingEngine(() => settings, _ => { }, () => 8080, () => BuildAllRealmSnapshots(), transport, NullLogger.Instance, actorPortProvider: () => 19999, isAllowed: () => isLinked);
        var wish = new UpnpApplyOptions(Enabled: true, AcknowledgeIpExposure: true);

        var refused = await engine.ApplyAsync(wish);
        Assert.That(refused.ErrorCode, Is.EqualTo(UpnpErrorCodes.NeedsGoogleAccount));
        Assert.That(settings.UpnpEnabled, Is.False);
        Assert.That(transport.AddCalls, Is.Empty);

        isLinked = true;
        var opened = await engine.ApplyAsync(wish);
        Assert.That(opened.State, Is.EqualTo(UpnpServiceState.Active));

        isLinked = false;
        var closed = await engine.RefreshAsync();
        Assert.That(closed.Enabled, Is.False);
        Assert.That(transport.DeleteCalls, Is.Not.Empty);
        Assert.That(settings.UpnpEnabled, Is.True);

        isLinked = true;
        Assert.That((await engine.RefreshAsync()).State, Is.EqualTo(UpnpServiceState.Active));
    }

    /// <summary>Enabling without AcknowledgeIpExposure returns upnpIpWarningRequired and does not persist or open ports.</summary>
    [Test]
    public async Task ApplyWithoutIpAcknowledgementRefusesAndLeavesSettingsUntouchedAsync()
    {
        var settings = new HostSettings { UpnpEnabled = false };
        var saved = false;
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        using var engine = CreateEngine(settings, _ => saved = true, () => 8080, () => BuildAllRealmSnapshots(), transport);

        var result = await engine.ApplyAsync(new UpnpApplyOptions(Enabled: true, AcknowledgeIpExposure: false));

        Assert.That(result.ErrorCode, Is.EqualTo(UpnpErrorCodes.IpWarningRequired));
        Assert.That(result.Enabled, Is.False);
        Assert.That(result.State, Is.EqualTo(UpnpServiceState.Disabled));
        Assert.That(result.MessageEn, Does.Contain("IP"));
        Assert.That(result.MessageVi, Does.Contain("IP"));
        Assert.That(saved, Is.False);
        Assert.That(settings.UpnpEnabled, Is.False);
        Assert.That(transport.DiscoverCalls, Is.EqualTo(0));
        Assert.That(transport.AddCalls, Is.Empty);
    }

    /// <summary>Enumerates WebPort plus ConnectServer, GameServer, and ChatServer across all 4 realms including custom ports.</summary>
    [Test]
    public void AllowlistEnumeratesAllFourRealmsAndCustomPorts()
    {
        var settings = new HostSettings
        {
            WebPort = 18080,
            AdminPort = 8095,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        var snapshots = BuildAllRealmSnapshots(customAdvertisedDelta: 2000);
        var context = new UpnpAllowlistContext(settings, WebPort: 18080, snapshots, IncludeWebPort: true, IncludeGamePorts: true, ActorPort: 19999);

        var eligible = UpnpPortAllowlist.ResolveEligible(context);

        Assert.That(eligible, Has.Some.Matches<UpnpPortMappingRequest>(p => p.Role == "Web" && p.RealmKey == null && p.InternalPort == 18080 && p.ExternalPort == 18080 && p.Protocol == "TCP"));
        foreach (var realm in new[] { "s6", "s9", "arena", "classic" })
        {
            Assert.That(eligible, Has.Some.Matches<UpnpPortMappingRequest>(p => p.RealmKey == realm && p.Role == "ConnectServer"));
            Assert.That(eligible, Has.Some.Matches<UpnpPortMappingRequest>(p => p.RealmKey == realm && p.Role == "GameServer" && p.ExternalPort == p.InternalPort + 2000));
            Assert.That(eligible, Has.Some.Matches<UpnpPortMappingRequest>(p => p.RealmKey == realm && p.Role == "ChatServer"));
        }

        // An advertised port colliding with a BridgePort (+1000) is fail-closed refused.
        var collidingSnapshots = BuildAllRealmSnapshots(customAdvertisedDelta: 1000);
        var collidingEligible = UpnpPortAllowlist.ResolveEligible(context with { Snapshots = collidingSnapshots });
        Assert.That(collidingEligible.Any(p => p.Role == "GameServer"), Is.False);

        // Disabled realm is excluded.
        settings.ClassicEnabled = false;
        var withoutClassic = UpnpPortAllowlist.ResolveEligible(context with { Settings = settings });
        Assert.That(withoutClassic.Any(p => p.RealmKey == "classic"), Is.False);
    }

    /// <summary>Explicitly refuses AdminPort+0..3, DatabasePort, 5432, BridgePort, HNMO_ACTOR_PORT, and invalid ports.</summary>
    [TestCase(8095)]
    [TestCase(8096)]
    [TestCase(8097)]
    [TestCase(8098)]
    [TestCase(55432)]
    [TestCase(5432)]
    [TestCase(45406)]
    [TestCase(19999)]
    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(65536)]
    public void AllowlistHardRefusesProtectedAndInvalidPorts(int forbiddenPort)
    {
        var settings = new HostSettings
        {
            WebPort = 8080,
            AdminPort = 8095,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        var snapshots = BuildAllRealmSnapshots();
        var context = new UpnpAllowlistContext(settings, WebPort: 8080, snapshots, IncludeWebPort: true, IncludeGamePorts: true, ActorPort: 19999);

        var eligible = UpnpPortAllowlist.ResolveEligible(context);
        Assert.That(eligible.Any(p => p.InternalPort == forbiddenPort || p.ExternalPort == forbiddenPort), Is.False);

        var forged = new UpnpPortMappingRequest(forbiddenPort, forbiddenPort, "TCP", "GameServer", "s6", "forged");
        var valid = UpnpPortAllowlist.TryValidate(forged, context, out var errorCode, out _);
        Assert.That(valid, Is.False);
        Assert.That(errorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));
    }

    /// <summary>IGD v1 and v2 full happy path, lease clamping, refresh renewal, scoped unmap, and shutdown cleanup.</summary>
    [TestCase(UpnpProtocolKind.UpnpIgdV1)]
    [TestCase(UpnpProtocolKind.UpnpIgdV2)]
    public async Task IgdFullLifecycleMapsRenewsScopedUnmapsAndCleansUpOnlyOwnedAsync(UpnpProtocolKind protocol)
    {
        var settings = new HostSettings { WebPort = 8080, SeasonSixEnabled = true };
        HostSettings? savedSettings = null;
        var transport = new FakeGatewayTransport(protocol, GatewayIp, PublicWanIp, LocalLanIp);
        var snapshots = new[] { BuildRealmSnapshot("s6", 44406, 55901, 55980) };
        using var engine = CreateEngine(settings, s => savedSettings = s, () => 8080, () => snapshots, transport);
        using var hosted = new UpnpPortForwardingHostedService(engine, NullLogger<UpnpPortForwardingHostedService>.Instance);

        var active = await engine.ApplyAsync(new UpnpApplyOptions(
            Enabled: true,
            IncludeWebPort: true,
            IncludeGamePorts: true,
            LeaseDurationSeconds: 10, // clamped to 300
            AcknowledgeIpExposure: true));

        Assert.That(active.Enabled, Is.True);
        Assert.That(active.State, Is.EqualTo(UpnpServiceState.Active));
        Assert.That(active.ActiveProtocol, Is.EqualTo(protocol));
        Assert.That(active.ExternalIpAddress, Is.EqualTo(PublicWanIp.ToString()));
        Assert.That(active.IsCgnatOrDoubleNat, Is.False);
        Assert.That(active.ErrorCode, Is.Null);
        Assert.That(active.Mappings, Has.Count.EqualTo(4));
        Assert.That(active.Mappings.All(m => m.Mapped && m.LeaseDurationSeconds == 300), Is.True);
        Assert.That(savedSettings!.UpnpLeaseDurationSeconds, Is.EqualTo(300));
        Assert.That(engine.OwnedMappingCount, Is.EqualTo(4));

        // Refresh renews leases.
        var addCountBeforeRefresh = transport.AddCalls.Count;
        var refreshed = await engine.RefreshAsync();
        Assert.That(refreshed.State, Is.EqualTo(UpnpServiceState.Active));
        Assert.That(transport.AddCalls.Count, Is.EqualTo(addCountBeforeRefresh + 4));

        // Reducing scope unmaps only the removed Web port.
        var reduced = await engine.ApplyAsync(new UpnpApplyOptions(
            Enabled: true,
            IncludeWebPort: false,
            IncludeGamePorts: true,
            LeaseDurationSeconds: 999999, // clamped to 86400
            AcknowledgeIpExposure: true));
        Assert.That(reduced.State, Is.EqualTo(UpnpServiceState.Active));
        Assert.That(reduced.Mappings, Has.Count.EqualTo(3));
        Assert.That(savedSettings.UpnpLeaseDurationSeconds, Is.EqualTo(86400));
        Assert.That(transport.DeleteCalls.Select(d => d.ExternalPort), Is.EqualTo(new[] { 8080 }));

        // Graceful shutdown removes remaining 3 HNMO-owned mappings and nothing else.
        await hosted.StopAsync(CancellationToken.None);
        Assert.That(engine.OwnedMappingCount, Is.EqualTo(0));
        Assert.That(transport.DeleteCalls.Select(d => d.ExternalPort), Is.EquivalentTo(new[] { 8080, 44406, 55901, 55980 }));
    }

    /// <summary>Partial mapping failure yields Partial state and upnpPartialMapping with per-port error codes.</summary>
    [Test]
    public async Task PartialFailureReportsConflictAndPermissionDeniedAsync()
    {
        var settings = new HostSettings { WebPort = 8080, SeasonSixEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        transport.MapErrors[55901] = (UpnpErrorCodes.PortConflict, "ConflictInMappingEntry");
        transport.MapErrors[55980] = (UpnpErrorCodes.PermissionDenied, "Action not authorized");
        var snapshots = new[] { BuildRealmSnapshot("s6", 44406, 55901, 55980) };
        using var engine = CreateEngine(settings, _ => { }, () => 8080, () => snapshots, transport);

        var status = await engine.ApplyAsync(new UpnpApplyOptions(true, true, true, 3600, AcknowledgeIpExposure: true));

        Assert.That(status.State, Is.EqualTo(UpnpServiceState.Partial));
        Assert.That(status.ErrorCode, Is.EqualTo(UpnpErrorCodes.PartialMapping));
        Assert.That(status.Mappings.Single(m => m.ExternalPort == 8080).Mapped, Is.True);
        Assert.That(status.Mappings.Single(m => m.ExternalPort == 55901).ErrorCode, Is.EqualTo(UpnpErrorCodes.PortConflict));
        Assert.That(status.Mappings.Single(m => m.ExternalPort == 55980).ErrorCode, Is.EqualTo(UpnpErrorCodes.PermissionDenied));

        // Disabling removes only successfully mapped HNMO-owned ports (8080, 44406).
        var disabled = await engine.ApplyAsync(new UpnpApplyOptions(false));
        Assert.That(disabled.State, Is.EqualTo(UpnpServiceState.Disabled));
        Assert.That(disabled.ErrorCode, Is.EqualTo(UpnpErrorCodes.Disabled));
        Assert.That(transport.DeleteCalls.Select(d => d.ExternalPort), Is.EquivalentTo(new[] { 8080, 44406 }));
    }

    /// <summary>CGNAT, RFC 1918, loopback, and link-local WAN IPs trigger upnpCgnatDetected and recommend Cloudflare Tunnel.</summary>
    [TestCase("100.64.0.1")]
    [TestCase("100.127.255.254")]
    [TestCase("10.0.0.1")]
    [TestCase("172.16.5.4")]
    [TestCase("192.168.100.1")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.10.2")]
    public async Task CgnatAndDoubleNatIpsAreDetectedAndRecommendCloudflareTunnelAsync(string wanIpText)
    {
        var settings = new HostSettings { WebPort = 8080, SeasonSixEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, IPAddress.Parse(wanIpText), LocalLanIp);
        using var engine = CreateEngine(settings, _ => { }, () => 8080, () => [], transport);

        var status = await engine.ApplyAsync(new UpnpApplyOptions(true, true, true, 3600, AcknowledgeIpExposure: true));

        Assert.That(status.State, Is.EqualTo(UpnpServiceState.Unavailable));
        Assert.That(status.IsCgnatOrDoubleNat, Is.True);
        Assert.That(status.ErrorCode, Is.EqualTo(UpnpErrorCodes.CgnatDetected));
        Assert.That(status.ExternalIpAddress, Is.EqualTo(wanIpText));
        Assert.That(status.MessageEn, Does.Contain("Cloudflare Tunnel"));
        Assert.That(status.MessageVi, Does.Contain("Cloudflare Tunnel"));
        Assert.That(transport.AddCalls, Is.Empty);
    }

    /// <summary>SSRF guards reject off-gateway hosts, non-HTTP schemes, loopback/metadata, redirects, DTD XML, and oversized XML.</summary>
    [Test]
    public async Task SsrfAndXmlHardeningRejectUnsafeGatewayResponsesAsync()
    {
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://192.168.1.1:5000/ctl/IPConn"), GatewayIp, out _), Is.True);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://192.168.1.2:5000/ctl/IPConn"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://203.0.113.9:5000/ctl/IPConn"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("https://192.168.1.1:5000/ctl/IPConn"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://127.0.0.1:5000/ctl/IPConn"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://169.254.169.254/latest/meta-data/"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://user:pass@192.168.1.1:5000/ctl"), GatewayIp, out _), Is.False);

        // Redirects are never followed.
        var redirectFollowed = false;
        using var redirectHandler = new StubHttpHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/redirect")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Found);
                resp.Headers.Location = new Uri("http://169.254.169.254/latest/meta-data/");
                return Task.FromResult(resp);
            }

            redirectFollowed = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var transport = new DefaultUpnpGatewayTransport(NullLogger.Instance, httpHandlerOverride: redirectHandler, defaultGatewayOverride: () => GatewayIp);
        var redirectedGateway = await transport.FetchAndParseDescriptionAsync(new Uri("http://192.168.1.1:5000/redirect"), GatewayIp, CancellationToken.None);
        Assert.That(redirectedGateway, Is.Null);
        Assert.That(redirectFollowed, Is.False);

        // DTD / XXE payload rejected.
        var dtdXml = "<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><root>&xxe;</root>";
        var parsedDtd = UpnpWireProtocol.ParseIgdDescription(dtdXml, new Uri("http://192.168.1.1:5000/root.xml"), GatewayIp, out _);
        Assert.That(parsedDtd, Is.Null);

        // Control URL pointing off-gateway rejected.
        var offGatewayXml = """
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device><serviceList><service>
                <serviceType>urn:schemas-upnp-org:service:WANIPConnection:2</serviceType>
                <controlURL>http://192.168.1.99:5000/evil</controlURL>
              </service></serviceList></device>
            </root>
            """;
        var parsedEvil = UpnpWireProtocol.ParseIgdDescription(offGatewayXml, new Uri("http://192.168.1.1:5000/root.xml"), GatewayIp, out _);
        Assert.That(parsedEvil, Is.Null);

        // Oversized XML (> 64 KiB) rejected.
        using var bigHandler = new StubHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new string('A', UpnpSsrfGuard.MaxXmlBytes + 1024), Encoding.UTF8, "text/xml"),
            }));
        using var bigTransport = new DefaultUpnpGatewayTransport(NullLogger.Instance, httpHandlerOverride: bigHandler);
        var bigResult = await bigTransport.FetchAndParseDescriptionAsync(new Uri("http://192.168.1.1:5000/big.xml"), GatewayIp, CancellationToken.None);
        Assert.That(bigResult, Is.Null);
    }

    /// <summary>SOAP fault parsing maps 718 to portConflict and 606 to permissionDenied; NAT-PMP and PCP wire codecs round-trip.</summary>
    [Test]
    public async Task SoapFaultsNatPmpAndPcpWireCodecsWorkCorrectlyAsync()
    {
        var conflictFault = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError><errorCode>718</errorCode><errorDescription>ConflictInMappingEntry</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>";
        Assert.That(UpnpWireProtocol.ParseSoapFault(conflictFault, HttpStatusCode.InternalServerError).ErrorCode, Is.EqualTo(UpnpErrorCodes.PortConflict));

        var authFault = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError><errorCode>606</errorCode></UPnPError></detail></s:Fault></s:Body></s:Envelope>";
        Assert.That(UpnpWireProtocol.ParseSoapFault(authFault, HttpStatusCode.InternalServerError).ErrorCode, Is.EqualTo(UpnpErrorCodes.PermissionDenied));

        // NAT-PMP wire exchange via fake UDP handler.
        var lastNatPmpLifetimes = new List<uint>();
        using var natPmpTransport = new DefaultUpnpGatewayTransport(
            NullLogger.Instance,
            udpExchangeOverride: (_, req, _) =>
            {
                if (req.Length == 2 && req[0] == 0 && req[1] == 0)
                {
                    var resp = new byte[12];
                    resp[0] = 0;
                    resp[1] = 128;
                    PublicWanIp.TryWriteBytes(resp.AsSpan(8, 4), out _);
                    return Task.FromResult<byte[]?>(resp);
                }

                if (req.Length == 12 && req[0] == 0 && req[1] == 2)
                {
                    var lifetime = BinaryPrimitives.ReadUInt32BigEndian(req.AsSpan(8, 4));
                    lastNatPmpLifetimes.Add(lifetime);
                    var resp = new byte[16];
                    resp[0] = 0;
                    resp[1] = 130;
                    req.AsSpan(4, 2).CopyTo(resp.AsSpan(8, 2));
                    req.AsSpan(6, 2).CopyTo(resp.AsSpan(10, 2));
                    BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(12, 4), lifetime);
                    return Task.FromResult<byte[]?>(resp);
                }

                return Task.FromResult<byte[]?>(null);
            },
            defaultGatewayOverride: () => GatewayIp);

        var natGw = new UpnpDiscoveredGateway(UpnpProtocolKind.NatPmp, GatewayIp, null, null);
        var natIp = await natPmpTransport.GetExternalIpAsync(natGw, CancellationToken.None);
        Assert.That(natIp.Ok, Is.True);
        Assert.That(natIp.ExternalIp, Is.EqualTo(PublicWanIp));
        var webReq = new UpnpPortMappingRequest(8080, 8080, "TCP", "Web", null, "HNMO Web");
        var natMap = await natPmpTransport.AddPortMappingAsync(natGw, webReq, LocalLanIp, 3600, CancellationToken.None);
        Assert.That(natMap.Ok, Is.True);
        Assert.That(natMap.GrantedLeaseSeconds, Is.EqualTo(3600));
        var natUnmap = await natPmpTransport.DeletePortMappingAsync(natGw, webReq, CancellationToken.None);
        Assert.That(natUnmap.Ok, Is.True);
        Assert.That(lastNatPmpLifetimes, Is.EqualTo(new uint[] { 3600u, 0u }));

        // PCP wire exchange including nonce echo and unmap Lifetime = 0.
        var pcpLifetimes = new List<uint>();
        using var pcpTransport = new DefaultUpnpGatewayTransport(
            NullLogger.Instance,
            udpExchangeOverride: (_, req, _) =>
            {
                if (req.Length == 60 && req[0] == 2 && req[1] == 1)
                {
                    var lifetime = BinaryPrimitives.ReadUInt32BigEndian(req.AsSpan(4, 4));
                    pcpLifetimes.Add(lifetime);
                    var resp = new byte[60];
                    resp[0] = 2;
                    resp[1] = 0x81;
                    BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(4, 4), lifetime);
                    req.AsSpan(24, 12).CopyTo(resp.AsSpan(24, 12)); // echo nonce
                    resp[36] = 6; // TCP protocol
                    req.AsSpan(40, 2).CopyTo(resp.AsSpan(40, 2)); // echo internal port
                    req.AsSpan(42, 2).CopyTo(resp.AsSpan(42, 2)); // echo assigned external port
                    PublicWanIp.MapToIPv6().TryWriteBytes(resp.AsSpan(44, 16), out _);
                    return Task.FromResult<byte[]?>(resp);
                }

                return Task.FromResult<byte[]?>(null);
            },
            defaultGatewayOverride: () => GatewayIp);

        var pcpGw = new UpnpDiscoveredGateway(UpnpProtocolKind.Pcp, GatewayIp, null, null);
        var pcpMap = await pcpTransport.AddPortMappingAsync(pcpGw, webReq, LocalLanIp, 1800, CancellationToken.None);
        Assert.That(pcpMap.Ok, Is.True);
        Assert.That(pcpMap.AssignedExternalIp, Is.EqualTo(PublicWanIp));
        var pcpUnmap = await pcpTransport.DeletePortMappingAsync(pcpGw, webReq, CancellationToken.None);
        Assert.That(pcpUnmap.Ok, Is.True);
        Assert.That(pcpLifetimes, Is.EqualTo(new uint[] { 1800u, 0u }));

        // PCP nonce mismatch fails closed.
        var badNonce = new byte[60];
        badNonce[0] = 2;
        badNonce[1] = 0x81;
        var badParse = UpnpWireProtocol.ParsePcpMapResponse(badNonce, Enumerable.Repeat((byte)0x55, 12).ToArray());
        Assert.That(badParse.Ok, Is.False);
    }

    /// <summary>Bridge /api/control/upnp/* enforces HasHostToken, returns upnpHostOnly on forwarded apply, and round-trips JSON.</summary>
    [Test]
    public async Task BridgeControlUpnpEndpointsEnforceAuthAndRoundTripAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-upnp-ep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var settings = new HostSettings { WebPort = 8080, SeasonSixEnabled = true };
        var fakeTransport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        var engine = CreateEngine(settings, _ => { }, () => 8080, () => [BuildRealmSnapshot("s6", 44406, 55901, 55980)], fakeTransport);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        var options = new LauncherOptions { HostSetupToken = token, SavePath = tempRoot, WebPort = 8080 };
        ControlEndpoints.Map(app, null, null, options, tempRoot, tempRoot, new HttpClient(), NullLogger.Instance, upnpService: engine);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // Missing host token -> 403 Forbidden with consistent UpnpStatusSnapshot JSON.
            var unauth = await client.GetAsync("/api/control/upnp/status");
            Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var unauthSnap = await unauth.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(unauthSnap!.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));

            var unauthPorts = await client.GetAsync("/api/control/upnp/ports");
            Assert.That(unauthPorts.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var unauthPortsSnap = await unauthPorts.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(unauthPortsSnap!.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));

            // Forwarded request with valid token -> 403 upnpHostOnly on apply.
            using var forwardedReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/upnp/apply")
            {
                Content = JsonContent.Create(new UpnpApplyOptions(true, true, true, 3600, true), options: JsonOptions),
            };
            forwardedReq.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, token);
            forwardedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
            var forwardedResp = await client.SendAsync(forwardedReq);
            Assert.That(forwardedResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var hostOnlySnap = await forwardedResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(hostOnlySnap!.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));

            // Authorized loopback calls round-trip cleanly.
            client.DefaultRequestHeaders.TryAddWithoutValidation(HostSetupSecret.HeaderName, token);
            var ports = await client.GetFromJsonAsync<List<UpnpPortMappingRequest>>("/api/control/upnp/ports", JsonOptions);
            Assert.That(ports, Has.Count.EqualTo(3), "the web game only when the host chose it");

            var applyResp = await client.PostAsJsonAsync("/api/control/upnp/apply", new UpnpApplyOptions(true, true, true, 3600, true), JsonOptions);
            Assert.That(applyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var applied = await applyResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(applied!.State, Is.EqualTo(UpnpServiceState.Active));
            Assert.That(applied.Mappings, Has.Count.EqualTo(4));

            // Invalid JSON -> 400 BadRequest with consistent UpnpStatusSnapshot JSON.
            using var badJsonContent = new StringContent("{not-json", Encoding.UTF8, "application/json");
            var badJsonResp = await client.PostAsync("/api/control/upnp/apply", badJsonContent);
            Assert.That(badJsonResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var badJsonSnap = await badJsonResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(badJsonSnap!.ErrorCode, Is.EqualTo(UpnpErrorCodes.UnknownError));
            Assert.That(badJsonSnap.State, Is.EqualTo(UpnpServiceState.Error));

            var clearResp = await client.PostAsync("/api/control/upnp/clear", null);
            Assert.That(clearResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var cleared = await clearResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(cleared!.Mappings, Is.Empty);
            Assert.That(cleared.State, Is.EqualTo(UpnpServiceState.Disabled));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            engine.Dispose();
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>Verifies UDP source IP+port validation helper and connected loopback ExchangeUdpAsync.</summary>
    [Test]
    public async Task UdpSourceVerificationRejectsSpoofedSourceAsync()
    {
        var expected = new IPEndPoint(GatewayIp, UpnpWireProtocol.NatPmpPcpPort);
        Assert.That(DefaultUpnpGatewayTransport.IsExpectedUdpSource(new IPEndPoint(GatewayIp, UpnpWireProtocol.NatPmpPcpPort), expected), Is.True);
        Assert.That(DefaultUpnpGatewayTransport.IsExpectedUdpSource(new IPEndPoint(GatewayIp.MapToIPv6(), UpnpWireProtocol.NatPmpPcpPort), expected), Is.True);
        Assert.That(DefaultUpnpGatewayTransport.IsExpectedUdpSource(new IPEndPoint(IPAddress.Parse("192.168.1.99"), UpnpWireProtocol.NatPmpPcpPort), expected), Is.False);
        Assert.That(DefaultUpnpGatewayTransport.IsExpectedUdpSource(new IPEndPoint(GatewayIp, 5352), expected), Is.False);

        using var targetServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var spoofer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var targetEndpoint = (IPEndPoint)targetServer.Client.LocalEndPoint!;
        byte[] validReply = [0x01, 0x02, 0x03];
        byte[] spoofReply = [0xDE, 0xAD, 0xBE];

        var serverTask = Task.Run(async () =>
        {
            var received = await targetServer.ReceiveAsync();
            // Send spoofed packet from wrong port first, then real reply from target endpoint.
            await spoofer.SendAsync(spoofReply, spoofReply.Length, received.RemoteEndPoint);
            await Task.Delay(50);
            await targetServer.SendAsync(validReply, validReply.Length, received.RemoteEndPoint);
        });

        using var transport = new DefaultUpnpGatewayTransport(NullLogger.Instance);
        var reply = await transport.ExchangeUdpAsync(targetEndpoint, [0xAA], CancellationToken.None);
        await serverTask;

        Assert.That(reply, Is.EqualTo(validReply));
    }

    /// <summary>DiscoverSsdpAsync fails closed when defaultGateway is null or non-private without falling back to host NIC.</summary>
    [Test]
    public async Task DiscoverSsdpFailsClosedWhenDefaultGatewayMissingOrPublicAsync()
    {
        using var nullGwTransport = new DefaultUpnpGatewayTransport(NullLogger.Instance, defaultGatewayOverride: () => null);
        Assert.That(await nullGwTransport.DiscoverSsdpAsync(CancellationToken.None), Is.Null);
        Assert.That(await nullGwTransport.DiscoverGatewayAsync(CancellationToken.None), Is.Null);

        using var publicGwTransport = new DefaultUpnpGatewayTransport(NullLogger.Instance, defaultGatewayOverride: () => PublicWanIp);
        Assert.That(await publicGwTransport.DiscoverSsdpAsync(CancellationToken.None), Is.Null);
        Assert.That(await publicGwTransport.DiscoverGatewayAsync(CancellationToken.None), Is.Null);
    }

    /// <summary>Empty or wrong-length PCP nonces throw ArgumentException; port/protocol mismatches fail closed and unmap unexpected ports.</summary>
    [Test]
    public async Task PcpAndNatPmpValidateNonceProtocolAndAssignedPortsAsync()
    {
        var validPcp = new byte[60];
        validPcp[0] = 2;
        validPcp[1] = 0x81;
        validPcp[36] = 6;
        Assert.Throws<ArgumentException>(() => UpnpWireProtocol.ParsePcpMapResponse(validPcp, ReadOnlySpan<byte>.Empty));
        Assert.Throws<ArgumentException>(() => UpnpWireProtocol.ParsePcpMapResponse(validPcp, new byte[11]));
        Assert.Throws<ArgumentException>(() => UpnpWireProtocol.ParsePcpMapResponse(validPcp, new byte[13]));

        // NAT-PMP internal port mismatch & external port mismatch with best-effort unmap.
        var natPmpBadInternal = new byte[16];
        natPmpBadInternal[0] = 0;
        natPmpBadInternal[1] = 130;
        BinaryPrimitives.WriteUInt16BigEndian(natPmpBadInternal.AsSpan(8, 2), 9999);
        BinaryPrimitives.WriteUInt16BigEndian(natPmpBadInternal.AsSpan(10, 2), 8080);
        BinaryPrimitives.WriteUInt32BigEndian(natPmpBadInternal.AsSpan(12, 4), 3600);
        Assert.That(UpnpWireProtocol.ParseNatPmpMapResponse(natPmpBadInternal, 8080, 8080).ErrorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));

        var natPmpUnmaps = new List<(int ExtPort, uint Lifetime)>();
        using var natPmpTransport = new DefaultUpnpGatewayTransport(
            NullLogger.Instance,
            udpExchangeOverride: (_, req, _) =>
            {
                var lifetime = BinaryPrimitives.ReadUInt32BigEndian(req.AsSpan(8, 4));
                var extPort = BinaryPrimitives.ReadUInt16BigEndian(req.AsSpan(6, 2));
                if (lifetime == 0)
                {
                    natPmpUnmaps.Add((extPort, lifetime));
                    return Task.FromResult<byte[]?>(null);
                }

                var resp = new byte[16];
                resp[0] = 0;
                resp[1] = 130;
                BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(8, 2), 8080);
                BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(10, 2), 12345); // unexpected external port
                BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(12, 4), 3600);
                return Task.FromResult<byte[]?>(resp);
            },
            defaultGatewayOverride: () => GatewayIp);

        var natGw = new UpnpDiscoveredGateway(UpnpProtocolKind.NatPmp, GatewayIp, null, null);
        var req = new UpnpPortMappingRequest(8080, 8080, "TCP", "Web", null, "HNMO Web");
        var natMismatch = await natPmpTransport.AddPortMappingAsync(natGw, req, LocalLanIp, 3600, CancellationToken.None);
        Assert.That(natMismatch.Ok, Is.False);
        Assert.That(natMismatch.ErrorCode, Is.EqualTo(UpnpErrorCodes.PortConflict));
        Assert.That(natPmpUnmaps, Is.EqualTo(new[] { (12345, 0u) }));

        // PCP protocol mismatch, internal port mismatch, and external port mismatch with best-effort unmap.
        var nonce = Enumerable.Repeat((byte)0x42, 12).ToArray();
        var pcpBadProto = new byte[60];
        pcpBadProto[0] = 2;
        pcpBadProto[1] = 0x81;
        nonce.CopyTo(pcpBadProto.AsSpan(24, 12));
        pcpBadProto[36] = 17; // UDP instead of TCP
        Assert.That(UpnpWireProtocol.ParsePcpMapResponse(pcpBadProto, nonce, 8080, 8080).ErrorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));

        var pcpBadInternal = (byte[])pcpBadProto.Clone();
        pcpBadInternal[36] = 6;
        BinaryPrimitives.WriteUInt16BigEndian(pcpBadInternal.AsSpan(40, 2), 9999);
        BinaryPrimitives.WriteUInt16BigEndian(pcpBadInternal.AsSpan(42, 2), 8080);
        Assert.That(UpnpWireProtocol.ParsePcpMapResponse(pcpBadInternal, nonce, 8080, 8080).ErrorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));

        var pcpUnmaps = new List<(int ExtPort, uint Lifetime)>();
        using var pcpTransport = new DefaultUpnpGatewayTransport(
            NullLogger.Instance,
            udpExchangeOverride: (_, pkt, _) =>
            {
                var lifetime = BinaryPrimitives.ReadUInt32BigEndian(pkt.AsSpan(4, 4));
                var extPort = BinaryPrimitives.ReadUInt16BigEndian(pkt.AsSpan(42, 2));
                if (lifetime == 0)
                {
                    pcpUnmaps.Add((extPort, lifetime));
                    return Task.FromResult<byte[]?>(null);
                }

                var resp = new byte[60];
                resp[0] = 2;
                resp[1] = 0x81;
                BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(4, 4), 1800);
                pkt.AsSpan(24, 12).CopyTo(resp.AsSpan(24, 12));
                resp[36] = 6;
                BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(40, 2), 8080);
                BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(42, 2), 23456); // unexpected external port
                PublicWanIp.MapToIPv6().TryWriteBytes(resp.AsSpan(44, 16), out _);
                return Task.FromResult<byte[]?>(resp);
            },
            defaultGatewayOverride: () => GatewayIp);

        var pcpGw = new UpnpDiscoveredGateway(UpnpProtocolKind.Pcp, GatewayIp, null, null);
        var pcpMismatch = await pcpTransport.AddPortMappingAsync(pcpGw, req, LocalLanIp, 1800, CancellationToken.None);
        Assert.That(pcpMismatch.Ok, Is.False);
        Assert.That(pcpMismatch.ErrorCode, Is.EqualTo(UpnpErrorCodes.PortConflict));
        Assert.That(pcpUnmaps, Is.EqualTo(new[] { (23456, 0u) }));
    }

    /// <summary>Verifies L1-L10 hardening: URL fragment/IPv4-mapped IPv6, bounds, SSDP status/cap, SOAP sanitization, IP classifier, engine lease/cleanup, allowlist, and HostOnly X-Original-*.</summary>
    [Test]
    public async Task AdditionalSecurityHardeningChecksPassAsync()
    {
        // L1: fragment and IPv4-mapped IPv6 literal rejected.
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://192.168.1.1:5000/ctl#frag"), GatewayIp, out _), Is.False);
        Assert.That(UpnpSsrfGuard.ValidateDeviceUrl(new Uri("http://[::ffff:192.168.1.1]:5000/ctl"), GatewayIp, out _), Is.False);

        // L2: port and lifetime bounds enforced in wire builders and AddPortMappingAsync.
        Assert.Throws<ArgumentOutOfRangeException>(() => UpnpWireProtocol.BuildNatPmpMapTcpRequest(0, 8080, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpnpWireProtocol.BuildNatPmpMapTcpRequest(8080, 65536, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpnpWireProtocol.BuildNatPmpMapTcpRequest(8080, 8080, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpnpWireProtocol.BuildPcpMapTcpRequest(LocalLanIp, 0, 8080, 60, new byte[12]));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpnpWireProtocol.BuildPcpMapTcpRequest(LocalLanIp, 8080, 8080, -1, new byte[12]));
        using var gwTransport = new DefaultUpnpGatewayTransport(NullLogger.Instance);
        var udpReq = new UpnpPortMappingRequest(8080, 8080, "UDP", "Web", null, "HNMO");
        var gw = new UpnpDiscoveredGateway(UpnpProtocolKind.NatPmp, GatewayIp, null, null);
        Assert.That((await gwTransport.AddPortMappingAsync(gw, udpReq, LocalLanIp, 300, CancellationToken.None)).ErrorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));
        var tcpReq = new UpnpPortMappingRequest(8080, 8080, "TCP", "Web", null, "HNMO");
        Assert.That((await gwTransport.AddPortMappingAsync(gw, tcpReq, LocalLanIp, -5, CancellationToken.None)).ErrorCode, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));

        // L4: SSDP status line validation and 8 KiB cap.
        Assert.That(UpnpWireProtocol.ParseSsdpLocation("HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1:5000/root.xml\r\n\r\n"), Is.Not.Null);
        Assert.That(UpnpWireProtocol.ParseSsdpLocation("NOTIFY * HTTP/1.1\r\nLOCATION: http://192.168.1.1:5000/root.xml\r\n\r\n"), Is.Null);
        Assert.That(UpnpWireProtocol.ParseSsdpLocation("HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1:5000/" + new string('a', UpnpWireProtocol.MaxSsdpPacketBytes) + "\r\n\r\n"), Is.Null);

        // L5: SOAP fault truncates to 200 chars and strips control/bidi characters.
        var dirtyDesc = "bad\r\n\u202E" + new string('X', 300);
        var dirtyFault = $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError><errorCode>718</errorCode><errorDescription>{dirtyDesc}</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>";
        var (_, sanitizedDetail) = UpnpWireProtocol.ParseSoapFault(dirtyFault, HttpStatusCode.InternalServerError);
        Assert.That(sanitizedDetail.Contains('\r'), Is.False);
        Assert.That(sanitizedDetail.Contains('\n'), Is.False);
        Assert.That(sanitizedDetail.Contains('\u202E'), Is.False);
        Assert.That(sanitizedDetail.Length, Is.LessThanOrEqualTo(220));

        // L6: additional non-public IPv4/IPv6 ranges detected, test public IP stays public.
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(new IPAddress([192, 0, 0, 1])), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(new IPAddress([198, 18, 0, 1])), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(IPAddress.Parse("::192.0.2.1")), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(IPAddress.Parse("64:ff9b::192.0.2.1")), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(IPAddress.Parse("64:ff9b:1::1")), Is.True);
        Assert.That(UpnpIpClassifier.IsCgnatOrPrivateOrNonPublic(PublicWanIp), Is.False);

        // L7: zero granted lease treated as unmapped; huge lease clamped; failed delete retains owned mapping.
        var settings = new HostSettings { WebPort = 8080 };
        var fakeTransport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp)
        {
            OverrideGrantedLease = 0,
        };
        using (var zeroLeaseEngine = CreateEngine(settings, _ => { }, () => 8080, () => [], fakeTransport))
        {
            var res = await zeroLeaseEngine.ApplyAsync(new UpnpApplyOptions(true, true, false, 3600, AcknowledgeIpExposure: true));
            Assert.That(res.State, Is.EqualTo(UpnpServiceState.Error));
            Assert.That(res.Mappings[0].Mapped, Is.False);
            Assert.That(zeroLeaseEngine.OwnedMappingCount, Is.EqualTo(0));
        }

        fakeTransport.OverrideGrantedLease = int.MaxValue;
        fakeTransport.FailDeletes = true;
        using (var engine = CreateEngine(settings, _ => { }, () => 8080, () => [], fakeTransport))
        {
            var res = await engine.ApplyAsync(new UpnpApplyOptions(true, true, false, 3600, AcknowledgeIpExposure: true));
            Assert.That(res.Mappings[0].LeaseDurationSeconds, Is.EqualTo(UpnpErrorCodes.MaxLeaseDurationSeconds));
            Assert.That(engine.OwnedMappingCount, Is.EqualTo(1));

            var clearFail = await engine.ClearMappingsAsync();
            Assert.That(clearFail.State, Is.EqualTo(UpnpServiceState.Error));
            Assert.That(clearFail.Mappings, Has.Count.EqualTo(1));
            Assert.That(engine.OwnedMappingCount, Is.EqualTo(1));

            fakeTransport.FailDeletes = false;
            var clearOk = await engine.ClearMappingsAsync();
            Assert.That(clearOk.State, Is.EqualTo(UpnpServiceState.Disabled));
            Assert.That(clearOk.Mappings, Is.Empty);
            Assert.That(engine.OwnedMappingCount, Is.EqualTo(0));
        }

        // L10: allowlist guards null endpoints, AdvertisedPort < 0, non-Listening state, corrupted AdminPort fallback, Ordinal TCP.
        var badAdminSettings = new HostSettings { AdminPort = -1, SeasonSixEnabled = true };
        var mixedSnapshot = new RealmEndpointSnapshot(
            "s6",
            1,
            DateTime.UtcNow,
            1000,
            null,
            [
                null!,
                new RealmEndpointInfo("ConnectServer", null, null, "0.0.0.0", 44406, "Stopped", null, 44406, "127.0.0.1", 45406, "Bound", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("GameServer", 0, "s6", "0.0.0.0", 55901, "Bound", null, -5, "127.0.0.1", 56901, "Bound", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("ChatServer", null, null, "0.0.0.0", 55980, "Bound", null, 55980, "127.0.0.1", 56980, "Bound", null, 1, DateTime.UtcNow),
            ]);
        var allowCtx = new UpnpAllowlistContext(badAdminSettings, WebPort: 8095, [null!, mixedSnapshot], IncludeWebPort: true, IncludeGamePorts: true);
        var filtered = UpnpPortAllowlist.ResolveEligible(allowCtx);
        Assert.That(filtered.Select(p => p.ExternalPort), Is.EqualTo(new[] { 55980 })); // 8095 refused by fallback, Stopped and AdvertisedPort<0 excluded
        Assert.That(UpnpPortAllowlist.TryValidate(new UpnpPortMappingRequest(55980, 55980, "tcp", "ChatServer", "s6", "x"), allowCtx, out var protoErr, out _), Is.False);
        Assert.That(protoErr, Is.EqualTo(UpnpErrorCodes.InvalidPortRefused));

        // M6: HostOnly rejects X-Original-For, X-Original-Host, X-Original-Proto.
        foreach (var header in new[] { "X-Original-For", "X-Original-Host", "X-Original-Proto" })
        {
            var httpCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            httpCtx.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpCtx.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8080);
            httpCtx.Request.Headers[header] = "203.0.113.55";
            Assert.That(HostOnly.IsHostRequest(httpCtx), Is.False, header);
        }
    }

    /// <summary>
    /// The check every minute asks the router only when there is a reason: a season which started or stopped since, a router
    /// which didn't answer the last time, or a lease which runs out.
    /// </summary>
    [Test]
    public async Task TheCheckFollowsTheSeasonsAndARestartedRouterAsync()
    {
        var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        var clock = new SettableClock();
        IReadOnlyList<RealmEndpointSnapshot> running = [];
        using var engine = new UpnpPortForwardingEngine(
            () => settings, _ => { }, () => 8080, () => running, transport, NullLogger.Instance, clock, () => 19999);

        await engine.ApplyAsync(new UpnpApplyOptions(true, false, true, 3600, AcknowledgeIpExposure: true));
        Assert.That(transport.AddCalls, Is.Empty, "no season runs yet");
        Assert.That(await engine.CheckAsync(default), Is.False, "nothing changed");

        running = [BuildRealmSnapshot("s6", 44406, 55901, 55980)];
        Assert.That(await engine.CheckAsync(default), Is.True, "a season started");
        Assert.That(transport.AddCalls.Select(c => c.ExternalPort), Is.EquivalentTo(new[] { 44406, 55901, 55980 }));
        Assert.That(await engine.CheckAsync(default), Is.False);

        running = [BuildRealmSnapshot("s9", 44506, 56001, 56080)];
        Assert.That(await engine.CheckAsync(default), Is.True, "another season runs");
        Assert.That(transport.DeleteCalls.Select(c => c.ExternalPort), Is.EquivalentTo(new[] { 44406, 55901, 55980 }), "the ports of the stopped season are closed");

        clock.Now += TimeSpan.FromMinutes(29);
        running = [BuildRealmSnapshot("s9", 44506, 56001, 56080) with { FetchedUtc = clock.Now.UtcDateTime.AddMinutes(5) }];
        Assert.That(await engine.CheckAsync(default), Is.False);
        clock.Now += TimeSpan.FromMinutes(2);
        transport.HasGateway = false;
        Assert.That(await engine.CheckAsync(default), Is.True, "half of the lease is over");
        Assert.That((await engine.GetStatusAsync()).ErrorCode, Is.EqualTo(UpnpErrorCodes.NoGateway));

        transport.HasGateway = true;
        Assert.That(await engine.CheckAsync(default), Is.False, "not each minute");
        clock.Now += TimeSpan.FromMinutes(5);
        Assert.That(await engine.CheckAsync(default), Is.True, "tried again");
        Assert.That((await engine.GetStatusAsync()).State, Is.EqualTo(UpnpServiceState.Active));
    }

    /// <summary>
    /// Switched off in the settings file instead of on the card: the next look closes the ports in the router. One which the
    /// router does not close stays in the list, and a later refresh tries it again.
    /// </summary>
    [Test]
    public async Task SwitchedOffInTheFileClosesThePortsInTheRouterAsync()
    {
        var settings = new HostSettings { SeasonSixEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        var running = new[] { BuildRealmSnapshot("s6", 44406, 55901, 55980) };
        using var engine = CreateEngine(settings, _ => { }, () => 8080, () => running, transport);
        await engine.ApplyAsync(new UpnpApplyOptions(true, false, true, 3600, AcknowledgeIpExposure: true));
        Assert.That(engine.OwnedMappingCount, Is.EqualTo(3));

        settings.UpnpEnabled = false;
        transport.FailDeletes = true;
        Assert.That(await engine.CheckAsync(default), Is.True);
        var refused = await engine.GetStatusAsync();
        Assert.That((refused.Enabled, refused.State, refused.Mappings.Count), Is.EqualTo((false, UpnpServiceState.Error, 3)), "the host sees what is still open");

        transport.FailDeletes = false;
        transport.DeleteCalls.Clear();
        var closed = await engine.RefreshAsync();
        Assert.That(transport.DeleteCalls.Select(c => c.ExternalPort), Is.EquivalentTo(new[] { 44406, 55901, 55980 }));
        Assert.That(engine.OwnedMappingCount, Is.Zero);
        Assert.That((closed.Enabled, closed.State, closed.Mappings.Count), Is.EqualTo((false, UpnpServiceState.Disabled, 0)));
    }

    /// <summary>
    /// A router which refuses to close a port is asked again every five minutes, by itself: after switching off, after clearing the
    /// ports, and for a season which stopped. Once the port's time in the router is over there is nothing left to ask for.
    /// </summary>
    [TestCase("off")]
    [TestCase("clear")]
    [TestCase("stopped")]
    [TestCase("expired")]
    public async Task ARefusedPortIsClosedLaterByItselfAsync(string way)
    {
        var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        var clock = new SettableClock();
        IReadOnlyList<RealmEndpointSnapshot> running = [BuildRealmSnapshot("s6", 44406, 55901, 55980)];
        using var engine = new UpnpPortForwardingEngine(
            () => settings, _ => { }, () => 8080, () => running, transport, NullLogger.Instance, clock, () => 19999);
        await engine.ApplyAsync(new UpnpApplyOptions(true, false, true, 3600, AcknowledgeIpExposure: true));
        transport.AddCalls.Clear();

        transport.FailDeletes = true;
        switch (way)
        {
            case "clear":
                await engine.ClearMappingsAsync();
                break;
            case "stopped":
                running = [];
                await engine.CheckAsync(default);
                break;
            default:
                await engine.ApplyAsync(new UpnpApplyOptions(false, false, true, 3600, AcknowledgeIpExposure: false));
                break;
        }

        Assert.That(engine.OwnedMappingCount, Is.EqualTo(3), "the router refused");
        transport.DeleteCalls.Clear();
        Assert.That(await engine.CheckAsync(default), Is.False, "not each minute");
        Assert.That(transport.DeleteCalls, Is.Empty);

        transport.FailDeletes = way == "expired";
        clock.Now += way == "expired" ? TimeSpan.FromMinutes(61) : TimeSpan.FromMinutes(5);
        Assert.That(await engine.CheckAsync(default), Is.True);
        Assert.That(transport.DeleteCalls, Has.Count.EqualTo(way == "expired" ? 0 : 3));
        Assert.That(engine.OwnedMappingCount, Is.Zero);
        Assert.That(transport.AddCalls, Is.Empty, "closing opens nothing");
        Assert.That((await engine.GetStatusAsync()).Mappings, Is.Empty);
        Assert.That(settings.UpnpEnabled, Is.EqualTo(way is "clear" or "stopped"));
    }

    /// <summary>
    /// When the router doesn't answer the next time, the list still names the ports which HNMO opened, until their time is over.
    /// </summary>
    [Test]
    public async Task PortsOpenedBeforeStayInTheListWhenTheRouterIsGoneAsync()
    {
        var settings = new HostSettings { SeasonSixEnabled = true };
        var transport = new FakeGatewayTransport(UpnpProtocolKind.UpnpIgdV2, GatewayIp, PublicWanIp, LocalLanIp);
        var clock = new SettableClock();
        IReadOnlyList<RealmEndpointSnapshot> running = [BuildRealmSnapshot("s6", 44406, 55901, 55980)];
        using var engine = new UpnpPortForwardingEngine(
            () => settings, _ => { }, () => 8080, () => running, transport, NullLogger.Instance, clock, () => 19999);
        await engine.ApplyAsync(new UpnpApplyOptions(true, false, true, 3600, AcknowledgeIpExposure: true));

        transport.HasGateway = false;
        clock.Now += TimeSpan.FromMinutes(31);
        var gone = await engine.RefreshAsync();
        Assert.That((gone.State, gone.ErrorCode), Is.EqualTo((UpnpServiceState.Unavailable, UpnpErrorCodes.NoGateway)));
        Assert.That(gone.Mappings.Select(m => (m.ExternalPort, m.Mapped, m.LeaseDurationSeconds)), Is.EqualTo(new[] { (44406, true, 1740), (55901, true, 1740), (55980, true, 1740) }));

        clock.Now += TimeSpan.FromMinutes(30);
        Assert.That((await engine.RefreshAsync()).Mappings, Is.Empty, "their time in the router is over");
    }

    /// <summary>
    /// A router which doesn't know the entry any more counts as closed when a port is closed; every other refusal does not.
    /// A router which only takes entries without an end gets a name of its own.
    /// </summary>
    /// <param name="fault">The router's error number.</param>
    /// <param name="closed">Whether the port counts as closed.</param>
    /// <param name="code">The code when a port is opened.</param>
    [TestCase(714, true, UpnpErrorCodes.NoSuchMapping)]
    [TestCase(606, false, UpnpErrorCodes.PermissionDenied)]
    [TestCase(725, false, UpnpErrorCodes.PermanentOnly)]
    public async Task RouterFaultsWhileOpeningAndClosingAsync(int fault, bool closed, string code)
    {
        var xml = $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError><errorCode>{fault}</errorCode></UPnPError></detail></s:Fault></s:Body></s:Envelope>";
        using var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent(xml) }));
        using var transport = new DefaultUpnpGatewayTransport(NullLogger.Instance, httpHandlerOverride: handler);
        var gateway = new UpnpDiscoveredGateway(UpnpProtocolKind.UpnpIgdV2, GatewayIp, new Uri($"http://{GatewayIp}:5000/ctl/IPConn"), UpnpWireProtocol.WanIpServiceV2);
        var request = new UpnpPortMappingRequest(44406, 44406, "TCP", "ConnectServer", "s6", "HNMO");

        var removed = await transport.DeletePortMappingAsync(gateway, request, default);
        Assert.That((removed.Ok, removed.ErrorCode), Is.EqualTo((closed, closed ? null : code)));
        var added = await transport.AddPortMappingAsync(gateway, request, LocalLanIp, 3600, default);
        Assert.That((added.Ok, added.ErrorCode), Is.EqualTo((false, code)));
    }

    private static UpnpPortForwardingEngine CreateEngine(
        HostSettings settings,
        Action<HostSettings> save,
        Func<int> webPort,
        Func<IReadOnlyList<RealmEndpointSnapshot>> snapshots,
        IUpnpGatewayTransport transport) =>
        new(() => settings, save, webPort, snapshots, transport, NullLogger.Instance, actorPortProvider: () => 19999);

    private static IReadOnlyList<RealmEndpointSnapshot> BuildAllRealmSnapshots(int customAdvertisedDelta = 0) =>
    [
        BuildRealmSnapshot("s6", 44406, 55901, 55980, customAdvertisedDelta),
        BuildRealmSnapshot("s9", 44506, 56001, 56080, customAdvertisedDelta),
        BuildRealmSnapshot("arena", 44606, 56101, 56180, customAdvertisedDelta),
        BuildRealmSnapshot("classic", 44706, 56201, 56280, customAdvertisedDelta),
    ];

    private static RealmEndpointSnapshot BuildRealmSnapshot(
        string realm,
        int connectPort,
        int gamePort,
        int chatPort,
        int customAdvertisedDelta = 0) =>
        new(
            realm,
            ProcessId: 1234,
            ProcessStartedUtc: DateTime.UtcNow,
            BridgePortOffset: 1000,
            BridgePortOffsetError: null,
            Endpoints:
            [
                new RealmEndpointInfo("ConnectServer", null, null, "0.0.0.0", connectPort, "Bound", null, connectPort, "127.0.0.1", connectPort + 1000, "Bound", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("GameServer", 0, "s6", "0.0.0.0", gamePort, "Bound", null, gamePort + customAdvertisedDelta, "127.0.0.1", gamePort + 1000, "Bound", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("ChatServer", null, null, "0.0.0.0", chatPort, "Bound", null, chatPort, "127.0.0.1", chatPort + 1000, "Bound", null, 1, DateTime.UtcNow),
            ]);

    private sealed class FakeGatewayTransport : IUpnpGatewayTransport
    {
        private readonly UpnpProtocolKind _protocol;
        private readonly IPAddress _gatewayIp;
        private readonly IPAddress _externalIp;
        private readonly IPAddress _localIp;

        public FakeGatewayTransport(UpnpProtocolKind protocol, IPAddress gatewayIp, IPAddress externalIp, IPAddress localIp)
        {
            this._protocol = protocol;
            this._gatewayIp = gatewayIp;
            this._externalIp = externalIp;
            this._localIp = localIp;
        }

        public int DiscoverCalls { get; private set; }

        public bool HasGateway { get; set; } = true;

        public List<UpnpPortMappingRequest> AddCalls { get; } = [];

        public List<UpnpPortMappingRequest> DeleteCalls { get; } = [];

        public Dictionary<int, (string ErrorCode, string Detail)> MapErrors { get; } = [];

        public int? OverrideGrantedLease { get; set; }

        public bool FailDeletes { get; set; }

        public Task<UpnpDiscoveredGateway?> DiscoverGatewayAsync(CancellationToken cancellationToken)
        {
            this.DiscoverCalls++;
            return Task.FromResult(!this.HasGateway ? null : new UpnpDiscoveredGateway(
                this._protocol,
                this._gatewayIp,
                new Uri($"http://{this._gatewayIp}:5000/ctl/IPConn"),
                this._protocol == UpnpProtocolKind.UpnpIgdV2 ? UpnpWireProtocol.WanIpServiceV2 : UpnpWireProtocol.WanIpServiceV1));
        }

        public Task<UpnpGatewayExternalIpResult> GetExternalIpAsync(UpnpDiscoveredGateway gateway, CancellationToken cancellationToken)
            => Task.FromResult(new UpnpGatewayExternalIpResult(true, this._externalIp, null, null));

        public Task<UpnpGatewayMapResult> AddPortMappingAsync(
            UpnpDiscoveredGateway gateway,
            UpnpPortMappingRequest request,
            IPAddress localAddress,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            this.AddCalls.Add(request);
            if (this.MapErrors.TryGetValue(request.ExternalPort, out var err))
            {
                return Task.FromResult(new UpnpGatewayMapResult(false, 0, err.ErrorCode, err.Detail));
            }

            return Task.FromResult(new UpnpGatewayMapResult(true, this.OverrideGrantedLease ?? leaseDurationSeconds, null, null, this._externalIp, request.ExternalPort));
        }

        public Task<UpnpGatewayUnmapResult> DeletePortMappingAsync(
            UpnpDiscoveredGateway gateway,
            UpnpPortMappingRequest request,
            CancellationToken cancellationToken)
        {
            this.DeleteCalls.Add(request);
            return this.FailDeletes
                ? Task.FromResult(new UpnpGatewayUnmapResult(false, UpnpErrorCodes.PermissionDenied, "Refused by gateway"))
                : Task.FromResult(new UpnpGatewayUnmapResult(true, null, null));
        }

        public Task<IPAddress?> GetLocalAddressForGatewayAsync(IPAddress gatewayAddress, CancellationToken cancellationToken)
            => Task.FromResult<IPAddress?>(this._localIp);
    }

    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            this._handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => this._handler(request, cancellationToken);
    }
}
