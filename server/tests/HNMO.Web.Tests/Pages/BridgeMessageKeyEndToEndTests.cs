// <copyright file="BridgeMessageKeyEndToEndTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// End-to-end tests for Bridge error keys: the real Bridge IPC endpoints (<see cref="ControlIpcEndpoints"/> and
/// <see cref="CloudflaredTunnelService"/>) answer over HTTP, the admin's <see cref="ControlBridgeClient"/> parses the
/// response, and the page shows EN/VI text. No test injects a message key: every key comes from the Bridge.
/// Where the page's own checks stop a bad request before it is sent, a request rewriter changes the outgoing body
/// so the Bridge's server-side check answers (as it would for an older or modified admin).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BridgeMessageKeyEndToEndTests
{
    private const string HostToken = "e2e-bridge-host-token";
    private const string InternalFeatureId = "whitelabel-classic";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private CultureInfo _prevCulture = null!;
    private string _root = null!;

    /// <summary>Creates a temporary content root.</summary>
    [SetUp]
    public void SetUp()
    {
        this._prevCulture = CultureInfo.CurrentUICulture;
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-bridge-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._root, "save"));
    }

    /// <summary>Restores the culture and deletes the content root.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._prevCulture;
        try
        {
            Directory.Delete(this._root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A paused auto-tunnel shows EN/VI text on the card and never the internal feature id.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected page text.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "Auto-tunnel is paused on this server. You can turn it back on under Paused features in Host settings.")]
    [TestCase("vi", "Auto-tunnel đang tạm ngưng trên máy chủ này. Bạn có thể bật lại ở mục Tính năng tạm ngưng trong Cài đặt máy chủ.")]
    public async Task TunnelPausedOnBridgeShowsLocalizedTextAsync(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        await using var bridge = await BridgeHost.StartAsync(this._root, autoTunnelAllowed: false).ConfigureAwait(true);
        using var context = CloudflareTunnelCardTests.CreateAdminContext(isHostComputer: false, bridge.CreateClient(), AllowingGate());

        var cut = context.Render<CloudflareTunnelCard>();
        WaitFor(cut, () => cut.Find("#tunnel-last-error").TextContent.Contains(expectedText, StringComparison.Ordinal));
        Assert.That(cut.Find("#tunnel-last-error").TextContent, Does.Contain(expectedText));

        await ClickWhenEnabledAsync(cut, "#tunnel-start").ConfigureAwait(true);

        WaitFor(cut, () => cut.Find("#tunnel-error").TextContent == expectedText);
        Assert.That(cut.Find("#tunnel-error").TextContent, Is.EqualTo(expectedText));
        Assert.That(bridge.LastMessageKey, Is.EqualTo("autoTunnelDisabled"));
        Assert.That(cut.Find("#tunnel-last-error").TextContent, Does.Contain(expectedText));
        AssertNoBridgeEnglish(cut.Markup, culture, "Auto-tunnel is paused on this server. Turn it back on");
    }

    /// <summary>A host without <c>cloudflared</c> sees EN/VI text on the card.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected page text.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "cloudflared is not installed on the host computer. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.")]
    [TestCase("vi", "cloudflared chưa được cài đặt trên máy chủ. Hãy cài Cloudflare Tunnel (cloudflared) hoặc đặt nó cạnh HNMO, rồi thử lại.")]
    public async Task TunnelWithoutCloudflaredShowsLocalizedTextAsync(string culture, string expectedText)
    {
        if (CloudflaredTunnelService.FindBinaryPath(this._root) is not null)
        {
            Assert.Ignore("cloudflared is installed on this machine; the not-installed answer cannot be produced.");
        }

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        await using var bridge = await BridgeHost.StartAsync(this._root, autoTunnelAllowed: true).ConfigureAwait(true);
        using var context = CloudflareTunnelCardTests.CreateAdminContext(isHostComputer: false, bridge.CreateClient(), AllowingGate());

        var cut = context.Render<CloudflareTunnelCard>();
        await ClickWhenEnabledAsync(cut, "#tunnel-start").ConfigureAwait(true);

        WaitFor(cut, () => cut.Find("#tunnel-error").TextContent == expectedText);
        Assert.That(cut.Find("#tunnel-error").TextContent, Is.EqualTo(expectedText));
        Assert.That(bridge.LastMessageKey, Is.EqualTo("cloudflaredNotInstalled"));
        AssertNoBridgeEnglish(cut.Markup, culture, "cloudflared is not installed. Install");
    }

    /// <summary>Bridge-side tunnel request checks answer with keys the card shows in EN/VI.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="sentBody">Request body that reaches the Bridge.</param>
    /// <param name="expectedKey">Key the Bridge must answer with.</param>
    /// <param name="expectedText">Expected page text.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "not json", "invalidRequest", "Invalid tunnel request.")]
    [TestCase("vi", "not json", "invalidRequest", "Yêu cầu tunnel không hợp lệ.")]
    [TestCase("en", """{"mode":"bogus"}""", "tunnelInvalidMode", "Tunnel mode must be 'quick' or 'named'.")]
    [TestCase("vi", """{"mode":"bogus"}""", "tunnelInvalidMode", "Chế độ tunnel phải là 'quick' hoặc 'named'.")]
    [TestCase("en", """{"mode":"named"}""", "tunnelTokenRequired", "A Cloudflare Tunnel token is required for named tunnel mode.")]
    [TestCase("vi", """{"mode":"named"}""", "tunnelTokenRequired", "Cần nhập token Cloudflare Tunnel khi chọn chế độ named.")]
    [TestCase("en", """{"mode":"named","token":"bad token"}""", "tunnelTokenInvalid", "Cloudflare Tunnel token is invalid or too long.")]
    [TestCase("vi", """{"mode":"named","token":"bad token"}""", "tunnelTokenInvalid", "Token Cloudflare Tunnel không hợp lệ hoặc quá dài.")]
    [TestCase("en", """{"mode":"named","token":"ok-token","publicUrl":"https://"}""", "tunnelInvalidPublicUrl", "Public tunnel URL must be a valid HTTPS domain without credentials.")]
    [TestCase("vi", """{"mode":"named","token":"ok-token","publicUrl":"https://"}""", "tunnelInvalidPublicUrl", "URL tunnel công khai phải là tên miền HTTPS hợp lệ và không chứa thông tin đăng nhập.")]
    public async Task TunnelRequestRejectedByBridgeShowsLocalizedTextAsync(string culture, string sentBody, string expectedKey, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        await using var bridge = await BridgeHost.StartAsync(this._root, autoTunnelAllowed: true).ConfigureAwait(true);
        var client = bridge.CreateClient(req => RewriteBody(req, "/api/control/tunnel/start", sentBody));
        using var context = CloudflareTunnelCardTests.CreateAdminContext(isHostComputer: false, client, AllowingGate());

        var cut = context.Render<CloudflareTunnelCard>();
        await ClickWhenEnabledAsync(cut, "#tunnel-start").ConfigureAwait(true);

        WaitFor(cut, () => cut.Find("#tunnel-error").TextContent == expectedText);
        Assert.That(cut.Find("#tunnel-error").TextContent, Is.EqualTo(expectedText));
        Assert.That(bridge.LastMessageKey, Is.EqualTo(expectedKey));
    }

    /// <summary>Bridge-side publish checks answer with keys the client updates tab shows in EN/VI.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="sentBody">Request body that reaches the Bridge.</param>
    /// <param name="expectedKey">Key the Bridge must answer with.</param>
    /// <param name="expectedText">Expected page text.</param>
    /// <param name="bridgeEnglish">The Bridge's English <c>error</c>, which a Vietnamese page must not show.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", "not json", "invalidRequest", "Invalid client update request.", "Invalid request body.")]
    [TestCase("vi", "not json", "invalidRequest", "Yêu cầu cập nhật client không hợp lệ.", "Invalid request body.")]
    [TestCase("en", """{"version":"   "}""", "versionRequired", "Version is required.", "Version is required.")]
    [TestCase("vi", """{"version":"   "}""", "versionRequired", "Cần nhập phiên bản.", "Version is required.")]
    public async Task ClientUpdatePublishRejectedByBridgeShowsLocalizedTextAsync(string culture, string sentBody, string expectedKey, string expectedText, string bridgeEnglish)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        await using var bridge = await BridgeHost.StartAsync(this._root, autoTunnelAllowed: true).ConfigureAwait(true);
        var client = bridge.CreateClient(req => RewriteBody(req, "/api/control/client-update/publish", sentBody));
        using var context = ClientUpdatesTabTests.CreateContext(isHostComputer: false, client);

        var cut = context.Render<ClientUpdatesTab>();
        WaitFor(cut, () => cut.Find("#client-update-staged-count").TextContent == "0");
        Assert.That(cut.Find("#client-update-staged-count").TextContent, Is.EqualTo("0"));
        cut.Find("#client-update-version").Change("1.2.3");
        await ClickWhenEnabledAsync(cut, "#client-update-publish").ConfigureAwait(true);

        WaitFor(cut, () => cut.Find("#client-update-error").TextContent == expectedText);
        Assert.That(cut.Find("#client-update-error").TextContent, Is.EqualTo(expectedText));
        Assert.That(bridge.LastMessageKey, Is.EqualTo(expectedKey));
        AssertNoBridgeEnglish(cut.Markup, culture, bridgeEnglish);
    }

    /// <summary>Every Bridge error body keeps an English <c>error</c> for old clients, adds a <c>messageKey</c>, and never names an internal feature id.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BridgeErrorBodiesKeepErrorAddKeyAndHideFeatureIdsAsync()
    {
        await using var bridge = await BridgeHost.StartAsync(this._root, autoTunnelAllowed: false).ConfigureAwait(true);
        using var http = new HttpClient { BaseAddress = new Uri(bridge.BaseUrl) };

        foreach (var (path, body, key) in new[]
        {
            ("/api/control/tunnel/start", """{"mode":"quick"}""", "autoTunnelDisabled"),
            ("/api/control/tunnel/start", "not json", "invalidRequest"),
            ("/api/control/client-update/publish", "not json", "invalidRequest"),
            ("/api/control/client-update/publish", """{"version":""}""", "versionRequired"),
        })
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, HostToken);
            using var resp = await http.SendAsync(req).ConfigureAwait(true);
            var raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
            using var doc = JsonDocument.Parse(raw);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo(key), path + " " + body);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.Not.Null.And.Not.Empty, path + " " + body);
            Assert.That(raw, Does.Not.Contain(InternalFeatureId), path + " " + body);
        }

        using var statusReq = new HttpRequestMessage(HttpMethod.Get, "/api/control/tunnel/status");
        statusReq.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, HostToken);
        using var statusResp = await http.SendAsync(statusReq).ConfigureAwait(true);
        var statusRaw = await statusResp.Content.ReadAsStringAsync().ConfigureAwait(true);
        using var statusDoc = JsonDocument.Parse(statusRaw);
        Assert.That(statusDoc.RootElement.GetProperty("errorKey").GetString(), Is.EqualTo("autoTunnelDisabled"));
        Assert.That(statusRaw, Does.Not.Contain(InternalFeatureId));
    }

    private static async Task ClickWhenEnabledAsync<TComponent>(IRenderedComponent<TComponent> cut, string selector)
        where TComponent : Microsoft.AspNetCore.Components.IComponent
    {
        WaitFor(cut, () => !cut.Find(selector).HasAttribute("disabled"));
        Assert.That(cut.Find(selector).HasAttribute("disabled"), Is.False, selector + " stays disabled");
        await cut.InvokeAsync(() => cut.Find(selector).Click()).ConfigureAwait(true);
    }

    // bUnit's WaitForState, not WaitForAssertion: NUnit records a failed Assert even when bUnit retries it.
    private static void WaitFor<TComponent>(IRenderedComponent<TComponent> cut, Func<bool> condition)
        where TComponent : Microsoft.AspNetCore.Components.IComponent
    {
        try
        {
            cut.WaitForState(
                () =>
                {
                    try
                    {
                        return condition();
                    }
                    catch (ElementNotFoundException)
                    {
                        return false;
                    }
                },
                Wait);
        }
        catch (Bunit.Extensions.WaitForHelpers.WaitForFailedException)
        {
            // The Assert after the wait reports what the page shows.
        }
    }

    private static IHubFeatureGate AllowingGate()
    {
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string>())).Returns(true);
        return gate.Object;
    }

    private static void AssertNoBridgeEnglish(string markup, string culture, string bridgeEnglish)
    {
        Assert.That(markup, Does.Not.Contain(InternalFeatureId));
        if (culture == "vi")
        {
            Assert.That(markup, Does.Not.Contain(bridgeEnglish), "a Vietnamese page must not show the Bridge's English error");
        }
    }

    private static void RewriteBody(HttpRequestMessage request, string path, string body)
    {
        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == path)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }
    }

    private sealed class BridgeHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly CloudflaredTunnelService _tunnel;
        private readonly List<HttpClient> _clients = [];

        private BridgeHost(WebApplication app, CloudflaredTunnelService tunnel, string baseUrl)
        {
            this._app = app;
            this._tunnel = tunnel;
            this.BaseUrl = baseUrl;
        }

        public string BaseUrl { get; }

        public string? LastMessageKey { get; private set; }

        public static async Task<BridgeHost> StartAsync(string root, bool autoTunnelAllowed)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var tunnel = new CloudflaredTunnelService(root, NullLogger.Instance, () => autoTunnelAllowed);
            ControlIpcEndpoints.MapClientUpdateAndTunnel(
                app,
                ctx => string.Equals(ctx.Request.Headers[HostSetupEndpoints.TokenHeaderName].ToString(), HostToken, StringComparison.Ordinal),
                new ClientUpdateOperations(
                    () => Path.Combine(root, "save", "client-update", "files"),
                    () => null,
                    _ => throw new InvalidOperationException("These tests only send requests the Bridge must refuse.")),
                webPort: 18080,
                tunnel);
            await app.StartAsync().ConfigureAwait(false);
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new BridgeHost(app, tunnel, baseUrl);
        }

        public ControlBridgeClient CreateClient(Action<HttpRequestMessage>? rewrite = null)
        {
            var http = new HttpClient(new ObservingHandler(this, rewrite) { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false } });
            this._clients.Add(http);
            return new ControlBridgeClient(http, () => this.BaseUrl, () => HostToken);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var client in this._clients)
            {
                client.Dispose();
            }

            await this._app.StopAsync().ConfigureAwait(false);
            await this._app.DisposeAsync().ConfigureAwait(false);
            this._tunnel.Dispose();
        }

        private sealed class ObservingHandler(BridgeHost host, Action<HttpRequestMessage>? rewrite) : DelegatingHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                rewrite?.Invoke(request);
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
                    var raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        using var doc = JsonDocument.Parse(raw);
                        if (doc.RootElement.ValueKind == JsonValueKind.Object
                            && doc.RootElement.TryGetProperty("messageKey", out var key))
                        {
                            host.LastMessageKey = key.GetString();
                        }
                    }
                    catch (JsonException)
                    {
                    }
                }

                return response;
            }
        }
    }
}
