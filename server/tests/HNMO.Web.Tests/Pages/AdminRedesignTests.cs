// <copyright file="AdminRedesignTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Reflection;
using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.NetworkAnalyzer;

/// <summary>
/// Verification suite for ROADMAP 15.4–15.5 (Admin Navigation Catalog, Setup Checklist,
/// Ctrl+K Global Search, Favourites and menu groups (#506 Phase 2), and Searchable Admin Guide).
/// </summary>
[TestFixture]
public class AdminRedesignTests
{
    private static readonly HashSet<string> UtilityExcludedRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "login",
        "create-host-account",
        "host-agreement",
        "custom-branding", // the old address of Brand & Identity (N124), opens /brand
        "cross-host-arena", // closed in 1.1.0: not in the menu, the page says that it is not open yet
        "error",
        "access-denied",
        "not-found",

        // The old addresses of pages merged in i045; each opens its merged page (MergedPagesTests).
        "public-item-trail",
        "host",
        "server-log",
        "logfiles",
        "hnmo-update",
        "config-updates",
        "merchants/legacy",
        "licence", // the old address of Server plan (6 Dec 2026), opens /server-plan
        "ultimate-autoplay", // the old address of Autoplay & MU Helper, opens /autoplay
    };

    /// <summary>Verifies every catalog route is unique and has complete EN/VI metadata.</summary>
    [Test]
    public void NavCatalogCoversEveryAdminPageOnceWithBilingualMetadata()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in AdminNavCatalog.Entries)
        {
            Assert.That(seen.Add(entry.Route), Is.True, $"Duplicate catalog route '{entry.Route}'");
            Assert.That(entry.TitleEn, Is.Not.Empty, entry.Route);
            Assert.That(entry.TitleVi, Is.Not.Empty, entry.Route);
            Assert.That(entry.DescriptionEn, Is.Not.Empty, entry.Route);
            Assert.That(entry.DescriptionVi, Is.Not.Empty, entry.Route);
            Assert.That(entry.Icon, Does.StartWith("oi-"), entry.Route);
        }

        // Reflection check: every static parameterless @page route in AdminPanel (except auth/error/dynamic) is catalogued.
        var pageTypes = typeof(AdminGuide).Assembly.GetTypes()
            .Where(t => typeof(IComponent).IsAssignableFrom(t)
                && t.GetCustomAttributes<RouteAttribute>(inherit: false).Any());

        foreach (var type in pageTypes)
        {
            foreach (var attr in type.GetCustomAttributes<RouteAttribute>(inherit: false))
            {
                if (attr.Template.Contains('{', StringComparison.Ordinal))
                {
                    continue;
                }

                var key = AdminNavigationPreferences.NormalizeRoute(attr.Template);
                if (UtilityExcludedRoutes.Contains(key))
                {
                    continue;
                }

                Assert.That(
                    AdminNavCatalog.FindByRoute(key),
                    Is.Not.Null,
                    $"Parameterless AdminPanel page '{attr.Template}' ({type.Name}) is missing from AdminNavCatalog.");
            }
        }
    }

    /// <summary>
    /// Every page has a short line for the sidebar, in English and Vietnamese, that fits the menu's width without being cut.
    /// </summary>
    [Test]
    public void EveryMenuPageHasAShortHintThatFits()
    {
        foreach (var entry in AdminNavCatalog.Entries)
        {
            Assert.That(AdminNavHints.All.TryGetValue(entry.Route, out var hint), Is.True, $"No sidebar hint for '{entry.Route}'.");
            Assert.That(hint.En, Is.Not.Empty.And.Length.LessThanOrEqualTo(AdminNavHints.MaximumLength), $"English hint of '{entry.Route}'.");
            Assert.That(hint.Vi, Is.Not.Empty.And.Length.LessThanOrEqualTo(AdminNavHints.MaximumLength), $"Vietnamese hint of '{entry.Route}'.");
        }

        Assert.That(AdminNavHints.All.Keys, Is.SubsetOf(AdminNavCatalog.Entries.Select(e => e.Route)), "A hint names a page the menu does not have.");
    }

    /// <summary>
    /// Verifies <see cref="AdminNavigationPreferences"/> keeps favourites and the groups opened or closed by hand
    /// (the Recent list and the Basic/All switch are gone, #506 Phase 2).
    /// </summary>
    [Test]
    public void PreferencesTrackFavouritesAndOpenGroups()
    {
        var prefs = new AdminNavigationPreferences();

        prefs.ToggleFavourite("/servers");
        Assert.That(prefs.IsFavourite("servers"), Is.True);
        prefs.ToggleFavourite("servers");
        Assert.That(prefs.IsFavourite("/servers"), Is.False);

        Assert.That(prefs.IsGroupOpen("players", openByDefault: false), Is.False);
        Assert.That(prefs.IsGroupOpen("dashboard", openByDefault: true), Is.True);
        prefs.SetGroupOpen("players", true);
        prefs.SetGroupOpen("dashboard", false);
        Assert.That(prefs.IsGroupOpen("players", openByDefault: false), Is.True);
        Assert.That(prefs.IsGroupOpen("dashboard", openByDefault: true), Is.False);
        Assert.That(typeof(AdminNavigationPreferences).GetProperty("Recent"), Is.Null);
        Assert.That(typeof(AdminNavigationPreferences).GetProperty("AdvancedMode"), Is.Null);
    }

    /// <summary>
    /// Every menu group has an EN and VI name, the Host Profile group is split into 5 sections,
    /// and every entry names the group it is listed in.
    /// </summary>
    [Test]
    public void MenuGroupsAreBilingualAndProfileHasItsSections()
    {
        foreach (var group in AdminNavCatalog.Groups)
        {
            Assert.That(group.NameEn, Is.Not.Empty, group.Id);
            Assert.That(group.NameVi, Is.Not.Empty.And.Not.EqualTo(group.NameEn), group.Id);
            Assert.That(group.Entries.All(e => e.GroupId == group.Id), Is.True, group.Id);
        }

        Assert.That(
            AdminNavCatalog.Groups.Select(g => g.Id),
            Is.EqualTo(new[]
            {
                "start-here",
                "identity-website",
                "connection-server",
                "payments-vip",
                "team-access",
                "shared",
                "players",
                "shops",
                "events",
                "rules",
                "items",
                "world",
                "system",
                "help",
            }));
        Assert.That(AdminNavCatalog.Entries.Count, Is.EqualTo(134));
        Assert.That(AdminNavCatalog.FindGroupOf("finish-setup")?.Id, Is.EqualTo("start-here"));
        Assert.That(AdminNavCatalog.FindGroupOf("seasons")?.Id, Is.EqualTo("start-here"));
        Assert.That(AdminNavCatalog.FindGroupOf("online-guide")?.Id, Is.EqualTo("start-here"));
        Assert.That(AdminNavCatalog.FindGroupOf("brand")?.Id, Is.EqualTo("identity-website"));
        Assert.That(AdminNavCatalog.FindGroupOf("server-control")?.Id, Is.EqualTo("connection-server"));
        Assert.That(AdminNavCatalog.FindGroupOf("payments")?.Id, Is.EqualTo("payments-vip"));
        Assert.That(AdminNavCatalog.FindGroupOf("team")?.Id, Is.EqualTo("team-access"));
        Assert.That(AdminNavCatalog.FindGroupOf("/network-analyzer")?.Id, Is.EqualTo("system"));
        Assert.That(AdminNavCatalog.FindGroupOf("setup")?.Id, Is.EqualTo("system"));
        Assert.That(AdminNavCatalog.FindGroupOf("merchants")?.Id, Is.EqualTo("world"));
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Has.None.EqualTo("advanced"), "There is no Advanced group (owner decision, 6 Dec).");
        Assert.That(AdminNavCatalog.Groups.Select(g => g.NameVi), Has.None.EqualTo("Nâng cao"));
        Assert.That(AdminNavCatalog.FindGroupOf("servers")?.Id, Is.EqualTo("rules"));
    }

    /// <summary>Verifies <see cref="AdminGuide"/> renders recipes/reference articles and filters by query.</summary>
    [Test]
    public void AdminGuideRendersAndFiltersRecipesAsync()
    {
        var prev = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.AddAdministratorAuthorization();
            ctx.ComponentFactories.AddStub<Breadcrumb>();

            var cut = ctx.Render<AdminGuide>();
            Assert.That(cut.FindAll("article[data-guide-id]").Count, Is.EqualTo(AdminGuideCatalog.Articles.Count));
            Assert.That(cut.FindAll("article[data-guide-id='host-play-with-friends']"), Has.Count.EqualTo(1));
            Assert.That(cut.Markup, Does.Contain("Share").And.Contain("VPS"));

            Assert.That(cut.Find("details.page-help").TextContent, Does.Contain("Ctrl+K"));

            cut.Find("#admin-guide-search").Input("Weekend 2x");
            Assert.That(cut.FindAll("article[data-guide-id]").Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(cut.Markup, Does.Contain("Weekend 2x EXP"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    /// <summary>Verifies global <see cref="ConfigurationSearch"/> matches pages &amp; guide articles in EN and VI.</summary>
    [Test]
    public void GlobalSearchMatchesPagesAndAdminGuide()
    {
        var prev = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        try
        {
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            var provider = new Mock<IMigratableDatabaseContextProvider>();
            provider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
            var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            var dataSource = new Mock<IDataSource<GameConfiguration>>();
            var setupService = new SetupService(provider.Object, plugInManager);
            var cache = new ConfigurationSearchIndexCache(
                provider.Object,
                dataSource.Object,
                NullLogger<ConfigurationSearchIndexCache>.Instance,
                setupService);

            ctx.Services.AddSingleton(cache);
            ctx.Services.AddSingleton(setupService);
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<ConfigurationSearch>>(NullLogger<ConfigurationSearch>.Instance);

            // The search offers only what the person may open (i043), so an Administrator searches here.
            ctx.AddAdministratorAuthorization();
            ctx.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));

            var cut = ctx.Render<ConfigurationSearch>();
            // Focusing can re-render the search box (it loads the pages the admin may open), which replaces its event
            // handlers; find the box again and retry until the typed text reaches the current render.
            cut.WaitForAssertion(() => cut.Find("#admin-global-search-input").Focus(), TimeSpan.FromSeconds(5));
            cut.WaitForAssertion(() => cut.Find("#admin-global-search-input").Input("Cẩm nang"), TimeSpan.FromSeconds(5));
            cut.WaitForState(() => cut.FindAll(".configuration-search__result").Count > 0, TimeSpan.FromSeconds(5));

            Assert.That(cut.Markup, Does.Contain("Cẩm nang quản trị"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }
}
