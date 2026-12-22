// <copyright file="CloudflareTunnelCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Concurrent;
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
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// bUnit tests for <see cref="CloudflareTunnelCard"/> and <see cref="ControlBridgeClient.ValidateTunnelStart"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class CloudflareTunnelCardTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private CultureInfo _prevCulture = null!;

    /// <summary>Sets English culture before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores culture after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._prevCulture;
    }

    /// <summary>Hides the card and refuses Bridge requests for non-Administrator users.</summary>
    [Test]
    public void NonAdministratorCannotSeeOrCallTunnelCard()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return JsonResponse(HttpStatusCode.OK, new { installed = true, running = false });
        }));
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tun-tok"));
        var auth = context.AddAuthorization();
        auth.SetAuthorized("operator");
        auth.SetRoles(AdminRoles.Operator);

        var cut = context.Render<CloudflareTunnelCard>();
        Assert.That(cut.FindAll("#profile-cloudflare-tunnel"), Is.Empty);
        Assert.That(calls, Is.EqualTo(0));
    }

    /// <summary>Respects the whitelabel-classic:auto-tunnel feature gate.</summary>
    [Test]
    public void DisabledAutoTunnelFeatureGateDisablesControls()
    {
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(false);

        using var http = new HttpClient(new StubHandler(req =>
            JsonResponse(HttpStatusCode.OK, new { installed = true, running = false, mode = "quick" })));
        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tun-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        Assert.That(cut.FindAll("#tunnel-disabled-note"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#tunnel-mode").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#tunnel-start").HasAttribute("disabled"), Is.True);
        var note = cut.Find("#tunnel-disabled-note").TextContent;
        Assert.That(note, Does.Not.Contain("whitelabel-classic"));
        Assert.That(note, Does.Not.Contain("Hub"));
        Assert.That(cut.Find("#tunnel-disabled-note a").GetAttribute("href"), Does.StartWith("host-settings"));
    }

    /// <summary>Validates named mode requirements and HTTPS URL normalization matching Bridge rules.</summary>
    /// <param name="mode">Mode input.</param>
    /// <param name="token">Token input.</param>
    /// <param name="publicUrl">Public URL input.</param>
    /// <param name="expected">Expected validation error code.</param>
    /// <param name="expectedNormalized">Expected normalized HTTPS origin.</param>
    [TestCase("quick", null, null, TunnelValidationError.None, null)]
    [TestCase("bogus", null, null, TunnelValidationError.InvalidMode, null)]
    [TestCase("named", "", null, TunnelValidationError.TokenRequired, null)]
    [TestCase("named", "bad token", null, TunnelValidationError.TokenInvalidCharacters, null)]
    [TestCase("named", "abc\"def", null, TunnelValidationError.TokenInvalidCharacters, null)]
    [TestCase("named", "valid-token", "http://play.example.com", TunnelValidationError.InvalidPublicUrl, null)]
    [TestCase("named", "valid-token", "ftp://play.example.com", TunnelValidationError.InvalidPublicUrl, null)]
    [TestCase("named", "valid-token", "https://user:pass@play.example.com", TunnelValidationError.InvalidPublicUrl, null)]
    [TestCase("named", "valid-token", "play.example.com", TunnelValidationError.None, "https://play.example.com")]
    [TestCase("named", "valid-token", "https://play.example.com/path", TunnelValidationError.None, "https://play.example.com")]
    public void ValidatesTunnelStartInputs(
        string mode,
        string? token,
        string? publicUrl,
        TunnelValidationError expected,
        string? expectedNormalized)
    {
        var result = ControlBridgeClient.ValidateTunnelStart(mode, token, publicUrl, out _, out var normalized);
        Assert.That(result, Is.EqualTo(expected));
        Assert.That(normalized, Is.EqualTo(expectedNormalized));
    }

    /// <summary>Scrubs local paths from remote admin errors and clears the tunnel token from memory and DOM after Start.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task StartsStopsAndRefreshesTunnelWhileScrubbingPathsAndClearingTokenAsync()
    {
        var calls = new ConcurrentQueue<(HttpMethod Method, string Path, string? Token)>();
        CloudflaredStartRequestDto? startBody = null;
        var running = false;
        var fakeBinaryPath = Path.Combine(Path.GetTempPath(), "hnmo-bin", "cloudflared.exe");
        var secretToken = "super-sensitive-named-tunnel-token";

        using var http = new HttpClient(new StubHandler(async req =>
        {
            var token = req.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var vals) ? vals.SingleOrDefault() : null;
            calls.Enqueue((req.Method, req.RequestUri!.AbsolutePath, token));

            if (req.RequestUri.AbsolutePath == "/api/control/tunnel/status" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    installed = true,
                    running,
                    mode = running ? "named" : "quick",
                    publicUrl = running ? "https://play.example.com" : null,
                    error = running ? null : $"Failed starting {fakeBinaryPath}",
                });
            }

            if (req.RequestUri.AbsolutePath == "/api/control/tunnel/start" && req.Method == HttpMethod.Post)
            {
                var raw = await req.Content!.ReadAsStringAsync().ConfigureAwait(false);
                startBody = JsonSerializer.Deserialize<CloudflaredStartRequestDto>(raw, WebJson);
                running = true;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    installed = true,
                    running = true,
                    mode = startBody!.Mode,
                    publicUrl = startBody.PublicUrl,
                    error = (string?)null,
                });
            }

            if (req.RequestUri.AbsolutePath == "/api/control/tunnel/stop" && req.Method == HttpMethod.Post)
            {
                running = false;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    installed = true,
                    running = false,
                    mode = "named",
                    publicUrl = (string?)null,
                    error = (string?)null,
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tun-host-token"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("#tunnel-last-error").TextContent, Does.Contain("[path]"));
            Assert.That(cut.Markup, Does.Not.Contain(fakeBinaryPath));
        });

        cut.Find("#tunnel-mode").Change("named");
        Assert.That(cut.Find("#tunnel-token").GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("autocomplete"), Is.EqualTo("off"));

        // Confirm keystrokes are not streamed via oninput over SignalR.
        Assert.Throws<Bunit.MissingEventHandlerException>(() => cut.Find("#tunnel-token").Input(secretToken));

        // Reject invalid URL before calling Bridge.
        cut.Find("#tunnel-token").Change(secretToken);
        cut.Find("#tunnel-public-url").Input("http://insecure.example.com");
        await cut.InvokeAsync(() => cut.Find("#tunnel-start").Click());
        Assert.That(cut.Find("#tunnel-error").TextContent, Does.Contain("HTTPS"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("value"), Is.Null.Or.Empty);
        Assert.That(calls.Any(c => c.Path == "/api/control/tunnel/start"), Is.False);

        // Start valid named tunnel and confirm token cleared from DOM and sent cleanly.
        cut.Find("#tunnel-token").Change(secretToken);
        cut.Find("#tunnel-public-url").Input("https://play.example.com/extra");
        await cut.InvokeAsync(() => cut.Find("#tunnel-start").Click());

        Assert.That(startBody, Is.Not.Null);
        Assert.That(startBody!.Mode, Is.EqualTo("named"));
        Assert.That(startBody.Token, Is.EqualTo(secretToken));
        Assert.That(startBody.PublicUrl, Is.EqualTo("https://play.example.com"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("value"), Is.Null.Or.Empty);
        Assert.That(cut.Markup, Does.Not.Contain(secretToken));
        Assert.That(cut.Find("#tunnel-state").TextContent, Is.EqualTo("Running"));
        Assert.That(cut.Find("#tunnel-url").GetAttribute("href"), Is.EqualTo("https://play.example.com/"));

        await cut.InvokeAsync(() => cut.Find("#tunnel-stop").Click());
        Assert.That(cut.Find("#tunnel-state").TextContent, Is.EqualTo("Stopped"));

        await cut.InvokeAsync(() => cut.Find("#tunnel-refresh").Click());
        Assert.That(calls.Select(c => c.Token), Has.All.EqualTo("tun-host-token"));
        Assert.That(calls.Select(c => c.Path), Does.Contain("/api/control/tunnel/status")
            .And.Contain("/api/control/tunnel/start")
            .And.Contain("/api/control/tunnel/stop"));
    }

    /// <summary>Scrubs echoed tunnel tokens from Bridge error responses.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task EchoedTunnelTokenInErrorResponseIsRedactedAsync()
    {
        var secretToken = "echoed-secret-token-value";
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/tunnel/status")
            {
                return JsonResponse(HttpStatusCode.OK, new { installed = true, running = false, mode = "named" });
            }

            return JsonResponse(HttpStatusCode.BadGateway, new
            {
                error = $"cloudflared failed for {secretToken}",
                status = new { installed = true, running = false, mode = "named", error = $"TUNNEL_TOKEN={secretToken}" },
            });
        }));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "host-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        cut.Find("#tunnel-mode").Change("named");
        cut.Find("#tunnel-token").Change(secretToken);
        await cut.InvokeAsync(() => cut.Find("#tunnel-start").Click());

        Assert.That(cut.Markup, Does.Not.Contain(secretToken));
        Assert.That(cut.Find("#tunnel-error").TextContent, Does.Contain("[redacted]"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("value"), Is.Null.Or.Empty);
    }

    /// <summary>Preserves auto-tunnel policy reason on 403 start responses and clears the tunnel token.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task PreservesAutoTunnel403ErrorAndClearsTokenAsync()
    {
        const string secretToken = "policy-denied-secret-token";
        var errorMessage = "auto-tunnel is disabled by policy";
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/tunnel/status")
            {
                return JsonResponse(HttpStatusCode.OK, new { installed = true, running = false, mode = "named" });
            }

            return JsonResponse(HttpStatusCode.Forbidden, new { error = errorMessage });
        }));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "host-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        cut.Find("#tunnel-mode").Change("named");
        cut.Find("#tunnel-token").Change(secretToken);
        await cut.InvokeAsync(() => cut.Find("#tunnel-start").Click());

        Assert.That(cut.Find("#tunnel-error").TextContent, Does.Contain("auto-tunnel"));
        Assert.That(cut.Find("#tunnel-error").TextContent, Does.Not.Contain("Open admin panel"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("value"), Is.Null.Or.Empty);
        Assert.That(cut.Markup, Does.Not.Contain(secretToken));

        errorMessage = "bad host token";
        cut.Find("#tunnel-token").Change(secretToken);
        await cut.InvokeAsync(() => cut.Find("#tunnel-start").Click());

        Assert.That(cut.Find("#tunnel-error").TextContent, Does.Contain("Open HNMO from the HNMO icon next to the clock"));
        Assert.That(cut.Find("#tunnel-token").GetAttribute("value"), Is.Null.Or.Empty);
        Assert.That(cut.Markup, Does.Not.Contain(secretToken));
    }

    /// <summary>Shows tray-icon guidance on 401/403 and plain guidance without raw HTTP codes on 500.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="status">HTTP status code.</param>
    /// <param name="expectedText">Expected localized message substring.</param>
    [TestCase("en", HttpStatusCode.Unauthorized, "Open HNMO from the HNMO icon next to the clock → Open admin panel.")]
    [TestCase("vi", HttpStatusCode.Forbidden, "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.")]
    [TestCase("en", HttpStatusCode.InternalServerError, "Check that HNMO is running and try again.")]
    [TestCase("vi", HttpStatusCode.InternalServerError, "Hãy kiểm tra HNMO đang chạy và thử lại.")]
    public async Task FormatsHttpErrorsWithoutRawCodesAsync(string culture, HttpStatusCode status, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "host-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        await cut.InvokeAsync(() => cut.Find("#tunnel-refresh").Click());

        var errorText = cut.Find("#tunnel-error").TextContent;
        Assert.That(errorText, Does.Contain(expectedText));
        Assert.That(errorText, Does.Not.Contain("HTTP 401").And.Not.Contain("HTTP 403").And.Not.Contain("HTTP 500"));
    }

    /// <summary>Maps Bridge <c>messageKey</c> values to localized EN/VI text without mixing English error text into Vietnamese.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="messageKey">Bridge message key.</param>
    /// <param name="expectedText">Expected localized message.</param>
    [TestCase("en", "launcherDisabled", "Launcher control is disabled on this server.")]
    [TestCase("vi", "launcherDisabled", "Trình điều khiển khởi chạy đang bị tắt trên máy chủ này.")]
    [TestCase("en", "autoTunnelDisabled", "Auto-tunnel is paused on this server. You can turn it back on under Paused features in Host settings.")]
    [TestCase("vi", "autoTunnelDisabled", "Auto-tunnel đang tạm ngưng trên máy chủ này. Bạn có thể bật lại ở mục Tính năng tạm ngưng trong Cài đặt máy chủ.")]
    [TestCase("en", "cloudflaredNotInstalled", "cloudflared is not installed on the host computer. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.")]
    [TestCase("vi", "cloudflaredNotInstalled", "cloudflared chưa được cài đặt trên máy chủ. Hãy cài Cloudflare Tunnel (cloudflared) hoặc đặt nó cạnh HNMO, rồi thử lại.")]
    [TestCase("en", "tunnelExited", "The tunnel stopped unexpectedly. Check the launcher log and try again.")]
    [TestCase("vi", "tunnelExited", "Tunnel đã dừng bất ngờ. Hãy xem nhật ký trình khởi chạy và thử lại.")]
    [TestCase("en", "tunnelInvalidMode", "Tunnel mode must be 'quick' or 'named'.")]
    [TestCase("vi", "tunnelInvalidMode", "Chế độ tunnel phải là 'quick' hoặc 'named'.")]
    [TestCase("en", "tunnelTokenRequired", "A Cloudflare Tunnel token is required for named tunnel mode.")]
    [TestCase("vi", "tunnelTokenRequired", "Cần nhập token Cloudflare Tunnel khi chọn chế độ named.")]
    [TestCase("en", "tunnelTokenInvalid", "Cloudflare Tunnel token is invalid or too long.")]
    [TestCase("vi", "tunnelTokenInvalid", "Token Cloudflare Tunnel không hợp lệ hoặc quá dài.")]
    [TestCase("en", "tunnelInvalidPublicUrl", "Public tunnel URL must be a valid HTTPS domain without credentials.")]
    [TestCase("vi", "tunnelInvalidPublicUrl", "URL tunnel công khai phải là tên miền HTTPS hợp lệ và không chứa thông tin đăng nhập.")]
    [TestCase("en", "invalidRequest", "Invalid tunnel request.")]
    [TestCase("vi", "invalidRequest", "Yêu cầu tunnel không hợp lệ.")]
    [TestCase("en", "tunnelStartFailed", "Could not start the tunnel. Check the launcher status and try again.")]
    [TestCase("vi", "tunnelStartFailed", "Không thể bật tunnel. Hãy kiểm tra trạng thái trình khởi chạy và thử lại.")]
    [TestCase("en", "timeout", "The launcher request timed out. Check the launcher status and try again.")]
    [TestCase("vi", "timeout", "Yêu cầu tới trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy và thử lại.")]
    [TestCase("en", "responseTooLarge", "Launcher response exceeded the maximum allowed size.")]
    [TestCase("vi", "responseTooLarge", "Phản hồi từ trình khởi chạy vượt quá dung lượng cho phép.")]
    [TestCase("en", "invalidResponse", "Launcher answered with an unreadable response.")]
    [TestCase("vi", "invalidResponse", "Trình khởi chạy trả về dữ liệu không hợp lệ.")]
    public async Task MapsBridgeMessageKeysToLocalizedTextAsync(string culture, string messageKey, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        const string rawEnglish = "Raw English bridge diagnostic";
        using var http = new HttpClient(new StubHandler(_ => JsonResponse(
            HttpStatusCode.BadRequest,
            new { error = rawEnglish, messageKey })));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "host-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        await cut.InvokeAsync(() => cut.Find("#tunnel-refresh").Click());

        var errorText = cut.Find("#tunnel-error").TextContent;
        Assert.That(errorText, Is.EqualTo(expectedText));
        Assert.That(errorText, Does.Not.Contain(rawEnglish));
    }

    /// <summary>Falls back to generic localized text when Bridge <c>messageKey</c> is unknown and no raw error is provided.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected fallback text.</param>
    [TestCase("en", "Could not read the tunnel status. Check that HNMO is running and try again.")]
    [TestCase("vi", "Không thể đọc trạng thái tunnel. Hãy kiểm tra HNMO đang chạy và thử lại.")]
    public async Task UnknownMessageKeyFallsBackToLocalizedTextAsync(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler(_ => JsonResponse(
            HttpStatusCode.BadRequest,
            new { messageKey = "unmappedFutureKey" })));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed("whitelabel-classic:auto-tunnel")).Returns(true);

        using var context = CreateAdminContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "host-tok"),
            gate.Object);

        var cut = context.Render<CloudflareTunnelCard>();
        await cut.InvokeAsync(() => cut.Find("#tunnel-refresh").Click());

        Assert.That(cut.Find("#tunnel-error").TextContent, Is.EqualTo(expectedText));
    }

    /// <summary>Creates an Administrator bUnit context for the card.</summary>
    /// <param name="isHostComputer">Whether the request comes from the host computer.</param>
    /// <param name="client">Bridge client.</param>
    /// <param name="gate">Hub feature gate.</param>
    /// <returns>The bUnit context.</returns>
    internal static BunitContext CreateAdminContext(bool isHostComputer, IControlBridgeClient client, IHubFeatureGate gate)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(client);
        context.Services.AddSingleton(gate);

        var accessor = new Mock<IHttpContextAccessor>();
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = isHostComputer ? IPAddress.Loopback : IPAddress.Parse("198.51.100.20");
        httpContext.Request.Host = new HostString(isHostComputer ? "localhost" : "admin.example.test");
        accessor.Setup(a => a.HttpContext).Returns(httpContext);
        context.Services.AddSingleton(accessor.Object);

        var auth = context.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        return context;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload, WebJson), Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> syncRespond)
            : this(req => Task.FromResult(syncRespond(req)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}
