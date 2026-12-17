// <copyright file="AdminRouteAndRealmMenuTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Reflection;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Guards that 1.0.8 AdminPanel consolidation preserves all 12 navigation groups and all 108 routes from 1.0.7
/// (<c>fe3e32f87</c>), and renders accurate per-realm menu entries for <c>Season 6.3</c>, <c>Season 9</c>, and <c>Arena</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminRouteAndRealmMenuTests
{
    private static readonly string[] ExpectedGroupOrder =
    [
        "dashboard", "profile", "shared", "players", "shops", "events", "rules",
        "items", "skills", "world", "system", "help",
    ];

    /// <summary>Exact 108 catalog routes from 1.0.7 (<c>fe3e32f87:server/src/Web/AdminPanel/Services/AdminNavCatalog.cs</c>).</summary>
    private static readonly string[] Legacy107Routes =
    [
        "",
        "server-control",
        "logged-in",
        "economy-dashboard",
        "host-profile",
        "website-appearance",
        "payments",
        "coins-currencies",
        "bank-topups",
        "stripe",
        "topup-milestones",
        "server-plan",
        "team",
        "users",
        "account/security",
        "api-keys",
        "audit",
        "bug-reports",
        "accounts",
        "bans",
        "news",
        "email-settings",
        "discord",
        "character-tools",
        "guilds",
        "leaderboards",
        "chat-log",
        "banned-words",
        "activity-log",
        "account-safety",
        "anti-cheat",
        "duplicate-items",
        "item-trace",
        "gm",
        "cash-shop-catalog",
        "market",
        "escrow-contracts",
        "jewel-bank",
        "off-trade",
        "vip",
        "timetable",
        "event-alerts",
        "server-announcements",
        "castle-siege",
        "s6-events",
        "s9-events",
        "arena",
        "world-bosses-rankings",
        "top-races",
        "missions-rewards",
        "onboarding-starter-kit",
        "community",
        "guilds-levels-ladder",
        "lucky-number",
        "season-plan",
        "gift-codes",
        "gift-box",
        "gremory-case",
        "servers",
        "rate-tuning",
        "gameplay-rules",
        "catchup",
        "resets-relife",
        "stat-reset",
        "party-options",
        "qol-settings",
        "ultimate-autoplay",
        "rankings-settings",
        "custom-ranks",
        "chat-commands",
        "marriage",
        "mounts",
        "content-activation",
        "item-definitions",
        "edit-item-drops",
        "fixed-options",
        "talismans",
        "vault-chaos-rewards",
        "leftovers",
        "s9-systems",
        "worlds",
        "world-editor",
        "map-editor",
        "terrain-editor",
        "merchants",
        "buffer-npc",
        "teleport-npc",
        "monster-strength",
        "seasons",
        "host-settings",
        "updates",
        "crash-watch",
        "maintenance-tools",
        "state-retention",
        "db-log-retention",
        "server-logs",
        "connection-limits",
        "login-limits",
        "test-tools",
        "import-server",
        "plugins",
        "setup",
        "logging-configuration",
        "network-analyzer",
        "config-captions",
        "create-game-server",
        "create-connect-server",
        "admin-guide",
    ];

    private static readonly string[] AllPolicies =
    [
        AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
    ];

    private CultureInfo _previousCulture = null!;

    /// <summary>Runs tests in English for predictable captions.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the previous UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>
    /// Verifies all 12 groups exist in 1.0.8 and every one of the 108 routes from 1.0.7 (<c>fe3e32f87</c>) resolves
    /// to a routed Blazor <c>@page</c> component and ASP.NET Core endpoint without 404 regressions.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task All108RoutesFrom107And12GroupsStillResolveIn108Async()
    {
        Assert.That(Legacy107Routes, Has.Length.EqualTo(108));
        Assert.That(Legacy107Routes, Is.Unique);

        // All 12 navigation groups are retained in exact menu order and 1.0.8 holds >= 108 catalog entries.
        Assert.That(AdminNavCatalog.Groups, Has.Count.EqualTo(12));
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Is.EqualTo(ExpectedGroupOrder));
        Assert.That(AdminNavCatalog.Entries, Has.Count.GreaterThanOrEqualTo(108));

        // 1. Component RouteAttribute inspection across HNMO.Web.AdminPanel assembly.
        var allPolicySet = AllPolicies.ToHashSet(StringComparer.Ordinal);
        var componentRoutes = typeof(AdminNavCatalog).Assembly
            .GetTypes()
            .Where(t => typeof(IComponent).IsAssignableFrom(t))
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>(inherit: false).Select(r => (Type: t, Route: r.Template.TrimStart('/'))))
            .ToList();
        var routeTemplates = componentRoutes.Select(x => x.Route).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 2. Real ASP.NET Core Razor Component EndpointDataSource mapping verification.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(AdminNavCatalog).Assembly.GetName().Name,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthorization();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthorization();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var endpointPatterns = app.Services.GetRequiredService<EndpointDataSource>()
                .Endpoints
                .OfType<RouteEndpoint>()
                .Select(e => (e.RoutePattern.RawText ?? string.Empty).TrimStart('/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var route in Legacy107Routes)
            {
                Assert.That(routeTemplates, Does.Contain(route), $"1.0.7 route '/{route}' missing from Razor @page attributes");
                Assert.That(endpointPatterns, Does.Contain(route), $"1.0.7 route '/{route}' missing from ASP.NET Core EndpointDataSource");
                Assert.That(AdminNavAccess.CanOpenUrl(route, allPolicySet), Is.True, $"1.0.7 route '/{route}' failed AdminNavAccess.CanOpenUrl");
            }
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }

        // Consolidated /ultimate-autoplay alias resolves directly to the unified AutoPlay component alongside /autoplay.
        var autoplayRoutes = componentRoutes.Where(x => x.Type == typeof(AutoPlay)).Select(x => x.Route).ToList();
        Assert.That(autoplayRoutes, Is.EquivalentTo(new[] { "autoplay", "ultimate-autoplay" }));
        Assert.That(AdminNavCatalog.FindByRoute("autoplay"), Is.Not.Null);
    }

    /// <summary>
    /// Verifies each enabled realm on <c>adminpanel-consolidation</c> (<c>Season 6.3</c>, <c>Season 9</c>, <c>Arena</c>)
    /// keeps all 12 groups, shared/host-profile sections intact, and displays the expected realm-specific menu items.
    /// </summary>
    /// <param name="season">The active <see cref="HnmoSeasonInstance"/> key.</param>
    /// <param name="expectedVisibleRoutes">Routes that must appear in the rendered <see cref="NavMenu"/>.</param>
    /// <param name="expectedHiddenRoutes">Routes that must be hidden in this realm.</param>
    [TestCase(
        HnmoSeasonInstance.SeasonSix,
        new[] { "host-profile", "accounts", "bots", "s6-events", "s9-events", "gremory-case", "mounts", "autoplay" },
        new[] { "arena", "s9-systems" })]
    [TestCase(
        HnmoSeasonInstance.SeasonNine,
        new[] { "host-profile", "accounts", "bots", "s9-systems", "s9-events", "gremory-case", "mounts", "autoplay" },
        new[] { "arena" })]
    [TestCase(
        HnmoSeasonInstance.Arena,
        new[] { "host-profile", "accounts", "bots", "arena", "s9-events", "autoplay" },
        new[] { "s9-systems", "mounts" })]
    public void NavMenuShowsExpectedEntriesPerRealmAcrossS6S9AndArena(
        string season,
        string[] expectedVisibleRoutes,
        string[] expectedHiddenRoutes)
    {
        var allPolicySet = AllPolicies.ToHashSet(StringComparer.Ordinal);
        var catalogVisible = AdminNavCatalog.Entries
            .Where(e => AdminNavAccess.IsVisible(e, allPolicySet, networkAnalyzerAvailable: true, season))
            .Select(e => e.Route)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var route in expectedVisibleRoutes)
        {
            Assert.That(catalogVisible, Does.Contain(route), $"[{season}] catalog expected visible route '{route}'");
        }

        foreach (var route in expectedHiddenRoutes)
        {
            Assert.That(catalogVisible, Does.Not.Contain(route), $"[{season}] catalog expected hidden route '{route}'");
        }

        using var ui = CreateLoadedNavMenuContext(season);
        var menu = ui.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(15));
        OpenAllGroups(menu);

        // All 12 navigation groups stay rendered on every realm.
        var renderedGroups = menu.FindAll("li[data-nav-group]").Select(li => li.GetAttribute("data-nav-group")).ToList();
        Assert.That(renderedGroups, Is.EqualTo(ExpectedGroupOrder));

        // Shared and Host Profile groups remain intact regardless of active realm.
        var profileHrefs = menu.Find("#nav-group-items-profile").QuerySelectorAll("a.nav-link[href]")
            .Select(a => a.GetAttribute("href")).ToList();
        Assert.That(profileHrefs, Does.Contain("host-profile").And.Contain("website-appearance").And.Contain("server-control").And.Contain("seasons"));
        var sharedHrefs = menu.Find("#nav-group-items-shared").QuerySelectorAll("a.nav-link[href]")
            .Select(a => a.GetAttribute("href")).ToList();
        Assert.That(sharedHrefs, Does.Contain("accounts").And.Contain("bans").And.Contain("news"));

        // Rendered page links across the menu match realm visibility rules.
        var renderedHrefs = menu.FindAll(".hn-nav-group__items a.nav-link[href]")
            .Select(a => a.GetAttribute("href") ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var route in expectedVisibleRoutes)
        {
            Assert.That(renderedHrefs, Does.Contain(route), $"[{season}] rendered NavMenu missing '{route}'");
        }

        foreach (var route in expectedHiddenRoutes)
        {
            Assert.That(renderedHrefs, Does.Not.Contain(route), $"[{season}] rendered NavMenu should hide '{route}'");
        }
    }

    private static BunitContext CreateLoadedNavMenuContext(string season)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AllPolicies);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IPacketCaptureService>());
        context.Services.AddSingleton(new AdminPanelSeason(season));
        return context;
    }

    private static void OpenAllGroups(IRenderedComponent<NavMenu> menu)
    {
        const string closed = ".hn-nav-group__toggle[aria-expanded='false']";
        while (menu.FindAll(closed).Count > 0)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    menu.Find(closed).Click();
                    break;
                }
                catch (Bunit.Rendering.UnknownEventHandlerIdException) when (attempt < 10)
                {
                    Thread.Sleep(20);
                }
            }
        }
    }
}
