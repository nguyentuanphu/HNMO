// <copyright file="ClientUpdatesTabTests.cs" company="HNMO">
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
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// bUnit tests for <see cref="ClientUpdatesTab"/> and the <c>?tab=client</c> tab on <see cref="UpdatesPage"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClientUpdatesTabTests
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

    /// <summary>Renders the Client updates tab on UpdatesPage in English and Vietnamese.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedTab">Expected tab label.</param>
    [TestCase("en", "Client updates")]
    [TestCase("vi", "Cập nhật client")]
    public void UpdatesPageRendersClientTabInEnglishAndVietnamese(string culture, string expectedTab)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = CreateContext(isHostComputer: false, client: null);
        context.ComponentFactories.AddStub<HnmoUpdate>();
        context.ComponentFactories.AddStub<Updates>();
        var nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("updates?tab=client");

        var cut = context.Render<UpdatesPage>();
        Assert.That(cut.Find("#updates-tab-client").TextContent, Is.EqualTo(expectedTab));
        Assert.That(cut.Find("#updates-tab-client").ClassList, Does.Contain("active"));
        Assert.That(cut.Find("#updates-client-scope").GetAttribute("data-scope"), Is.EqualTo("shared"));
        Assert.That(cut.FindAll("#client-updates-panel"), Has.Count.EqualTo(1));
    }

    /// <summary>Hides the full host staging path from remote admins and reveals it only on the host computer.</summary>
    /// <param name="isHostComputer">Whether request is directly from the host computer.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void RespectsHostComputerStagingPathRule(bool isHostComputer)
    {
        var fullHostDir = Path.Combine(Path.GetTempPath(), "hnmo-host-stage", "save", "client-update", "files");
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/client-update" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    filesDir = fullHostDir,
                    stagedFileCount = 3,
                    manifest = (object?)null,
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = CreateContext(isHostComputer, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-token"));
        var cut = context.Render<ClientUpdatesTab>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#client-update-staged-count").TextContent, Is.EqualTo("3")));

        var displayed = cut.Find("#client-update-dir").TextContent;
        if (isHostComputer)
        {
            Assert.That(displayed, Is.EqualTo(fullHostDir));
        }
        else
        {
            Assert.That(displayed, Is.EqualTo("client-update/files"));
            Assert.That(cut.Markup, Does.Not.Contain(fullHostDir));
        }
    }

    /// <summary>Rejects empty version without calling Bridge, then publishes a valid manifest and refreshes.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ValidatesVersionAndPublishesManifestViaBridgeAsync()
    {
        var requests = new ConcurrentQueue<(HttpMethod Method, string Path, string? Token)>();
        ClientUpdatePublishRequestDto? published = null;
        object? manifest = null;

        using var http = new HttpClient(new StubHandler(async req =>
        {
            var token = req.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var vals) ? vals.SingleOrDefault() : null;
            requests.Enqueue((req.Method, req.RequestUri!.AbsolutePath, token));

            if (req.RequestUri.AbsolutePath == "/api/control/client-update" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    filesDir = "save/client-update/files",
                    stagedFileCount = 1,
                    manifest,
                });
            }

            if (req.RequestUri.AbsolutePath == "/api/control/client-update/publish" && req.Method == HttpMethod.Post)
            {
                var raw = await req.Content!.ReadAsStringAsync().ConfigureAwait(false);
                published = JsonSerializer.Deserialize<ClientUpdatePublishRequestDto>(raw, WebJson)!;
                manifest = new
                {
                    version = published.Version,
                    minVersion = published.MinVersion,
                    forceUpdate = published.ForceUpdate,
                    brandName = published.BrandName,
                    publishedUtc = "2026-12-21T01:00:00Z",
                    generationId = "20261221T010000000Z-abcdef12",
                    files = new[] { new { path = "launcher.exe", sha256 = "0123456789abcdef0123456789abcdef", size = 1024L } },
                };
                return JsonResponse(HttpStatusCode.OK, new { ok = true, filesDir = "save/client-update/files", manifest });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));
        var cut = context.Render<ClientUpdatesTab>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#client-update-manifest-empty"), Has.Count.EqualTo(1)));

        cut.Find("#client-update-version").Change("   ");
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("Version is required"));
        Assert.That(requests.Any(r => r.Path == "/api/control/client-update/publish"), Is.False);

        cut.Find("#client-update-version").Change(" 1.2.0 ");
        cut.Find("#client-update-min-version").Change(" 1.0.0 ");
        cut.Find("#client-update-brand").Change(" TestRealm ");
        cut.Find("#client-update-force").Change(true);
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());

        Assert.That(published, Is.Not.Null);
        Assert.That(published!.Version, Is.EqualTo("1.2.0"));
        Assert.That(published.MinVersion, Is.EqualTo("1.0.0"));
        Assert.That(published.BrandName, Is.EqualTo("TestRealm"));
        Assert.That(published.ForceUpdate, Is.True);
        Assert.That(cut.Find("#client-update-manifest-version").TextContent, Is.EqualTo("1.2.0"));
        Assert.That(cut.Find("#client-update-manifest-min-version").TextContent, Is.EqualTo("1.0.0"));
        Assert.That(cut.Find("#client-update-manifest-brand").TextContent, Is.EqualTo("TestRealm"));
        Assert.That(cut.Find("#client-update-manifest-force").TextContent, Is.EqualTo("Yes"));
        Assert.That(requests.Select(r => r.Token), Has.All.EqualTo("cu-secret"));
        Assert.That(requests.Count(r => r.Method == HttpMethod.Get && r.Path == "/api/control/client-update"), Is.GreaterThanOrEqualTo(2));
    }

    /// <summary>Blocks non-Administrator users from viewing or calling Bridge client-update routes.</summary>
    [Test]
    public void NonAdministratorIsBlocked()
    {
        var calls = 0;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IControlBridgeClient>(
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));
        var auth = context.AddAuthorization();
        auth.SetAuthorized("operator");
        auth.SetRoles(AdminRoles.Operator);

        var cut = context.Render<ClientUpdatesTab>();
        Assert.That(cut.FindAll("#client-update-unauthorized"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#client-update-publish"), Is.Empty);
        Assert.That(calls, Is.EqualTo(0));
    }

    /// <summary>Shows a localized warning when the launcher Bridge is unreachable.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected localized warning substring.</param>
    [TestCase("en", "unreachable")]
    [TestCase("vi", "Không thể kết nối")]
    public void ShowsUnavailableBannerWhenBridgeIsOffline(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler((Func<HttpRequestMessage, HttpResponseMessage>)(_ => throw new HttpRequestException("offline"))));
        using var context = CreateContext(
            isHostComputer: false,
            new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));

        var cut = context.Render<ClientUpdatesTab>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#client-update-unavailable").TextContent, Does.Contain(expectedText)));
    }

    /// <summary>Rejects overly long or control-character metadata and avoids showing dual success+error banners when reload fails.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task EnforcesLengthLimitsAndAvoidsDualBannerOnRefreshFailureAsync()
    {
        var getCount = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/client-update" && req.Method == HttpMethod.Get)
            {
                getCount++;
                if (getCount == 1)
                {
                    return JsonResponse(HttpStatusCode.OK, new { filesDir = "save/client-update/files", stagedFileCount = 1, manifest = (object?)null });
                }

                throw new HttpRequestException("dropped");
            }

            if (req.RequestUri.AbsolutePath == "/api/control/client-update/publish" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new { ok = true, filesDir = "save/client-update/files", manifest = (object?)null });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));
        var cut = context.Render<ClientUpdatesTab>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#client-update-staged-count").TextContent, Is.EqualTo("1")));

        cut.Find("#client-update-version").Change(new string('9', 65));
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("64"));

        cut.Find("#client-update-version").Change("1.2.3");
        cut.Find("#client-update-min-version").Change(new string('8', 65));
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("Minimum version"));

        cut.Find("#client-update-min-version").Change("1.0\u00070");
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("control"));

        cut.Find("#client-update-min-version").Change("1.0.0");
        cut.Find("#client-update-brand").Change(new string('B', 81));
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("80"));

        cut.Find("#client-update-brand").Change("Brand\u0001Name");
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("Brand name"));

        cut.Find("#client-update-brand").Change("TestBrand");
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());
        Assert.That(cut.FindAll("#client-update-error"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#client-update-message"), Is.Empty);
        Assert.That(cut.Find("#client-update-error").TextContent, Does.Contain("Manifest published"));
    }

    /// <summary>Preserves the manifest-published context when post-publish reload returns a reachable non-OK response.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="reloadStatus">HTTP status returned on post-publish GET.</param>
    /// <param name="expectedPrefix">Expected localized published-context substring.</param>
    [TestCase("en", HttpStatusCode.InternalServerError, "Manifest published, but reloading status failed.")]
    [TestCase("vi", HttpStatusCode.Forbidden, "Đã phát hành manifest, nhưng không tải lại được trạng thái.")]
    public async Task PreservesPublishedContextWhenPostPublishReloadReturnsNonOkAsync(string culture, HttpStatusCode reloadStatus, string expectedPrefix)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var getCount = 0;
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/client-update" && req.Method == HttpMethod.Get)
            {
                getCount++;
                return getCount == 1
                    ? JsonResponse(HttpStatusCode.OK, new { filesDir = "save/client-update/files", stagedFileCount = 2, manifest = (object?)null })
                    : new HttpResponseMessage(reloadStatus);
            }

            if (req.RequestUri.AbsolutePath == "/api/control/client-update/publish" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new { ok = true, filesDir = "save/client-update/files", manifest = (object?)null });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));
        var cut = context.Render<ClientUpdatesTab>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#client-update-staged-count").TextContent, Is.EqualTo("2")));

        cut.Find("#client-update-version").Change("2.0.0");
        await cut.InvokeAsync(() => cut.Find("#client-update-publish").Click());

        var errorText = cut.Find("#client-update-error").TextContent;
        Assert.That(errorText, Does.Contain(expectedPrefix));
        Assert.That(errorText, Does.Not.Contain("HTTP 500").And.Not.Contain("HTTP 403"));
        Assert.That(cut.FindAll("#client-update-message"), Is.Empty);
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
        using var http = new HttpClient(new StubHandler(req => new HttpResponseMessage(status)));
        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));

        var cut = context.Render<ClientUpdatesTab>();
        await cut.InvokeAsync(() => cut.Find("#client-update-refresh").Click());

        var errorText = cut.Find("#client-update-error").TextContent;
        Assert.That(errorText, Does.Contain(expectedText));
        Assert.That(errorText, Does.Not.Contain("HTTP 401").And.Not.Contain("HTTP 403").And.Not.Contain("HTTP 500"));
    }

    /// <summary>Maps Bridge <c>messageKey</c> values to localized EN/VI text without mixing English error text into Vietnamese.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="messageKey">Bridge message key.</param>
    /// <param name="expectedText">Expected localized message.</param>
    [TestCase("en", "launcherDisabled", "Launcher control is disabled on this server.")]
    [TestCase("vi", "launcherDisabled", "Trình điều khiển khởi chạy đang bị tắt trên máy chủ này.")]
    [TestCase("en", "invalidRequest", "Invalid client update request.")]
    [TestCase("vi", "invalidRequest", "Yêu cầu cập nhật client không hợp lệ.")]
    [TestCase("en", "versionRequired", "Version is required.")]
    [TestCase("vi", "versionRequired", "Cần nhập phiên bản.")]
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
        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));

        var cut = context.Render<ClientUpdatesTab>();
        await cut.InvokeAsync(() => cut.Find("#client-update-refresh").Click());

        var errorText = cut.Find("#client-update-error").TextContent;
        Assert.That(errorText, Is.EqualTo(expectedText));
        Assert.That(errorText, Does.Not.Contain(rawEnglish));
    }

    /// <summary>Falls back to generic localized text when Bridge <c>messageKey</c> is unknown and no raw error is provided.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="expectedText">Expected fallback text.</param>
    [TestCase("en", "Could not reach the client update settings. Check that HNMO is running and try again.")]
    [TestCase("vi", "Không thể tải cài đặt cập nhật client. Hãy kiểm tra HNMO đang chạy và thử lại.")]
    public async Task UnknownMessageKeyFallsBackToLocalizedTextAsync(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var http = new HttpClient(new StubHandler(_ => JsonResponse(
            HttpStatusCode.BadRequest,
            new { messageKey = "unmappedFutureKey" })));
        using var context = CreateContext(isHostComputer: false, new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "cu-secret"));

        var cut = context.Render<ClientUpdatesTab>();
        await cut.InvokeAsync(() => cut.Find("#client-update-refresh").Click());

        Assert.That(cut.Find("#client-update-error").TextContent, Is.EqualTo(expectedText));
    }

    /// <summary>Creates an Administrator bUnit context for the client updates tab.</summary>
    /// <param name="isHostComputer">Whether the request comes from the host computer.</param>
    /// <param name="client">Bridge client, or <see langword="null"/> for none.</param>
    /// <returns>The bUnit context.</returns>
    internal static BunitContext CreateContext(bool isHostComputer, IControlBridgeClient? client)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var accessor = new Mock<IHttpContextAccessor>();
        var httpContext = new DefaultHttpContext();
        if (isHostComputer)
        {
            httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpContext.Request.Host = new HostString("localhost", 8095);
        }
        else
        {
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.10");
            httpContext.Request.Host = new HostString("admin.example.test");
        }

        accessor.Setup(a => a.HttpContext).Returns(httpContext);
        context.Services.AddSingleton(accessor.Object);

        if (client is not null)
        {
            context.Services.AddSingleton(client);
        }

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
