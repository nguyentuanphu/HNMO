// <copyright file="HostRulesLauncherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Text;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Yarp.ReverseProxy.Forwarder;

/// <summary>Tests that the launcher holds back what needs a linked Google account.</summary>
[TestFixture]
public sealed class HostRulesLauncherTests
{
    private string _folder = string.Empty;

    /// <summary>Makes a folder.</summary>
    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-launcher-rules-").FullName;

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, true);

    /// <summary>A quick address and an own domain are two functions; the answer says that a Google account is needed.</summary>
    /// <param name="mode">The kind of the address.</param>
    /// <param name="key">Its function.</param>
    /// <returns>The task.</returns>
    [TestCase("quick", HostFeatureKeys.PublicWebAddress)]
    [TestCase("named", HostFeatureKeys.OwnDomain)]
    public async Task APublicAddressNeedsTheAccountAsync(string mode, string key)
    {
        using var closed = new CloudflaredTunnelService(this._folder, NullLogger.Instance, () => true, asked => asked != key);
        var (ok, status, error, _, messageKey) = await closed.StartAsync(18080, mode, "token", null, CancellationToken.None);
        using var other = new CloudflaredTunnelService(this._folder, NullLogger.Instance, () => true, asked => asked == key);
        var (_, _, _, _, otherKey) = await other.StartAsync(18080, mode, "bad token", "not a url", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(status, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(messageKey, Is.EqualTo("tunnelNeedsGoogleAccount"));
            Assert.That(error, Does.Contain("Google"));
            Assert.That(otherKey, Is.Not.EqualTo("tunnelNeedsGoogleAccount"));
        });
    }

    /// <summary>The Tailscale address isn't offered when the Hub switched the function off for this host.</summary>
    [Test]
    [NonParallelizable]
    public void TheTailscaleAddressFollowsTheSwitch()
    {
        Assert.That(ControlEndpoints.FindTailscaleAddress(this._folder, () => "address"), Is.EqualTo("address"));
        Assert.That(ControlEndpoints.FindTailscaleAddress(this._folder, () => "address", key => key != HostFeatureKeys.Tailscale), Is.Null);
    }

    /// <summary>A pause of the host itself keeps its own text.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task APausedAddressKeepsItsOwnTextAsync()
    {
        using var tunnel = new CloudflaredTunnelService(this._folder, NullLogger.Instance, () => false, _ => true);
        var (_, _, _, _, messageKey) = await tunnel.StartAsync(18080, "quick", null, null, CancellationToken.None);
        Assert.That(messageKey, Is.EqualTo("autoTunnelDisabled"));
    }

    /// <summary>
    /// From another computer the admin panel needs the account; the host itself always gets in. A request through a public
    /// address also comes from this computer, but carries the visitor's address.
    /// </summary>
    /// <param name="address">The visitor's address.</param>
    /// <param name="host">The name which was asked for.</param>
    /// <param name="forwardedFor">The visitor's address behind a public address, if any.</param>
    /// <param name="isLinked">Whether the function is open.</param>
    /// <param name="expected">The answer.</param>
    /// <returns>The task.</returns>
    [TestCase("127.0.0.1", "localhost", null, false, 200)]
    [TestCase("192.168.1.20", "192.168.1.10", null, false, 403)]
    [TestCase("127.0.0.1", "play.example.com", "203.0.113.5", false, 403)]
    [TestCase("192.168.1.20", "192.168.1.10", null, true, 200)]
    public async Task TheAdminPanelFromAnotherComputerNeedsTheAccountAsync(string address, string host, string? forwardedFor, bool isLinked, int expected)
    {
        var app = WebApplication.CreateBuilder().Build();
        var forwarder = new Forwarder();
        AdminGateway.Use(app, new AdminGateway(
            new PortalOptions { ApiBaseUrl = "http://127.0.0.1:9" },
            forwarder,
            new Clients(),
            NullLogger<AdminGateway>.Instance,
            isAllowedFromOutside: () => isLinked));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(address);
        context.Request.Host = new HostString(host);
        context.Request.Path = "/adminpanel/login";
        context.Response.Body = new MemoryStream();
        if (forwardedFor is not null)
        {
            context.Request.Headers["CF-Connecting-IP"] = forwardedFor;
        }

        await ((IApplicationBuilder)app).Build()(context);

        Assert.Multiple(() =>
        {
            Assert.That(context.Response.StatusCode, Is.EqualTo(expected));
            Assert.That(forwarder.Count, Is.EqualTo(expected == 200 ? 1 : 0));
            if (expected == 403)
            {
                Assert.That(Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()), Does.Contain("Google"));
            }
        });
    }

    private sealed class Forwarder : IHttpForwarder
    {
        public int Count { get; private set; }

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig, HttpTransformer transformer)
        {
            this.Count++;
            return ValueTask.FromResult(ForwarderError.None);
        }
    }

    private sealed class Clients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new() { Timeout = TimeSpan.FromSeconds(1) };
    }
}
