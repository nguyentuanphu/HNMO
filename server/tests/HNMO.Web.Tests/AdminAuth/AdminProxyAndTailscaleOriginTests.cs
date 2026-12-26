// <copyright file="AdminProxyAndTailscaleOriginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Focused tests for CIDR <c>KnownIPNetworks</c> validation, Tailscale MagicDNS HTTPS callback origins,
/// and trusted private-link proxy <c>X-Forwarded-Proto</c> handling (i262 Slice 5).
/// </summary>
[TestFixture]
public sealed class AdminProxyAndTailscaleOriginTests
{
    private readonly Func<IReadOnlyCollection<IPAddress>> _ownTailscaleAddresses = AdminRequestOrigin.OwnTailscaleAddresses;
    private readonly Func<string, IReadOnlyCollection<IPAddress>> _resolveHostAddresses = AdminRequestOrigin.ResolveHostAddresses;

    /// <summary>The host's own variable takes any proxy but not everything; the trusted management proxies have to be private.</summary>
    [Test]
    public void ApplyKnownProxies_RefusesEverythingAndPublicManagementProxies()
    {
        var opts = new ForwardedHeadersOptions();
        AdminPanelEdgeProtection.ApplyKnownProxies(
            opts,
            "127.0.0.1, 0.0.0.0/0, ::/0, 203.0.113.0/24",
            ["100.64.0.0/10", "10.0.0.0/8", "192.168.1.5", "198.51.100.1", "198.51.100.0/24", "0.0.0.0/0"]);

        Assert.That(opts.KnownProxies, Does.Contain(IPAddress.Loopback));
        Assert.That(opts.KnownProxies, Does.Contain(IPAddress.Parse("192.168.1.5")));
        Assert.That(opts.KnownProxies, Does.Not.Contain(IPAddress.Parse("198.51.100.1")));
        Assert.That(opts.KnownIPNetworks.Any(n => n.BaseAddress.Equals(IPAddress.Parse("100.64.0.0")) && n.PrefixLength == 10), Is.True);
        Assert.That(opts.KnownIPNetworks.Any(n => n.BaseAddress.Equals(IPAddress.Parse("10.0.0.0")) && n.PrefixLength == 8), Is.True);
        Assert.That(opts.KnownIPNetworks.Any(n => n.PrefixLength == 0), Is.False);
        Assert.That(opts.KnownIPNetworks.Any(n => n.BaseAddress.Equals(IPAddress.Parse("203.0.113.0"))), Is.True);
        Assert.That(opts.KnownIPNetworks.Any(n => n.BaseAddress.Equals(IPAddress.Parse("198.51.100.0"))), Is.False);
    }

    /// <summary>The names in these tests lead to this address, which counts as one of this computer.</summary>
    [SetUp]
    public void SetOwnName()
    {
        AdminRequestOrigin.OwnTailscaleAddresses = () => [IPAddress.Parse("100.64.0.10")];
        AdminRequestOrigin.ResolveHostAddresses = host => [IPAddress.Parse(host == "hnmo-host.tailnet.ts.net" ? "100.64.0.10" : "100.64.0.99")];
    }

    /// <summary>Puts the real lookups back.</summary>
    [TearDown]
    public void ResetOwnName()
    {
        AdminRequestOrigin.OwnTailscaleAddresses = this._ownTailscaleAddresses;
        AdminRequestOrigin.ResolveHostAddresses = this._resolveHostAddresses;
    }

