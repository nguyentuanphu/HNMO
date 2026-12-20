// <copyright file="UpnpPortForwardingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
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

            // Missing host token -> 403 Forbidden.
            var unauth = await client.GetAsync("/api/control/upnp/status");
            Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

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
            Assert.That(ports, Has.Count.EqualTo(4));

            var applyResp = await client.PostAsJsonAsync("/api/control/upnp/apply", new UpnpApplyOptions(true, true, true, 3600, true), JsonOptions);
            Assert.That(applyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var applied = await applyResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(applied!.State, Is.EqualTo(UpnpServiceState.Active));
            Assert.That(applied.Mappings, Has.Count.EqualTo(4));

            var clearResp = await client.PostAsync("/api/control/upnp/clear", null);
            Assert.That(clearResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var cleared = await clearResp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions);
            Assert.That(cleared!.Mappings, Is.Empty);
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
                new RealmEndpointInfo("ConnectServer", null, null, "0.0.0.0", connectPort, "Listening", null, connectPort, "127.0.0.1", connectPort + 1000, "Listening", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("GameServer", 0, "s6", "0.0.0.0", gamePort, "Listening", null, gamePort + customAdvertisedDelta, "127.0.0.1", gamePort + 1000, "Listening", null, 1, DateTime.UtcNow),
                new RealmEndpointInfo("ChatServer", null, null, "0.0.0.0", chatPort, "Listening", null, chatPort, "127.0.0.1", chatPort + 1000, "Listening", null, 1, DateTime.UtcNow),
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

        public List<UpnpPortMappingRequest> AddCalls { get; } = [];

        public List<UpnpPortMappingRequest> DeleteCalls { get; } = [];

        public Dictionary<int, (string ErrorCode, string Detail)> MapErrors { get; } = [];

        public Task<UpnpDiscoveredGateway?> DiscoverGatewayAsync(CancellationToken cancellationToken)
        {
            this.DiscoverCalls++;
            return Task.FromResult<UpnpDiscoveredGateway?>(new UpnpDiscoveredGateway(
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

            return Task.FromResult(new UpnpGatewayMapResult(true, leaseDurationSeconds, null, null, this._externalIp));
        }

        public Task<UpnpGatewayUnmapResult> DeletePortMappingAsync(
            UpnpDiscoveredGateway gateway,
            UpnpPortMappingRequest request,
            CancellationToken cancellationToken)
        {
            this.DeleteCalls.Add(request);
            return Task.FromResult(new UpnpGatewayUnmapResult(true, null, null));
        }

        public Task<IPAddress?> GetLocalAddressForGatewayAsync(IPAddress gatewayAddress, CancellationToken cancellationToken)
            => Task.FromResult<IPAddress?>(this._localIp);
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
