// <copyright file="NavMenuTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Web.Tests.AdminAuth;
using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.NetworkAnalyzer;

/// <summary>
/// Tests for the <see cref="NavMenu"/>: the grouped menu of #506 Phase 2 (i043).
/// </summary>
[TestFixture]
public class NavMenuTests
{
    /// <summary>The menu groups in the order decided for 1.1.0.</summary>
    private static readonly string[] MenuOrder =
    [
        "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
        "shared", "players", "shops", "events", "rules",
        "items", "world", "system", "help",
    ];

    /// <summary>The non-empty rendered menu groups when raw editors are hidden.</summary>
    private static readonly string[] RenderedMenuOrderWithoutAdvanced =
    [
        "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
        "shared", "players", "shops", "events", "rules",
        "items", "world", "system", "help",
    ];

    /// <summary>The pages of the former Advanced group and the group each one is in now (owner decision, 6 Dec).</summary>
    private static readonly (string Route, string Group)[] MovedPages =
    [
        ("setup", "system"), ("logging-configuration", "system"), ("network-analyzer", "system"),
        ("config-captions", "system"), ("create-game-server", "system"), ("create-connect-server", "system"),
    ];

    private static readonly string[] AllPolicies =
    [
        AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
    ];

    private CultureInfo? _previousCulture;

    /// <summary>Runs every test in English, so that the captions are known.</summary>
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

    /// <summary>
    /// Tests that the menu can render after the services of its connection are disposed.
    /// The menu renders again when its background loading completes, which can happen after
    /// the browser tab was closed; it threw an <see cref="ObjectDisposedException"/> then.
    /// </summary>
    [Test]
    public void RendersAfterServicesAreDisposed()
    {
        using var context = CreateContext(loaded: false, AdminPolicies.Administrator);
        var menu = context.Render<NavMenu>();

        // Without a database the short menu (Setup and the pages that need none) shows every group open.
        Assert.That(menu.FindAll("a[href='network-analyzer']"), Has.Count.EqualTo(1));

        context.Services.Dispose();

        // Toggling the menu renders it again, without resolving services in the test itself.
        // The click is awaited, because the render may be queued behind the background loading.
        Assert.DoesNotThrowAsync(() => menu.Find("button.navbar-toggler").ClickAsync());
        Assert.That(menu.Find("button.navbar-toggler").GetAttribute("aria-expanded"), Is.EqualTo("true"));
    }

    /// <summary>A server without a Google account still shows the closed pages, with a lock; a right is needed all the same.</summary>
    [Test]
    [NonParallelizable]
    public void PagesWhichNeedAGoogleAccountAreShownWithALock()
    {
        HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
        try
        {
            using var context = CreateContext(loaded: true, AllPolicies);
            var menu = context.Render<NavMenu>();
            menu.WaitForState(() => menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(30));
            OpenAllGroups(menu);
            Assert.That(menu.FindAll("a[href='activity-log'] [data-needs-google]"), Has.Count.EqualTo(1));
            Assert.That(menu.Find("a[href='activity-log']").TextContent, Does.Contain("Sign in with Google to open"));
            Assert.That(menu.FindAll("a[href='rate-tuning'] [data-needs-google]"), Is.Empty);

            var entry = HNMO.Web.AdminPanel.Services.AdminNavCatalog.FindByRoute("activity-log")!;
            Assert.That(AdminNavAccess.IsVisible(entry, new HashSet<string>(), true, "s6"), Is.False);
            Assert.That(AdminNavAccess.CanOpen("activity-log", AllPolicies.ToHashSet(), null), Is.False);
        }
        finally
        {
            HNMO.GameLogic.HostFeatureSource.Use(null);
        }
    }

