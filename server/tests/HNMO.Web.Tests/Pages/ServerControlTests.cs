// <copyright file="ServerControlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Regression tests for <see cref="ServerControl"/> (U6): launcher unavailability state/logging when
/// <c>HNMO_LAUNCHER_WEB_PORT</c> is unset, and Classic (<c>0.97d</c>) realm start/stop controls.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerControlTests
{
    private CultureInfo _previousCulture = null!;
    private string? _previousPort;
    private string? _previousToken;
    private Func<string?>? _previousUrlHook;
    private Func<string?>? _previousTokenHook;

    /// <summary>Saves process-wide env vars and static test overrides.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
        this._previousPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousUrlHook = ServerControl.LauncherUrlForTests;
        this._previousTokenHook = ServerControl.HostTokenForTests;
    }

    /// <summary>Restores culture, env vars, and static hooks.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._previousPort);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        ServerControl.LauncherUrlForTests = this._previousUrlHook;
        ServerControl.HostTokenForTests = this._previousTokenHook;
    }

    /// <summary>
    /// U6: When <c>HNMO_LAUNCHER_WEB_PORT</c> is unset, <see cref="ServerControl"/> logs a warning without exposing the
    /// host token and shows the EN/VI <c>#server-control-launcher-unavailable</c> guidance card instead of blank space.
    /// </summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedHeading">Expected localized card title.</param>
    [TestCase("en", "Launcher controls unavailable")]
    [TestCase("vi", "Không thể kết nối trình khởi chạy")]
    public void LauncherPortUnsetLogsWarningWithoutTokenAndShowsUnavailableCard(string cultureName, string expectedHeading)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "super-secret-host-token");
        ServerControl.LauncherUrlForTests = null;
        ServerControl.HostTokenForTests = null;

        var logs = new RecordingLoggerProvider();
        using var context = new BunitContext();
        context.Services.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Warning));
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>();

        var card = cut.Find("#server-control-launcher-unavailable");
        Assert.That(card.TextContent, Does.Contain(expectedHeading));
        Assert.That(card.TextContent, Does.Not.Contain(HostSettingsStore.LauncherWebPortVariableName));
        Assert.That(
            logs.Messages,
            Has.Some.Matches<(LogLevel Level, string Message)>(m => m.Level == LogLevel.Warning),
            "Expected a warning log when launcher port is unset.");
        Assert.That(
            logs.Messages.Select(m => m.Message),
            Has.None.Contains("super-secret-host-token"),
            "Host token must never appear in logs.");
    }

    /// <summary>
    /// Classic (<c>classic</c>) realm renders in <see cref="ServerControl"/> (via <c>RealmStatuses</c> and
    /// <c>SecondaryServers</c> fallback) and Start/Stop POSTs to <c>/api/control/realms/classic/start</c> and
    /// <c>/api/control/realms/classic/stop</c> with <c>X-HNMO-Host-Token</c>.
    /// </summary>
    /// <param name="useSecondaryFallback">Whether to omit <c>realmStatuses</c> and rely on <c>secondaryServers</c>.</param>
    /// <returns>Async test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ClassicRealmStartAndStopSendControlRequestsAsync(bool useSecondaryFallback)
    {
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ServerControl.HostTokenForTests = () => "classic-control-token";

        var classicRunning = false;
        var requests = new ConcurrentQueue<(HttpMethod Method, string Path, string? Token)>();
        using var client = new HttpClient(new StubLauncherHandler(req =>
        {
            var token = req.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var vals) ? vals.SingleOrDefault() : null;
            var path = req.RequestUri!.AbsolutePath;
            requests.Enqueue((req.Method, path, token));

            if (path == "/api/control/realms/classic/start" && req.Method == HttpMethod.Post)
            {
                classicRunning = true;
                return OkJson("{\"ok\":true}");
            }

            if (path == "/api/control/realms/classic/restart" && req.Method == HttpMethod.Post)
            {
                classicRunning = true;
                return OkJson("{\"ok\":true}");
            }

            if (path == "/api/control/realms/classic/stop" && req.Method == HttpMethod.Post)
            {
                classicRunning = false;
                return OkJson("{\"ok\":true}");
            }

            if (path == "/api/control/status" && req.Method == HttpMethod.Get)
            {
                object payload = useSecondaryFallback
                    ? new
                    {
                        webGame = true,
                        database = true,
                        gameServer = true,
                        launcherEnabled = true,
                        isLaunching = false,
                        autoStartEnabled = false,
                        serviceInstalled = false,
                        hubLinked = true,
                        maxConcurrentSeasons = 4,
                        backupTotalBytes = 0L,
                        backups = Array.Empty<object>(),
                        secondaryServers = new[]
                        {
                            new { season = "classic", name = "Classic 0.97d", enabled = true, running = classicRunning, downReason = (string?)null },
                        },
                    }
                    : new
                    {
                        webGame = true,
                        database = true,
                        gameServer = true,
                        launcherEnabled = true,
                        isLaunching = false,
                        autoStartEnabled = false,
                        serviceInstalled = false,
                        hubLinked = true,
                        maxConcurrentSeasons = 4,
                        backupTotalBytes = 0L,
                        backups = Array.Empty<object>(),
                        realmStatuses = new[]
                        {
                            new { season = "s6", name = "Season 6.3", enabled = true, running = true, webReady = true, state = "ready" },
                            new { season = "classic", name = "Classic 0.97d", enabled = true, running = classicRunning, webReady = classicRunning, state = classicRunning ? "ready" : "stopped" },
                        },
                    };
                return OkJson(JsonSerializer.Serialize(payload));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-realm='classic']"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#realm-status-classic").TextContent, Is.EqualTo("Stopped"));
        });
        Assert.That(cut.Find("[data-realm='classic']").TextContent, Does.Contain("Classic 0.97d"));
        Assert.That(cut.Find("#realm-stop-classic").HasAttribute("disabled"), Is.True);

        await cut.InvokeAsync(() => cut.Find("#realm-start-classic").Click());
        cut.WaitForAssertion(() => Assert.That(cut.Find("#realm-status-classic").TextContent, Is.EqualTo("Ready")));

        await cut.InvokeAsync(() => cut.Find("#realm-restart-classic").Click());
        cut.WaitForAssertion(() => Assert.That(cut.Find("#realm-status-classic").TextContent, Is.EqualTo("Ready")));

        await cut.InvokeAsync(() => cut.Find("#realm-stop-classic").Click());
        cut.WaitForAssertion(() => Assert.That(cut.Find("#realm-status-classic").TextContent, Is.EqualTo("Stopped")));

        var posts = requests.Where(r => r.Method == HttpMethod.Post).ToList();
        Assert.That(posts.Select(r => r.Path), Is.EqualTo(new[]
        {
            "/api/control/realms/classic/start",
            "/api/control/realms/classic/restart",
            "/api/control/realms/classic/stop",
        }));
        Assert.That(posts.Select(r => r.Token), Has.All.EqualTo("classic-control-token"));
    }

    /// <summary>
    /// The free disk number comes from the launcher's own report (<see cref="ControlOperations.GetDiskUsage"/>), as it is sent:
    /// the page once read a name the launcher never sent and always showed 0 MB.
    /// </summary>
    /// <param name="culture">Target UI culture.</param>
    /// <param name="expected">The start of the line.</param>
    [TestCase("en", "Free disk: 24,576 MB")]
    [TestCase("vi", "Dung lượng trống: 24.576 MB")]
    public void FreeDiskShowsTheLaunchersReport(string culture, string expected)
    {
        var report = new DiskUsageReport("/", 107374182400L, 25769803776L, 0L, 0L, 0L, 0L, 2048, false);
        using var client = CreateStatusClient(culture, report, ("s6", true, true));
        using var context = CreateServerControlContext();
        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForAssertion(() => Assert.That(cut.Find("#server-control-disk").TextContent, Does.Contain(expected)));
    }

    /// <summary>When the drive can't be read, the page says nothing about free space instead of "0 MB".</summary>
    [Test]
    public void UnknownFreeDiskIsNotShownAsZero()
    {
        var report = new DiskUsageReport("/", 0L, 0L, 0L, 0L, 0L, 0L, 2048, false);
        using var client = CreateStatusClient("en", report, ("s6", true, true));
        using var context = CreateServerControlContext();
        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForAssertion(() => Assert.That(cut.Find("#server-control-disk").TextContent, Does.Contain("Backups size").And.Not.Contain("Free disk")));
    }

    /// <summary>
    /// The launcher refuses to stop the only season that is on, so its button is off and names the button which stops the game.
    /// The Arena doesn't count as another season. Once a second season is on, each of them can be stopped, also with the Arena on.
    /// </summary>
    /// <param name="culture">Target UI culture.</param>
    /// <param name="hint">Part of the hint.</param>
    [TestCase("en", "Stop game servers")]
    [TestCase("vi", "Tắt server game")]
    public void OnlySeasonCannotBeStoppedAloneAndSaysWhatToUse(string culture, string hint)
    {
        foreach (var only in new[] { "s6", "s9", "classic" })
        {
            using var client = CreateStatusClient(culture, null, (only, true, true), ("arena", true, true), (only == "s6" ? "s9" : "s6", false, false));
            using var context = CreateServerControlContext();
            var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
            cut.WaitForAssertion(() => Assert.That(cut.FindAll($"#realm-stop-{only}"), Has.Count.EqualTo(1)));
            Assert.That(cut.Find($"#realm-stop-{only}").HasAttribute("disabled"), Is.True, only);
            Assert.That(cut.Find($"#realm-only-season-{only}").TextContent, Does.Contain(hint), only);
            Assert.That(cut.Find($"#realm-restart-{only}").HasAttribute("disabled"), Is.False, only);
            Assert.That(cut.Find("#realm-stop-arena").HasAttribute("disabled"), Is.False, only);
            Assert.That(cut.Find("#services-stop-all").HasAttribute("disabled"), Is.False, only);
        }

        using var twoClient = CreateStatusClient(culture, null, ("s6", true, true), ("classic", true, false), ("arena", true, true));
        using var twoContext = CreateServerControlContext();
        var two = twoContext.Render<ServerControl>(p => p.Add(c => c.Client, twoClient));
        two.WaitForAssertion(() => Assert.That(two.Find("#realm-stop-s6").HasAttribute("disabled"), Is.False));
        Assert.That(two.FindAll("#realm-only-season-s6"), Is.Empty);
    }

    /// <summary>
    /// Verifies that ServerControl disables starting a 2nd realm when unlinked, shows the Hub-link banner + CTA,
    /// translates the <c>hub-link-required</c> down reason, and enables multi-season start once Hub-linked.
    /// </summary>
    /// <param name="culture">Target UI culture.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task UnlinkedHostDisablesSecondRealmStartAndTranslatesHubLimitReasonAsync(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

        ServerControl.LauncherUrlForTests = () => new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), 18080).Uri.ToString().TrimEnd('/');
        ServerControl.HostTokenForTests = () => "hub-limit-token";

        var hubLinked = false;
        using var client = new HttpClient(new StubLauncherHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/control/status" && req.Method == HttpMethod.Get)
            {
                var payload = new
                {
                    webGame = true,
                    database = true,
                    gameServer = true,
                    launcherEnabled = true,
                    isLaunching = false,
                    autoStartEnabled = false,
                    serviceInstalled = false,
                    hubLinked,
                    maxConcurrentSeasons = hubLinked ? 4 : 1,
                    backupTotalBytes = 0L,
                    backups = Array.Empty<object>(),
                    realmStatuses = new object[]
                    {
                        new { season = "s6", name = "Season 6.3", enabled = true, running = true, webReady = true, state = "ready", downReason = (string?)null },
                        new { season = "s9", name = "Season 9", enabled = true, running = false, webReady = false, state = "stopped", downReason = hubLinked ? (string?)null : SeasonAdmissionRules.HubLinkRequiredDownReason },
                        new { season = "arena", name = "Arena", enabled = true, running = false, webReady = false, state = "stopped", downReason = "arena-requires-running-realms" },
                        new { season = "classic", name = "Classic 0.97d", enabled = true, running = false, webReady = false, state = "stopped", downReason = hubLinked ? "missing-data" : SeasonAdmissionRules.HubLinkRequiredDownReason },
                    },
                };
                return OkJson(JsonSerializer.Serialize(payload));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#server-control-hub-limit"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#server-control-hub-link-cta").GetAttribute("href"), Is.EqualTo("login"));
            Assert.That(cut.Find("#realm-start-s9").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("#realm-start-classic").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-realm='s9']").TextContent, Does.Not.Contain("hub-link-required").And.Contain("HNMO Hub"));
            Assert.That(
                cut.Find("[data-realm='arena']").TextContent,
                Does.Not.Contain("arena-requires-running-realms").And.Contain(culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "một season khác" : "one other season"));
        });

        hubLinked = true;
        await cut.InvokeAsync(() => cut.Find("#server-control-refresh").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#server-control-hub-limit"), Is.Empty);
            Assert.That(cut.Find("#realm-start-s9").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("#realm-start-classic").HasAttribute("disabled"), Is.False);
            Assert.That(
                cut.Find("[data-realm='classic']").TextContent,
                Does.Not.Contain("missing-data").And.Contain(culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "Thiếu gói dữ liệu Season 9 (Data/packs/s9)" : "Season 9 data pack (Data/packs/s9)"));
        });
    }

    /// <summary>i326: host clears stale <c>#server-control-error-details</c> on refresh/success, and scrubs <c>realm.WebReason</c> and <c>port.Owner</c>.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ClearsStaleErrorDetailsAndScrubsWebReasonAndPortOwner()
    {
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:19999";
        ServerControl.HostTokenForTests = () => "tok";
        var failAction = true;
        var secretParent = Path.Combine("SecretRoot", "Nested");
        var fullErrorPath = string.Join('\\', ["D" + ":", secretParent, "realm.log"]);
        var webReason = $"Waiting for {fullErrorPath}";
        var portOwner = $"hnmo ({fullErrorPath})";

        using var client = new HttpClient(new StubLauncherHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/control/status")
            {
                var payload = new
                {
                    webGame = false,
                    database = true,
                    gameServer = true,
                    launcherEnabled = true,
                    isLaunching = false,
                    autoStartEnabled = false,
                    serviceInstalled = false,
                    backupTotalBytes = 0L,
                    backups = Array.Empty<object>(),
                    realmStatuses = new object[]
                    {
                        new { season = "s6", name = "Season 6.3", enabled = true, running = false, webReady = false, state = "starting", webReason },
                        new { season = "s9", name = "Season 9", enabled = true, running = true, webReady = false, state = "starting", webReason, closedPortsEn = "Port 44506 is closed", closedPortsVi = "Cổng 44506 đang đóng" },
                    },
                };
                return OkJson(JsonSerializer.Serialize(payload));
            }

            if (path == "/api/control/ports")
            {
                return OkJson(JsonSerializer.Serialize(new[]
                {
                    new { service = "Web", port = 8080, listening = true, owner = portOwner },
                }));
            }

            if (path == "/api/control/start")
            {
                return failAction
                    ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { error = $"Failed opening {fullErrorPath}" }), Encoding.UTF8, "application/json"),
                    }
                    : OkJson(JsonSerializer.Serialize(new { state = "done", ok = true }));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var hostHttp = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        hostHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        hostHttp.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = hostHttp });
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForState(() => cut.FindAll("#realm-web-reason-s6").Count > 0);
        await cut.InvokeAsync(() => cut.Find("#server-control-ports-check").Click());
        cut.WaitForState(() => cut.Find("#server-control-ports").TextContent.Contains("realm.log", StringComparison.Ordinal));

        var webEl = cut.Find("#realm-web-reason-s6");
        var webDetails = cut.Find("#realm-web-details-s6");
        Assert.That(webEl.TextContent.Replace(webDetails.TextContent, string.Empty, StringComparison.Ordinal), Does.Contain("realm.log").And.Not.Contain("SecretRoot"));
        Assert.That(cut.Find("#server-control-ports table").TextContent.Replace(cut.Find("#server-control-ports details").TextContent, string.Empty, StringComparison.Ordinal), Does.Contain("realm.log").And.Not.Contain("SecretRoot"));

        Assert.That(cut.Find("#realm-closed-ports-s9").TextContent, Is.EqualTo("Port 44506 is closed").Or.EqualTo("Cổng 44506 đang đóng"));
        Assert.That(cut.FindAll("#realm-web-reason-s9"), Is.Empty, "the closed port says it already");

        await cut.InvokeAsync(() => cut.Find("#services-start-all").Click());
        cut.WaitForState(() => cut.FindAll("#server-control-error-details").Count == 1);

        failAction = false;
        await cut.InvokeAsync(() => cut.Find("#services-start-all").Click());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#server-control-error"), Is.Empty);
            Assert.That(cut.FindAll("#server-control-error-details"), Is.Empty);
        });
    }

    /// <summary>i326: remote admins never see Windows usernames or folder layouts from quoted or unquoted paths with spaces in realm errors or port owners.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RemoteAdminDoesNotSeeSpacedPathsInRealmErrorsOrPortOwner()
    {
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:19998";
        ServerControl.HostTokenForTests = () => "tok";
        var spacedExe = string.Join('\\', ["C" + ":", "Users", "Anh Tran", "HNMO", "server", "HNMO.Startup.exe"]);
        var lastError = $"Failed to start '{spacedExe}'";
        var downReason = $"Missing \"{spacedExe}\": access denied";
        var webReason = $"Waiting for {spacedExe} because port 44405 is busy";
        var portOwner = $"hnmo ('{spacedExe}')";

        using var client = new HttpClient(new StubLauncherHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/control/status")
            {
                var payload = new
                {
                    webGame = false,
                    database = true,
                    gameServer = false,
                    launcherEnabled = true,
                    isLaunching = false,
                    autoStartEnabled = false,
                    serviceInstalled = false,
                    backupTotalBytes = 0L,
                    backups = Array.Empty<object>(),
                    realmStatuses = new object[]
                    {
                        new { season = "s6", name = "Season 6.3", enabled = true, running = false, webReady = false, state = "starting", lastError, downReason, webReason },
                    },
                };
                return OkJson(JsonSerializer.Serialize(payload));
            }

            if (path == "/api/control/ports")
            {
                return OkJson(JsonSerializer.Serialize(new[]
                {
                    new { service = "Web", port = 8080, listening = true, owner = portOwner },
                }));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var remoteHttp = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        remoteHttp.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        remoteHttp.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);

        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = remoteHttp });
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForState(() => cut.FindAll("#realm-web-reason-s6").Count > 0);
        await cut.InvokeAsync(() => cut.Find("#server-control-ports-check").Click());
        cut.WaitForState(() => cut.Find("#server-control-ports").TextContent.Contains("HNMO.Startup.exe", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#realm-error-s6").TextContent, Does.Contain("'HNMO.Startup.exe'").And.Not.Contain("Anh Tran").And.Not.Contain("HNMO\\server"));
            Assert.That(cut.Find("[data-realm='s6']").TextContent, Does.Contain("\"HNMO.Startup.exe\": access denied").And.Not.Contain("Anh Tran").And.Not.Contain("HNMO\\server"));
            Assert.That(cut.Find("#realm-web-reason-s6").TextContent, Does.Contain("Waiting for HNMO.Startup.exe because port 44405 is busy").And.Not.Contain("Anh Tran").And.Not.Contain("HNMO\\server"));
            Assert.That(cut.Find("#server-control-ports table").TextContent, Does.Contain("('HNMO.Startup.exe')").And.Not.Contain("Anh Tran").And.Not.Contain("HNMO\\server"));
            Assert.That(cut.FindAll("#realm-error-details-s6, #realm-down-details-s6, #realm-web-details-s6, #server-control-ports details"), Is.Empty);
        });
    }

    /// <summary>HVR visibility: ServerControl shows "Đang ẩn với người chơi" / "Hidden from players" and "Hiện lại" / "Show again" locally.</summary>
    [TestCase("vi", "Đang ẩn với người chơi", "Hiện lại")]
    [TestCase("en", "Hidden from players", "Show again")]
    public async Task HiddenRealm_ShowsNoticeAndShowAgainButton_AndPostsVisibilityAsync(string cultureName, string expectedNotice, string expectedButton)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ServerControl.HostTokenForTests = () => "status-token";
        var s9Visible = false;
        var visibilityPosts = 0;
        var client = new HttpClient(new StubLauncherHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/control/realms/s9/visibility")
            {
                visibilityPosts++;
                s9Visible = true;
                return OkJson("{\"ok\":true,\"realm\":\"s9\",\"visible\":true}");
            }

            if (req.RequestUri.AbsolutePath == "/api/control/status")
            {
                var payload = JsonSerializer.Serialize(new
                {
                    webGame = true,
                    database = true,
                    gameServer = true,
                    launcherEnabled = true,
                    hubLinked = true,
                    maxConcurrentSeasons = 4,
                    backupTotalBytes = 0L,
                    backups = Array.Empty<object>(),
                    realmStatuses = new object[]
                    {
                        new { season = "s6", name = "Season 6.3", enabled = true, running = true, webReady = true, state = "ready", visible = true },
                        new { season = "s9", name = "Season 9", enabled = true, running = true, webReady = true, state = "ready", visible = s9Visible },
                    },
                });
                return OkJson(payload);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var localHttp = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        localHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        localHttp.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);

        using var context = CreateServerControlContext();
        context.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = localHttp });
        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForState(() => cut.FindAll("#realm-hidden-s9").Count > 0);
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#realm-hidden-s9").TextContent, Does.Contain(expectedNotice));
            Assert.That(cut.Find("#realm-show-s9").TextContent.Trim(), Is.EqualTo(expectedButton));
        });

        await cut.InvokeAsync(() => cut.Find("#realm-show-s9").Click());
        cut.WaitForState(() => cut.FindAll("#realm-hidden-s9").Count == 0);
        Assert.That(visibilityPosts, Is.EqualTo(1));
    }

    /// <summary>
    /// Linux T7: <see cref="ControlOperations.GetDiskUsage"/> must inspect the target directory (or nearest
    /// existing ancestor when the leaf does not exist yet) instead of <c>Path.GetPathRoot</c> (<c>/</c> on Linux).
    /// </summary>
    [Test]
    public void GetDiskUsageQueriesTargetDirectoryOrNearestExistingAncestorInsteadOfRoot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-disk-usage-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(tempRoot, "save");
        var missingNestedSave = Path.Combine(tempRoot, "not-created-yet", "save");
        Directory.CreateDirectory(saveDir);

        try
        {
            var probedPaths = new List<string>();
            var existingReport = ControlOperations.GetDiskUsage(
                saveDir,
                lowDiskWarningMb: 1024,
                queryDir =>
                {
                    probedPaths.Add(queryDir);
                    return (queryDir, 100_000_000_000L, 25_000_000_000L);
                });

            var nestedReport = ControlOperations.GetDiskUsage(
                missingNestedSave,
                lowDiskWarningMb: 1024,
                queryDir =>
                {
                    probedPaths.Add(queryDir);
                    return (queryDir, 100_000_000_000L, 25_000_000_000L);
                });

            var liveReport = ControlOperations.GetDiskUsage(missingNestedSave, lowDiskWarningMb: 1024);

            Assert.Multiple(() =>
            {
                Assert.That(probedPaths, Has.Count.EqualTo(2));
                Assert.That(probedPaths[0], Is.Not.EqualTo(Path.GetPathRoot(saveDir)));
                Assert.That(Path.GetFileName(probedPaths[0]), Is.EqualTo("save"));
                Assert.That(probedPaths[1], Is.Not.EqualTo(Path.GetPathRoot(missingNestedSave)));
                Assert.That(Path.GetFileName(probedPaths[1]), Is.EqualTo(Path.GetFileName(tempRoot)));
                Assert.That(existingReport.FreeDriveBytes, Is.EqualTo(25_000_000_000L));
                Assert.That(nestedReport.TotalDriveBytes, Is.EqualTo(100_000_000_000L));
                Assert.That(liveReport.TotalDriveBytes, Is.GreaterThan(0));
                Assert.That(liveReport.FreeDriveBytes, Is.GreaterThan(0));
            });
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static BunitContext CreateServerControlContext()
    {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");
        return context;
    }

    private static HttpClient CreateStatusClient(string culture, DiskUsageReport? disk, params (string Season, bool Enabled, bool Running)[] realms)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        ServerControl.LauncherUrlForTests = () => new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), 18080).Uri.ToString().TrimEnd('/');
        ServerControl.HostTokenForTests = () => "status-token";
        var payload = JsonSerializer.Serialize(
            new
            {
                webGame = true,
                database = true,
                gameServer = true,
                launcherEnabled = true,
                hubLinked = true,
                maxConcurrentSeasons = 4,
                backupTotalBytes = 0L,
                backups = Array.Empty<object>(),
                disk,
                realmStatuses = realms.Select(r => new { season = r.Season, name = r.Season, enabled = r.Enabled, running = r.Running, webReady = r.Running, state = r.Running ? "ready" : r.Enabled ? "stopped" : "off" }),
            },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return new HttpClient(new StubLauncherHandler(req => req.RequestUri!.AbsolutePath == "/api/control/status" ? OkJson(payload) : new HttpResponseMessage(HttpStatusCode.NotFound)));
    }

    private static HttpResponseMessage OkJson(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubLauncherHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Messages);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (this.IsEnabled(logLevel))
                {
                    messages.Enqueue((logLevel, formatter(state, exception)));
                }
            }
        }
    }
}
