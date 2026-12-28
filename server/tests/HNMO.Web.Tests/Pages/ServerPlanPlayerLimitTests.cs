// <copyright file="ServerPlanPlayerLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>
/// Regression tests for i531: dashboard summary, Server Plan page, and alerts reflect
/// offline (3), linked (10), paid (as bought), single-host override first, and live link updates without restart.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerPlanPlayerLimitTests
{
    private string? _oldHub;
    private string? _oldState;
    private string _oldMachineId = string.Empty;
    private DirectoryInfo _dir = null!;
    private CultureInfo _oldCulture = null!;

    /// <summary>Isolates Hub state and culture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldState = DeveloperHub.StateFile;
        this._oldMachineId = DeveloperHub.MachineId;
        this._oldCulture = CultureInfo.CurrentUICulture;
        this._dir = Directory.CreateTempSubdirectory();
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.MachineId = "mach-server-plan-limits";
        DeveloperHub.ResetMemoryState();
        HostFeatureSource.Use(null);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores static state.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.MachineId = this._oldMachineId;
        DeveloperHub.ResetMemoryState();
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>Dashboard summary, plan page line, and alerts show 3 offline, 10 linked, and single-host switch first.</summary>
    [Test]
    public void DashboardPlanPageAndAlertsFollowActiveLimit()
    {
        var offline = new HostFeatureRules(isLinked: false, noticeEndsUtc: null, DateTimeOffset.UtcNow);
        var linked = new HostFeatureRules(isLinked: true, noticeEndsUtc: null, DateTimeOffset.UtcNow);
        var singleHost = new HostFeatureRules(
            isLinked: false,
            noticeEndsUtc: null,
            DateTimeOffset.UtcNow,
            kindSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 8, BotLimit: null),
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 5, BotLimit: null));

        HostFeatureSource.Use(_ => offline);
        var offlineProblem = ServerPlanText.Problem(new LicenseStatusInfo(10, "expired", "m", "license.hnmo", true));
        var offlineHeartbeat = ServerPlanText.HeartbeatAlert(new DeveloperHubState { HeartbeatStatus = "withdrawn-extras" });

        Assert.Multiple(() =>
        {
            Assert.That(ServerPlanText.CommunityOverviewSummary(offline, vi: false), Does.Contain("up to 3 players at once"));
            Assert.That(ServerPlanText.CommunityPlayerLimitLine(offline, vi: false), Does.Contain("Up to 3 players at once"));
            Assert.That(offlineProblem.En, Does.Contain("up to 3 players at once"));
            Assert.That(offlineHeartbeat?.En, Does.Contain("3-player limit"));
            Assert.That(offlineHeartbeat?.Vi, Does.Contain("3 người chơi"));

            Assert.That(ServerPlanText.CommunityOverviewSummary(linked, vi: false), Does.Contain("up to 10 players at once"));
            Assert.That(ServerPlanText.CommunityPlayerLimitLine(linked, vi: false), Does.Contain("Up to 10 players at once"));

            Assert.That(ServerPlanText.CommunityOverviewSummary(singleHost, vi: false), Does.Contain("up to 5 players at once"));
            Assert.That(ServerPlanText.CommunityPlayerLimitLine(singleHost, vi: false), Does.Contain("Up to 5 players at once"));
        });
    }

    /// <summary>Paid plan shows bought player count on the Server Plan page.</summary>
    [Test]
    public void PaidPlanShowsBoughtPlayerCount()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(50, "Licensed to Test: up to 50 players at once.", "m", "license.hnmo", true, true, "Test"));
        ctx.Services.AddSingleton(settings.Object);

        var page = ctx.Render<Licence>();
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain("Up to 50 players at once"));
    }

    /// <summary>Server Plan page updates from 3 to 10 without a restart when Google is linked.</summary>
    [Test]
    public void PlanPageUpdatesFromThreeToTenWhenLinkedWithoutRestart()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var isLinked = false;
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked, noticeEndsUtc: null, DateTimeOffset.UtcNow));

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "No license: up to 10 players at once.", "m", "license.hnmo", false));
        ctx.Services.AddSingleton(settings.Object);

        var page = ctx.Render<Licence>();
        Assert.That(page.Find("#server-plan-players").TextContent, Does.Contain("Up to 3 players at once"));

        isLinked = true;
        HostFeatureSource.Invalidate();

        page.WaitForAssertion(() =>
            Assert.That(page.Find("#server-plan-players").TextContent, Does.Contain("Up to 10 players at once")));
    }
}
