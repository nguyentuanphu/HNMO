// <copyright file="ControlAccessPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.Net;
using HNMO.Interfaces;
using HNMO.Web;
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

            // Unauthenticated Tailscale peer is rejected.
            var unauthTs = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080");
            Assert.That(ControlAccessPolicy.Authorize(unauthTs, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.False);

            // Tailscale peer + valid Viewer token: allowed Viewer, denied Operator/Administrator.
            var tsViewer = MakeContext("100.64.0.20", "hnmo.my-tailnet.ts.net:8080", bearer: viewerToken);
            Assert.That(ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.True);
            Assert.That(ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Operator).Allowed, Is.False);
            Assert.That(ControlAccessPolicy.Authorize(tsViewer, HostToken, store, null, ControlDeviceRole.Administrator).Allowed, Is.False);

            // Operator passes Operator, fails Administrator.
            var tsOp = MakeContext("100.64.0.21", "100.64.0.10:8080", bearer: operatorToken);
            Assert.That(ControlAccessPolicy.Authorize(tsOp, HostToken, store, null, ControlDeviceRole.Operator).Allowed, Is.True);
            Assert.That(ControlAccessPolicy.Authorize(tsOp, HostToken, store, null, ControlDeviceRole.Administrator).Allowed, Is.False);

            // Public IP rejected even with valid Administrator token.
            var publicIp = MakeContext("203.0.113.50", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken);
            Assert.That(ControlAccessPolicy.Authorize(publicIp, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.False);

            // Spoofed X-Forwarded-For from untrusted Tailscale peer is rejected.
            var spoofedTs = MakeContext("100.64.0.22", "hnmo.my-tailnet.ts.net:8080", bearer: adminToken, forwardedFor: "127.0.0.1");
            Assert.That(ControlAccessPolicy.Authorize(spoofedTs, HostToken, store, null, ControlDeviceRole.Viewer).Allowed, Is.False);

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
