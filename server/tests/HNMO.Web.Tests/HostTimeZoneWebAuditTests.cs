// <copyright file="HostTimeZoneWebAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using IndexPage = HNMO.Web.AdminPanel.Pages.Index;

/// <summary>
/// Admin panel UI verification for <c>TZ-26</c> in the i178 host timezone audit.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostTimeZoneWebAuditTests
{
    private CultureInfo _oldCulture = null!;

    /// <summary>Pins UI culture to English before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the previous UI culture after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._oldCulture;
    }

    /// <summary>TZ-26a: Dashboard timezone dropdown labels the empty option accurately as Sydney default (never OS Local).</summary>
    [Test]
    public void Tz26DashboardDropdownLabelsEmptyAsSydneyDefault()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();

        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns(new List<IManageableServer>());
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Mock<IDataSource<GameConfiguration>>();
        gameConfig.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new GameConfiguration());
        var readModel = new Mock<IAdminReadModel>();

        context.Services.AddSingleton(servers.Object);
        context.Services.AddSingleton(new Mock<ILoginServer>().Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(gameConfig.Object);
        context.Services.AddSingleton(readModel.Object);
        context.Services.AddSingleton<ServerReadOperations>();

        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings());
        hostSettings.Setup(s => s.SettingsFilePath).Returns(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tz26-{Guid.NewGuid():N}.json"));
        hostSettings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "Default", "m", "license.hnmo", false));
        context.Services.AddSingleton(hostSettings.Object);
        var http = new Mock<System.Net.Http.IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new System.Net.Http.HttpClient());
        context.Services.AddSingleton(new HostOverviewService(hostSettings.Object, http.Object));
        context.AddAdministratorAuthorization();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.ComponentFactories.AddStub<HostOverviewPanel>();
        context.ComponentFactories.AddStub<SeasonChooser>();
        context.ComponentFactories.AddStub<OnlinePlayersChart>();
        context.ComponentFactories.AddStub<CastleSiegeCard>();
        context.ComponentFactories.AddStub<SystemInfoCard>();
        context.ComponentFactories.AddStub<ConfigurationUpdatesCard>();

        var cut = context.Render<IndexPage>();
        var select = cut.Find("#dashboard-timezone");
        var emptyOptionText = select.QuerySelector("option[value='']")?.TextContent ?? string.Empty;

        Assert.That(emptyOptionText, Does.Contain("Sydney default"));
        Assert.That(emptyOptionText, Does.Not.Contain("Computer default"));
    }

    /// <summary>TZ-26b: HostClock displays Ho Chi Minh (+7) when HostSettings.TimeZoneId is set to Asia/Ho_Chi_Minh.</summary>
    [Test]
    public void Tz26HostClockShowsConfiguredHoChiMinhOffset()
    {
        using var context = new BunitContext();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { TimeZoneId = "Asia/Ho_Chi_Minh" });
        context.Services.AddSingleton(hostSettings.Object);
        context.Renderer.SetRendererInfo(new RendererInfo("Server", true));

        var cut = context.Render<HostClock>();
        Assert.That(cut.Find("#host-clock .hn-host-clock__zone").TextContent, Is.EqualTo("UTC+7"));
        Assert.That(cut.Find("#host-clock").GetAttribute("title"), Does.Contain("Asia/Ho_Chi_Minh"));
    }

    /// <summary>Q5: Changing the Dashboard timezone shows an EN/VI notice that game servers must be restarted.</summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void DashboardTimeZoneChangeShowsRestartNoticeInEnAndVi(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();

        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns(new List<IManageableServer>());
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Mock<IDataSource<GameConfiguration>>();
        gameConfig.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new GameConfiguration());
        var readModel = new Mock<IAdminReadModel>();

        context.Services.AddSingleton(servers.Object);
        context.Services.AddSingleton(new Mock<ILoginServer>().Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(gameConfig.Object);
        context.Services.AddSingleton(readModel.Object);
        context.Services.AddSingleton<ServerReadOperations>();

        var saved = new HostSettings();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(() => saved);
        hostSettings.Setup(s => s.SettingsFilePath).Returns(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tzq5-{Guid.NewGuid():N}.json"));
        hostSettings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "Default", "m", "license.hnmo", false));
        hostSettings.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<System.Threading.CancellationToken>()))
            .Callback<HostSettings, string?, System.Threading.CancellationToken>((s, _, _) => saved = s)
            .Returns(System.Threading.Tasks.Task.CompletedTask);
        context.Services.AddSingleton(hostSettings.Object);

        var http = new Mock<System.Net.Http.IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new System.Net.Http.HttpClient());
        context.Services.AddSingleton(new HostOverviewService(hostSettings.Object, http.Object));
        context.AddAdministratorAuthorization();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.ComponentFactories.AddStub<HostOverviewPanel>();
        context.ComponentFactories.AddStub<SeasonChooser>();
        context.ComponentFactories.AddStub<OnlinePlayersChart>();
        context.ComponentFactories.AddStub<CastleSiegeCard>();
        context.ComponentFactories.AddStub<SystemInfoCard>();
        context.ComponentFactories.AddStub<ConfigurationUpdatesCard>();

        var cut = context.Render<IndexPage>();
        cut.Find("#dashboard-timezone").Change("Asia/Ho_Chi_Minh");

        Assert.That(saved.TimeZoneId, Is.EqualTo("Asia/Ho_Chi_Minh"));
        var notice = cut.Find("#dashboard-timezone-restart-notice").TextContent;
        if (culture == "vi")
        {
            Assert.That(notice, Does.Contain("khởi động lại"));
        }
        else
        {
            Assert.That(notice, Does.Contain("Restart"));
        }
    }
}
