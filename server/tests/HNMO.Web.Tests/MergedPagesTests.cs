// <copyright file="MergedPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The pages merged in i045 (#506 Phase 2): one Logs page and one Updates page with tabs, the Host page in the
/// Dashboard and the old shop table view in the shop editor. The old addresses keep working and need the same rights.
/// </summary>
[TestFixture]
public class MergedPagesTests
{
    private CultureInfo? _previousCulture;

    /// <summary>Gets the old addresses with the address they open now.</summary>
    private static IEnumerable<TestCaseData> OldAddresses =>
    [
        new TestCaseData("server-log", "server-logs?tab=live"),
        new TestCaseData("logfiles", "server-logs?tab=files"),
        new TestCaseData("hnmo-update", "updates?tab=hnmo"),
        new TestCaseData("config-updates", "updates?tab=data"),
    ];

    /// <summary>Runs every test in English.</summary>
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
        CultureInfo.CurrentUICulture = this._previousCulture!;
    }

    /// <summary>Each old address maps to its tab of the merged page.</summary>
    /// <param name="old">The old address.</param>
    /// <param name="expected">The new address.</param>
    [TestCaseSource(nameof(OldAddresses))]
    public void OldAddressMapsToItsTab(string old, string expected)
    {
        var actual = ServerLogs.NewAddressFor(old) ?? UpdatesPage.NewAddressFor(old);
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(ServerLogs.NewAddressFor("server-logs"), Is.Null);
        Assert.That(UpdatesPage.NewAddressFor("updates"), Is.Null);
    }

    /// <summary>Opening an old address replaces it with the merged page's tab, which is then shown.</summary>
    /// <param name="old">The old address.</param>
    /// <param name="expected">The new address.</param>
    [TestCaseSource(nameof(OldAddresses))]
    public void OldAddressOpensItsTab(string old, string expected)
    {
        using var context = CreateContext();
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(old);

        var isLogs = old is "server-log" or "logfiles";
        var markup = isLogs ? context.Render<ServerLogs>() as object : context.Render<UpdatesPage>();
        var tab = expected[(expected.IndexOf('=') + 1)..];
        var selector = $"#{(isLogs ? "logs" : "updates")}-tab-{tab}";

        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo(expected));
        var active = markup is IRenderedComponent<ServerLogs> logs ? logs.Find(selector) : ((IRenderedComponent<UpdatesPage>)markup).Find(selector);
        Assert.That(active.ClassList, Does.Contain("active"));
    }

    /// <summary>The Logs page shows the live log or the files, each in its tab, and keeps every function of both pages.</summary>
    [Test]
    public void LogsPageShowsOneTabAtATime()
    {
        using var context = CreateContext();
        var navigation = context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("server-logs");
        var page = context.Render<ServerLogs>();
        Assert.That(page.FindAll("#live-stub"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#files-stub"), Is.Empty);
        Assert.That(page.Find("h1").TextContent, Is.EqualTo("Logs"));

        navigation.NavigateTo("server-logs?tab=files");
        page = context.Render<ServerLogs>();
        Assert.That(page.FindAll("#files-stub"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#live-stub"), Is.Empty);
    }

    /// <summary>The Updates page marks the HNMO tab shared and the game data tab per season.</summary>
    [Test]
    public void UpdatesPageMarksTheScopeOfEachTab()
    {
        using var context = CreateContext();
        var navigation = context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("updates");
        var page = context.Render<UpdatesPage>();
        Assert.That(page.FindAll("#hnmo-stub"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#updates-hnmo-scope").GetAttribute("data-scope"), Is.EqualTo("shared"));

        navigation.NavigateTo("updates?tab=data");
        page = context.Render<UpdatesPage>();
        Assert.That(page.FindAll("#data-stub"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#updates-data-scope").GetAttribute("data-scope"), Is.EqualTo("season"));
    }

    /// <summary>The Vietnamese page has Vietnamese tabs.</summary>
    [Test]
    public void TabsAreTranslated()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        using var context = CreateContext();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("server-logs");
        var logs = context.Render<ServerLogs>();
        Assert.That(logs.Find("#logs-tab-files").TextContent, Is.EqualTo("Tệp nhật ký"));
        var updates = context.Render<UpdatesPage>();
        Assert.That(updates.Find("#updates-tab-data").TextContent, Is.EqualTo("Cập nhật dữ liệu game"));
    }

    /// <summary>The menu has the merged pages once and none of the old ones; the old addresses keep the old rights.</summary>
    [Test]
    public void MenuHasTheMergedPagesOnly()
    {
        var routes = AdminNavCatalog.Entries.Select(e => e.Route).ToList();
        Assert.That(routes, Has.None.AnyOf("host", "server-log", "logfiles", "hnmo-update", "config-updates", "merchants/legacy"));
        Assert.That(routes.Count(r => r == "server-logs"), Is.EqualTo(1));
        Assert.That(routes.Count(r => r == "updates"), Is.EqualTo(1));
        Assert.That(AdminNavCatalog.Entries.SelectMany(e => e.RelatedRoutes), Has.None.AnyOf("host", "server-log", "logfiles", "hnmo-update", "config-updates", "merchants/legacy"));

        var operatorOnly = new HashSet<string> { AdminPolicies.Operator, AdminPolicies.Viewer, AdminPolicies.CashShop };
        var administrator = new HashSet<string> { AdminPolicies.Administrator };
        foreach (var old in new[] { "server-log", "logfiles", "hnmo-update", "config-updates", "merchants/legacy", "server-logs?tab=files", "updates?tab=data" })
        {
            Assert.That(AdminNavAccess.CanOpenUrl(old, operatorOnly), Is.False, old);
            Assert.That(AdminNavAccess.CanOpenUrl(old, administrator), Is.True, old);
        }
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddAdministratorAuthorization();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.ComponentFactories.AddStub<PageHelp>();
        context.ComponentFactories.AddStub<ServerLog>("<p id=\"live-stub\"></p>");
        context.ComponentFactories.AddStub<LogFiles>("<p id=\"files-stub\"></p>");
        context.ComponentFactories.AddStub<HnmoUpdate>("<p id=\"hnmo-stub\"></p>");
        context.ComponentFactories.AddStub<Updates>("<p id=\"data-stub\"></p>");
        return context;
    }
}
