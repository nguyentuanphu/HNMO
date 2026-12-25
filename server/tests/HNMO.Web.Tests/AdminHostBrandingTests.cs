// <copyright file="AdminHostBrandingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Regression tests verifying U4 (NOW scope): Admin Panel document and page titles use the configured host brand
/// name instead of hardcoded <c>HNMO</c>, while <c>Powered by HNMO</c> and the host-operated disclaimer always stay visible.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminHostBrandingTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Forces English UI culture for predictable assertions.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the previous UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
    }

    /// <summary><see cref="App"/> renders the configured host name in the SSR <c>&lt;title&gt;</c> tag.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AppDocumentTitleUsesConfiguredHostNameInsteadOfHardcodedHnmoAsync()
    {
        var persistence = await CreatePersistenceWithHostNameAsync("Valkyrie MU").ConfigureAwait(false);
        using var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ui.ComponentFactories.AddStub<ResourcePreloader>();
        ui.ComponentFactories.AddStub<ImportMap>();
        ui.ComponentFactories.AddStub<HeadOutlet>();
        ui.ComponentFactories.AddStub<Routes>();
        ui.ComponentFactories.AddStub<ReconnectModal>();

        var httpContext = new DefaultHttpContext();
        var cut = ui.Render<CascadingValue<HttpContext?>>(p => p
            .Add(x => x.Value, httpContext)
            .AddChildContent<App>());

        var title = cut.Find("title").TextContent;
        Assert.That(title, Does.Contain("Valkyrie MU"));
        Assert.That(title, Does.Not.Contain("HNMO"));
    }

    /// <summary>Dashboard (<see cref="HNMO.Web.AdminPanel.Pages.Index"/>), <see cref="CashShopCatalog"/>, and <see cref="Login"/> render configured host names in <c>&lt;PageTitle&gt;</c>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task PageTitlesUseConfiguredHostNameAndFallBackWhenEmptyAsync()
    {
        var customPersistence = await CreatePersistenceWithHostNameAsync("Valkyrie MU").ConfigureAwait(false);

        using (var ui = CreatePageTestContext(customPersistence))
        {
            var cashShopCut = ui.Render(RenderWithHeadOutlet<CashShopCatalog>());
            cashShopCut.WaitForAssertion(() => Assert.That(cashShopCut.Find("title").TextContent, Does.Contain("Valkyrie MU")), TimeSpan.FromSeconds(5));
            Assert.That(cashShopCut.Find("title").TextContent, Does.Not.Contain("HNMO"));
        }

        using (var ui = CreatePageTestContext(customPersistence))
        {
            var indexCut = ui.Render(RenderWithHeadOutlet<HNMO.Web.AdminPanel.Pages.Index>());
            indexCut.WaitForAssertion(() => Assert.That(indexCut.Find("title").TextContent, Does.Contain("Valkyrie MU")), TimeSpan.FromSeconds(5));
            Assert.That(indexCut.Find("title").TextContent, Does.Not.Contain("HNMO"));
        }

        using (var ui = CreatePageTestContext(customPersistence))
        {
            var botsCut = ui.Render(RenderWithHeadOutlet<BotsSettings>());
            botsCut.WaitForAssertion(() => Assert.That(botsCut.Find("title").TextContent, Does.Contain("Valkyrie MU")), TimeSpan.FromSeconds(5));
            Assert.That(botsCut.Find("title").TextContent, Does.Not.Contain("HNMO"));
        }

        // Fallback when GameNameConfiguration is empty/not set must still avoid hardcoded "HNMO AdminPanel" / "HNMO:".
        var fallbackPersistence = await CreatePersistenceWithHostNameAsync(string.Empty).ConfigureAwait(false);
        using (var fallbackUi = CreatePageTestContext(fallbackPersistence))
        {
            var indexCut = fallbackUi.Render(RenderWithHeadOutlet<HNMO.Web.AdminPanel.Pages.Index>());
            indexCut.WaitForAssertion(
                () => Assert.That(indexCut.Find("title").TextContent, Does.Contain(GameNameConfiguration.DefaultName)),
                TimeSpan.FromSeconds(5));
            Assert.That(indexCut.Find("title").TextContent, Does.Not.Contain("HNMO"));
        }
    }

    /// <summary>Custom host branding never hides <c>Powered by HNMO, developed by HenryN</c> or the host-operated software disclaimer.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FooterAndLoginLayoutKeepPoweredByHnmoAndDisclaimerWithCustomHostBrandingAsync()
    {
        var persistence = await CreatePersistenceWithHostNameAsync("Valkyrie MU").ConfigureAwait(false);

        using var enCtx = CreateLayoutContext(persistence);
        var enLayout = enCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var enFooter = enLayout.Find("#admin-footer").TextContent;
        Assert.That(enFooter, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(enFooter, Does.Contain("developed by HenryN"));
        Assert.That(enFooter, Does.Contain("HNMO"));
        Assert.That(enFooter, Does.Contain("HNMO Developments only develops the software; this server is run by its host."));

        var loginLayout = enCtx.Render<LoginLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        Assert.That(loginLayout.Find("h1").TextContent.Trim(), Is.EqualTo("Valkyrie MU"));
        Assert.That(loginLayout.Markup, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(loginLayout.Markup, Does.Contain("developed by HenryN"));
        Assert.That(loginLayout.Markup, Does.Contain("HNMO"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi");
        using var viCtx = CreateLayoutContext(persistence);
        var viLayout = viCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var viFooter = viLayout.Find("#admin-footer").TextContent;
        Assert.That(viFooter, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(viFooter, Does.Contain("phát triển bởi HenryN"));
        Assert.That(viFooter, Does.Contain("HNMO"));
        Assert.That(viFooter, Does.Contain("HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành."));

        var viLoginLayout = viCtx.Render<LoginLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        Assert.That(viLoginLayout.Find("h1").TextContent.Trim(), Is.EqualTo("Valkyrie MU"));
        Assert.That(viLoginLayout.Markup, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(viLoginLayout.Markup, Does.Contain("phát triển bởi HenryN"));
        Assert.That(viLoginLayout.Markup, Does.Contain("HNMO"));
    }

    /// <summary>
    /// Hostile host names containing <c>&lt;script&gt;</c>, ASCII control chars, bidi controls, and 200-char payloads
    /// are HTML-escaped, stripped of control/bidi characters, and length-bounded across titles, layouts, and footer.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HostileHostNameIsSanitizedBoundedAndEscapedInTitleAndFooterAsync()
    {
        var hostile = $"<script>alert(1)</script>\u0001\u0007\u202E\u2066{new string('X', 200)}";
        var persistence = await CreatePersistenceWithHostNameAsync(hostile).ConfigureAwait(false);

        using var ui = CreatePageTestContext(persistence);
        var pageCut = ui.Render(RenderWithHeadOutlet<CashShopCatalog>());
        pageCut.WaitForAssertion(() => Assert.That(pageCut.Find("title").TextContent, Does.Contain("<script>alert(1)</script>")), TimeSpan.FromSeconds(5));
        var pageTitle = pageCut.Find("title").TextContent;
        AssertSanitizedBoundedHostSegment(pageTitle);
        Assert.That(pageCut.FindAll("script"), Is.Empty);

        using var appUi = new BunitContext();
        appUi.JSInterop.Mode = JSRuntimeMode.Loose;
        appUi.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        appUi.ComponentFactories.AddStub<ResourcePreloader>();
        appUi.ComponentFactories.AddStub<ImportMap>();
        appUi.ComponentFactories.AddStub<HeadOutlet>();
        appUi.ComponentFactories.AddStub<Routes>();
        appUi.ComponentFactories.AddStub<ReconnectModal>();
        var appCut = appUi.Render<CascadingValue<HttpContext?>>(p => p
            .Add(x => x.Value, new DefaultHttpContext())
            .AddChildContent<App>());
        var appTitle = appCut.Find("title").TextContent;
        AssertSanitizedBoundedHostSegment(appTitle);
        Assert.That(appCut.Markup, Does.Not.Contain("<script>alert(1)</script>"));

        using var layoutUi = CreateLayoutContext(persistence);
        var mainLayout = layoutUi.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var footer = mainLayout.Find("#admin-footer").TextContent;
        Assert.That(footer, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(footer, Does.Contain("HNMO Developments only develops the software; this server is run by its host."));
        Assert.That(footer, Does.Not.Contain("<script>"));

        var loginLayout = layoutUi.Render<LoginLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var loginHeading = loginLayout.Find("h1").TextContent.Trim();
        AssertSanitizedBoundedHostSegment(loginHeading);
        Assert.That(loginHeading.Length, Is.LessThanOrEqualTo(60));
        Assert.That(loginLayout.FindAll("script"), Is.Empty);
        Assert.That(loginLayout.Markup, Does.Not.Contain("<script>alert(1)</script>"));
        Assert.That(loginLayout.Markup, Does.Contain("Powered by HNMO, developed by HenryN"));
    }

    /// <summary>
    /// <see cref="AdminHostBranding.ResolveHostNameAsync"/> caches the read per persistence provider instead of
    /// querying the database on every page render, and invalidates immediately when branding is saved.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ResolveHostNameAsyncCachesReadsAndInvalidatesOnBrandingSaveAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = inner.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Original MU" });
            gameConfig.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var counting = new CountingPersistenceContextProvider(inner);
        var services = new ServiceCollection();
        services.AddSingleton<IPersistenceContextProvider>(counting);
        using var provider = services.BuildServiceProvider();

        Assert.That(await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false), Is.EqualTo("Original MU"));
        var readsAfterFirst = counting.PlugInReadCount;
        Assert.That(readsAfterFirst, Is.GreaterThan(0));
        Assert.That(await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false), Is.EqualTo("Original MU"));
        Assert.That(await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false), Is.EqualTo("Original MU"));
        Assert.That(counting.PlugInReadCount, Is.EqualTo(readsAfterFirst), "Repeated branding resolution must hit cache instead of DB.");

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var pluginManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(
            counting,
            dataSource.Object,
            pluginManager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        var updated = new GameNameConfiguration { Name = "Citadel MU" };
        var cfg = new PlugInConfiguration();
        cfg.SetConfiguration(updated, null);
        var json = cfg.CustomConfiguration ?? "{}";
        var id = typeof(GameNamePlugIn).GUID;
        var preview = await writes.ReplaceFromPanelAsync(id, updated, json, false, null, default).ConfigureAwait(false);
        var token = preview["confirmationToken"]!.GetValue<string>();
        await writes.ReplaceFromPanelAsync(id, updated, json, true, token, default).ConfigureAwait(false);
        var readsAfterSave = counting.PlugInReadCount;

        Assert.That(await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false), Is.EqualTo("Citadel MU"));
        var readsAfterInvalidate = counting.PlugInReadCount;
        Assert.That(readsAfterInvalidate, Is.EqualTo(readsAfterSave + readsAfterFirst), "Cache should refresh once after GameNamePlugIn save.");
        Assert.That(await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false), Is.EqualTo("Citadel MU"));
        Assert.That(counting.PlugInReadCount, Is.EqualTo(readsAfterInvalidate), "Subsequent reads should hit refreshed cache.");
    }

    /// <summary>Verifies <c>#hnmo-dev-credit</c> uses theme tokens rather than hardcoded dark colors so light mode stays high contrast.</summary>
    [Test]
    public void DeveloperCreditFooterAndLoginCssAdaptToThemeTokensWithoutHardcodedDarkSurface()
    {
        var repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        foreach (var rel in new[]
        {
            "server/src/Web/AdminPanel/Components/Layout/MainLayout.razor",
            "server/src/Web/AdminPanel/Components/Layout/LoginLayout.razor",
            "server/src/Web/AdminPanel/Components/Layout/MainLayout.razor.css",
            "server/src/Web/AdminPanel/Components/Layout/LoginLayout.razor.css",
        })
        {
            var text = System.IO.File.ReadAllText(System.IO.Path.Combine(repoRoot, rel.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            Assert.That(text, Does.Contain("hnmo-dev-credit"), rel);
            Assert.That(text, Does.Contain("--hn-text"), rel);
            Assert.That(text, Does.Contain("--hn-surface-2"), rel);
            Assert.That(text, Does.Not.Contain("#141924"), rel);
            Assert.That(text, Does.Not.Contain("#eef1f7"), rel);
        }
    }

    private static void AssertSanitizedBoundedHostSegment(string value)
    {
        Assert.That(value.Any(char.IsControl), Is.False, $"Control char leaked: {value}");
        Assert.That(
            value.Any(c => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')),
            Is.False,
            $"Bidi format char leaked: {value}");
        Assert.That(value.Length, Is.LessThan(120), $"Long hostile payload was not bounded: {value.Length}");
    }

    private static RenderFragment RenderWithHeadOutlet<TComponent>()
        where TComponent : IComponent => builder =>
    {
        builder.OpenComponent<HeadOutlet>(0);
        builder.CloseComponent();
        builder.OpenComponent<TComponent>(1);
        builder.CloseComponent();
    };

    private static async Task<InMemoryPersistenceContextProvider> CreatePersistenceWithHostNameAsync(string hostName)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var gameName = setup.CreateNew<PlugInConfiguration>();
        gameName.TypeId = typeof(GameNamePlugIn).GUID;
        gameName.IsActive = true;
        gameName.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = hostName });
        await setup.SaveChangesAsync().ConfigureAwait(false);
        return provider;
    }

    private static BunitContext CreatePageTestContext(InMemoryPersistenceContextProvider persistence)
    {
        var config = new HNMO.Persistence.BasicModel.GameConfiguration
        {
            CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration(),
        };
        var persistenceContext = new Mock<IContext>();
        persistenceContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(persistenceContext.Object);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var adminReadModel = Mock.Of<IAdminReadModel>();

        var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddLogging();
        ui.Services.Configure<RequestLocalizationOptions>(options => options.AddSupportedUICultures("en", "vi"));
        ui.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ui.Services.AddSingleton(dataSource.Object);
        ui.Services.AddSingleton(serverProvider.Object);
        ui.Services.AddSingleton(loginServer.Object);
        ui.Services.AddSingleton(adminReadModel);
        ui.Services.AddSingleton(new ServerReadOperations(serverProvider.Object, loginServer.Object, persistence, dataSource.Object, adminReadModel));
        ui.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ui.Services.AddSingleton(Mock.Of<ILookupController>());
        ui.Services.AddSingleton(Mock.Of<IToastService>());
        ui.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ui.Services.AddSingleton(new AdminAuditSettings());
        ui.Services.AddSingleton(Mock.Of<IHttpContextAccessor>());
        ui.Services.AddSingleton(Mock.Of<IHostSettingsService>());
        var pluginManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        ui.Services.AddSingleton(pluginManager);
        ui.Services.AddSingleton(new PluginWriteOperations(
            persistence,
            dataSource.Object,
            pluginManager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false }));
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<Breadcrumb>();
        ui.ComponentFactories.AddStub<PageHelp>();
        ui.ComponentFactories.AddStub<HostOverviewPanel>();
        ui.ComponentFactories.AddStub<SeasonChooser>();
        ui.ComponentFactories.AddStub<OnlinePlayersChart>();
        ui.ComponentFactories.AddStub<CastleSiegeCard>();
        ui.ComponentFactories.AddStub<SystemInfoCard>();
        ui.ComponentFactories.AddStub<ConfigurationUpdatesCard>();
        ui.ComponentFactories.AddStub<CashShopSwitch>();
        return ui;
    }

    private static BunitContext CreateLayoutContext(InMemoryPersistenceContextProvider persistence)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());

        var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "test"))));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
        var authService = new Mock<IAuthorizationService>();
        authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        ctx.Services.AddSingleton(authProvider.Object);
        ctx.Services.AddSingleton(authService.Object);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
        ctx.Services.AddAuthorization();
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    private sealed class CountingPersistenceContextProvider(InMemoryPersistenceContextProvider inner) : IPersistenceContextProvider
    {
        public int PlugInReadCount { get; private set; }

        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
        {
            if (editType == typeof(PlugInConfiguration))
            {
                this.PlugInReadCount++;
            }

            return inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
        }
    }
}
