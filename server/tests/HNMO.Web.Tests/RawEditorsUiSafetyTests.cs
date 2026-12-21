// <copyright file="RawEditorsUiSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using AdminIndex = HNMO.Web.AdminPanel.Pages.Index;
using GuildEntity = HNMO.DataModel.Entities.Guild;
using GuildPage = HNMO.Web.AdminPanel.Pages.Guild;

/// <summary>
/// Tests for i330 B: hidden-by-default "Advanced: raw data" menu group, per-user "Show advanced tools" switch,
/// gating of outside raw editor entry points, red warning banner, "Use X instead" links, and EN/VI captions.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class RawEditorsUiSafetyTests
{
    private const string EnWarning = "This edits the database directly. Back up first; changes are logged.";
    private const string ViWarning = "Thao tác này sửa trực tiếp cơ sở dữ liệu. Hãy sao lưu trước; mọi thay đổi đều được ghi nhật ký.";

    private static readonly string[] AllPolicies =
    [
        AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer,
    ];

    private static readonly string[] AllRealms =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Arena,
        HnmoSeasonInstance.Classic,
    ];

    private CultureInfo? _previousCulture;
    private CultureInfo? _previousUiCulture;
    private CultureInfo? _previousAdminCulture;
    private bool _previousEmbedded;

    /// <summary>Saves active cultures and environment flags.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousAdminCulture = Resources.Culture;
        this._previousEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        SetCulture("en");
    }

    /// <summary>Restores active cultures and environment flags.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = this._previousCulture!;
        CultureInfo.CurrentUICulture = this._previousUiCulture!;
        Resources.Culture = this._previousAdminCulture;
        AdminPanelEnvironment.IsHostingEmbedded = this._previousEmbedded;
    }

    /// <summary>All 4 realms hide raw editors by default and show all 8 sub-headings and 38 editors only inside "Advanced: raw data" when switched ON.</summary>
    /// <param name="season">The realm key.</param>
    /// <param name="culture">EN or VI culture.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, "en")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "en")]
    [TestCase(HnmoSeasonInstance.Arena, "en")]
    [TestCase(HnmoSeasonInstance.Classic, "en")]
    [TestCase(HnmoSeasonInstance.SeasonSix, "vi")]
    [TestCase(HnmoSeasonInstance.Classic, "vi")]
    public void NavMenu_HiddenByDefault_AndSwitchOnShows8SubHeadingsAnd38Editors_AcrossRealmsAndCultures(string season, string culture)
    {
        SetCulture(culture);
        var uiPrefs = new AdminUserUiPreferencesService();
        using var ctx = CreateNavMenuContext(season, "admin-a", uiPrefs, AllPolicies);
        var menu = RenderLoaded(ctx);

        // Hidden by default: zero raw editors anywhere and no Advanced group or Skills group.
        Assert.Multiple(() =>
        {
            Assert.That(menu.FindAll("#nav-group-advanced-raw"), Is.Empty);
            Assert.That(menu.FindAll("#nav-group-skills"), Is.Empty);
            Assert.That(menu.FindAll("a[href^='edit-config'], a[href^='/edit-config'], .hn-nav-raw"), Is.Empty);
            Assert.That(menu.Find("label[for='nav-show-advanced-tools']").TextContent.Trim(),
                Is.EqualTo(culture == "vi" ? "Hiện công cụ nâng cao" : "Show advanced tools"));
        });

        // Switch ON -> "Advanced: raw data" appears and expands with 8 sub-headings and all 38 editors.
        menu.Find("#nav-show-advanced-tools").Change(true);
        menu.WaitForState(() => menu.FindAll("#nav-group-advanced-raw").Count == 1, TimeSpan.FromSeconds(5));
        Assert.That(menu.Find("#nav-group-advanced-raw .hn-nav-group__name").TextContent.Trim(),
            Is.EqualTo(culture == "vi" ? "Nâng cao: dữ liệu thô" : "Advanced: raw data"));

        OpenAllGroups(menu);
        var advancedContainer = menu.Find("#nav-group-items-advanced-raw");
        var headings = advancedContainer.QuerySelectorAll("li.nav-subsection").Select(e => e.TextContent.Trim()).ToList();
        var expectedHeadings = culture == "vi"
            ? new[] { "Người chơi", "Cửa hàng", "Sự kiện", "Luật chơi", "Vật phẩm", "Kỹ năng", "Thế giới", "Hệ thống" }
            : new[] { "Players", "Shops", "Events", "Rules", "Items", "Skills", "World", "System" };
        Assert.That(headings, Is.EqualTo(expectedHeadings));

        var rawInsideGroup = advancedContainer.QuerySelectorAll("a[href^='edit-config']").Select(a => a.GetAttribute("href") ?? string.Empty).ToList();
        var rawAnywhere = menu.FindAll("a[href^='edit-config'], a[href^='/edit-config']").Select(a => a.GetAttribute("href") ?? string.Empty).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(rawInsideGroup, Has.Count.EqualTo(38));
            Assert.That(rawInsideGroup, Is.Unique);
            Assert.That(rawAnywhere, Is.EquivalentTo(rawInsideGroup), "No raw editor link may appear outside #nav-group-items-advanced-raw.");
            Assert.That(menu.FindAll("#nav-group-skills"), Is.Empty, "Skills catalog group stays empty and hidden.");
        });
    }

    /// <summary>Per-user isolation: enabling for Admin A persists to disk and never enables for Admin B.</summary>
    [Test]
    public void Preferences_AreIsolatedPerUser_AndPersistAcrossInstances()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-ui-prefs-");
        try
        {
            var path = Path.Combine(tempDir.FullName, AdminUserUiPreferencesService.FileName);
            var adminA = CreatePrincipal("11111111-1111-1111-1111-111111111111", "adminA");
            var adminB = CreatePrincipal("22222222-2222-2222-2222-222222222222", "adminB");

            var store1 = new AdminUserUiPreferencesService(path);
            Assert.That(store1.GetShowAdvancedTools(adminA), Is.False);
            Assert.That(store1.GetShowAdvancedTools(adminB), Is.False);

            store1.SetShowAdvancedTools(adminA, true);
            Assert.That(store1.GetShowAdvancedTools(adminA), Is.True);
            Assert.That(store1.GetShowAdvancedTools(adminB), Is.False);

            // Second instance simulates restart or another realm process reading the same shared file.
            var store2 = new AdminUserUiPreferencesService(path);
            Assert.That(store2.GetShowAdvancedTools(adminA), Is.True);
            Assert.That(store2.GetShowAdvancedTools(adminB), Is.False);

            // Also confirm rendered NavMenu isolation between Admin A and Admin B sharing the same service.
            using var ctxA = CreateNavMenuContext(HnmoSeasonInstance.SeasonSix, adminA, store2, AllPolicies);
            using var ctxB = CreateNavMenuContext(HnmoSeasonInstance.SeasonSix, adminB, store2, AllPolicies);
            var menuA = RenderLoaded(ctxA);
            var menuB = RenderLoaded(ctxB);
            var authStateA = ctxA.Services.GetRequiredService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>().GetAuthenticationStateAsync().GetAwaiter().GetResult();
            var resolvedKeyA = AdminUserUiPreferencesService.ResolveUserKey(authStateA.User);
            Assert.That(resolvedKeyA, Is.EqualTo(AdminUserUiPreferencesService.ResolveUserKey(adminA)),
                $"Claims: {string.Join(", ", authStateA.User.Claims.Select(c => $"{c.Type}={c.Value}"))}");
            Assert.That(menuA.FindAll("#nav-group-advanced-raw"), Has.Count.EqualTo(1));
            Assert.That(menuB.FindAll("#nav-group-advanced-raw"), Is.Empty);

            store2.SetShowAdvancedTools(adminA, false);
            menuA.WaitForState(() => menuA.FindAll("#nav-group-advanced-raw").Count == 0, TimeSpan.FromSeconds(5));
            Assert.That(new AdminUserUiPreferencesService(path).GetShowAdvancedTools(adminA), Is.False);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    /// <summary>Guard: AdminNavCatalog contains zero raw editor routes.</summary>
    [Test]
    public void Guard_AdminNavCatalogContainsNoRawEditorRoutes()
    {
        var offending = AdminNavCatalog.Entries
            .Where(e => AdminUserUiPreferencesService.IsRawEditorUrl(e.Route))
            .Select(e => e.Route)
            .ToList();
        Assert.That(offending, Is.Empty);
    }

    /// <summary>Outside entry points (Dashboard, Guild, ServerItem, LookupField, Search) hide raw editor links until enabled.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OutsideEntryPoints_AreGatedBehindShowAdvancedToolsAsync()
    {
        var uiPrefs = new AdminUserUiPreferencesService();
        var admin = CreatePrincipal("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", "adminA");

        // 1. Dashboard (Index): raw links hidden when OFF, visible when ON; purpose-built links stay visible.
        using (var dashCtx = new BunitContext())
        {
            dashCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            var auth = dashCtx.AddAuthorization();
            auth.SetAuthorized("adminA");
            auth.SetRoles(AdminRoles.Administrator);
            auth.SetPolicies(AllPolicies);
            auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

            var serverProvider = new Mock<IServerProvider>();
            serverProvider.Setup(s => s.Servers).Returns([]);
            dashCtx.Services.AddSingleton(serverProvider.Object);
            dashCtx.Services.AddSingleton(Mock.Of<ILoginServer>());
            dashCtx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
            dashCtx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            dashCtx.Services.AddSingleton(uiPrefs);
            dashCtx.Services.AddLogging();
            dashCtx.Services.AddSingleton<IAdminReadModel, HNMO.Web.Tests.Mcp.TestReadModel>();
            dashCtx.Services.AddAdminReadOperations();
            dashCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            dashCtx.ComponentFactories.AddStub<OnlinePlayersChart>();
            dashCtx.ComponentFactories.AddStub<HostOverviewPanel>();
            dashCtx.ComponentFactories.AddStub<CastleSiegeCard>();
            dashCtx.ComponentFactories.AddStub<SystemInfoCard>();
            dashCtx.ComponentFactories.AddStub<ConfigurationUpdatesCard>();
            dashCtx.ComponentFactories.AddStub<SeasonChooser>();

            var dash = dashCtx.Render<AdminIndex>();
            Assert.That(dash.FindAll("a[href^='edit-config'], a[href^='/edit-config']"), Is.Empty);
            Assert.That(dash.FindAll("a[href='merchants/'], a[href='cash-shop-catalog'], a[href='edit-item-drops'], a[href='plugins']"), Has.Count.EqualTo(4));

            uiPrefs.SetShowAdvancedTools(admin, true);
            dash.WaitForState(() => dash.FindAll("#dashboard-raw-config-links a[href^='edit-config']").Count == 6, TimeSpan.FromSeconds(5));
            uiPrefs.SetShowAdvancedTools(admin, false);
            dash.WaitForState(() => dash.FindAll("a[href^='edit-config']").Count == 0, TimeSpan.FromSeconds(5));
        }

        // 2. Guild page: "Edit data" button hidden when OFF, visible when ON for Administrator.
        var guildId = Guid.NewGuid();
        using (var guildCtx = new BunitContext())
        {
            guildCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            var auth = guildCtx.AddAuthorization();
            auth.SetAuthorized("adminA");
            auth.SetRoles(AdminRoles.Administrator);
            auth.SetPolicies(AllPolicies);
            auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

            var guildSvc = new Mock<IGuildService>();
            guildSvc.Setup(g => g.GetGuildAsync(guildId))
                .ReturnsAsync(new GuildListItem { Id = guildId, Name = "Knights", Score = 10, MemberCount = 1 });
            guildSvc.Setup(g => g.GetGuildMembersAsync(guildId)).ReturnsAsync([]);
            guildCtx.Services.AddSingleton(guildSvc.Object);
            guildCtx.Services.AddSingleton<LoadingOverlayService>();
            guildCtx.Services.AddSingleton(uiPrefs);
            guildCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var guildPage = guildCtx.Render<GuildPage>(p => p.Add(g => g.GuildId, guildId));
            guildPage.WaitForState(() => guildPage.FindAll("h1").Count == 1, TimeSpan.FromSeconds(5));
            Assert.That(guildPage.FindAll("a[href^='edit-config']"), Is.Empty);

            uiPrefs.SetShowAdvancedTools(admin, true);
            guildPage.WaitForState(() => guildPage.FindAll("a[href^='edit-config']").Count == 1, TimeSpan.FromSeconds(5));
            uiPrefs.SetShowAdvancedTools(admin, false);
            guildPage.WaitForState(() => guildPage.FindAll("a[href^='edit-config']").Count == 0, TimeSpan.FromSeconds(5));
        }

        // 3. ServerItem: GameServerDefinition and ChatServerDefinition render plain text when OFF, links when ON.
        foreach (var serverType in new[] { ServerType.GameServer, ServerType.ChatServer })
        {
            using var srvCtx = new BunitContext();
            var auth = srvCtx.AddAuthorization();
            auth.SetAuthorized("adminA");
            auth.SetRoles(AdminRoles.Administrator);
            auth.SetPolicies(AllPolicies);
            auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

            var serverMock = new Mock<IManageableServer>();
            serverMock.SetupGet(s => s.Id).Returns(1);
            serverMock.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());
            serverMock.SetupGet(s => s.Type).Returns(serverType);
            serverMock.SetupGet(s => s.Description).Returns("Realm 1");
            serverMock.SetupGet(s => s.ServerState).Returns(ServerState.Stopped);

            var opContext = new Mock<IAdminOperationContext>();
            srvCtx.Services.AddSingleton(uiPrefs);
            srvCtx.Services.AddSingleton(Mock.Of<IToastService>());
            srvCtx.Services.AddSingleton(Mock.Of<IModalService>());
            srvCtx.Services.AddSingleton(Mock.Of<IGameServerInstanceManager>());
            srvCtx.Services.AddSingleton(Mock.Of<IConnectServerInstanceManager>());
            srvCtx.Services.AddSingleton(Mock.Of<IPersistenceContextProvider>());
            srvCtx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
            srvCtx.Services.AddSingleton(new ServerWriteOperations(
                Mock.Of<IServerProvider>(),
                AdminOperationTestServices.CreateExecutor(),
                new AdminWriteSettings { ReadOnly = false }));
            srvCtx.Services.AddScoped<AdminPolicyGuard>();

            var item = srvCtx.Render<ServerItem>(p => p.Add(s => s.Server, serverMock.Object));
            Assert.That(item.FindAll("a[href^='edit-config']"), Is.Empty, serverType.ToString());
            Assert.That(item.Markup, Does.Contain("Realm 1"));

            uiPrefs.SetShowAdvancedTools(admin, true);
            item.WaitForState(() => item.FindAll("a[href^='edit-config']").Count == 1, TimeSpan.FromSeconds(5));
            uiPrefs.SetShowAdvancedTools(admin, false);
            item.WaitForState(() => item.FindAll("a[href^='edit-config']").Count == 0, TimeSpan.FromSeconds(5));
        }

        // 4. LookupField: hides edit-config/ link unless ShowRawEditorLinks is cascaded true.
        var provider = new InMemoryPersistenceContextProvider();
        using var dataCtx = provider.CreateNewContext();
        var itemDef = dataCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
        itemDef.Name = "Kris";
        itemDef.Number = 0;
        itemDef.Group = 0;
        var lookup = new Mock<ILookupController>();
        lookup.Setup(l => l.GetSuggestionsAsync<ItemDefinition>(It.IsAny<string>(), It.IsAny<IContext?>()))
            .ReturnsAsync([itemDef]);

        var editContext = new Microsoft.AspNetCore.Components.Forms.EditContext(itemDef);
        using (var lookupOffCtx = new BunitContext())
        {
            lookupOffCtx.Services.AddSingleton(lookup.Object);
            lookupOffCtx.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
            var field = lookupOffCtx.Render<LookupField<ItemDefinition>>(p => p
                .Add(f => f.Value, itemDef)
                .Add(f => f.ValueExpression, () => itemDef)
                .AddCascadingValue(editContext)
                .AddCascadingValue<IContext>(dataCtx));
            Assert.That(field.FindAll("a[href^='edit-config']"), Is.Empty);
        }

        using (var lookupOnCtx = new BunitContext())
        {
            lookupOnCtx.Services.AddSingleton(lookup.Object);
            lookupOnCtx.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
            var field = lookupOnCtx.Render<LookupField<ItemDefinition>>(p => p
                .Add(f => f.Value, itemDef)
                .Add(f => f.ValueExpression, () => itemDef)
                .AddCascadingValue(editContext)
                .AddCascadingValue<IContext>(dataCtx)
                .AddCascadingValue("ShowRawEditorLinks", true));
            Assert.That(field.FindAll("a[href^='edit-config']"), Has.Count.EqualTo(1));
        }

        // 5. ConfigurationSearch: hides /edit-config results when OFF, shows when ON.
        var gameConfig = dataCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        gameConfig.ExperienceRate = 2f;
        await dataCtx.SaveChangesAsync().ConfigureAwait(false);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        var cfgCtxMock = new Mock<IConfigurationContext>();
        cfgCtxMock.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(gameConfig.Id));
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(cfgCtxMock.Object);
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var setupService = new SetupService(dbProvider.Object, plugInManager);
        var cache = new ConfigurationSearchIndexCache(dbProvider.Object, configSource.Object, NullLogger<ConfigurationSearchIndexCache>.Instance, setupService);
        await cache.EnsureLoadedAsync().ConfigureAwait(false);
        Assert.That(cache.Entries.Any(e => AdminUserUiPreferencesService.IsRawEditorUrl(e.Url)), Is.True);

        using (var searchCtx = new BunitContext())
        {
            searchCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            var auth = searchCtx.AddAuthorization();
            auth.SetAuthorized("adminA");
            auth.SetRoles(AdminRoles.Administrator);
            auth.SetPolicies(AllPolicies);
            auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
            searchCtx.Services.AddSingleton(cache);
            searchCtx.Services.AddSingleton(setupService);
            searchCtx.Services.AddSingleton<NavigationHistory>();
            searchCtx.Services.AddSingleton(uiPrefs);
            searchCtx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<ConfigurationSearch>>(NullLogger<ConfigurationSearch>.Instance);
            searchCtx.Renderer.SetRendererInfo(new RendererInfo("Server", true));

            var search = searchCtx.Render<ConfigurationSearch>();
            search.Find("#admin-global-search-input").Input("ExperienceRate");
            search.Find("#admin-global-search-input").Focus();
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(search.FindAll(".configuration-search__result-caption").Where(e => e.TextContent.Contains("Experience Rate", StringComparison.OrdinalIgnoreCase)), Is.Empty);

            uiPrefs.SetShowAdvancedTools(admin, true);
            search.Find("#admin-global-search-input").Focus();
            search.WaitForState(() => search.FindAll(".configuration-search__result").Count > 0, TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Red warning banner and "Use X instead" links render properly in EN and VI across all 4 realms, with zero GitHub links.</summary>
    /// <param name="culture">EN or VI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void WarningBannerAndUseInsteadLinks_RenderInEnAndVi_AndRespectRealms(string culture)
    {
        SetCulture(culture);
        var expectedWarning = culture == "vi" ? ViWarning : EnWarning;

        foreach (var season in AllRealms)
        {
            using var bunit = new BunitContext();
            bunit.Services.AddSingleton(new AdminPanelSeason(season));

            var castleBanner = bunit.Render<RawEditorBanner>(p => p
                .Add(b => b.ModelType, typeof(CastleSiegeConfiguration))
                .Add(b => b.ShowWarning, true));
            Assert.That(castleBanner.Find("div[role='alert'].alert-danger").TextContent, Does.Contain(expectedWarning));
            Assert.That(castleBanner.Markup, Does.Not.Contain("github.com"));

            if (season == HnmoSeasonInstance.Arena)
            {
                Assert.That(castleBanner.FindAll("a[data-raw-editor-use-instead]"), Is.Empty, "Arena must not link Castle Siege.");
            }
            else
            {
                var link = castleBanner.Find("a[data-raw-editor-use-instead]");
                Assert.That(link.GetAttribute("href"), Is.EqualTo("/castle-siege"));
                Assert.That(link.TextContent, Does.Contain(culture == "vi" ? "Hãy dùng Quản lý Công Thành Chiến thay thế" : "Use Castle Siege Management instead"));
            }

            var cashShopBanner = bunit.Render<RawEditorBanner>(p => p
                .Add(b => b.ModelType, typeof(CashShopConfiguration))
                .Add(b => b.ShowWarning, true));
            Assert.That(cashShopBanner.FindAll("a[data-raw-editor-use-instead]"),
                season == HnmoSeasonInstance.Arena ? Is.Empty : Has.Count.EqualTo(1));
        }

        // EditConfigGrid renders red warning banner and "Use Castle Siege Management instead".
        using (var gridCtx = new BunitContext())
        {
            gridCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            gridCtx.AddAdministratorAuthorization();
            var cfg = new HNMO.Persistence.BasicModel.GameConfiguration();
            var ds = new Mock<IDataSource<GameConfiguration>>();
            ds.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            ds.Setup(s => s.IsSupporting(typeof(CastleSiegeConfiguration))).Returns(false);
            var typed = new Mock<IContext>();
            typed.Setup(c => c.GetAsync(typeof(CastleSiegeConfiguration), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<object>());
            var prov = new Mock<IPersistenceContextProvider>();
            prov.Setup(p => p.CreateNewTypedContext(typeof(CastleSiegeConfiguration), true, It.IsAny<GameConfiguration?>())).Returns(typed.Object);
            gridCtx.Services.AddSingleton(ds.Object);
            gridCtx.Services.AddSingleton(prov.Object);
            gridCtx.Services.AddSingleton(Mock.Of<IToastService>());
            gridCtx.Services.AddSingleton(Mock.Of<IModalService>());
            gridCtx.Services.AddSingleton<LoadingOverlayService>();
            gridCtx.Services.AddSingleton<CreationPanelService>();
            gridCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
            gridCtx.Services.AddLogging();
            gridCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var grid = gridCtx.Render<EditConfigGrid>(p => p.Add(g => g.TypeString, typeof(CastleSiegeConfiguration).FullName!));
            grid.WaitForState(() => grid.FindAll("[data-raw-editor-warning]").Count == 1, TimeSpan.FromSeconds(5));
            Assert.That(grid.Find("[data-raw-editor-warning]").TextContent, Does.Contain(expectedWarning));
            Assert.That(grid.Find("a[data-raw-editor-use-instead]").GetAttribute("href"), Is.EqualTo("/castle-siege"));
        }

        // EditConfig renders red warning banner and "Use Castle Siege Management instead" when allowed.
        using (var editCtx = new BunitContext())
        {
            editCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            editCtx.AddAdministratorAuthorization();
            var cfg = new HNMO.Persistence.BasicModel.GameConfiguration();
            var csCfg = new HNMO.Persistence.BasicModel.CastleSiegeConfiguration();
            cfg.CastleSiegeConfiguration = csCfg;
            var ds = new Mock<IDataSource<GameConfiguration>>();
            ds.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            ds.Setup(s => s.IsSupporting(typeof(CastleSiegeConfiguration))).Returns(false);
            var typed = new Mock<IContext>();
            typed.Setup(c => c.GetByIdAsync(csCfg.Id, typeof(CastleSiegeConfiguration), It.IsAny<CancellationToken>())).ReturnsAsync(csCfg);
            var prov = new Mock<IPersistenceContextProvider>();
            prov.Setup(p => p.CreateNewTypedContext(typeof(CastleSiegeConfiguration), true, It.IsAny<GameConfiguration?>())).Returns(typed.Object);
            editCtx.Services.AddSingleton(ds.Object);
            editCtx.Services.AddSingleton(prov.Object);
            editCtx.Services.AddSingleton(Mock.Of<IToastService>());
            editCtx.Services.AddSingleton(Mock.Of<IModalService>());
            editCtx.Services.AddSingleton<LoadingOverlayService>();
            editCtx.Services.AddSingleton<NavigationHistory>();
            editCtx.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
            editCtx.Services.AddSingleton(Mock.Of<ILookupController>());
            editCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
            editCtx.Services.AddLogging();
            editCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var edit = editCtx.Render<EditConfig>(p => p
                .Add(e => e.TypeString, typeof(CastleSiegeConfiguration).FullName!)
                .Add(e => e.Id, csCfg.Id));
            edit.WaitForState(() => edit.FindAll("[data-raw-editor-warning]").Count == 1, TimeSpan.FromSeconds(5));
            Assert.That(edit.Find("[data-raw-editor-warning]").TextContent, Does.Contain(expectedWarning));
            Assert.That(edit.Find("a[data-raw-editor-use-instead]").GetAttribute("href"), Is.EqualTo("/castle-siege"));
        }

        // EditAccount shows red warning banner for writable Administrator, and hides it for read-only Operator.
        foreach (var isAdmin in new[] { true, false })
        {
            using var accCtx = new BunitContext();
            accCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            var auth = accCtx.AddAuthorization();
            auth.SetAuthorized(isAdmin ? "admin" : "op");
            auth.SetRoles(isAdmin ? AdminRoles.Administrator : AdminRoles.Operator);
            auth.SetPolicies(isAdmin ? [AdminPolicies.Administrator, AdminPolicies.Operator] : [AdminPolicies.Operator]);

            var acc = new HNMO.Persistence.BasicModel.Account { LoginName = "hero1" };
            var ch = new HNMO.Persistence.BasicModel.Character { Name = "Knight1" };
            acc.Characters.Add(ch);
            var accDs = new Mock<IDataSource<Account>>();
            accDs.Setup(s => s.GetOwnerAsync(acc.Id, It.IsAny<CancellationToken>())).ReturnsAsync(acc);
            accDs.Setup(s => s.IsSupporting(typeof(Character))).Returns(true);
            accDs.Setup(s => s.Get(ch.Id)).Returns(ch);
            accDs.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Mock<IContext>().Object);
            var prov = new Mock<IPersistenceContextProvider>();
            accCtx.Services.AddSingleton(accDs.Object);
            accCtx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
            accCtx.Services.AddSingleton(prov.Object);
            accCtx.Services.AddSingleton(Mock.Of<IToastService>());
            accCtx.Services.AddSingleton(Mock.Of<IModalService>());
            accCtx.Services.AddSingleton<LoadingOverlayService>();
            accCtx.Services.AddSingleton<NavigationHistory>();
            accCtx.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
            accCtx.Services.AddSingleton(Mock.Of<ILookupController>());
            accCtx.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
            accCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
            accCtx.Services.AddScoped<AdminPolicyGuard>();
            accCtx.Services.AddLogging();
            accCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var page = accCtx.Render<EditAccount>(p => p
                .Add(e => e.AccountId, acc.Id)
                .Add(e => e.TypeString, typeof(Character).FullName!)
                .Add(e => e.Id, ch.Id));
            page.WaitForState(() => page.FindAll("a[data-raw-editor-use-instead]").Count == 1, TimeSpan.FromSeconds(5));
            Assert.That(page.Find("a[data-raw-editor-use-instead]").GetAttribute("href"), Is.EqualTo("/character-tools"));
            Assert.That(page.FindAll("[data-raw-editor-warning]"), isAdmin ? Has.Count.EqualTo(1) : Is.Empty);
            if (isAdmin)
            {
                Assert.That(page.Find("[data-raw-editor-warning]").TextContent, Does.Contain(expectedWarning));
            }
        }

        // SystemConfiguration recommendation respects AdminPanelEnvironment.IsHostingEmbedded.
        AdminPanelEnvironment.IsHostingEmbedded = false;
        Assert.That(RawEditorRecommendations.ForType(typeof(SystemConfiguration), HnmoSeasonInstance.SeasonSix), Is.Null);
        AdminPanelEnvironment.IsHostingEmbedded = true;
        Assert.That(RawEditorRecommendations.ForType(typeof(SystemConfiguration), HnmoSeasonInstance.SeasonSix)?.Href, Is.EqualTo("/host-settings"));
    }

    /// <summary>Every one of the 37 unique raw editor types (including the 7 previously missing types and fixed typos) resolves in both EN and VI.</summary>
    [Test]
    public void All37RawEditorTypeCaptions_AndFixedTypos_ResolveInEnAndVi()
    {
        var en = CultureInfo.GetCultureInfo("en");
        var vi = CultureInfo.GetCultureInfo("vi");

        // Fixed typos & phrasing
        Assert.Multiple(() =>
        {
            Assert.That(typeof(LetterBody).GetPluralizedTypeCaption(en), Is.EqualTo("Letter Bodies"));
            Assert.That(typeof(ItemCrafting).GetPluralizedTypeCaption(en), Is.EqualTo("Item Crafting"));
            Assert.That(typeof(MonsterDefinition).GetPropertyCaption(nameof(MonsterDefinition.ItemCraftings), en), Is.EqualTo("Item Crafting"));
            Assert.That(typeof(DuelConfiguration).GetPluralizedTypeCaption(en), Is.EqualTo("Duel Configuration"));
            Assert.That(typeof(ItemOptionCombinationBonus).GetPluralizedTypeCaption(en), Is.EqualTo("Item Option Combination Bonuses"));
            Assert.That(typeof(JewelMix).GetPluralizedTypeCaption(en), Is.EqualTo("Jewel Mixes"));
            Assert.That(typeof(CharacterClass).GetPluralizedTypeCaption(en), Is.EqualTo("Character Classes"));
        });

        // 7 previously missing types (including 3 from HNMO.AttributeSystem!)
        var required = new (Type Type, string EnPlural, string ViPlural)[]
        {
            (typeof(GensMember), "Gens Members", "Thành viên Gens"),
            (typeof(CashShopStorageItem), "Cash Shop Storage Items", "Vật phẩm kho Cash Shop"),
            (typeof(CastleSiegeData), "Castle Siege Data", "Dữ liệu Công Thành Chiến"),
            (typeof(CrywolfData), "Crywolf Data", "Dữ liệu Crywolf"),
            (typeof(AttributeDefinition), "Attribute Definitions", "Định nghĩa thuộc tính"),
            (typeof(AttributeRelationship), "Attribute Relationships", "Quan hệ thuộc tính"),
            (typeof(ConstValueAttribute), "Constant Value Attributes", "Thuộc tính giá trị hằng"),
        };

        foreach (var (type, enExpected, viExpected) in required)
        {
            Assert.That(type.GetPluralizedTypeCaption(en), Is.EqualTo(enExpected), $"{type.Name} EN");
            Assert.That(type.GetPluralizedTypeCaption(vi), Is.EqualTo(viExpected), $"{type.Name} VI");
        }

        // All 37 unique types from ConfigNavMenu resolve non-empty in EN and VI.
        var allTypes = ConfigNavMenu.RawEditorAreas
            .SelectMany(a => ConfigNavMenu.EntriesFor(a.AreaId, Guid.NewGuid()))
            .Select(e => e.Href.Split('/', StringSplitOptions.RemoveEmptyEntries)[1])
            .Distinct(StringComparer.Ordinal)
            .Select(typeName => AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.FullName?.StartsWith(nameof(HNMO), StringComparison.Ordinal) ?? false)
                .Select(a => a.GetType(typeName))
                .FirstOrDefault(t => t is not null))
            .ToList();

        Assert.That(allTypes, Has.Count.EqualTo(37));
        Assert.That(allTypes.All(t => t is not null), Is.True);
        foreach (var type in allTypes)
        {
            Assert.That(type!.GetPluralizedTypeCaption(en), Is.Not.Empty, $"{type!.Name} EN");
            Assert.That(type.GetPluralizedTypeCaption(vi), Is.Not.Empty, $"{type.Name} VI");
        }
    }

    private static void SetCulture(string culture)
    {
        var ci = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = ci;
        CultureInfo.CurrentUICulture = ci;
        Resources.Culture = ci;
    }

    private static ClaimsPrincipal CreatePrincipal(string id, string name) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, id),
                new Claim(ClaimTypes.Name, name),
                new Claim(ClaimTypes.Role, AdminRoles.Administrator),
            ],
            "test"));

    private static BunitContext CreateNavMenuContext(string season, string userName, AdminUserUiPreferencesService uiPrefs, params string[] policies)
        => CreateNavMenuContext(season, CreatePrincipal(Guid.NewGuid().ToString("D"), userName), uiPrefs, policies);

    private static BunitContext CreateNavMenuContext(string season, ClaimsPrincipal principal, AdminUserUiPreferencesService uiPrefs, params string[] policies)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized(principal.Identity!.Name!);
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(policies);
        if (principal.FindFirstValue(ClaimTypes.NameIdentifier) is { } id)
        {
            authorization.SetClaims(new Claim(ClaimTypes.NameIdentifier, id));
        }

        var cfgContext = new Mock<IConfigurationContext>();
        cfgContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(cfgContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(uiPrefs);
        context.Services.AddSingleton<IPacketCaptureService>(new TestCaptureService());
        context.Services.AddSingleton(new AdminPanelSeason(season));
        return context;
    }

    private static IRenderedComponent<NavMenu> RenderLoaded(BunitContext context)
    {
        var menu = context.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(15));
        return menu;
    }

    private static void OpenAllGroups(IRenderedComponent<NavMenu> menu)
    {
        const string closed = ".hn-nav-group__toggle[aria-expanded='false']";
        while (menu.FindAll(closed).Count > 0)
        {
            ClickWithRetry(menu, closed);
        }
    }

    private static void ClickWithRetry(IRenderedComponent<NavMenu> menu, string selector)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                menu.Find(selector).ClickAsync().GetAwaiter().GetResult();
                return;
            }
            catch (Bunit.Rendering.UnknownEventHandlerIdException) when (attempt < 10)
            {
                Thread.Sleep(20);
            }
        }
    }
}
