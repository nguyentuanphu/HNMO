// <copyright file="NameIndexHostReportWebTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Failing-first tests verifying <see cref="HostOverviewService"/> and <see cref="HostOverviewPanel"/>
/// surface case-insensitive duplicate name reports on <c>/host</c> only when conflicts exist.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class NameIndexHostReportWebTests
{
    private CultureInfo _oldCulture = null!;
    private string? _oldHub;
    private DirectoryInfo _dir = null!;

    [SetUp]
    public void SetUp()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._dir = Directory.CreateTempSubdirectory();
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    [Test]
    public void HostOverviewService_Problems_IncludesDuplicateReportWarningWhenDuplicatesExist()
    {
        var overview = new HostOverview(
            DatabaseUp: true,
            ConnectServerUp: true,
            Seasons: [],
            PlayersOnline: 0,
            Uptime: TimeSpan.FromMinutes(1),
            Addresses: HostAddresses.From(new HostSettings(), null),
            Licence: new LicenseStatusInfo(10, "Free", "m", "license.hnmo", false),
            FolderSeat: FolderSeatStatus.Off,
            Version: "1.0.8",
            LastBackup: null,
            Problems: [],
            NameDuplicates:
            [
                new CaseInsensitiveNameDuplicateIssue(
                    "Account",
                    "data.\"Account\"",
                    "ix_account_login_name_lower",
                    1,
                    2,
                    [new CaseInsensitiveNameDuplicateSample("alice", 2, ["Alice", "alice"])]),
            ]);

        var problems = HostOverviewService.Problems(overview, []);

        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Link, Is.EqualTo("#host-name-duplicates"));
        Assert.That(problems[0].TextEn, Does.Contain("duplicate").IgnoreCase.And.Contain("Account"));
    }

    [Test]
    public void HostOverviewPanel_SurfacesDuplicateDiagnosticsOnHostOverview_AndHidesWhenEmpty()
    {
        var issues = new List<CaseInsensitiveNameDuplicateIssue>
        {
            new(
                "Account",
                "data.\"Account\"",
                "ix_account_login_name_lower",
                1,
                2,
                [new CaseInsensitiveNameDuplicateSample("alice", 2, ["Alice", "alice"])]),
            new(
                "Character",
                "data.\"Character\"",
                "ix_character_name_lower",
                1,
                2,
                [new CaseInsensitiveNameDuplicateSample("herodup", 2, ["HeroDup", "herodup"])]),
        };

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { DatabasePort = 1, ConnectServerPort = 1 });
        settings.Setup(s => s.SettingsFilePath).Returns(Path.Combine(this._dir.FullName, "hnmo-settings.json"));
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "Free", "m", "license.hnmo", false));
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([]);
        var http = new Mock<IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new StubNotFoundHandler()));

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddLogging();
        bunit.Services.AddSingleton(settings.Object);
        bunit.Services.AddSingleton(servers.Object);
        bunit.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        bunit.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object, readNameDuplicates: () => issues));
        bunit.AddAdministratorAuthorization();

        var page = bunit.Render<HostOverviewPanel>();
        page.WaitForState(() => page.FindAll("#host-name-duplicates").Count == 1, TimeSpan.FromSeconds(60));

        var sectionText = page.Find("#host-name-duplicates").TextContent;
        Assert.That(sectionText, Does.Contain("ix_account_login_name_lower"));
        Assert.That(sectionText, Does.Contain("Alice"));
        Assert.That(sectionText, Does.Contain("alice"));
        Assert.That(sectionText, Does.Contain("ix_character_name_lower"));
        Assert.That(sectionText, Does.Contain("HeroDup"));
        Assert.That(page.Find("#host-problems-list").TextContent, Does.Contain("Account").And.Contain("Character"));

        // When no conflicts exist, the Host panel omits duplicate diagnostics completely (preserving privacy contract).
        issues.Clear();
        using var cleanContext = new BunitContext();
        cleanContext.JSInterop.Mode = JSRuntimeMode.Loose;
        cleanContext.Services.AddLogging();
        cleanContext.Services.AddSingleton(settings.Object);
        cleanContext.Services.AddSingleton(servers.Object);
        cleanContext.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        cleanContext.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object, readNameDuplicates: () => issues));
        cleanContext.AddAdministratorAuthorization();

        var cleanPage = cleanContext.Render<HostOverviewPanel>();
        cleanPage.WaitForState(() => cleanPage.FindAll("#host-status").Count == 1, TimeSpan.FromSeconds(60));
        Assert.That(cleanPage.FindAll("#host-name-duplicates"), Is.Empty);
        Assert.That(cleanPage.Markup, Does.Not.Contain("account").And.Not.Contain("character name"));

        // Verify the default store-backed HostOverviewService wiring also surfaces NameDuplicateReportStore conflicts cleanly.
        const string dbKey = "127.0.0.1:5432/hnmo_report_test";
        try
        {
            NameDuplicateReportStore.Record(
                dbKey,
                new CaseInsensitiveNameDuplicateReport(
                    DateTime.UtcNow,
                    [new CaseInsensitiveNameDuplicateIssue("Guild", "guild.\"Guild\"", "ix_guild_name_lower", 1, 2, [new CaseInsensitiveNameDuplicateSample("knights", 2, ["Knights", "knights"])])]));

            using var storeContext = new BunitContext();
            storeContext.JSInterop.Mode = JSRuntimeMode.Loose;
            storeContext.Services.AddLogging();
            storeContext.Services.AddSingleton(settings.Object);
            storeContext.Services.AddSingleton(servers.Object);
            storeContext.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            storeContext.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object));
            storeContext.AddAdministratorAuthorization();

            var storePage = storeContext.Render<HostOverviewPanel>();
            storePage.WaitForState(() => storePage.FindAll("#host-name-duplicates").Count == 1, TimeSpan.FromSeconds(60));
            Assert.That(storePage.Find("#host-name-duplicates").TextContent, Does.Contain("ix_guild_name_lower").And.Contain("Knights"));
        }
        finally
        {
            NameDuplicateReportStore.Clear(dbKey);
        }
    }

    private sealed class StubNotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
