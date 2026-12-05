// <copyright file="HostHomePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The host section of the Dashboard (the former Host page, merged into the Dashboard in i045): its blocks, the addresses, the newest version asked once an hour, and the
/// rules about what it never shows.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostHomePageTests
{
    private string? _oldHub;
    private CultureInfo _oldCulture = null!;
    private DirectoryInfo _dir = null!;
    private BunitContext _context = null!;
    private HostSettings _host = null!;
    private LicenseStatusInfo _licence = null!;
    private Func<HttpRequestMessage, HttpResponseMessage> _answer = null!;
    private int _calls;

    /// <summary>A save folder of its own and the page's services.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._dir = Directory.CreateTempSubdirectory();
        this._host = new HostSettings { PublicAddress = "play.example.com", WebPort = 18080, AdminPort = 18095, DatabasePort = 1, ConnectServerPort = 1 };
        this._licence = new LicenseStatusInfo(10, "No license", "m", "license.hnmo", false);
        this._calls = 0;
        this._answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(() => this._host);
        settings.Setup(s => s.SettingsFilePath).Returns(Path.Combine(this._dir.FullName, "hnmo-settings.json"));
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(() => this._licence);
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns(new List<IManageableServer>());
        var http = new Mock<IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new Fake(this)));

        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            var website = setup.CreateNew<PlugInConfiguration>();
            website.TypeId = typeof(WebsitePlugIn).GUID;
            website.IsActive = true;
            website.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { AdminPath = "admin-secret0123456789" });
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddLogging();
        this._context.Services.AddSingleton(settings.Object);
        this._context.Services.AddSingleton(servers.Object);
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object));
        this._context.AddAdministratorAuthorization();
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gives the test run its settings back.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._context.DisposeAsync().ConfigureAwait(false);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>Every block is there, with the addresses and the path behind the web port.</summary>
    [Test]
    public void ShowsEveryBlockAndTheAddresses()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<HostOverviewPanel>();
        page.WaitForState(() => page.FindAll("#host-status").Count == 1, TimeSpan.FromSeconds(10));

        foreach (var id in new[] { "host-status", "host-addresses", "host-licence", "host-version", "host-backup", "host-problems" })
        {
            Assert.That(page.FindAll("#" + id), Has.Count.EqualTo(1), id);
        }

        Assert.That(page.Find("#host-play-url").TextContent, Is.EqualTo("http://play.example.com:18080/"));
        Assert.That(page.Find("#host-control-url").TextContent, Is.EqualTo("http://localhost:18080/control"));
        Assert.That(page.Find("#host-admin-url").TextContent, Is.EqualTo("http://127.0.0.1:18095/"));
        Assert.That(page.Find("#host-admin-path-url").TextContent, Is.EqualTo("http://play.example.com:18080/admin-secret0123456789/"));
        Assert.That(page.Find("#host-admin-path-note").TextContent, Does.Contain("HTTPS"));
        Assert.That(page.Find("#host-licence").TextContent, Does.Contain("Current plan: Free"));
        Assert.That(page.Find("#host-version-unknown").TextContent, Does.Contain("off"));
        Assert.That(page.Find("#host-backup-none").TextContent, Does.Contain("No backup"));
        Assert.That(page.FindAll("#host-version-check"), Is.Empty, "no check while the hub is off");
    }

    /// <summary>The newest version, a backup and a crash show up; the check is asked once and then kept.</summary>
    [Test]
    public void ShowsVersionBackupAndProblemsAndAsksTheHubOnce()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", null);
        Directory.CreateDirectory(Path.Combine(this._dir.FullName, "backups"));
        File.WriteAllText(Path.Combine(this._dir.FullName, "backups", "hnmo-2026-11-29.zip"), "x");
        this._answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"latestTag":"v9.9.9","publishedAtSydney":"29/11/2026 10:00","isUpdateAvailable":true,"downloadUrl":"https://example.test/r"}""") };
        this._licence = new LicenseStatusInfo(200, "ok", "m", "license.hnmo", true, true, "Henry", new DateOnly(2027, 5, 1), ["s6"]);

        var page = this._context.Render<HostOverviewPanel>();
        page.WaitForState(() => page.FindAll("#host-version-latest").Count == 1, TimeSpan.FromSeconds(10));

        Assert.That(page.Find("#host-version-latest").TextContent, Does.Contain("v9.9.9").And.Contain("update available"));
        Assert.That(page.Find("#host-licence").TextContent, Does.Contain("Henry").And.Contain("01/05/2027"));
        Assert.That(page.Find("#host-backup-last").TextContent, Does.Contain("Sydney"));
        Assert.That(page.FindAll("#host-problems-list li").Count, Is.GreaterThan(0), "the closed ports are problems");
        Assert.That(this._calls, Is.EqualTo(1));
        this._context.Render<HostOverviewPanel>().WaitForState(() => this._calls >= 1, TimeSpan.FromSeconds(5));
        Assert.That(this._calls, Is.EqualTo(1), "kept for an hour");
    }

    /// <summary>The page never contains a player's name or an account.</summary>
    [Test]
    public void ShowsNoPlayerData()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<HostOverviewPanel>();
        page.WaitForState(() => page.FindAll("#host-status").Count == 1, TimeSpan.FromSeconds(10));

        Assert.That(page.FindAll("#host-players"), Has.Count.EqualTo(1));
        Assert.That(page.Markup, Does.Not.Contain("account").And.Not.Contain("character name"));
    }

    /// <summary>The section says it is shared by every season, and the log link opens the log files tab.</summary>
    [Test]
    public void IsMarkedSharedAndLinksToTheLogsPage()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<HostOverviewPanel>();
        page.WaitForState(() => page.FindAll("#host-status").Count == 1, TimeSpan.FromSeconds(10));

        Assert.That(page.FindAll("section#host-overview"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#host-overview-scope").GetAttribute("data-scope"), Is.EqualTo("shared"));
        Assert.That(page.FindAll("a[href='logfiles'], a[href='host']"), Is.Empty, "no link to the old pages");
    }

    /// <summary>Without the host's services (a panel outside HNMO, or a test) the section shows nothing.</summary>
    [Test]
    public void ShowsNothingWithoutTheHostServices()
    {
        using var bare = new BunitContext();
        bare.JSInterop.Mode = JSRuntimeMode.Loose;
        bare.AddAdministratorAuthorization();
        var page = bare.Render<HostOverviewPanel>();
        Assert.That(page.Markup.Trim(), Is.Empty);
    }

    private sealed class Fake(HostHomePageTests owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            owner._calls++;
            Assert.That(request.RequestUri!.Host, Is.EqualTo("127.0.0.1"), "only this computer's control page is asked");
            return Task.FromResult(owner._answer(request));
        }
    }
}
