// <copyright file="ServerControlSeasonSwitchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// UI tests verifying EN/VI Hub season-switch banners in <see cref="ServerControl"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerControlSeasonSwitchTests
{
    private CultureInfo _previousCulture = null!;
    private Func<string?>? _previousUrlHook;
    private Func<string?>? _previousTokenHook;

    /// <summary>Saves culture and launcher hooks before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousUrlHook = ServerControl.LauncherUrlForTests;
        this._previousTokenHook = ServerControl.HostTokenForTests;
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ServerControl.HostTokenForTests = () => "test-token";
    }

    /// <summary>Restores culture and launcher hooks after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        ServerControl.LauncherUrlForTests = this._previousUrlHook;
        ServerControl.HostTokenForTests = this._previousTokenHook;
    }

    /// <summary>Renders EN and VI banners for stopped, still-running turn-off, and emergency-stop states with no GitHub links.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="stillRunning">Whether the realm is currently running.</param>
    /// <param name="emergencyStop">Whether the switch is an emergency stop.</param>
    /// <param name="expectedBadge">Expected Hub-side notice badge text.</param>
    /// <param name="expectedFragment">Expected localized banner text fragment.</param>
    [TestCase("en", false, false, "HNMO Hub Notice", "Season 6.3 turned off by HNMO: Critical balance bug")]
    [TestCase("vi", false, false, "Thông báo từ Hub HNMO", "Season 6.3 đã bị HNMO tắt: Lỗi cân bằng nghiêm trọng")]
    [TestCase("en", true, false, "HNMO Hub Notice", "keeps running until the next stop/restart")]
    [TestCase("vi", true, false, "Thông báo từ Hub HNMO", "vẫn tiếp tục chạy cho đến lần dừng hoặc khởi động lại tiếp theo")]
    [TestCase("en", true, true, "HNMO Hub Notice", "emergency stop in progress")]
    [TestCase("vi", true, true, "Thông báo từ Hub HNMO", "đang dừng khẩn cấp")]
    public void HubSeasonSwitchBanner_RendersLocalizedVariantsAndDisablesStartAndRestart(
        string cultureName,
        bool stillRunning,
        bool emergencyStop,
        string expectedBadge,
        string expectedFragment)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var msgEn = "Season 6.3 turned off by HNMO: Critical balance bug" + (stillRunning
            ? (emergencyStop
                ? " — emergency stop in progress (saving players and stopping gracefully)."
                : " — keeps running until the next stop/restart.")
            : string.Empty);
        var msgVi = "Season 6.3 đã bị HNMO tắt: Lỗi cân bằng nghiêm trọng" + (stillRunning
            ? (emergencyStop
                ? " — đang dừng khẩn cấp (lưu người chơi và dừng an toàn)."
                : " — vẫn tiếp tục chạy cho đến lần dừng hoặc khởi động lại tiếp theo.")
            : string.Empty);

        var payload = JsonSerializer.Serialize(new
        {
            webGame = stillRunning,
            webGameReason = (string?)null,
            database = true,
            gameServer = stillRunning,
            gameServerDownReason = (string?)null,
            launcherEnabled = true,
            isLaunching = false,
            autoStartEnabled = false,
            serviceInstalled = false,
            backupTotalBytes = 0L,
            backups = Array.Empty<object>(),
            disk = new { totalDriveBytes = 107374182400L, freeDriveBytes = 10737418240L },
            ports = new { web = 8080, admin = 8095, connectServer = 44406, database = 55432 },
            hubLinked = true,
            maxConcurrentSeasons = 4,
            hubSeasonSwitchActive = true,
            seasonSwitches = new[]
            {
                new
                {
                    season = "s6",
                    seasonDisplayNameEn = "Season 6.3",
                    seasonDisplayNameVi = "Season 6.3",
                    mode = emergencyStop ? "emergency-stop" : "turn-off",
                    emergencyStop,
                    scope = "global",
                    reasonEn = "Critical balance bug",
                    reasonVi = "Lỗi cân bằng nghiêm trọng",
                    until = "2026-12-30T00:00:00+00:00",
                    updatedAt = "2026-12-21T05:00:00+00:00",
                    stillRunning,
                    messageEn = msgEn,
                    messageVi = msgVi,
                    source = "hub",
                },
            },
            realmStatuses = new[]
            {
                new
                {
                    season = "s6",
                    name = "Season 6.3",
                    enabled = true,
                    running = stillRunning,
                    webReady = stillRunning,
                    state = stillRunning ? "ready" : "stopped",
                    elapsedSeconds = (int?)null,
                    firstStartNote = false,
                    downReason = (string?)null,
                    webReason = (string?)null,
                    lastError = (string?)null,
                },
            },
        });

        using var client = new HttpClient(new StaticJsonHandler(payload));
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForElement("#server-control-hub-switch-s6");

        var banner = cut.Find("#server-control-hub-switch-s6");
        Assert.That(banner.GetAttribute("data-source"), Is.EqualTo("hub"));
        Assert.That(banner.TextContent, Does.Contain(expectedBadge));
        Assert.That(banner.TextContent, Does.Contain(expectedFragment));
        var forbiddenDomain = "github" + ".com";
        Assert.That(banner.TextContent, Does.Not.Contain(forbiddenDomain));
        Assert.That(cut.Markup, Does.Not.Contain(forbiddenDomain));

        var startBtn = cut.Find("#realm-start-s6");
        var restartBtn = cut.Find("#realm-restart-s6");
        Assert.That(startBtn.HasAttribute("disabled"), Is.True);
        Assert.That(restartBtn.HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#realm-hub-switch-s6").TextContent, Is.Not.Empty);
        Assert.That(cut.Find("#services-start-all").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#services-restart-all").HasAttribute("disabled"), Is.True);
    }

    /// <summary>Disables Arena Start/Restart and global Start/Restart-all when all other enabled realms are switched off by Hub.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedArenaBadge">Expected dependency badge text.</param>
    [TestCase("en", "Blocked by HNMO dependency")]
    [TestCase("vi", "Bị chặn do phụ thuộc HNMO")]
    public void HubSeasonSwitch_ArenaDependencyDisablesArenaAndServicesRestartAll(string cultureName, string expectedArenaBadge)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var payload = JsonSerializer.Serialize(new
        {
            webGame = true,
            webGameReason = (string?)null,
            database = true,
            gameServer = true,
            gameServerDownReason = (string?)null,
            launcherEnabled = true,
            isLaunching = false,
            autoStartEnabled = false,
            serviceInstalled = false,
            backupTotalBytes = 0L,
            backups = Array.Empty<object>(),
            disk = new { totalDriveBytes = 107374182400L, freeDriveBytes = 10737418240L },
            ports = new { web = 8080, admin = 8095, connectServer = 44406, database = 55432 },
            hubLinked = true,
            maxConcurrentSeasons = 4,
            hubSeasonSwitchActive = true,
            seasonSwitches = new[]
            {
                new
                {
                    season = "classic",
                    seasonDisplayNameEn = "Classic 0.97d",
                    seasonDisplayNameVi = "Cổ điển 0.97d",
                    mode = "turn-off",
                    emergencyStop = false,
                    scope = "global",
                    reasonEn = "Hold Classic",
                    reasonVi = "Tạm giữ Classic",
                    until = (string?)null,
                    updatedAt = "2026-12-21T05:00:00.000Z",
                    stillRunning = true,
                    messageEn = "Classic 0.97d turned off by HNMO: Hold Classic — keeps running until the next stop/restart.",
                    messageVi = "Cổ điển 0.97d đã bị HNMO tắt: Tạm giữ Classic — vẫn tiếp tục chạy cho đến lần dừng hoặc khởi động lại tiếp theo.",
                    source = "hub",
                },
            },
            realmStatuses = new[]
            {
                new
                {
                    season = "classic",
                    name = "Classic 0.97d",
                    enabled = true,
                    running = true,
                    webReady = true,
                    state = "ready",
                    elapsedSeconds = (int?)null,
                    firstStartNote = false,
                    downReason = (string?)null,
                    webReason = (string?)null,
                    lastError = (string?)null,
                },
                new
                {
                    season = "arena",
                    name = "Arena",
                    enabled = true,
                    running = false,
                    webReady = false,
                    state = "stopped",
                    elapsedSeconds = (int?)null,
                    firstStartNote = false,
                    downReason = (string?)null,
                    webReason = (string?)null,
                    lastError = (string?)null,
                },
            },
        });

        using var client = new HttpClient(new StaticJsonHandler(payload));
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForElement("#realm-hub-switch-arena");

        Assert.That(cut.Find("#realm-hub-switch-arena").TextContent, Does.Contain(expectedArenaBadge));
        Assert.That(cut.Find("#realm-start-arena").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#realm-restart-arena").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#services-start-all").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#services-restart-all").HasAttribute("disabled"), Is.True);
    }

    private sealed class StaticJsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
