// <copyright file="ClassicU1ToU6AndNavTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using NUnit.Framework;
using System.Security.Claims;

/// <summary>
/// C6 tests covering Classic 0.97d U1–U6 parity (version Check now when Classic-only, EN/VI only,
/// zero <c>||</c>/<c>@src=</c> leaks, host brand + Classic realm + developer credit, Cash Shop OFF/0.97d UI,
/// ServerControl/SeasonsPage Classic rows &amp; empty states) and 4-realm <see cref="NavMenu"/>/<see cref="AdminNavCatalog"/> parity.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicU1ToU6AndNavTests
{
    private CultureInfo? _previousUiCulture;
    private CultureInfo? _previousCulture;

    /// <summary>Captures current cultures cleanly per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores cultures cleanly per test.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = null;
        CultureInfo.CurrentUICulture = this._previousUiCulture!;
        CultureInfo.CurrentCulture = this._previousCulture!;
    }

    /// <summary>U1: Host overview Version "Check now" and Problems work when Classic is the only realm ON.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task U1_ClassicOnly_HostOverviewCheckNowAndProblemsWorkCleanlyAsync()
    {
        var previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        var tempDir = Directory.CreateTempSubdirectory();
        try
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", null);
            var settings = new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                PublicAddress = "classic.example.com",
                WebPort = 18080,
                AdminPort = 18095,
                ConnectServerPort = 44406,
                DatabasePort = 1,
            };
            var settingsService = new Mock<IHostSettingsService>();
            settingsService.Setup(s => s.Load()).Returns(settings);
            settingsService.Setup(s => s.SettingsFilePath).Returns(Path.Combine(tempDir.FullName, "hnmo-settings.json"));
            settingsService.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
                .Returns(new LicenseStatusInfo(10, "Free", "machine", "license.hnmo", false));

            var servers = new Mock<IServerProvider>();
            servers.Setup(s => s.Servers).Returns(new List<IManageableServer>());

            var calls = 0;
            var latestTag = "v1.0.8-rc1";
            var now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            var httpFactory = new Mock<IHttpClientFactory>();
            httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() =>
                new HttpClient(new DelegateHandler(_ =>
                {
                    calls++;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent($$"""{"latestTag":"{{latestTag}}","publishedAtSydney":"18/12/2026 11:00","isUpdateAvailable":true,"downloadUrl":"https://example.test/r"}"""),
                    };
                })));

            var persistence = new InMemoryPersistenceContextProvider();
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddLogging();
            ctx.Services.AddSingleton(settingsService.Object);
            ctx.Services.AddSingleton(servers.Object);
            ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            ctx.Services.AddSingleton(new HostOverviewService(settingsService.Object, httpFactory.Object, () => now));
            ctx.AddAdministratorAuthorization();
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var panel = ctx.Render<HostOverviewPanel>();
            panel.WaitForState(() => panel.FindAll("#host-version-latest").Count == 1, TimeSpan.FromSeconds(60));
            Assert.That(panel.Find("#host-admin-url").TextContent, Is.EqualTo("http://127.0.0.1:18098/"));
            Assert.That(panel.Find("#host-version-latest").TextContent, Does.Contain("v1.0.8-rc1"));
            Assert.That(panel.Find("#host-version-download").GetAttribute("href"), Is.EqualTo("https://hnmo.au/download"));
            Assert.That(panel.Markup, Does.Not.Contain("example.test"), "the file's own address isn't shown");
            Assert.That(panel.Find("#host-problems-list").TextContent, Does.Contain("Classic 0.97d is turned on but doesn't answer."));
            Assert.That(panel.Find("#host-problems-list").TextContent, Does.Not.Contain("No Season 6.3 game server is running."));

            now = now.AddMinutes(2);
            latestTag = "v1.0.8";
            await panel.Find("#host-version-check").ClickAsync().ConfigureAwait(false);
            panel.WaitForState(() => panel.Find("#host-version-latest").TextContent.Contains("v1.0.8", StringComparison.Ordinal) && !panel.Find("#host-version-latest").TextContent.Contains("rc1", StringComparison.Ordinal), TimeSpan.FromSeconds(60));
            Assert.That(calls, Is.EqualTo(2));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", previousHub);
            tempDir.Delete(recursive: true);
        }
    }

    /// <summary>U2: CashShopSwitch and ServerControl fall back cleanly to EN when UI culture is German or Chinese (EN/VI only).</summary>
    /// <param name="cultureName">Non-EN/VI UI culture such as German or Chinese.</param>
    [TestCase("de")]
    [TestCase("zh-CN")]
    public void U2_CashShopSwitchAndServerControl_FallBackToEnglishForGermanAndChinese(string cultureName)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var persistence = new InMemoryPersistenceContextProvider();
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        var pluginOps = new PluginWriteOperations(persistence, dataSource.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null), AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(pluginOps);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton<ILogger<CashShopSwitch>>(NullLogger<CashShopSwitch>.Instance);
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);

        var cashShop = ctx.Render<CashShopSwitch>();
        Assert.Multiple(() =>
        {
            Assert.That(cashShop.Markup, Does.Contain("Cash shop of"));
            Assert.That(cashShop.Markup, Does.Not.Contain("Cash Shop von"));
            Assert.That(cashShop.Markup, Does.Not.Contain("的商城"));
            Assert.That(cashShop.Find("#cash-shop-state").TextContent, Is.EqualTo("Off: classic"));
        });

        var control = ctx.Render<ServerControl>();
        Assert.Multiple(() =>
        {
            Assert.That(control.Find("h1").TextContent, Is.EqualTo("Server control"));
            Assert.That(control.Markup, Does.Not.Contain("Serversteuerung"));
            Assert.That(control.Markup, Does.Not.Contain("服务器控制"));
            Assert.That(control.Markup, Does.Not.Contain("Verwalten Sie"));
            Assert.That(control.Markup, Does.Not.Contain("在此直接管理"));
        });
    }

    /// <summary>U3: Classic maps, spawns, monsters, global ConfigurationSearch, and WebsiteController API never leak raw <c>||</c> or <c>@src=</c> markers.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task U3_ClassicMapsSpawnsMonstersSearchAndWebsiteApi_HaveZeroMetadataLeaksAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var initializer = new HNMO.Persistence.Initialization.Version097d.DataInitialization(persistence, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var configContext = persistence.CreateNewConfigurationContext();
        var config = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        foreach (var map in config.Maps)
        {
            Assert.That(map.ToString(), Does.Not.Contain("||").And.Not.Contain("@src="), $"Map {map.Number}");
            foreach (var spawn in map.MonsterSpawns)
            {
                Assert.That(spawn.ToString(), Does.Not.Contain("||").And.Not.Contain("@src="), $"Spawn on map {map.Number}");
            }
        }

        foreach (var monster in config.Monsters)
        {
            Assert.That(monster.ToString(), Does.Not.Contain("||").And.Not.Contain("@src="), $"Monster {monster.Number}");
            Assert.That(monster.Designation.ToString(), Does.Not.Contain("||").And.Not.Contain("@src="), $"Monster designation {monster.Number}");
        }

        // Inject realistic bilingual + @src= metadata to verify ConfigurationSearch & WebsiteController strip raw metadata.
        var taggedMap = config.Maps.First();
        taggedMap.Name = new LocalizedString("Lorencia").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Thành Lorencia").WithSourceKey("Maps/Lorencia");
        var taggedItem = config.Items.First();
        taggedItem.Name = new LocalizedString("Kris Classic").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Dao găm Cổ điển").WithSourceKey("Items/Kris");
        var taggedClass = config.CharacterClasses.First();
        taggedClass.Name = new LocalizedString("Dark Knight").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Chiến Binh").WithSourceKey("Classes/DK");
        var taggedMiniGame = config.MiniGameDefinitions.First(m => m.IsActive);
        taggedMiniGame.Name = new LocalizedString("Blood Castle").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Huyết Lâu").WithSourceKey("Events/BC");
        taggedMiniGame.Description = new LocalizedString("Classic event").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Sự kiện cổ điển").WithSourceKey("Events/BCDesc");

        using var searchCtx = new BunitContext();
        searchCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        searchCtx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var setupService = new SetupService(dbProvider.Object, plugInManager);
        var cache = new ConfigurationSearchIndexCache(dbProvider.Object, dataSource.Object, NullLogger<ConfigurationSearchIndexCache>.Instance, setupService);
        searchCtx.Services.AddSingleton(cache);
        searchCtx.Services.AddSingleton(setupService);
        searchCtx.Services.AddSingleton(dataSource.Object);
        searchCtx.Services.AddSingleton<NavigationHistory>();
        searchCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
        searchCtx.Services.AddSingleton<ILogger<ConfigurationSearch>>(NullLogger<ConfigurationSearch>.Instance);
        searchCtx.Renderer.SetRendererInfo(new RendererInfo("Server", true));

        var search = searchCtx.Render<ConfigurationSearch>();
        search.WaitForState(() => search.FindAll(".spinner-border").Count == 0, TimeSpan.FromSeconds(5));
        search.Find("#admin-global-search-input").Input("Kris");
        search.Find("#admin-global-search-input").Focus();
        search.WaitForState(() => search.FindAll(".configuration-search__result").Count > 0, TimeSpan.FromSeconds(5));
        var captions = search.FindAll(".configuration-search__result-caption").Select(e => e.TextContent).ToList();
        Assert.That(captions, Has.Some.Contains("Kris Classic"));
        Assert.That(captions, Has.None.Contains("||").And.None.Contains("@src="));

        // Verify WebsiteController.GetAsync() emits clean localized strings (never raw .Value containing || / @src=).
        var gsDef = configContext.CreateNew<GameServerDefinition>();
        gsDef.ServerID = 0;
        gsDef.Description = "Classic Server";
        gsDef.GameConfiguration = config;
        var gsCfg = configContext.CreateNew<GameServerConfiguration>();
        gsCfg.MaximumPlayers = 100;
        foreach (var map in config.Maps.Where(m => m.IsActive))
        {
            gsCfg.Maps.Add(map);
        }

        gsDef.ServerConfiguration = gsCfg;
        using var gameServer = new HNMO.GameServer.GameServer(
            gsDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            Mock.Of<IConfigurationChangeMediator>());
        var controller = new WebsiteController(
            new Dictionary<int, IGameServer> { [0] = gameServer },
            persistence: persistence);
        var ok = await controller.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(ok, Is.Not.Null);
        var payloadJson = JsonSerializer.Serialize(ok!.Value);
        Assert.That(payloadJson, Does.Contain("Lorencia"));
        Assert.That(payloadJson, Does.Contain("Dark Knight"));
        Assert.That(payloadJson, Does.Contain("Blood Castle"));
        Assert.That(payloadJson, Does.Not.Contain("||").And.Not.Contain("@src="));
    }

    /// <summary>U4: Admin UI shows host's configured server brand alongside Classic 0.97d realm and HNMO developer disclaimer.</summary>
    /// <param name="cultureName">Language under test.</param>
    /// <param name="expectedDisclaimer">Expected localized developer disclaimer.</param>
    [TestCase("en", "HNMO Developments only develops the software; this server is run by its host.")]
    [TestCase("vi", "HNMO Developments chỉ phát triển phần mềm; server này do chủ server vận hành.")]
    public void U4_MainLayoutShowsHostBrandClassicRealmAndDeveloperCredit(string cultureName, string expectedDisclaimer)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var persistence = new InMemoryPersistenceContextProvider();
        using (var setup = persistence.CreateNewContext())
        {
            var cfg = setup.CreateNew<PlugInConfiguration>();
            cfg.TypeId = typeof(GameNamePlugIn).GUID;
            cfg.IsActive = true;
            cfg.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "HostClassicMU" });
            setup.SaveChangesAsync().GetAwaiter().GetResult();
        }

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var setupService = new SetupService(dbProvider.Object, plugInManager);
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { AdminPort = 8095, ClassicEnabled = true });

        ctx.Services.AddLogging();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(dbProvider.Object);
        ctx.Services.AddSingleton(setupService);
        ctx.Services.AddSingleton(new DataUpdateService(dbProvider.Object, plugInManager));
        ctx.Services.AddSingleton(new AdminNavigationPreferences());
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(hostSettings.Object);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
        ctx.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(plugInManager);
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
        ctx.Services.AddSingleton(new ConfigurationSearchIndexCache(dbProvider.Object, new Mock<IDataSource<GameConfiguration>>().Object, NullLogger<ConfigurationSearchIndexCache>.Instance, setupService));
        ctx.Services.AddSingleton<ILogger<ConfigurationSearch>>(NullLogger<ConfigurationSearch>.Instance);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddAuthorization();
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();

        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        cut.WaitForState(() => cut.Find(".hn-brand__text").TextContent.Contains("HostClassicMU", StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find(".hn-brand__text").TextContent, Does.Contain("HostClassicMU"));
            Assert.That(cut.Find("#season-switch-classic").TextContent, Is.EqualTo("Classic 0.97d"));
            Assert.That(cut.Find("#admin-footer").TextContent, Does.Contain(expectedDisclaimer));
        });
    }

    /// <summary>U5: CashShopSwitch mentions Classic 0.97d and CashShopCatalog renders Classic-off notice and empty state when 0 packages match.</summary>
    /// <param name="cultureName">Language under test.</param>
    /// <returns>The test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task U5_CashShopSwitchAndCatalog_ShowClassicOffNoticeAndEmptyStateAsync(string cultureName)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        ClassicRules.ActiveOverride = true;

        var persistence = new InMemoryPersistenceContextProvider();
        var initializer = new HNMO.Persistence.Initialization.Version097d.DataInitialization(persistence, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var configContext = persistence.CreateNewConfigurationContext();
        var config = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var plugInManager = new PlugInManager(config.PlugInConfigurations, NullLoggerFactory.Instance, null, null);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(configContext);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var pluginOps = new PluginWriteOperations(persistence, dataSource.Object, plugInManager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(pluginOps);
        ctx.Services.AddSingleton(dataSource.Object);
        ctx.Services.AddSingleton(Mock.Of<ILookupController>());
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        ctx.Services.AddSingleton<ILogger<CashShopSwitch>>(NullLogger<CashShopSwitch>.Instance);
        ctx.Services.AddSingleton<ILogger<CashShopCatalog>>(NullLogger<CashShopCatalog>.Instance);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);

        var switchCut = ctx.Render<CashShopSwitch>();
        Assert.That(switchCut.Find("#cash-shop-note").TextContent, Does.Contain("Classic 0.97d"));

        var catalogCut = ctx.Render<CashShopCatalog>();
        catalogCut.WaitForState(() => catalogCut.FindAll("#cash-shop-classic-notice").Count == 1 && catalogCut.FindAll("#cash-shop-off-notice").Count == 1, TimeSpan.FromSeconds(5));
        Assert.That(catalogCut.FindAll("#cash-shop-classic-notice"), Has.Count.EqualTo(1));
        Assert.That(catalogCut.FindAll("#cash-shop-off-notice"), Has.Count.EqualTo(1));

        // Switch the shop ON in Classic, then filter to "for sale only" when Classic defaults all packages off -> clear empty state message.
        catalogCut.WaitForState(() => catalogCut.Find("#cash-shop-enabled").GetAttribute("disabled") is null, TimeSpan.FromSeconds(5));
        catalogCut.Find("#cash-shop-enabled").Change(true);
        catalogCut.WaitForState(() => catalogCut.FindAll("#onlyForSale").Count == 1, TimeSpan.FromSeconds(5));
        catalogCut.Find("#onlyForSale").Change(true);
        catalogCut.WaitForState(() => catalogCut.FindAll("#cash-shop-empty").Count == 1, TimeSpan.FromSeconds(5));
        Assert.That(catalogCut.Find("#cash-shop-empty").TextContent, Is.Not.Empty);
    }

    /// <summary>U6: ServerControl and SeasonsPage handle Classic first-start notice, Classic-only Primary badge, and empty states cleanly.</summary>
    /// <param name="cultureName">Language under test.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void U6_ServerControlAndSeasonsPage_ShowClassicFirstStartPrimaryAndEmptyStates(string cultureName)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        // 1. ServerControl empty state when launcher unavailable (_status is null).
        using (var emptyCtrlCtx = new BunitContext())
        {
            emptyCtrlCtx.Services.AddSingleton(Mock.Of<IToastService>());
            emptyCtrlCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            emptyCtrlCtx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);

            var emptyPage = emptyCtrlCtx.Render<ServerControl>();
            Assert.That(emptyPage.FindAll("#server-control-empty"), Has.Count.EqualTo(1));
        }

        // 2. ServerControl with Classic starting: firstStartNote must name Classic 0.97d (NOT Season 9!).
        var statusJson = """
            {
              "webGame": true,
              "database": true,
              "gameServer": false,
              "launcherEnabled": true,
              "isLaunching": true,
              "autoStartEnabled": false,
              "serviceInstalled": false,
              "backupTotalBytes": 0,
              "backups": [],
              "disk": {"totalDriveBytes": 107374182400, "freeDriveBytes": 10737418240},
              "ports": {"web": 8080, "admin": 8098, "connectServer": 44706, "database": 5432},
              "realmStatuses": [
                {"season":"s6","name":"Season 6.3","enabled":false,"running":false,"webReady":false,"state":"off","firstStartNote":false},
                {"season":"classic","name":"Classic 0.97d","enabled":true,"running":true,"webReady":false,"state":"starting","elapsedSeconds":12,"firstStartNote":true}
              ]
            }
            """;
        var previousUrl = ServerControl.LauncherUrlForTests;
        var previousToken = ServerControl.HostTokenForTests;
        try
        {
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
            ServerControl.HostTokenForTests = () => "test-host-token";
            using var ctrlCtx = new BunitContext();
            using var client = new HttpClient(new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(statusJson, System.Text.Encoding.UTF8, "application/json"),
            }));
            ctrlCtx.Services.AddSingleton(Mock.Of<IToastService>());
            ctrlCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctrlCtx.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);

            var page = ctrlCtx.Render<ServerControl>(p => p.Add(c => c.Client, client));
            var classicCard = page.Find("[data-realm='classic']");
            Assert.That(classicCard.TextContent, Does.Contain("Classic 0.97d"));
            Assert.That(classicCard.TextContent, Does.Not.Contain("Season 9"));
            Assert.That(page.Find("#realm-status-s6").TextContent, Is.EqualTo(cultureName == "vi" ? "Tắt" : "Off"));
        }
        finally
        {
            ServerControl.LauncherUrlForTests = previousUrl;
            ServerControl.HostTokenForTests = previousToken;
        }

        // 3. SeasonsPage when Classic-only is enabled -> S6 Off, Classic Primary; null settings -> #seasons-empty.
        using (var seasonsCtx = new BunitContext())
        {
            var settingsMock = new Mock<IHostSettingsService>();
            settingsMock.Setup(s => s.SettingsFilePath).Returns("save/hnmo-settings.json");
            settingsMock.Setup(s => s.Load()).Returns(new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
            seasonsCtx.Services.AddSingleton(settingsMock.Object);
            seasonsCtx.Services.AddSingleton<IServerRestartService>(new StubRestartService());
            seasonsCtx.Services.AddSingleton<IHttpContextAccessor>(CreateLocalHttpContextAccessor());
            seasonsCtx.Services.AddSingleton<NavigationHistory>();

            var cut = seasonsCtx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-s6-status").TextContent, Is.EqualTo(Resources.SeasonsStatusOff));
                Assert.That(cut.Find("#season-classic-status").TextContent, Does.Contain(Resources.SeasonsPrimaryBadge));
            });
        }

        using (var emptySeasonsCtx = new BunitContext())
        {
            var nullSettingsMock = new Mock<IHostSettingsService>();
            nullSettingsMock.Setup(s => s.SettingsFilePath).Returns("save/hnmo-settings.json");
            nullSettingsMock.Setup(s => s.Load()).Returns((HostSettings)null!);
            emptySeasonsCtx.Services.AddSingleton(nullSettingsMock.Object);
            emptySeasonsCtx.Services.AddSingleton<IServerRestartService>(new StubRestartService());
            emptySeasonsCtx.Services.AddSingleton<IHttpContextAccessor>(CreateLocalHttpContextAccessor());
            emptySeasonsCtx.Services.AddSingleton<NavigationHistory>();

            var emptyCut = emptySeasonsCtx.Render<SeasonsPage>();
            Assert.That(emptyCut.FindAll("#seasons-empty"), Has.Count.EqualTo(1));
        }
    }

    /// <summary>
    /// Verifies rendered <see cref="NavMenu"/> shows all 12 groups across S6.3, S9, Arena, and Classic,
    /// and Classic hides ONLY features disabled by Classic 0.97d while keeping VIP, Castle Siege, S6 Events, Shops, and Content Activation visible.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FourRealmAdminNav_ShowsAll12GroupsAndClassicHidesOnlyDisabledEntriesAsync()
    {
        var expectedGroups = new[]
        {
            "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
            "shared", "players", "shops", "events",
            "rules", "items", "world", "system", "help",
        };
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Is.EqualTo(expectedGroups));

        var hiddenBySeason = new Dictionary<string, string[]>
        {
            [HnmoSeasonInstance.SeasonSix] = ["arena", "s9-systems"],
            [HnmoSeasonInstance.SeasonNine] = ["arena"],
            [HnmoSeasonInstance.Arena] = ["s9-systems", "mounts", "cash-shop-catalog", "gremory-case", "castle-siege", "season-plan", "leftovers", "talismans", "jewel-bank", "market", "escrow-contracts"],
            [HnmoSeasonInstance.Classic] = ["arena", "s9-systems", "mounts", "gremory-case", "season-plan", "leftovers", "talismans", "jewel-bank", "market", "escrow-contracts"],
        };

        var classicMustKeepVisible = new[]
        {
            "vip", "cash-shop-catalog", "castle-siege", "s6-events", "s9-events",
            "content-activation", "merchants", "edit-item-drops", "vault-chaos-rewards", "off-trade",
        };

        foreach (var (season, expectedHidden) in hiddenBySeason)
        {
            using var ctx = CreateFullNavMenuContext(season);
            var menu = ctx.Render<NavMenu>();
            menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(10));

            while (menu.FindAll(".hn-nav-group__toggle[aria-expanded='false']").Count > 0)
            {
                await ClickGroupToggleWithRetryAsync(menu, ".hn-nav-group__toggle[aria-expanded='false']").ConfigureAwait(false);
            }

            var expectedRenderedGroups = new[]
            {
                "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
                "shared", "players", "shops", "events",
                "rules", "items", "world", "system", "help",
            };
            var renderedGroups = menu.FindAll("[data-nav-group]").Select(e => e.GetAttribute("data-nav-group")).ToList();
            Assert.That(renderedGroups, Is.EqualTo(expectedRenderedGroups), $"All 14 groups must appear in {season}");

            var renderedLinks = menu.FindAll("a.nav-link")
                .Select(a => AdminNavigationPreferences.NormalizeRoute(a.GetAttribute("href")))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var hiddenRoute in expectedHidden)
            {
                Assert.That(renderedLinks, Does.Not.Contain(hiddenRoute), $"{hiddenRoute} should be hidden in {season}");
            }

            var expectedVisibleCatalogRoutes = AdminNavCatalog.Entries
                .Where(e => AdminNavAccess.IsVisible(e, new HashSet<string> { AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer }, networkAnalyzerAvailable: true, season))
                .Select(e => AdminNavigationPreferences.NormalizeRoute(e.Route))
                .ToList();
            foreach (var visibleRoute in expectedVisibleCatalogRoutes)
            {
                Assert.That(renderedLinks, Does.Contain(visibleRoute), $"{visibleRoute} should render in {season}");
            }

            if (season == HnmoSeasonInstance.Classic)
            {
                foreach (var keep in classicMustKeepVisible)
                {
                    Assert.That(renderedLinks, Does.Contain(keep), $"Classic must keep {keep} visible");
                }
            }
        }
    }

    private static BunitContext CreateFullNavMenuContext(string season)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);

        var configContext = new Mock<IConfigurationContext>();
        configContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configContext.Object);
        contextProvider.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>()))
            .Returns(() => new InMemoryPersistenceContextProvider().CreateNewContext());

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton<IMigratableDatabaseContextProvider>(contextProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(new AdminNavigationPreferences());
        context.Services.AddSingleton<IPacketCaptureService>(new TestCaptureService());
        context.Services.AddSingleton(new AdminPanelSeason(season));
        return context;
    }

    private static HttpContextAccessor CreateLocalHttpContextAccessor()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("localhost", 8095);
        return new HttpContextAccessor { HttpContext = httpContext };
    }

    private sealed class StubRestartService : IServerRestartService
    {
        public bool IsSupported => true;

        public Task RequestRestartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private static async Task ClickGroupToggleWithRetryAsync(IRenderedComponent<NavMenu> menu, string selector)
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
}
