// <copyright file="TailscaleHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Unit tests for <see cref="TailscaleHelper"/> (i094): CGNAT <c>100.64.0.0/10</c> and <c>*.ts.net</c> host checks,
/// relay origin checks, and QR SVG rendering.
/// </summary>
[TestFixture]
public sealed class TailscaleHelperTests
{
    /// <summary>Accepts <c>100.64.0.0/10</c> addresses (including IPv4-mapped IPv6) and rejects boundaries outside it.</summary>
    [Test]
    public void IsTailscaleIpv4_AcceptsCgnatRangeAndRejectsOutside()
    {
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.64.0.1")), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.127.255.254")), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("::ffff:100.100.10.5")), Is.True);

        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.63.255.255")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("100.128.0.0")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(IPAddress.Parse("192.168.1.10")), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleIpv4(null), Is.False);
    }

    /// <summary>Accepts <c>100.x</c> CGNAT and <c>*.ts.net</c> hosts and rejects malformed or non-Tailscale hosts.</summary>
    [Test]
    public void IsTailscaleHost_AcceptsIpAndTsNetAndRejectsInvalid()
    {
        Assert.That(TailscaleHelper.IsTailscaleHost("100.80.1.2"), Is.True);
        Assert.That(TailscaleHelper.IsTailscaleHost("my-pc.tail1234.ts.net"), Is.True);

        Assert.That(TailscaleHelper.IsTailscaleHost(".ts.net"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("evil.ts.net/path"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost("example.com"), Is.False);
        Assert.That(TailscaleHelper.IsTailscaleHost(string.Empty), Is.False);
    }

    /// <summary>Allows loopback, same-authority, and Tailscale origins; rejects arbitrary external origins.</summary>
    [Test]
    public void IsRelayOriginAllowed_AllowsTailscaleAndRejectsExternalOrigin()
    {
        var tailscaleCtx = new DefaultHttpContext();
        tailscaleCtx.Request.Host = new HostString("100.80.1.2", 8080);
        tailscaleCtx.Request.Headers.Origin = "http://100.80.1.2:8080";
        Assert.That(TailscaleHelper.IsRelayOriginAllowed(tailscaleCtx), Is.True);

        var tsNetCtx = new DefaultHttpContext();
        tsNetCtx.Request.Scheme = "https";
        tsNetCtx.Request.Host = new HostString("phone.tail1234.ts.net");
        tsNetCtx.Request.Headers.Origin = "https://phone.tail1234.ts.net";
        Assert.That(TailscaleHelper.IsRelayOriginAllowed(tsNetCtx), Is.True);

        var crossOriginTsCtx = new DefaultHttpContext();
        crossOriginTsCtx.Request.Host = new HostString("localhost", 8080);
        crossOriginTsCtx.Request.Headers.Origin = "https://phone.tail1234.ts.net";
        Assert.That(TailscaleHelper.IsRelayOriginAllowed(crossOriginTsCtx), Is.False);

        var evilCtx = new DefaultHttpContext();
        evilCtx.Request.Host = new HostString("100.80.1.2", 8080);
        evilCtx.Request.Headers.Origin = "https://evil.example.com";
        Assert.That(TailscaleHelper.IsRelayOriginAllowed(evilCtx), Is.False);
    }

    /// <summary>Renders an SVG QR code for a Tailscale play URL.</summary>
    [Test]
    public void BuildQrSvg_ReturnsSvgMarkup()
    {
        var svg = TailscaleHelper.BuildQrSvg("http://100.80.1.2:8080/");
        Assert.That(svg, Does.Contain("<svg"));
        Assert.That(svg, Does.Contain("</svg>"));
    }
}
