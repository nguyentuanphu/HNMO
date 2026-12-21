// <copyright file="MovedButtonsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The buttons which moved to their proper pages (#506 Phase 2, i046): Stop and Stop launcher to Server control,
/// the Email and VIP buttons off Accounts, Stripe to Admin profile &amp; money. Nothing is lost: each has its page,
/// the old places link there, and the menu's permission check (i128) uses each page's own policy.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MovedButtonsTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Runs every test in English unless it says otherwise.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>Server control has Stop HNMO; it asks first and then posts the launcher's stop request.</summary>
    [Test]
    public void ServerControlStopsHnmoAfterAsking()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        var address = new Uri("http://127.0.0.1:1/api/control/shutdown");
        var panel = context.Render<StopHnmoPanel>(p => p.Add(c => c.Client, client).Add(c => c.ShutdownAddress, address));

        panel.Find("#server-control-stop-button").Click();
        Assert.That(handler.Requests, Is.Empty, "it asks first");
        panel.Find("#server-control-stop-cancel").Click();
        panel.Find("#server-control-stop-button").Click();
        panel.Find("#server-control-stop-yes").Click();

        panel.WaitForElement("#server-control-stopped");
        Assert.That(handler.Requests, Is.EqualTo(new[] { "POST " + address }));
        Assert.That(StopHnmoPanel.LocalShutdownAddress.AbsolutePath, Is.EqualTo("/api/control/shutdown"));
        Assert.That(StopHnmoPanel.LocalShutdownAddress.IsLoopback, Is.True);
    }

    /// <summary>The Server control page shows the stop card, also where the launcher console can't be framed.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="title">The card's title.</param>
    [TestCase("en", "Stop HNMO")]
    [TestCase("vi", "Tắt HNMO")]
    public void ServerControlPageHasTheStopCard(string culture, string title)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");
        var page = context.Render<ServerControl>();

        Assert.That(page.Find("#server-control-stop h2").TextContent, Is.EqualTo(title));
        Assert.That(AdminNavAccess.PolicyFor("server-control"), Is.EqualTo(AdminPolicies.Administrator));
    }

    /// <summary>The Logs page has no stop button any more, only a link to Server control.</summary>
    [Test]
    public void LogsLinkToServerControlInsteadOfStopping()
    {
        using var context = new BunitContext();
        var log = context.Render<ServerLog>();

        Assert.That(log.FindAll("#server-log-stop, #server-log-stop-yes"), Is.Empty);
        var link = log.Find("#server-log-stop-moved");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("server-control"));
        Assert.That(link.TextContent, Is.EqualTo("Stop HNMO moved to Server control"));
        Assert.That(AdminNavCatalog.FindByRoute("server-logs")!.TitleEn, Is.EqualTo("Logs"));
    }

    /// <summary>The launcher's own page keeps Stop launcher with Start/Stop/Restart, hidden inside the admin panel's frame.</summary>
    [Test]
    public void LauncherPageStopSitsWithTheServiceButtons()
    {
        var html = File.ReadAllText(FindRepositoryFile("client/web/public/control.html"));
        var shutdown = html.IndexOf("id=\"btnShutdown\"", StringComparison.Ordinal);
        Assert.That(shutdown, Is.GreaterThan(html.IndexOf("data-i18n=\"statusTitle\"", StringComparison.Ordinal)));
        Assert.That(shutdown, Is.LessThan(html.IndexOf("data-i18n=\"systemTitle\"", StringComparison.Ordinal)), "in the Services & Actions card");
        Assert.That(shutdown, Is.LessThan(html.IndexOf("data-i18n=\"updatesTitle\"", StringComparison.Ordinal)), "not on the Updates card");
        Assert.That(html, Does.Contain("<script type=\"module\" src=\"/js/controlPage.js\"></script>"));

        var script = File.ReadAllText(FindRepositoryFile("client/web/src/controlPage.ts"));
        Assert.That(script, Does.Contain("window.self !== window.top"));
        Assert.That(script, Does.Contain("byId('btnShutdown')"));
        Assert.That(script, Does.Contain("btnShutdown.hidden = true"));
    }

    /// <summary>Accounts has no Email or VIP button: both have their own pages in the menu (Shared, Shops &amp; trading).</summary>
    [Test]
    public void EmailAndVipAreOffTheAccountsPage()
    {
        var accounts = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/Accounts.razor"));
        Assert.That(accounts, Does.Not.Contain("href=\"email-settings\"").And.Not.Contain("href=\"vip\""));

        Assert.That(AdminNavCatalog.FindGroupOf("email-settings")!.Id, Is.EqualTo("profile"));
        Assert.That(AdminNavCatalog.FindGroupOf("vip")!.Id, Is.EqualTo("profile"));

        // i128: the buttons were shown to Operators, but both pages need an Administrator.
        Assert.That(AdminNavAccess.PolicyFor("email-settings"), Is.EqualTo(AdminPolicies.Administrator));
        Assert.That(AdminNavAccess.PolicyFor("vip"), Is.EqualTo(AdminPolicies.Administrator));
    }

    /// <summary>Stripe has its page in Money, Top-ups &amp; VIP of Host Profile (hidden unless test mode); Top-up milestones links to it in test mode.</summary>
    [Test]
    public void StripeIsInAdminProfileMoney()
    {
        var profile = AdminNavCatalog.Groups.Single(g => g.Id == "profile").Entries.ToList();
        var money = profile.FindIndex(e => e.SectionEn == "Money, Top-ups & VIP");
        var stripe = profile.FindIndex(e => e.Route == "stripe");
        Assert.That(stripe, Is.GreaterThan(money).And.LessThan(profile.FindIndex(money + 1, e => e.SectionEn is not null)));
        Assert.That(AdminNavAccess.PolicyFor("stripe"), Is.EqualTo(AdminPolicies.Administrator));

        var previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var tempDirectory = Directory.CreateTempSubdirectory();
        try
        {
            AdminPanelEnvironment.AreTestToolsAvailable = false;
            using var context = new BunitContext();
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            var page = context.Render<StripeSettings>();
            Assert.That(page.Find("h1").TextContent, Is.EqualTo("Not Found"));
            Assert.That(page.FindAll("#admin-page-unavailable"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#stripe-settings, #stripe-test-only"), Is.Empty);
            Assert.That(page.Markup, Does.Not.Contain("Stripe").IgnoreCase);

            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var state = HnmoStateStore.Open(Path.Combine(tempDirectory.FullName, HnmoStateStore.StateFileName))!;
            using var testContext = new BunitContext();
            testContext.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            testContext.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }));
            var testPage = testContext.Render<StripeSettings>();
            Assert.That(testPage.Find("h1").TextContent, Is.EqualTo("Stripe card payments"));
            Assert.That(testPage.FindAll("#stripe-settings"), Has.Count.EqualTo(1));
        }
        finally
        {
            AdminPanelEnvironment.AreTestToolsAvailable = previousTestTools;
            tempDirectory.Delete(recursive: true);
        }

        var panel = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/TestTopUpSettingsPanel.razor"));
        Assert.That(panel, Does.Not.Contain("<TestStripeSettingsPanel"));
        Assert.That(panel, Does.Contain("<a href=\"stripe\">"));
    }

    /// <summary>R2: Server control is native Blazor (no iframe), restarts a single realm, and asks before restoring a backup.</summary>
    [Test]
    public void ServerControlIsNativeBlazorWithPerRealmRestartAndRestoreConfirmation()
    {
        var statusJson = """
            {
              "webGame": true,
              "database": true,
              "gameServer": true,
              "launcherEnabled": true,
              "isLaunching": false,
              "autoStartEnabled": false,
              "serviceInstalled": false,
              "backupTotalBytes": 1048576,
              "backups": [{"fileName":"backup-2026-12-14.zip","sizeBytes":1048576}],
              "disk": {"freeMb": 20480},
              "ports": {"web": 8080, "admin": 8095, "connectServer": 44406, "database": 5432},
              "realmStatuses": [
                {"season":"s6","name":"Season 6.3","enabled":true,"running":true,"webReady":true,"state":"ready"},
                {"season":"s9","name":"Season 9","enabled":true,"running":true,"webReady":true,"state":"ready"},
                {"season":"arena","name":"Arena","enabled":false,"running":false,"webReady":false,"state":"off"}
              ]
            }
            """;
        var handler = new RecordingHandler(statusJson);
        using var client = new HttpClient(handler);
        var previousUrl = ServerControl.LauncherUrlForTests;
        var previousToken = ServerControl.HostTokenForTests;
        try
        {
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
            ServerControl.HostTokenForTests = () => "test-host-token";
            using var context = new BunitContext();
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
            Assert.That(page.FindAll("iframe"), Is.Empty, "R2 must not use an iframe");
            Assert.That(page.Find("#realm-status-s6").TextContent, Is.EqualTo("Ready"));
            Assert.That(page.Find("#realm-status-s9").TextContent, Is.EqualTo("Ready"));
            Assert.That(page.Find("#realm-status-arena").TextContent, Is.EqualTo("Off"));

            page.Find("#realm-restart-s9").Click();
            Assert.That(handler.Requests, Does.Contain("POST http://127.0.0.1:18080/api/control/realms/s9/restart"));
            Assert.That(handler.Requests, Does.Not.Contain("POST http://127.0.0.1:18080/api/control/realms/s6/restart"));
            Assert.That(handler.Requests, Does.Not.Contain("POST http://127.0.0.1:18080/api/control/restart"));

            page.Find("#server-control-backups table button").Click();
            Assert.That(page.FindAll("#server-control-restore-confirm"), Has.Count.EqualTo(1), "restore must ask first");
            Assert.That(handler.Requests, Does.Not.Contain("POST http://127.0.0.1:18080/api/control/restore"));

            page.Find("#server-control-restore-yes").Click();
            Assert.That(handler.Requests, Does.Contain("POST http://127.0.0.1:18080/api/control/restore"));
            var restoreBody = handler.RequestBodies["POST http://127.0.0.1:18080/api/control/restore"];
            using var restoreJson = System.Text.Json.JsonDocument.Parse(restoreBody);
            Assert.That(restoreJson.RootElement.TryGetProperty("fileName", out var fileNameProp), Is.True, "restore must send fileName");
            Assert.That(fileNameProp.GetString(), Is.EqualTo("backup-2026-12-14.zip"));
            Assert.That(restoreJson.RootElement.TryGetProperty("file", out _), Is.False, "restore must not send legacy file key");
        }
        finally
        {
            ServerControl.LauncherUrlForTests = previousUrl;
            ServerControl.HostTokenForTests = previousToken;
        }
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    private sealed class RecordingHandler(string? statusJson = null) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public Dictionary<string, string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = $"{request.Method} {request.RequestUri}";
            this.Requests.Add(key);
            if (request.Content is not null)
            {
                this.RequestBodies[key] = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            if (statusJson is not null && request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/api/control/status")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(statusJson, System.Text.Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
