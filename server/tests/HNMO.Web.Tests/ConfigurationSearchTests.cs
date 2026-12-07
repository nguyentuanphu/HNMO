// <copyright file="ConfigurationSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests that the header search offers only pages the person may open, with the menu's check (i043, i128).
/// </summary>
[TestFixture]
public class ConfigurationSearchTests
{
    private CultureInfo? _previousCulture;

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

    /// <summary>An Operator finds the pages without a policy, but no Administrator page and no guide article.</summary>
    [Test]
    public void AnOperatorFindsNoAdministratorPage()
    {
        using var context = CreateContext(HnmoSeasonInstance.SeasonSix, AdminPolicies.Operator);
        var results = Search(context, "log");

        Assert.That(results, Does.Contain("[Page] Chat Log"));
        Assert.That(results, Has.None.Contains("Activity Log").And.None.StartsWith("[Guide]"));
        foreach (var caption in results.Where(r => r.StartsWith("[Page] ", StringComparison.Ordinal)))
        {
            var entry = AdminNavCatalog.Entries.Single(e => "[Page] " + e.TitleEn == caption);
            Assert.That(AdminNavAccess.PolicyFor(entry.Route), Is.Null.Or.EqualTo(AdminPolicies.Operator), caption);
        }
    }

    /// <summary>An Administrator finds the Administrator pages and the guide.</summary>
    [Test]
    public void AnAdministratorFindsAdministratorPages()
    {
        using var context = CreateContext(HnmoSeasonInstance.SeasonSix, AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.Viewer);
        var results = Search(context, "log");

        Assert.That(results, Does.Contain("[Page] Activity Log"));
    }

    /// <summary>The search leaves out the pages the menu hides on this season's panel.</summary>
    [Test]
    public void PagesForOtherSeasonsAreNotFound()
    {
        using var six = CreateContext(HnmoSeasonInstance.SeasonSix, AdminPolicies.Administrator);
        Assert.That(Search(six, "Arena"), Has.None.Contains("Arena Characters"));

        using var arena = CreateContext(HnmoSeasonInstance.Arena, AdminPolicies.Administrator);
        Assert.That(Search(arena, "Arena"), Has.Some.Contains("Arena Characters"));
    }

    private static List<string> Search(BunitContext context, string text)
    {
        var search = context.Render<ConfigurationSearch>();
        // Wait for the background SearchIndexCache warmup render to finish so the input's event handler IDs are stable.
        search.WaitForState(() => search.FindAll(".spinner-border").Count == 0, TimeSpan.FromSeconds(5));
        search.Find("#admin-global-search-input").Input(text);
        search.Find("#admin-global-search-input").Focus();
        search.WaitForAssertion(() => Assert.That(search.FindAll(".configuration-search__result"), Is.Not.Empty), TimeSpan.FromSeconds(5));
        return search.FindAll(".configuration-search__result-caption").Select(e => e.TextContent.Trim()).ToList();
    }

    private static BunitContext CreateContext(string season, params string[] policies)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("someone");
        authorization.SetPolicies(policies);

        // No database: no configuration properties, items or accounts; the pages and guide articles remain.
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var setup = new SetupService(contextProvider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        context.Services.AddSingleton(setup);
        context.Services.AddSingleton(new ConfigurationSearchIndexCache(
            contextProvider.Object,
            new Mock<IDataSource<GameConfiguration>>().Object,
            NullLogger<ConfigurationSearchIndexCache>.Instance,
            setup));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(new AdminPanelSeason(season));
        context.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", isInteractive: true));
        return context;
    }
}
