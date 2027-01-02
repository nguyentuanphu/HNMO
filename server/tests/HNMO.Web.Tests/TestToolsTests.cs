// <copyright file="TestToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using AdminResources = HNMO.Web.AdminPanel.Properties.Resources;

/// <summary>
/// The test tools (#506 Phase 2, i048): the simulated bank top-ups, test coin packages and Stripe test cards are
/// shown only in the test mode, under a clearly marked "Test tools" heading; the developer pages that the mock had under
/// Advanced stay in System, Administrator only, under their own sub-heading (no Advanced group).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TestToolsTests
{
    private CultureInfo _previousCulture = null!;
    private bool _previousTestTools;
    private DirectoryInfo _directory = null!;

    /// <summary>English, no test mode, an empty state folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        this._directory = Directory.CreateTempSubdirectory();
    }

    /// <summary>Restores the culture and the test mode.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        this._directory.Delete(recursive: true);
    }

    /// <summary>The Stripe page is hidden and unopenable across all 4 realms unless test mode is enabled.</summary>
    [Test]
    public void StripeIsInTheMenuOnlyInTestMode()
    {
        var admin = new HashSet<string> { AdminPolicies.Administrator, AdminPolicies.CashShop, AdminPolicies.Operator };
        var stripe = AdminNavCatalog.FindByRoute("stripe")!;
        string[] realms = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

        foreach (var realm in realms)
        {
            Assert.That(AdminNavAccess.IsVisible(stripe, admin, false, realm), Is.False, realm);
        }

        Assert.That(AdminNavAccess.CanOpen("stripe", admin), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("stripe", admin), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("/stripe?tab=test", admin), Is.False);
        Assert.That(AdminNavAccess.ExistsHere("stripe", false), Is.False);

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        foreach (var realm in realms)
        {
            Assert.That(AdminNavAccess.IsVisible(stripe, admin, false, realm), Is.True, realm);
        }

        Assert.That(AdminNavAccess.CanOpen("stripe", admin), Is.True);
        Assert.That(AdminNavAccess.CanOpenUrl("stripe", admin), Is.True);
        Assert.That(AdminNavAccess.ExistsHere("stripe", false), Is.True);
    }

    /// <summary>On a normal host (or whenever test mode is incomplete), Top-up milestones and /stripe hide all Stripe test UI.</summary>
    /// <param name="culture">The UI language.</param>
    /// <param name="notFoundTitle">Expected generic Not Found heading.</param>
    [TestCase("en", "Not Found")]
    [TestCase("vi", "Không tìm thấy")]
    public void NormalHostSeesNoTestPanels(string culture, string notFoundTitle)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var prevAdminCulture = AdminResources.Culture;
        AdminResources.Culture = CultureInfo.GetCultureInfo(culture);
        try
        {
            using var context = this.CreateContext(demo: false);
            var panel = context.Render<TestTopUpSettingsPanel>();
            Assert.That(panel.Markup.Trim(), Is.Empty);

            var stripe = context.Render<StripeSettings>();
            Assert.That(stripe.Find("h1").TextContent, Is.EqualTo(notFoundTitle));
            Assert.That(stripe.FindAll("#admin-page-unavailable"), Has.Count.EqualTo(1));
            Assert.That(stripe.FindAll("#stripe-settings, #test-stripe-on, #stripe-test-only"), Is.Empty);
            Assert.That(stripe.Markup, Does.Not.Contain("Stripe").IgnoreCase);

            // Fail-closed if AreTestToolsAvailable is false even when demo store is present.
            using var storeOnlyContext = this.CreateContext(demo: true);
            var storeOnlyStripe = storeOnlyContext.Render<StripeSettings>();
            Assert.That(storeOnlyStripe.FindAll("#admin-page-unavailable"), Has.Count.EqualTo(1));
            Assert.That(storeOnlyStripe.Markup, Does.Not.Contain("Stripe").IgnoreCase);

            // Fail-closed if AreTestToolsAvailable is true without an active demo store.
            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var envOnlyStripe = context.Render<StripeSettings>();
            Assert.That(envOnlyStripe.FindAll("#admin-page-unavailable"), Has.Count.EqualTo(1));
            Assert.That(envOnlyStripe.Markup, Does.Not.Contain("Stripe").IgnoreCase);
        }
        finally
        {
            AdminResources.Culture = prevAdminCulture;
        }
    }

    /// <summary>In the test mode, the panels are there, folded under "Test tools".</summary>
    /// <param name="culture">The language.</param>
    /// <param name="heading">The heading of the test tools.</param>
    [TestCase("en", "Test tools (test mode only)")]
    [TestCase("vi", "Công cụ thử nghiệm (chỉ ở chế độ thử)")]
    public void TestModeShowsTheTestTools(string culture, string heading)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        using var context = this.CreateContext(demo: true);
        var panel = context.Render<TestTopUpSettingsPanel>();
        Assert.That(panel.Find("#test-tools > summary").TextContent, Is.EqualTo(heading));
        Assert.That(panel.FindAll("#test-tools #test-topup-settings #test-bank-on"), Has.Count.EqualTo(1));
        Assert.That(panel.FindAll("#test-stripe-moved a[href='stripe']"), Has.Count.EqualTo(1));

        var stripe = context.Render<StripeSettings>();
        Assert.That(stripe.Find("#stripe-settings > summary").TextContent, Is.EqualTo(heading));
        Assert.That(stripe.FindComponents<TestStripeSettingsPanel>(), Has.Count.EqualTo(1));
        Assert.That(stripe.FindAll("#stripe-test-only, #admin-page-unavailable"), Is.Empty);
    }

    /// <summary>PaymentsOverview omits the Stripe test-card mention unless test tools are enabled.</summary>
    /// <param name="culture">The language.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void PaymentsOverviewHidesStripeMentionUnlessTestModeIsOn(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var file = Path.Combine(this._directory.FullName, "payments.json");
        var store = BankTopUpPendingStore.Open(file);

        AdminPanelEnvironment.AreTestToolsAvailable = false;
        using (var offCtx = new BunitContext())
        {
            offCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            var offPage = offCtx.Render<PaymentsOverview>(p => p.Add(c => c.Store, store));
            Assert.That(offPage.Find("#payments-other-methods").TextContent, Does.Not.Contain("Stripe").IgnoreCase);
            Assert.That(offPage.Find("#payments-other-methods a[href='server-plan']"), Is.Not.Null);
        }

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        using (var onCtx = new BunitContext())
        {
            onCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            var onPage = onCtx.Render<PaymentsOverview>(p => p.Add(c => c.Store, store));
            Assert.That(onPage.Find("#payments-other-methods").TextContent, Does.Contain("Stripe"));
        }
    }

    /// <summary>MainLayout hides test-tool chips in #related-pages-bar and suppresses Stripe nav chrome when test mode is off.</summary>
    [Test]
    public void MainLayoutHidesTestToolRelatedLinksWhenOffAndShowsWhenOn()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        using var offCtx = CreateMainLayoutContext();
        var offNav = offCtx.Services.GetRequiredService<NavigationManager>();
        offNav.NavigateTo("/bots");
        var botsOff = offCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        Assert.That(botsOff.FindAll("#related-pages-bar a[href='test-tools']"), Is.Empty);

        offNav.NavigateTo("/stripe");
        var stripeOff = offCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        Assert.That(stripeOff.FindAll("#page-scope-badge"), Is.Empty);
        Assert.That(stripeOff.FindAll("#related-pages-bar"), Is.Empty);

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        using var onCtx = CreateMainLayoutContext();
        var onNav = onCtx.Services.GetRequiredService<NavigationManager>();
        onNav.NavigateTo("/test-tools");
        var testToolsOn = onCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        Assert.That(testToolsOn.FindAll("#related-pages-bar a[href='stripe']"), Has.Count.EqualTo(1));
    }

    /// <summary>LoginDisplay.BuildSections builds sections from the real AdminNavCatalog without throwing.</summary>
    [Test]
    public void LoginDisplayBuildSections_UsesRealCatalog()
    {
        var sections = LoginDisplay.BuildSections(_ => true);
        Assert.That(sections.Select(s => s.Name), Is.EqualTo(new[]
        {
            "Identity & Website",
            "Connection & Server",
            "Payments & VIP",
            "Team & Access",
        }));
        var expectedCount = LoginDisplay.ProfileGroupIds
            .Sum(id => AdminNavCatalog.Groups.Single(g => g.Id == id).Entries.Count);
        Assert.That(sections.Sum(s => s.Entries.Count), Is.EqualTo(expectedCount));
    }

    /// <summary>LoginDisplay profile menu and ConfigurationSearch hide Stripe when test mode is off and show it when on.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task LoginDisplayAndSearchHideStripeUnlessTestModeIsOnAsync()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        await AssertProfileAndSearchAsync(expectStripe: false).ConfigureAwait(false);

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        await AssertProfileAndSearchAsync(expectStripe: true).ConfigureAwait(false);
    }

    /// <summary>
    /// The developer pages stay in System under "Developer tools", every one for Administrators only, and there is no
    /// Advanced group.
    /// </summary>
    [Test]
    public void DeveloperPagesAreAdministratorOnlyInSystem()
    {
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Does.Not.Contain("advanced"));
        var system = AdminNavCatalog.Groups.Single(g => g.Id == "system").Entries.ToList();
        var start = system.FindIndex(e => e.SectionEn == "Developer tools");
        Assert.That(start, Is.GreaterThan(0));
        Assert.That(system[start].SectionVi, Is.EqualTo("Công cụ nhà phát triển"));
        var developer = system.Skip(start).Select(e => e.Route).ToList();
        Assert.That(developer, Is.EqualTo(new[] { "setup", "logging-configuration", "network-analyzer", "config-captions", "create-game-server", "create-connect-server" }));
        foreach (var route in developer)
        {
            Assert.That(AdminNavAccess.PolicyFor(route), Is.EqualTo(AdminPolicies.Administrator), route);
        }
    }

    private BunitContext CreateContext(bool demo)
    {
        var context = new BunitContext();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        var state = HnmoStateStore.Open(Path.Combine(this._directory.FullName, HnmoStateStore.StateFileName))!;
        context.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = demo }));
        return context;
    }

    private static async Task AssertProfileAndSearchAsync(bool expectStripe)
    {
        using var profileCtx = new BunitContext();
        profileCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = profileCtx.AddAuthorization();
        auth.SetAuthorized("host");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);
        profileCtx.Services.AddSingleton(new AdminAuthenticationStateProvider(NullLoggerFactory.Instance, null!));

        var profile = profileCtx.Render<LoginDisplay>();
        await profile.Find("#profile-menu-button").ClickAsync().ConfigureAwait(false);
        var menu = profile.Find("#profile-menu-items");
        Assert.That(menu.QuerySelectorAll("a[href='stripe']"), Has.Length.EqualTo(expectStripe ? 1 : 0));

        using var searchCtx = new BunitContext();
        searchCtx.JSInterop.Mode = JSRuntimeMode.Loose;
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

        searchCtx.Services.AddSingleton(cache);
        searchCtx.Services.AddSingleton(setupService);
        searchCtx.Services.AddSingleton<NavigationHistory>();
        searchCtx.Services.AddSingleton<ILogger<ConfigurationSearch>>(NullLogger<ConfigurationSearch>.Instance);
        searchCtx.AddAdministratorAuthorization();
        searchCtx.Renderer.SetRendererInfo(new RendererInfo("Server", true));

        var search = searchCtx.Render<ConfigurationSearch>();
        search.WaitForAssertion(() => search.Find("#admin-global-search-input").Focus(), TimeSpan.FromSeconds(5));
        search.WaitForAssertion(() => search.Find("#admin-global-search-input").Input("Stripe"), TimeSpan.FromSeconds(5));
        if (expectStripe)
        {
            search.WaitForState(() => search.FindAll(".configuration-search__result").Count > 0, TimeSpan.FromSeconds(5));
            Assert.That(search.Markup, Does.Contain("Stripe card payments"));
        }
        else
        {
            Assert.That(search.Markup, Does.Not.Contain("Stripe card payments"));
        }
    }

    private static BunitContext CreateMainLayoutContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = context.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);
        context.Services.AddLogging();
        context.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions { RequireTwoFactor = false }));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton<LoadingOverlayService>();
        context.Services.AddSingleton(Mock.Of<IJSRuntime>());
        context.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        context.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        context.Services.AddSingleton(serverProvider.Object);
        context.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        context.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        context.Services.AddSingleton(new HttpClient());
        context.Services.AddSingleton<AdminNavigationPreferences>();
        context.Services.AddSingleton(HubFeatureGate.Default);
        context.ComponentFactories.AddStub<NavMenu>();
        context.ComponentFactories.AddStub<SeasonSwitcher>();
        context.ComponentFactories.AddStub<ConfigurationSearch>();
        context.ComponentFactories.AddStub<LanguageSwitch>();
        context.ComponentFactories.AddStub<LoginDisplay>();
        context.ComponentFactories.AddStub<CreationPanel>();
        context.ComponentFactories.AddStub<HostClock>();
        context.ComponentFactories.AddStub<ThemeSelector>();
        context.ComponentFactories.AddStub<BreadcrumbNavigation>();
        context.ComponentFactories.AddStub<HostUpdateBanner>();
        context.ComponentFactories.AddStub<GoogleNoticeBanner>();
        context.ComponentFactories.AddStub<ToastContainer>();
        context.ComponentFactories.AddStub<ModalContainer>();
        context.ComponentFactories.AddStub<ModalLoadingIndicator>();
        context.ComponentFactories.AddStub<PageHelp>();
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }
}