    /// <summary>The MagicDNS name of another computer is refused unless the host lists it.</summary>
    [Test]
    public void TryResolveCallbackOrigin_RefusesTheTailscaleNameOfAnotherComputer()
    {
        var foreign = MakeContext("100.64.0.10", "other.tailnet.ts.net", scheme: "https");
        Assert.That(AdminRequestOrigin.TryResolveCallbackOrigin(foreign, [], null, null, 8080, out _, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(AdminGoogleStartFailureKind.OriginNotAllowed));
        Assert.That(
            AdminRequestOrigin.TryResolveCallbackOrigin(foreign, ["https://other.tailnet.ts.net"], null, null, 8080, out var origin, out _),
            Is.True);
        Assert.That(origin, Is.EqualTo("https://other.tailnet.ts.net"));
    }

    /// <summary>Verifies <c>*.ts.net</c> HTTPS callback origin acceptance and untrusted/HTTP rejection.</summary>
    [Test]
    public void TryResolveCallbackOrigin_AllowsTailscaleMagicDnsHttpsOnly()
    {
        var tsHttps = MakeContext("100.64.0.10", "hnmo-host.tailnet.ts.net", scheme: "https");
        Assert.That(
            AdminRequestOrigin.TryResolveCallbackOrigin(tsHttps, [], null, null, 8080, out var origin, out var failure),
            Is.True);
        Assert.That(origin, Is.EqualTo("https://hnmo-host.tailnet.ts.net"));
        Assert.That(failure, Is.EqualTo(AdminGoogleStartFailureKind.None));

        var tsHttp = MakeContext("100.64.0.10", "hnmo-host.tailnet.ts.net", scheme: "http");
        Assert.That(
            AdminRequestOrigin.TryResolveCallbackOrigin(tsHttp, [], null, null, 8080, out _, out var httpFailure),
            Is.False);
        Assert.That(httpFailure, Is.EqualTo(AdminGoogleStartFailureKind.RequiresHttps));

        var evilHttps = MakeContext("203.0.113.9", "evil.example.com", scheme: "https");
        Assert.That(
            AdminRequestOrigin.TryResolveCallbackOrigin(evilHttps, [], null, null, 8080, out _, out var evilFailure),
            Is.False);
        Assert.That(evilFailure, Is.EqualTo(AdminGoogleStartFailureKind.OriginNotAllowed));
    }

    /// <summary>Verifies trusted private proxy grants effective HTTPS while keeping <see cref="HostComputerRequest.IsFromHostComputer"/> false.</summary>
    [Test]
    public void IsEffectiveHttps_AcceptsTrustedPrivateProxyButKeepsRemoteCallerNotHostComputer()
    {
        string[] trusted = ["100.64.0.55/32"];

        var viaTrusted = MakeContext("100.64.0.55", "hnmo-host.tailnet.ts.net", scheme: "http", forwardedProto: "https");
        Assert.That(AdminRequestOrigin.IsEffectiveHttps(viaTrusted, trusted), Is.True);
        Assert.That(HostComputerRequest.IsFromHostComputer(viaTrusted), Is.False);

        var viaPublic = MakeContext("203.0.113.55", "hnmo-host.tailnet.ts.net", scheme: "http", forwardedProto: "https");
        Assert.That(AdminRequestOrigin.IsEffectiveHttps(viaPublic, trusted), Is.False);
        Assert.That(HostComputerRequest.IsFromHostComputer(viaPublic), Is.False);
    }

    /// <summary>Verifies IPv4-mapped IPv6 CIDRs normalize safely without throwing <see cref="ArgumentOutOfRangeException"/>.</summary>
    [Test]
    public void TryParseTrustedPrivateProxyNetwork_NormalizesIpv4MappedIpv6CidrsWithoutCrashing()
    {
        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:10.0.0.0/104", out var net10), Is.True);
        Assert.That(net10.BaseAddress, Is.EqualTo(IPAddress.Parse("10.0.0.0")));
        Assert.That(net10.PrefixLength, Is.EqualTo(8));
        Assert.That(net10.Contains(IPAddress.Parse("10.1.2.3")), Is.True);

        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:100.64.0.0/106", out var netCgnat), Is.True);
        Assert.That(netCgnat.BaseAddress, Is.EqualTo(IPAddress.Parse("100.64.0.0")));
        Assert.That(netCgnat.PrefixLength, Is.EqualTo(10));

        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:192.168.1.5/128", out var single), Is.True);
        Assert.That(single.BaseAddress, Is.EqualTo(IPAddress.Parse("192.168.1.5")));
        Assert.That(single.PrefixLength, Is.EqualTo(32));

        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:10.0.0.0/80", out _), Is.False);
        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:0.0.0.0/96", out _), Is.False);
        Assert.That(AdminPanelEdgeProtection.TryParseTrustedPrivateProxyNetwork("::ffff:203.0.113.0/120", out _), Is.False);
    }

    /// <summary>Verifies cookie helpers resolve <c>HostSettings:TrustedControlProxies</c> from request services for the <c>Secure</c> attribute.</summary>
    [Test]
    public void TrustedBrowserService_UsesTrustedControlProxiesFromRequestServices()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["HostSettings:TrustedControlProxies:0"] = "100.64.0.55/32",
            })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .BuildServiceProvider();

        Assert.DoesNotThrow(() => AdminPanelEdgeProtection.ResolveTrustedControlProxies(null));

        var viaTrusted = MakeContext("100.64.0.55", "hnmo-host.tailnet.ts.net", scheme: "http", forwardedProto: "https");
        viaTrusted.RequestServices = services;
        TrustedBrowserService.SetCookie(viaTrusted, "trust-value");
        var trustedCookie = viaTrusted.Response.Headers.SetCookie.ToString();
        Assert.That(trustedCookie, Does.Contain("secure").IgnoreCase);

        var viaUntrusted = MakeContext("203.0.113.55", "hnmo-host.tailnet.ts.net", scheme: "http", forwardedProto: "https");
        viaUntrusted.RequestServices = services;
        TrustedBrowserService.SetCookie(viaUntrusted, "trust-value");
        var untrustedCookie = viaUntrusted.Response.Headers.SetCookie.ToString();
        Assert.That(untrustedCookie, Does.Not.Contain("; secure").IgnoreCase);
    }

    private static DefaultHttpContext MakeContext(string remoteIp, string host, string scheme, string? forwardedProto = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        ctx.Request.Scheme = scheme;
        ctx.Request.Host = new HostString(host);
        if (forwardedProto is not null)
        {
            ctx.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
        }

        return ctx;
    }
}
