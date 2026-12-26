// <copyright file="ControlAccessPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="ControlAccessPolicy"/> (i262 Slice 2): loopback token, Tailscale peers,
/// public IP rejection, spoofed forwarding header rejection, trusted private proxy CIDR, and role hierarchy.
/// </summary>
[TestFixture]
public sealed class ControlAccessPolicyTests
{
    private const string HostToken = "loopback-host-token-example";

    /// <summary>Verifies loopback host token grants Administrator on loopback and is rejected from Tailscale/public peers.</summary>
    [Test]
    public void LoopbackHostToken_OnlyWorksOnDirectLoopback()
    {
        var loopback = MakeContext("127.0.0.1", "127.0.0.1:8080", hostToken: HostToken);
        var ok = ControlAccessPolicy.Authorize(loopback, HostToken, deviceStore: null, trustedProxies: null, ControlDeviceRole.Administrator);
        Assert.That(ok.Allowed, Is.True);
        Assert.That(ok.ViaHostToken, Is.True);
        Assert.That(ok.Role, Is.EqualTo(ControlDeviceRole.Administrator));

        var tailscale = MakeContext("100.64.10.2", "game.example.ts.net:8080", hostToken: HostToken);
        Assert.That(ControlAccessPolicy.Authorize(tailscale, HostToken, null, null, ControlDeviceRole.Viewer).Allowed, Is.False);
    }

    /// <summary>Verifies Tailscale peer auth, role hierarchy, unauthenticated rejection, public IP rejection, and spoofed XFF rejection.</summary>
    [Test]
    public void PrivateNetworkAndRoleChecks_EnforceStrictBoundaries()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-cap-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var viewerToken = store.RedeemPairing(store.StartPairing("Viewer").Code, "ReadOnly", "100.64.0.2").Device!.Token;
            var operatorToken = store.RedeemPairing(store.StartPairing("Operator").Code, "Ops", "100.64.0.3").Device!.Token;
            var adminToken = store.RedeemPairing(store.StartPairing("Administrator").Code, "Admin", "100.64.0.4").Device!.Token;

            // Unauthenticated Tailscale peer is rejected with Unauthorized.
            var unauthTs = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080");
            var unauthRes = ControlAccessPolicy.Authorize(unauthTs, HostToken, store, null, ControlDeviceRole.Viewer);
            Assert.That(unauthRes.Allowed, Is.False);
            Assert.That(unauthRes.DenyReason, Is.EqualTo(ControlAccessDenyReason.Unauthorized));

            // Invalid bearer token on a private peer is rejected with Unauthorized.
            var badTokenTs = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080", bearer: "hnmop_invalid_token_value");
            var badTokenRes = ControlAccessPolicy.Authorize(badTokenTs, HostToken, store, null, ControlDeviceRole.Viewer);
            Assert.That(badTokenRes.Allowed, Is.False);
            Assert.That(badTokenRes.DenyReason, Is.EqualTo(ControlAccessDenyReason.Unauthorized));

