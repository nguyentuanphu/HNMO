// <copyright file="TailscaleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class TailscaleTests
{
    [Test]
    public void IsTailscaleIpv4_MatchesCgnatRangeOnly()
    {
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.64.0.1")), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.100.100.100")), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.127.255.254")), Is.True);

        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.63.255.254")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.128.0.1")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("192.168.1.10")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Loopback), Is.False);
    }

    [Test]
    public void IsTailscaleHost_Matches100xAndTsNetOnly()
    {
        Assert.That(TailscaleHelper.IsTailscaleHost("100.88.12.34"), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleHost("my-pc.tail1234.ts.net"), Is.True);

        Assert.That(TailscaleHelper.IsTailscaleHost("evil.ts.net.attacker.com"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost(".ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost(".bad.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("bad..ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("evil@pc.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("pc:8080.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("pc?a=1.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("pc#x.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("pc/path.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("pc\\path.ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("example.com"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("192.168.0.5"), Is.False);
    }

    [Test]
    public void RelayRouting_Allows100xAndTsNet()
    {
        var allowedHosts = new[] { "127.0.0.1", "localhost" };

        var ipPick = RelayRouting.PickAddress("100.77.10.2", [IPAddress.Parse("100.77.10.2")], allowedHosts, allowLoopback: true);
        Assert.That(ipPick, Is.EqualTo(IPAddress.Parse("100.77.10.2")));

        var tsNetPick = RelayRouting.PickAddress("gaming-pc.tail99.ts.net", [IPAddress.Parse("100.77.10.2")], allowedHosts, allowLoopback: true);
        Assert.That(tsNetPick, Is.EqualTo(IPAddress.Parse("100.77.10.2")));

        var refusedPick = RelayRouting.PickAddress("evil.example", [IPAddress.Parse("93.184.216.34")], allowedHosts, allowLoopback: true);
        Assert.That(refusedPick, Is.Null);
    }

    [Test]
    public void RelayAndWebsiteOrigin_AllowTailscale100xAndTsNet()
    {
        foreach (var (host, origin) in new[]
        {
            ("100.64.5.6:8080", "http://100.64.5.6:8080"),
            ("my-pc.tail123.ts.net:8080", "http://my-pc.tail123.ts.net:8080"),
        })
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Scheme = "http";
            ctx.Request.Host = new HostString(host);
            ctx.Request.Headers.Origin = origin;
            ctx.Request.Headers["X-HNMO-Session"] = "1";
            Assert.That(TailscaleHelper.IsRelayOriginAllowed(ctx), Is.True, origin);
            Assert.That(WebsiteSessions.IsSameOrigin(ctx), Is.True, origin);
        }

        var bad = new DefaultHttpContext();
        bad.Request.Scheme = "http";
        bad.Request.Host = new HostString("100.64.5.6:8080");
        bad.Request.Headers.Origin = "https://attacker.example";
        Assert.That(TailscaleHelper.IsRelayOriginAllowed(bad), Is.False);
    }

    [Test]
    public void BuildQrSvg_ProducesSvgMarkup()
    {
        var svg = TailscaleHelper.BuildQrSvg("http://100.64.5.6:8080/");
        Assert.That(svg, Does.Contain("<svg"));
        Assert.That(svg, Does.Contain("</svg>"));
    }
}