    /// <summary>The Shared Host has no world, yet its menu lists the shared pages.</summary>
    [Test]
    [NonParallelizable]
    public void SharedHostWithoutAWorldShowsItsPages()
    {
        var previousMode = Environment.GetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName, "shared");
            using var context = CreateContext(loaded: false, AllPolicies);
            var menu = context.Render<NavMenu>();
            menu.WaitForState(() => menu.FindAll("#nav-group-shared").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(30));
            OpenAllGroups(menu);
            Assert.That(menu.FindAll("li[data-nav-group='shared']"), Has.Count.EqualTo(1));
            Assert.That(menu.FindAll("a[href='accounts']"), Is.Not.Empty);
            foreach (var worldPage in new[] { "item-definitions", "plugins", "world-editor", "bots" })
            {
                Assert.That(menu.FindAll($"a[href='{worldPage}']"), Is.Empty, worldPage);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName, previousMode);
        }
    }

    /// <summary>
    /// The groups come in the decided order, every catalog group is preserved, and the empty Skills &amp; classes
    /// group hides cleanly while raw editors live inside the hidden-by-default "Advanced: raw data" group.
    /// </summary>
    [Test]
    public void GroupsFollowTheDecidedMenuOrder()
    {
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Is.EqualTo(MenuOrder));

        using var context = CreateContext(loaded: true, AllPolicies);
        var menu = RenderLoaded(context);

        var shown = menu.FindAll("li[data-nav-group]").Select(li => li.GetAttribute("data-nav-group")).ToList();
        Assert.That(shown, Is.EqualTo(RenderedMenuOrderWithoutAdvanced));
        Assert.That(menu.Find("#nav-group-identity-website").TextContent, Does.Contain("Identity & Website"));
        Assert.That(menu.Find("#nav-group-payments-vip").TextContent, Does.Contain("Payments & VIP"));
        Assert.That(menu.Find("#nav-group-team-access").TextContent, Does.Contain("Team & Access"));
        Assert.That(menu.FindAll("#nav-group-advanced, [data-nav-group='advanced'], #nav-group-advanced-raw"), Is.Empty);
        Assert.That(menu.FindAll(".hn-nav-group__name").Select(n => n.TextContent.Trim()), Has.None.EqualTo("Advanced"));
        Assert.That(menu.FindAll("a[href^='edit-config'], .hn-nav-raw"), Is.Empty);
    }

    /// <summary>
    /// Former Advanced catalog pages live in their System group, and all 37 raw data editors are hidden by default
    /// until the admin flips "Show advanced tools" ON, at which point they appear under "Advanced: raw data" with
    /// eight area sub-headings.
    /// </summary>
    [Test]
    public void FormerAdvancedPagesAndRawEditorsAreInTheirGroups()
    {
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Has.None.EqualTo("advanced"));
        foreach (var (route, group) in MovedPages)
        {
            Assert.That(AdminNavCatalog.FindGroupOf(route)?.Id, Is.EqualTo(group), route);
        }

        using var context = CreateContext(loaded: true, AllPolicies);
        var uiPrefs = new AdminUserUiPreferencesService();
        context.Services.AddSingleton(uiPrefs);
        var menu = RenderLoaded(context);
        OpenAllGroups(menu);

        // Logging Levels only exists inside the HNMO host, which the test host is not.
        foreach (var (route, group) in MovedPages.Where(p => AdminNavAccess.ExistsHere(p.Route, networkAnalyzerAvailable: true)))
        {
            Assert.That(menu.Find($"#nav-group-items-{group}").QuerySelectorAll($"a[href='{route}']"), Has.Length.EqualTo(1), route);
        }

        // Hidden by default: zero raw editors in any group.
        Assert.That(menu.FindAll(".hn-nav-raw a[href^='edit-config']"), Is.Empty);
        Assert.That(menu.FindAll("#nav-group-advanced-raw"), Is.Empty);

        // Toggle ON for this admin -> "Advanced: raw data" renders with all 8 sub-headings and all 37 editors.
        menu.Find("#nav-show-advanced-tools").Change(true);
        menu.WaitForState(() => menu.FindAll("#nav-group-advanced-raw").Count == 1, TimeSpan.FromSeconds(5));
        OpenAllGroups(menu);

        var advancedGroup = menu.Find("#nav-group-items-advanced-raw");
        var expectedEditors = new Dictionary<string, string[]>
        {
            ["players"] = ["HNMO.DataModel.Entities.LetterBody", "HNMO.DataModel.Entities.CrywolfData"],
            ["shops"] = ["HNMO.DataModel.Configuration.CashShopConfiguration"],
            ["events"] = ["HNMO.DataModel.Configuration.MiniGameDefinition", "HNMO.DataModel.Configuration.CastleSiegeConfiguration"],
            ["rules"] = ["/hide-collections", "HNMO.DataModel.Configuration.DuelConfiguration"],
            ["items"] = ["HNMO.DataModel.Configuration.Items.ItemDefinition/", "HNMO.DataModel.Configuration.DropItemGroup"],
            ["skills"] = ["HNMO.DataModel.Configuration.Skill"],
            ["world"] = ["HNMO.DataModel.Configuration.GameMapDefinition", "HNMO.DataModel.Configuration.MonsterDefinition"],
            ["system"] = ["HNMO.DataModel.Configuration.SystemConfiguration", "HNMO.DataModel.Configuration.GameClientDefinition"],
        };
        var allEditors = advancedGroup.QuerySelectorAll(".hn-nav-raw a[href^='edit-config']")
            .Select(a => a.GetAttribute("href") ?? string.Empty).ToList();
        foreach (var (area, hrefs) in expectedEditors)
        {
            Assert.That(advancedGroup.QuerySelectorAll($"#nav-raw-editors-{area}"), Has.Length.EqualTo(1), area);
            foreach (var href in hrefs)
            {
                Assert.That(allEditors.Any(e => e.Contains(href, StringComparison.Ordinal)), Is.True, $"{area}: {href}");
            }
        }

        // Each raw data editor is listed once in the whole menu, exclusively inside #nav-group-items-advanced-raw.
        Assert.That(allEditors, Is.Unique);
        Assert.That(allEditors, Has.Count.EqualTo(37));
        Assert.That(menu.FindAll(".hn-nav-raw a[href]"), Has.Count.EqualTo(37));
    }

    /// <summary>A raw data editor (or an item opened from its grid) opens the group which lists it.</summary>
    [Test]
    public void ARawEditorOpensItsGroup()
    {
        var groups = AdminNavCatalog.Groups.Select(g => g.Id).ToList();
        var rawAreas = ConfigNavMenu.RawEditorAreas.Select(a => a.AreaId).ToList();
        var id = Guid.NewGuid();
        Assert.That(ConfigNavMenu.GroupOf("edit-config-grid/hnmo.datamodel.entities.letterbody", groups, id), Is.EqualTo("players"));
        Assert.That(ConfigNavMenu.GroupOf("edit-config-grid/hnmo.datamodel.entities.character", groups, id), Is.Null);
        Assert.That(ConfigNavMenu.GroupOf("edit-config/hnmo.datamodel.configuration.items.itemdefinition/" + Guid.NewGuid(), groups, id), Is.EqualTo("items"));
        Assert.That(ConfigNavMenu.GroupOf($"edit-config/hnmo.datamodel.configuration.gameconfiguration/{id}/hide-collections", groups, id), Is.EqualTo("rules"));
        Assert.That(ConfigNavMenu.GroupOf("edit-config/hnmo.datamodel.configuration.gameconfiguration", groups, id), Is.EqualTo("system"));
        Assert.That(ConfigNavMenu.GroupOf("edit-config-grid/hnmo.datamodel.configuration.skill", rawAreas, id), Is.EqualTo("skills"));
        Assert.That(ConfigNavMenu.GroupOf("accounts", groups, id), Is.Null);
    }

    /// <summary>
    /// The Recent list, the Basic/All switch and the System and Inspect dropdowns are gone (#506 Phase 2, "Remove").
    /// Their pages are in the groups: team and API keys under Admin profile, the developer pages under System.
    /// </summary>
    [Test]
    public void RecentBasicAllAndTheSystemAndInspectDropdownsAreGone()
    {
        using var context = CreateContext(loaded: true, AllPolicies);
        var menu = RenderLoaded(context);

        Assert.That(menu.FindAll("#nav-mode-basic, #nav-mode-advanced, .hn-nav-mode, #nav-recent"), Is.Empty);
        Assert.That(menu.Markup, Does.Not.Contain(">Recent<").And.Not.Contain("All pages"));

        // No dropdown at all: the raw data editors are plain links in the groups.
        OpenAllGroups(menu);
        Assert.That(menu.FindAll("li.dropdown, .dropdown-item"), Is.Empty);

        var teamAccess = menu.Find("#nav-group-items-team-access");
        foreach (var route in new[] { "team", "users", "api-keys", "account/security", "audit" })
        {
            Assert.That(teamAccess.QuerySelectorAll($"a[href='{route}']"), Has.Length.EqualTo(1), route);
        }

        var payments = menu.Find("#nav-group-items-payments-vip");
        foreach (var route in new[] { "bank-topups", "topup-milestones" })
        {
            Assert.That(payments.QuerySelectorAll($"a[href='{route}']"), Has.Length.EqualTo(1), route);
        }

        var system = menu.Find("#nav-group-items-system");
        foreach (var route in new[] { "setup", "network-analyzer", "config-captions", "create-game-server" })
        {
            Assert.That(system.QuerySelectorAll($"a[href='{route}']"), Has.Length.EqualTo(1), route);
        }

        // Skills & classes hides when raw editors are gated off; raw editors are inside Advanced: raw data when ON.
        Assert.That(menu.FindAll("#nav-group-items-skills"), Is.Empty);

        // Every page is linked once in the groups.
        var links = menu.FindAll(".hn-nav-group__items a.nav-link[href]")
            .Select(a => a.GetAttribute("href"))
            .Where(h => h is not null && !h.StartsWith("edit-", StringComparison.Ordinal))
            .ToList();
        Assert.That(links, Is.Unique);
    }

    /// <summary>
    /// The Dashboard group is open at first, the others open and close with a click on their heading.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task GroupsOpenAndCloseAsync()
    {
        using var context = CreateContext(loaded: true, AllPolicies);
        var menu = RenderLoaded(context);

        Assert.That(menu.Find("#nav-group-start-here").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(menu.FindAll("a[href='logged-in']"), Has.Count.EqualTo(1));
        Assert.That(menu.Find("#nav-group-players").GetAttribute("aria-expanded"), Is.EqualTo("false"));
        Assert.That(menu.FindAll("a[href='guilds']"), Is.Empty);

        await Click(menu, "#nav-group-players").ConfigureAwait(false);
        Assert.That(menu.Find("#nav-group-players").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(menu.FindAll("a[href='guilds']"), Has.Count.EqualTo(1));

        await Click(menu, "#nav-group-players").ConfigureAwait(false);
        Assert.That(menu.FindAll("a[href='guilds']"), Is.Empty);

        await Click(menu, "#nav-group-start-here").ConfigureAwait(false);
        Assert.That(menu.FindAll("a[href='logged-in']"), Is.Empty);
    }

    /// <summary>
    /// i128: the menu hides what a person can't use. Someone with only the Operator policy sees no
    /// Administrator page, but still the pages without a policy (their own 2FA page).
    /// </summary>
    [Test]
    public void PagesSomeoneCannotOpenAreHidden()
    {
        using var context = CreateContext(loaded: true, AdminPolicies.Operator);
        var menu = RenderLoaded(context);
        OpenAllGroups(menu);

        var routes = menu.FindAll(".hn-nav-group__items a.nav-link[href]").Select(a => a.GetAttribute("href") ?? string.Empty).ToList();
        Assert.That(routes, Does.Contain("account/security"));
        Assert.That(routes, Does.Not.Contain("users").And.Not.Contain("team").And.Not.Contain("setup"));
        foreach (var route in routes)
        {
            Assert.That(AdminNavAccess.PolicyFor(route), Is.Null.Or.EqualTo(AdminPolicies.Operator), route);
        }

        // The pages moved out of the former Advanced group stay hidden: they need the Administrator policy.
        foreach (var (route, _) in MovedPages)
        {
            Assert.That(AdminNavAccess.PolicyFor(route), Is.EqualTo(AdminPolicies.Administrator), route);
            Assert.That(routes, Does.Not.Contain(route), route);
        }

        // No raw data editors (nor the toggle switch): they need the Administrator policy.
        Assert.That(menu.FindAll("a[href^='edit-config'], .hn-nav-raw, [id^='nav-raw-editors'], #nav-show-advanced-tools, #nav-group-advanced-raw"), Is.Empty);
        Assert.That(menu.FindAll("li[data-nav-group='skills'], li[data-nav-group='advanced']"), Is.Empty);
    }

    /// <summary>
    /// i043: every menu entry carries its scope dot (shared, this season, or one season), and the legend under the
    /// menu explains the dots.
    /// </summary>
    [Test]
    public void EveryEntryHasAScopeDotAndTheMenuALegend()
    {
        using var context = CreateContext(loaded: true, AllPolicies);
        context.Services.AddSingleton(new AdminPanelSeason(HNMO.Interfaces.HnmoSeasonInstance.SeasonSix));
        var menu = RenderLoaded(context);
        OpenAllGroups(menu);

        var links = menu.FindAll(".hn-nav-group__items li.nav-item:not(.hn-nav-raw) > a.nav-link");
        Assert.That(links, Is.Not.Empty);
        foreach (var link in links)
        {
            var route = link.GetAttribute("href") ?? string.Empty;
            if (route.StartsWith("/grafana", StringComparison.Ordinal))
            {
                continue; // the log explorer link, not a page of the panel
            }

            var entry = AdminNavCatalog.FindByRoute(route);
            Assert.That(entry, Is.Not.Null, route);
            var dot = link.QuerySelector(".hn-scope-dot");
            Assert.That(dot, Is.Not.Null, route);
            Assert.That(dot!.GetAttribute("data-scope"), Is.EqualTo(AdminNavScopeBadge.For(entry!).Kind), route);
        }

        Assert.That(menu.Find("a.nav-link[href='accounts'] .hn-scope-dot").GetAttribute("data-scope"), Is.EqualTo("shared"));
        Assert.That(menu.Find("a.nav-link[href='guilds'] .hn-scope-dot").GetAttribute("data-scope"), Is.EqualTo("season"));
        Assert.That(menu.Find("a.nav-link[href='s9-events'] .hn-scope-dot").GetAttribute("data-scope"), Is.EqualTo("s9"));
        var legend = menu.Find("#nav-scope-legend").TextContent;
        Assert.That(legend, Does.Contain("Shared · all seasons").And.Contain("This season only").And.Contain("Season 9 only"));
    }

    /// <summary>
    /// i043: a page whose game feature runs in some seasons only is left out of the other seasons' menus
    /// (Arena only in the Arena, Season 9 systems only in Season 9, Mount Chain never in the Arena); the Season 9
    /// events, which a switch can let run elsewhere, stay with their "Season 9 only" badge.
    /// </summary>
    /// <param name="season">The season of the panel.</param>
    /// <param name="shown">The season pages the menu shows.</param>
    /// <param name="hidden">The season pages the menu leaves out.</param>
    [TestCase("s6", new[] { "s9-events", "mounts" }, new[] { "arena", "s9-systems" })]
    [TestCase("s9", new[] { "s9-events", "mounts", "s9-systems" }, new[] { "arena" })]
    [TestCase("arena", new[] { "s9-events", "arena" }, new[] { "mounts", "s9-systems" })]
    public void PagesForOtherSeasonsAreHidden(string season, string[] shown, string[] hidden)
    {
        using var context = CreateContext(loaded: true, AllPolicies);
        context.Services.AddSingleton(new AdminPanelSeason(season));
        var menu = RenderLoaded(context);
        OpenAllGroups(menu);

        var routes = menu.FindAll(".hn-nav-group__items a.nav-link[href]").Select(a => a.GetAttribute("href") ?? string.Empty).ToList();
        Assert.That(routes, Is.SupersetOf(shown));
        foreach (var route in hidden)
        {
            Assert.That(routes, Does.Not.Contain(route), route);
        }
    }

    /// <summary>
    /// Tests that the menu does not throw when its background loading finishes after the
    /// services of the connection were disposed.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task BackgroundLoadingAfterServicesAreDisposedDoesNotThrowAsync()
    {
        var canConnect = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canConnectStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var context = CreateContext(loaded: false, AdminPolicies.Administrator);
        Mock.Get(context.Services.GetRequiredService<IMigratableDatabaseContextProvider>())
            .Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                canConnectStarted.TrySetResult();
                return canConnect.Task;
            });

        var menu = context.Render<NavMenu>();
        Assert.That(await Task.WhenAny(canConnectStarted.Task, Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false), Is.SameAs(canConnectStarted.Task));

        context.Services.Dispose();
        canConnect.SetResult(false);

        // Toggling the menu runs on the same dispatcher after the background loading finished.
        Assert.DoesNotThrowAsync(() => menu.Find("button.navbar-toggler").ClickAsync());
    }

    private static IRenderedComponent<NavMenu> RenderLoaded(BunitContext context)
    {
        var menu = context.Render<NavMenu>();
        // Loaded: the full menu (Players only shows with a game configuration), no Loading or Setup link.
        menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(30));
        return menu;
    }

    /// <summary>
    /// Clicks an element. The background update check of the menu may render it between finding the element
    /// and clicking it; the click is then tried again on the new render.
    /// </summary>
    private static async Task Click(IRenderedComponent<NavMenu> menu, string selector)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await menu.Find(selector).ClickAsync().ConfigureAwait(false);
                return;
            }
            catch (Bunit.Rendering.UnknownEventHandlerIdException) when (attempt < 10)
            {
                await Task.Delay(20).ConfigureAwait(false);
            }
        }
    }

    private static void OpenAllGroups(IRenderedComponent<NavMenu> menu)
    {
        const string closed = ".hn-nav-group__toggle[aria-expanded='false']";
        while (menu.FindAll(closed).Count > 0)
        {
            Click(menu, closed).GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// The live page starts with the whole menu the first draw showed, not with "Loading…" (owner, 23 Dec 2026: a season
    /// change flickered).
    /// </summary>
    [Test]
    public void TheLivePageStartsWithTheMenuOfTheFirstDraw()
    {
        var store = new HNMO.Web.AdminPanel.Services.FirstDraw();
        string? key = null;
        using (var first = CreateContext(true, AdminPolicies.Administrator, AdminPolicies.Viewer))
        {
            first.Services.AddSingleton(store);
            var page = first.AddBunitPersistentComponentState();
            var menu = first.Render<NavMenu>();
            menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(30));
            page.TriggerOnPersisting();

            // The menu may still be drawing on another thread; the values are then taken right after it.
            Assert.That(() => page.TryTake("first-draw-menu", out key), Is.True.After(10000, 20));
        }

        // The live page's database never answers here: what it shows can only come from the first draw.
        using var live = CreateContext(false, AdminPolicies.Administrator, AdminPolicies.Viewer);
        live.Services.AddSingleton(store);
        live.AddBunitPersistentComponentState().Persist("first-draw-menu", key);
        var liveMenu = live.Render<NavMenu>();
        Assert.That(liveMenu.Markup, Does.Not.Contain(HNMO.Web.AdminPanel.Properties.Resources.Loading));
        Assert.That(liveMenu.FindAll("#nav-group-players"), Is.Not.Empty);
    }

    private static BunitContext CreateContext(bool loaded, params string[] policies)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(policies);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(loaded);
        if (loaded)
        {
            var configurationContext = new Mock<IConfigurationContext>();
            configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
            contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);
        }

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);

        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton<IPacketCaptureService>(new TestCaptureService());
        return context;
    }

    /// <summary>
    /// Verifies that <c>cross-host-arena</c> is hidden from both menu visibility and search by default
    /// when the Hub switch <c>crossHostArena</c> is off.
    /// </summary>
    [Test]
    public void CrossHostArena_HiddenFromMenuAndSearch_WhenHubSwitchIsOff()
    {
        var entry = AdminNavCatalog.FindByRoute("cross-host-arena");
        Assert.That(entry, Is.Not.Null);
        Assert.That(
            HNMO.GameLogic.FeatureGateCatalog.TryGetFeatureIdForRoute("cross-host-arena", out var featureId, out _),
            Is.True);
        Assert.That(featureId, Is.EqualTo("crossHostArena"));
        Assert.That(HNMO.GameLogic.HubFeatureGate.DefaultOffFeatureIds, Does.Contain("crossHostArena"));

        var policySet = new System.Collections.Generic.HashSet<string>(AllPolicies, System.StringComparer.Ordinal);
        var gate = HNMO.GameLogic.HubFeatureGate.Default;
        Assert.That(
            AdminNavAccess.IsVisible(entry!, policySet, networkAnalyzerAvailable: false, "s6"),
            Is.False,
            $"IsRouteAllowed={gate.IsRouteAllowed("cross-host-arena")}, Resolve={gate.ResolveRouteFeatureId("cross-host-arena")}, IsFeatureAllowed={gate.IsFeatureAllowed("crossHostArena")}, NeedsGoogle={AdminNavAccess.NeedsGoogleAccount("cross-host-arena", null)}");

        var searchHits = AdminNavCatalog.Search(
            "Cross-Host",
            10,
            e => AdminNavAccess.IsVisible(e, policySet, networkAnalyzerAvailable: false, "s6"));
        Assert.That(searchHits.Any(e => e.Route == "cross-host-arena"), Is.False);
    }
}