            // Tailscale peer + valid Viewer token: allowed Viewer, denied Operator/Administrator with InsufficientRole.
            var tsViewer = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080", bearer: viewerToken);
            var viewerOk = ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Viewer);
            Assert.That(viewerOk.Allowed, Is.True);
            Assert.That(viewerOk.DenyReason, Is.EqualTo(ControlAccessDenyReason.None));
            var viewerOpDenied = ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Operator);
            Assert.That(viewerOpDenied.Allowed, Is.False);
            Assert.That(viewerOpDenied.DenyReason, Is.EqualTo(ControlAccessDenyReason.InsufficientRole));
            Assert.That(viewerOpDenied.Role, Is.EqualTo(ControlDeviceRole.Viewer));
            var viewerAdminDenied = ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Administrator);
            Assert.That(viewerAdminDenied.Allowed, Is.False);
            Assert.That(viewerAdminDenied.DenyReason, Is.EqualTo(ControlAccessDenyReason.InsufficientRole));

            // Operator passes Operator, fails Administrator.
            var tsOp = MakeContext("100.64.0.21", "100.64.0.10:8080", bearer: operatorToken);
            Assert.That(ControlAccessPolicy.Authorize(tsOp, HostToken, store, null, ControlDeviceRole.Operator).Allowed, Is.True);
            var opAdminDenied = ControlAccessPolicy.Authorize(tsOp, HostToken, store, null, ControlDeviceRole.Administrator);
            Assert.That(opAdminDenied.Allowed, Is.False);
            Assert.That(opAdminDenied.DenyReason, Is.EqualTo(ControlAccessDenyReason.InsufficientRole));
            Assert.That(opAdminDenied.Role, Is.EqualTo(ControlDeviceRole.Operator));

            // Public IP rejected even with valid Administrator token (ForbiddenPeer).
            var publicIp = MakeContext("203.0.113.50", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
            var publicRes = ControlAccessPolicy.Authorize(publicIp, HostToken, store, null, ControlDeviceRole.Viewer);
            Assert.That(publicRes.Allowed, Is.False);
            Assert.That(publicRes.DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Spoofed X-Forwarded-For from untrusted Tailscale peer is rejected (ForbiddenPeer).
            var spoofedTs = MakeContext("100.64.0.22", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken, forwardedFor: "127.0.0.1");
            var spoofedRes = ControlAccessPolicy.Authorize(spoofedTs, HostToken, store, null, ControlDeviceRole.Viewer);
            Assert.That(spoofedRes.Allowed, Is.False);
            Assert.That(spoofedRes.DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Explicitly configured trusted private proxy CIDR allows forwarding headers ONLY with valid device token.
            string[] trusted = ["100.64.0.55/32", "0.0.0.0/0", "203.0.113.0/24"];
            var viaProxy = MakeContext("100.64.0.55", "panel.internal.example", bearer: adminToken, forwardedFor: "100.64.0.100");
            Assert.That(ControlAccessPolicy.Authorize(viaProxy, HostToken, store, trusted, ControlDeviceRole.Administrator).Allowed, Is.True);

            var viaProxyNoToken = MakeContext("100.64.0.55", "panel.internal.example", forwardedFor: "100.64.0.100");
            Assert.That(ControlAccessPolicy.Authorize(viaProxyNoToken, HostToken, store, trusted, ControlDeviceRole.Viewer).Allowed, Is.False);

            // Catch-all 0.0.0.0/0 and public CIDRs in TrustedControlProxies are NEVER accepted.
            Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("0.0.0.0/0", out _), Is.False);
            Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::/0", out _), Is.False);
            Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("203.0.113.0/24", out _), Is.False);
            Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("100.64.0.0/10", out _), Is.True);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies X-Original-* forwarding headers are rejected by both <see cref="HostOnly"/> and <see cref="ControlAccessPolicy"/>.</summary>
    [Test]
    public void ForwardingHeaders_RejectXOriginalHeaders()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-cap-xorig-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var adminToken = store.RedeemPairing(store.StartPairing("Administrator").Code, "Admin", "100.64.0.4").Device!.Token;

            foreach (var header in new[] { "X-Original-For", "X-Original-Host", "X-Original-Proto" })
            {
                var loopback = MakeContext("127.0.0.1", "127.0.0.1:8080", hostToken: HostToken);
                loopback.Request.Headers[header] = "203.0.113.10";
                Assert.That(HostOnly.IsHostRequest(loopback), Is.False, $"HostOnly must reject {header}");
                Assert.That(ControlAccessPolicy.Authorize(loopback, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.False, $"ControlAccessPolicy must reject loopback token with {header}");

                var ts = MakeContext("100.64.0.22", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
                ts.Request.Headers[header] = "127.0.0.1";
                Assert.That(ControlAccessPolicy.Authorize(ts, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.False, $"ControlAccessPolicy must reject untrusted Tailscale peer with {header}");
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies <see cref="ControlAccessPolicy.RawRemoteIpItemKey"/> preserves the socket peer after <c>UseForwardedHeaders</c> rewrites <c>RemoteIpAddress</c>.</summary>
    [Test]
    public void RawRemoteIpItemKey_PreservesSocketPeerAfterForwardedHeadersRewrite()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-cap-raw-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var adminToken = store.RedeemPairing(store.StartPairing("Administrator").Code, "Admin", "100.64.0.4").Device!.Token;
            string[] trusted = ["100.64.0.55/32"];

            // Trusted proxy rewritten by UseForwardedHeaders to the client's public IP + X-Original-For.
            var proxied = MakeContext("203.0.113.42", "panel.internal.example", bearer: adminToken);
            proxied.Items[ControlAccessPolicy.RawRemoteIpItemKey] = IPAddress.Parse("100.64.0.55");
            proxied.Request.Headers["X-Original-For"] = "100.64.0.55";
            Assert.That(ControlAccessPolicy.Authorize(proxied, HostToken, store, trusted, ControlDeviceRole.Administrator).Allowed, Is.True);

            // Rewritten RemoteIpAddress claiming 127.0.0.1 must still fail HostOnly when RawRemoteIpItemKey is non-loopback.
            var spoofedLocal = MakeContext("127.0.0.1", "127.0.0.1:8080", hostToken: HostToken);
            spoofedLocal.Items[ControlAccessPolicy.RawRemoteIpItemKey] = IPAddress.Parse("100.64.0.55");
            Assert.That(HostOnly.IsHostRequest(spoofedLocal), Is.False);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies IPv4-mapped IPv6 CIDRs normalize without throwing <see cref="ArgumentOutOfRangeException"/>.</summary>
    [Test]
    public void TryParsePrivateProxyNetwork_NormalizesIpv4MappedIpv6CidrsWithoutCrashing()
    {
        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:10.0.0.0/104", out var net10), Is.True);
        Assert.That(net10.BaseAddress, Is.EqualTo(IPAddress.Parse("10.0.0.0")));
        Assert.That(net10.PrefixLength, Is.EqualTo(8));
        Assert.That(net10.Contains(IPAddress.Parse("10.20.30.40")), Is.True);

        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:100.64.0.0/106", out var netCgnat), Is.True);
        Assert.That(netCgnat.BaseAddress, Is.EqualTo(IPAddress.Parse("100.64.0.0")));
        Assert.That(netCgnat.PrefixLength, Is.EqualTo(10));

        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:10.0.0.5/128", out var single), Is.True);
        Assert.That(single.BaseAddress, Is.EqualTo(IPAddress.Parse("10.0.0.5")));
        Assert.That(single.PrefixLength, Is.EqualTo(32));

        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:10.0.0.0/80", out _), Is.False);
        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:0.0.0.0/96", out _), Is.False);
        Assert.That(ControlAccessPolicy.TryParsePrivateProxyNetwork("::ffff:203.0.113.0/120", out _), Is.False);

        var opts = new ForwardedHeadersOptions();
        ControlAccessPolicy.ApplyTrustedControlProxies(opts, ["::ffff:10.0.0.0/104", "100.64.0.55", "0.0.0.0/0", "203.0.113.0/24"]);
        Assert.That(opts.KnownIPNetworks.Any(n => n.BaseAddress.Equals(IPAddress.Parse("10.0.0.0")) && n.PrefixLength == 8), Is.True);
        Assert.That(opts.KnownProxies, Does.Contain(IPAddress.Parse("100.64.0.55")));
        Assert.That(opts.KnownIPNetworks.Any(n => n.PrefixLength == 0 || n.BaseAddress.Equals(IPAddress.Parse("203.0.113.0"))), Is.False);
    }

    /// <summary>Verifies <see cref="AdminGateway.ApplyForwardingHeaders"/> strips spoofable forwarding and <c>X-Original-*</c> headers.</summary>
    [Test]
    public void AdminGateway_ApplyForwardingHeaders_StripsSpoofedHeaders()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("100.64.0.44");
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("panel.example.test");

        using var proxyRequest = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:8095/");
        foreach (var header in new[]
        {
            "X-Forwarded-For",
            "X-Forwarded-Host",
            "X-Forwarded-Proto",
            "Forwarded",
            "X-Original-For",
            "X-Original-Host",
            "X-Original-Proto",
            "X-Original-Custom",
            "X-Real-IP",
            "CF-Connecting-IP",
            "True-Client-IP",
            "Via",
        })
        {
            proxyRequest.Headers.TryAddWithoutValidation(header, "spoofed-value");
        }

        AdminGateway.ApplyForwardingHeaders(ctx, proxyRequest);

        Assert.That(proxyRequest.Headers.Host, Is.EqualTo("panel.example.test"));
        Assert.That(proxyRequest.Headers.GetValues("X-Forwarded-For"), Is.EqualTo(new[] { "100.64.0.44" }));
        Assert.That(proxyRequest.Headers.GetValues("X-Forwarded-Proto"), Is.EqualTo(new[] { "https" }));
        foreach (var stripped in new[]
        {
            "X-Forwarded-Host",
            "Forwarded",
            "X-Original-For",
            "X-Original-Host",
            "X-Original-Proto",
            "X-Original-Custom",
            "X-Real-IP",
            "CF-Connecting-IP",
            "True-Client-IP",
            "Via",
        })
        {
            Assert.That(proxyRequest.Headers.Contains(stripped), Is.False, $"Header '{stripped}' must be stripped");
        }
    }

    /// <summary>Verifies configuring <c>ManagementAllowedPeers</c> or <c>TrustedControlProxies</c> disables blanket <c>100.64.0.0/10</c> access (A5).</summary>
    [Test]
    public void ManagementAllowedPeers_AndTrustedProxies_DisableBlanketTailscaleAccess()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-cap-a5-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var adminToken = store.RedeemPairing(store.StartPairing("Administrator").Code, "Owner", "100.64.0.10").Device!.Token;
            var playerToken = store.RedeemPairing(store.StartPairing("Viewer").Code, "SharedNetPlayer", "100.64.0.77").Device!.Token;

            string[] ownerOnly = ["100.64.0.10/32"];

            // Allowlisted owner peer is permitted without forwarding headers.
            var ownerCtx = MakeContext("100.64.0.10", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
            Assert.That(ControlAccessPolicy.Authorize(ownerCtx, HostToken, store, trustedProxies: null, ControlDeviceRole.Administrator, ownerOnly).Allowed, Is.True);

            // Non-allowlisted 100.64.x.x shared-network player is rejected with ForbiddenPeer.
            var playerCtx = MakeContext("100.64.0.77", "hnmo.my-tailnet.ts.net:8080", bearer: playerToken);
            var playerRes = ControlAccessPolicy.Authorize(playerCtx, HostToken, store, trustedProxies: null, ControlDeviceRole.Viewer, ownerOnly);
            Assert.That(playerRes.Allowed, Is.False);
            Assert.That(playerRes.DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Allowlisted ManagementAllowedPeers entry cannot smuggle forwarding headers.
            var ownerForwarded = MakeContext("100.64.0.10", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken, forwardedFor: "203.0.113.5");
            Assert.That(ControlAccessPolicy.Authorize(ownerForwarded, HostToken, store, trustedProxies: null, ControlDeviceRole.Administrator, ownerOnly).DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Direct loopback (with host token or owner bearer token) remains permitted.
            var loopbackHost = MakeContext("127.0.0.1", "127.0.0.1:8080", hostToken: HostToken);
            Assert.That(ControlAccessPolicy.Authorize(loopbackHost, HostToken, store, trustedProxies: null, ControlDeviceRole.Administrator, ownerOnly).Allowed, Is.True);
            var loopbackBearer = MakeContext("127.0.0.1", "127.0.0.1:8080", bearer: adminToken);
            Assert.That(ControlAccessPolicy.Authorize(loopbackBearer, HostToken, store, trustedProxies: null, ControlDeviceRole.Administrator, ownerOnly).Allowed, Is.True);

            // TrustedControlProxies alone also disables blanket 100.64.0.0/10 access.
            string[] proxyOnly = ["100.64.0.55/32"];
            var viaProxy = MakeContext("100.64.0.55", "panel.internal.example", bearer: adminToken, forwardedFor: "100.64.0.10");
            Assert.That(ControlAccessPolicy.Authorize(viaProxy, HostToken, store, proxyOnly, ControlDeviceRole.Administrator).Allowed, Is.True);
            var directSharedNet = MakeContext("100.64.0.77", "hnmo.my-tailnet.ts.net:8080", bearer: playerToken);
            Assert.That(ControlAccessPolicy.Authorize(directSharedNet, HostToken, store, proxyOnly, ControlDeviceRole.Viewer).DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Invalid/public-only allowlist fails closed (never falls back to blanket Tailscale).
            string[] invalidOnly = ["0.0.0.0/0", "203.0.113.0/24"];
            var fallbackAttempt = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
            Assert.That(ControlAccessPolicy.Authorize(fallbackAttempt, HostToken, store, trustedProxies: null, ControlDeviceRole.Viewer, invalidOnly).DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies <c>ManagementControlPort</c> / <c>HNMO_MANAGEMENT_PORT</c> resolution and local-port enforcement (A5).</summary>
    [Test]
    public void ManagementControlPort_RestrictsNonHostTokenRequestsToConfiguredPort()
    {
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(null, envOverride: ""), Is.EqualTo(0));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 9090 }, envOverride: ""), Is.EqualTo(9090));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 9090 }, envOverride: "9191"), Is.EqualTo(9191));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 9090 }, envOverride: "0"), Is.EqualTo(0));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 9090 }, envOverride: "not-a-port"), Is.EqualTo(-1));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 9090 }, envOverride: "+9090"), Is.EqualTo(-1));
        Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = 70000 }, envOverride: ""), Is.EqualTo(-1));

        var dir = Directory.CreateTempSubdirectory("hnmo-cap-port-");
        try
        {
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName));
            var adminToken = store.RedeemPairing(store.StartPairing("Administrator").Code, "Owner", "100.64.0.10").Device!.Token;

            var playerPortReq = MakeContext("100.64.0.10", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
            playerPortReq.Connection.LocalPort = 8080;
            Assert.That(ControlAccessPolicy.IsManagementPortAllowed(playerPortReq, 9090), Is.False);
            Assert.That(ControlAccessPolicy.Authorize(playerPortReq, HostToken, store, null, ControlDeviceRole.Viewer, ["100.64.0.10/32"], 9090).DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            var mgmtPortReq = MakeContext("100.64.0.10", "hnmo.my-tailnet.ts.net:9090", bearer: adminToken);
            mgmtPortReq.Connection.LocalPort = 9090;
            Assert.That(ControlAccessPolicy.IsManagementPortAllowed(mgmtPortReq, 9090), Is.True);
            Assert.That(ControlAccessPolicy.Authorize(mgmtPortReq, HostToken, store, null, ControlDeviceRole.Administrator, ["100.64.0.10/32"], 9090).Allowed, Is.True);

            // Misconfigured negative port fails closed for non-host-token callers.
            Assert.That(ControlAccessPolicy.IsManagementPortAllowed(mgmtPortReq, -1), Is.False);
            Assert.That(ControlAccessPolicy.Authorize(mgmtPortReq, HostToken, store, null, ControlDeviceRole.Viewer, null, -1).DenyReason, Is.EqualTo(ControlAccessDenyReason.ForbiddenPeer));

            // Loopback host token IPC remains valid on the main port for Tray/AdminPanel.
            var loopbackHost = MakeContext("127.0.0.1", "127.0.0.1:8080", hostToken: HostToken);
            loopbackHost.Connection.LocalPort = 8080;
            Assert.That(ControlAccessPolicy.Authorize(loopbackHost, HostToken, store, null, ControlDeviceRole.Administrator, ["100.64.0.10/32"], 9090).Allowed, Is.True);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies dedicated management port bind resolution rejects invalid allowlists, avoids wildcard bind conflicts, and isolates non-control routes.</summary>
    [Test]
    public void ManagementListener_BindsLoopbackOnInvalidAllowlistsAndIsolatesRoutes()
    {
        var invalidOnly = new HostSettings
        {
            ManagementAllowedPeers = ["0.0.0.0/0", "203.0.113.0/24", "not-a-cidr"],
            TrustedControlProxies = ["   "],
        };
        var (invalidUrls, invalidAdded, invalidWarn) = ControlAccessPolicy.ResolveManagementListenerUrls("http://0.0.0.0:8080", 9090, 8080, invalidOnly);
        Assert.That(invalidAdded, Is.True);
        Assert.That(invalidWarn, Is.False);
        Assert.That(invalidUrls, Does.Contain("http://127.0.0.1:9090"));
        Assert.That(invalidUrls, Does.Not.Contain("http://0.0.0.0:9090"));

        var validPeer = new HostSettings { ManagementAllowedPeers = ["100.64.0.10/32"] };
        var (validUrls, validAdded, _) = ControlAccessPolicy.ResolveManagementListenerUrls("http://0.0.0.0:8080", 9090, 8080, validPeer);
        Assert.That(validAdded, Is.True);
        Assert.That(validUrls, Does.Contain("http://0.0.0.0:9090"));

        var (conflictUrls, conflictAdded, conflictWarn) = ControlAccessPolicy.ResolveManagementListenerUrls("http://0.0.0.0:8080;http://0.0.0.0:9090", 9090, 8080, new HostSettings());
        Assert.That(conflictAdded, Is.False);
        Assert.That(conflictWarn, Is.True);
        Assert.That(conflictUrls, Does.Not.Contain("http://127.0.0.1:9090"));

        var mgmtCtx = new DefaultHttpContext();
        mgmtCtx.Connection.LocalPort = 9090;
        mgmtCtx.Request.Path = "/api/control/v2/status";
        Assert.That(ControlAccessPolicy.IsPathAllowedOnManagementListener(mgmtCtx, 9090, 8080), Is.True);

        foreach (var blocked in new[] { "/", "/health", "/relay", "/portal/login", "/website/home", "/adminpanel", "/api/controller" })
        {
            mgmtCtx.Request.Path = blocked;
            Assert.That(ControlAccessPolicy.IsPathAllowedOnManagementListener(mgmtCtx, 9090, 8080), Is.False, $"Path {blocked} must be blocked on management port");
        }

        mgmtCtx.Connection.LocalPort = 8080;
        mgmtCtx.Request.Path = "/website/home";
        Assert.That(ControlAccessPolicy.IsPathAllowedOnManagementListener(mgmtCtx, 9090, 8080), Is.True);
    }

    /// <summary>A port that HNMO uses itself is never a management port, from the settings or from the variable.</summary>
    [Test]
    public void ManagementControlPort_RefusesThePortsOfHnmo()
    {
        var settings = new HostSettings();
        int[] taken =
        [
            settings.AdminPort,
            settings.AdminPort + 1,
            settings.AdminPort + 4,
            settings.ConnectServerPort,
            settings.ConnectServerPort + 100,
            settings.ConnectServerPort + 300,
            settings.DatabasePort,
            45901,
            46001,
            45980 + 300,
        ];
        foreach (var port in taken)
        {
            Assert.That(ControlAccessPolicy.ResolveManagementControlPort(new HostSettings { ManagementControlPort = port }, envOverride: ""), Is.EqualTo(-1), $"{port}");
            Assert.That(ControlAccessPolicy.ResolveManagementControlPort(settings, envOverride: $"{port}"), Is.EqualTo(-1), $"{port} from the variable");
        }
    }

    /// <summary>Only a peer from another computer needs more than the loopback address.</summary>
    [Test]
    public void ManagementListener_StaysOnLoopbackForLoopbackPeersOnly()
    {
        var settings = new HostSettings { ManagementAllowedPeers = ["127.0.0.1"], TrustedControlProxies = ["::1", "127.0.0.0/8"] };
        var (urls, added, _) = ControlAccessPolicy.ResolveManagementListenerUrls("http://0.0.0.0:8080", 9090, 8080, settings);
        Assert.That(added, Is.True);
        Assert.That(urls, Does.Contain("http://127.0.0.1:9090"));
        Assert.That(urls, Does.Not.Contain("http://0.0.0.0:9090"));
    }

    /// <summary>The listener keeps its port until HNMO restarts; it stays closed for the rest after a change of the settings.</summary>
    [Test]
    public void ManagementListener_StaysIsolatedAfterALiveChangeOfThePort()
    {
        var context = new DefaultHttpContext();
        context.Connection.LocalPort = 9090;
        context.Request.Path = "/website/home";
        foreach (var livePort in new[] { 0, 9191, 9090, -1 })
        {
            Assert.That(ControlAccessPolicy.IsPathAllowedOnManagementListener(context, 9090, livePort, 8080), Is.False, $"{livePort}");
        }

        context.Connection.LocalPort = 8080;
        Assert.That(ControlAccessPolicy.IsPathAllowedOnManagementListener(context, 9090, 9191, 8080), Is.True);
    }

    private static DefaultHttpContext MakeContext(
        string remoteIp,
        string host,
        string? hostToken = null,
        string? bearer = null,
        string? forwardedFor = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        ctx.Request.Method = HttpMethods.Get;
        ctx.Request.Host = new HostString(host);
        if (hostToken is not null)
        {
            ctx.Request.Headers[HostSetupSecret.HeaderName] = hostToken;
        }

        if (bearer is not null)
        {
            ctx.Request.Headers.Authorization = $"Bearer {bearer}";
        }

        if (forwardedFor is not null)
        {
            ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        return ctx;
    }
}
