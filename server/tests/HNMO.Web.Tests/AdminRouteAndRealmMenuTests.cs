// <copyright file="AdminRouteAndRealmMenuTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using AngleSharp.Dom;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Map.Map;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using AdminResources = HNMO.Web.AdminPanel.Properties.Resources;
using Guild = HNMO.DataModel.Entities.Guild;
using SharedResources = HNMO.Web.Shared.Properties.Resources;

/// <summary>
/// Guards that 1.0.8 AdminPanel consolidation preserves all 12 navigation groups and all 108 routes from 1.0.7
/// (<c>fe3e32f87</c>), and renders accurate per-realm menu entries for <c>Season 6.3</c>, <c>Season 9</c>, and <c>Arena</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminRouteAndRealmMenuTests
{
    private static readonly string[] ExpectedRenderedGroupOrderWithoutAdvanced =
    [
        "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
        "shared", "players", "shops", "events", "rules",
        "items", "world", "system", "help",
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
    private bool _previousTestTools;

    /// <summary>Runs tests in English for predictable captions.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = false;
    }

    /// <summary>Restores the previous UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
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

        // All 14 navigation groups are retained in exact menu order and 1.1.0 holds >= 108 catalog entries.
        Assert.That(AdminNavCatalog.Groups, Has.Count.EqualTo(14));
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Is.EqualTo(new[]
        {
            "start-here", "identity-website", "connection-server", "payments-vip", "team-access",
            "shared", "players", "shops", "events", "rules",
            "items", "world", "system", "help",
        }));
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
                if (route is "stripe" or "test-tools")
                {
                    Assert.That(AdminNavAccess.CanOpenUrl(route, allPolicySet), Is.False, $"1.0.7 test route '/{route}' must be blocked when AreTestToolsAvailable is false");
                }
                else
                {
                    Assert.That(AdminNavAccess.CanOpenUrl(route, allPolicySet), Is.True, $"1.0.7 route '/{route}' failed AdminNavAccess.CanOpenUrl");
                }
            }

            AdminPanelEnvironment.AreTestToolsAvailable = true;
            Assert.That(AdminNavAccess.CanOpenUrl("stripe", allPolicySet), Is.True, "1.0.7 route '/stripe' opens in test mode");
            Assert.That(AdminNavAccess.CanOpenUrl("test-tools", allPolicySet), Is.True, "1.0.7 route '/test-tools' opens in test mode");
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
    /// Verifies each realm (<c>Season 6.3</c>, <c>Season 9</c>, <c>Arena</c>, and <c>Classic</c> via stub) keeps
    /// all 12 groups, shared/host-profile sections intact, and displays the expected realm-specific menu items.
    /// </summary>
    /// <param name="season">The active <see cref="HnmoSeasonInstance"/> (or Classic stub) key.</param>
    /// <param name="expectedVisibleRoutes">Routes that must appear in the rendered <see cref="NavMenu"/>.</param>
    /// <param name="expectedHiddenRoutes">Routes that must be hidden in this realm.</param>
    [TestCase(
        HnmoSeasonInstance.SeasonSix,
        new[] { "host-profile", "accounts", "bots", "s6-events", "s9-events", "gremory-case", "mounts", "autoplay" },
        new[] { "arena", "s9-systems", "stripe", "test-tools" })]
    [TestCase(
        HnmoSeasonInstance.SeasonNine,
        new[] { "host-profile", "accounts", "bots", "s9-systems", "s9-events", "gremory-case", "mounts", "autoplay" },
        new[] { "arena", "stripe", "test-tools" })]
    [TestCase(
        HnmoSeasonInstance.Arena,
        new[] { "host-profile", "accounts", "bots", "arena", "s9-events", "autoplay" },
        new[] { "s9-systems", "mounts", "stripe", "test-tools" })]
    [TestCase(
        "classic",
        new[] { "host-profile", "accounts", "bots", "s9-events", "autoplay", "cash-shop-catalog", "worlds" },
        new[] { "arena", "s9-systems", "mounts", "stripe", "test-tools" })]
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

        // The 14 navigation groups stay rendered on every realm.
        var renderedGroups = menu.FindAll("li[data-nav-group]").Select(li => li.GetAttribute("data-nav-group")).ToList();
        Assert.That(renderedGroups, Is.EqualTo(ExpectedRenderedGroupOrderWithoutAdvanced));

        // Shared and split host groups remain intact regardless of active realm.
        var identityHrefs = menu.Find("#nav-group-items-identity-website").QuerySelectorAll("a.nav-link[href]")
            .Select(a => a.GetAttribute("href")).ToList();
        Assert.That(identityHrefs, Does.Contain("host-profile").And.Contain("website-appearance"));
        var connectionHrefs = menu.Find("#nav-group-items-connection-server").QuerySelectorAll("a.nav-link[href]")
            .Select(a => a.GetAttribute("href")).ToList();
        Assert.That(connectionHrefs, Does.Contain("server-control"));
        var startHereHrefs = menu.Find("#nav-group-items-start-here").QuerySelectorAll("a.nav-link[href]")
            .Select(a => a.GetAttribute("href")).ToList();
        Assert.That(startHereHrefs, Does.Contain("seasons"));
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

    /// <summary>
    /// Broad route render sweep: renders every routable AdminPanel <c>@page</c> against seeded multi-language
    /// <see cref="LocalizedString"/> metadata (<c>Name||de=..||vi=..||@src=..||@stamp=..</c>) in EN and VI and
    /// asserts no rendered UI leaks raw <c>||</c>, <c>@src=</c>, or <c>@stamp=</c>.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AllRoutableAdminPagesRenderWithoutRawLocalizedStringLeaksAsync()
    {
        var pageTypes = typeof(AdminNavCatalog).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract
                && typeof(IComponent).IsAssignableFrom(t)
                && t != typeof(HNMO.Web.AdminPanel.Pages.PublicItemTrail) // Only leads on to the page Community.
                && t != typeof(HNMO.Web.AdminPanel.Pages.CustomBrandingEditor) // Only leads on to the page Brand.
                && t.GetCustomAttributes<RouteAttribute>(inherit: false).Any())
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        Assert.That(pageTypes.Count, Is.GreaterThanOrEqualTo(100));

        var failures = new List<string>();
        var prevUi = CultureInfo.CurrentUICulture;
        var prevAdmin = AdminResources.Culture;
        var prevShared = SharedResources.Culture;
        try
        {
            foreach (var language in new[] { "en", "vi" })
            {
                var culture = CultureInfo.GetCultureInfo(language);
                CultureInfo.CurrentUICulture = culture;
                AdminResources.Culture = culture;
                SharedResources.Culture = culture;

                foreach (var pageType in pageTypes)
                {
                    await using var ui = new BunitContext();
                    ui.JSInterop.Mode = JSRuntimeMode.Loose;

                    var (gameConfig, server, connectServer, account, guild, map, provider) = await CreateSeededLeakCheckGraphAsync().ConfigureAwait(false);
                    ConfigureLeakCheckServices(ui, gameConfig, server, account, guild, map, provider);
                    ui.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", isInteractive: true));

                    var parameters = BuildRouteParameters(pageType, account, guild, map, connectServer);
                    var cut = ui.Render(builder =>
                    {
                        builder.OpenComponent(0, pageType);
                        builder.AddMultipleAttributes(1, parameters);
                        builder.CloseComponent();
                    });

                    try
                    {
                        cut.WaitForState(() => cut.FindAll("details.page-help").Count > 0, TimeSpan.FromSeconds(5));
                    }
                    catch (Bunit.Extensions.WaitForHelpers.WaitForFailedException ex)
                    {
                        Assert.Fail($"Page {pageType.Name} ({language}) did not render details.page-help: {ex.Message}\nMarkup: {cut.Markup[..Math.Min(cut.Markup.Length, 400)]}");
                    }
                    try
                    {
                        cut.WaitForState(() => !cut.Markup.Contains(AdminResources.Loading, StringComparison.Ordinal), TimeSpan.FromMilliseconds(500));
                    }
                    catch (Bunit.Extensions.WaitForHelpers.WaitForFailedException)
                    {
                    }

                    var renderedTexts = ExtractVisibleMarkupAndAttributes(cut.Nodes).ToList();
                    foreach (var text in renderedTexts)
                    {
                        if (text.Contains("||", StringComparison.Ordinal)
                            || text.Contains("@src=", StringComparison.Ordinal)
                            || text.Contains("@stamp=", StringComparison.Ordinal))
                        {
                            failures.Add($"{pageType.Name} ({language}): {text}");
                        }
                    }
                }
            }
        }
        finally
        {
            AdminResources.Culture = prevAdmin;
            SharedResources.Culture = prevShared;
            CultureInfo.CurrentUICulture = prevUi;
        }

        Assert.That(failures, Is.Empty, "Rendered AdminPanel pages leaked raw LocalizedString markers:\n" + string.Join('\n', failures));
    }

    private static BunitContext CreateLoadedNavMenuContext(string season)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AllPolicies);

        var configId = Guid.NewGuid();
        var gameConfig = new HNMO.Persistence.BasicModel.GameConfiguration
        {
            Id = configId,
        };
        if (string.Equals(season, "classic", StringComparison.OrdinalIgnoreCase))
        {
            var lorencia = new HNMO.Persistence.BasicModel.GameMapDefinition
            {
                Number = 0,
                Name = "Lorencia",
                IntroducedIn = GameVersion.Version097d,
                IsActive = true,
            };
            gameConfig.Maps.Add(lorencia);
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(configId));
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(dataSource.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IPacketCaptureService>());
        context.Services.AddSingleton(new AdminPanelSeason(season));
        return context;
    }

    private static IEnumerable<string> ExtractVisibleMarkupAndAttributes(INodeList nodes)
    {
        foreach (var node in nodes)
        {
            if (node is IElement element)
            {
                if (element.TagName is "SCRIPT" or "STYLE")
                {
                    continue;
                }

                foreach (var attr in element.Attributes)
                {
                    if (!string.IsNullOrEmpty(attr.Value))
                    {
                        yield return attr.Value;
                    }
                }
            }
            else if (node.NodeType == NodeType.Text && node.TextContent.Length > 0)
            {
                yield return node.TextContent;
            }

            foreach (var childText in ExtractVisibleMarkupAndAttributes(node.ChildNodes))
            {
                yield return childText;
            }
        }
    }

    private static async ValueTask<(GameConfiguration Game, GameServerDefinition Server, ConnectServerDefinition ConnectServer, Account Account, Guild Guild, GameMapDefinition Map, InMemoryPersistenceContextProvider Provider)> CreateSeededLeakCheckGraphAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();

        var item = setup.CreateNew<ItemDefinition>();
        item.Group = 0;
        item.Number = 0;
        item.Name = "Kris||de=KrisDE||vi=Dao Găm||@src=Kris||@stamp=1";
        item.IntroducedIn = GameVersion.Version097d;
        item.IsActive = true;
        game.Items.Add(item);

        var skill = setup.CreateNew<Skill>();
        skill.Number = 4;
        skill.Name = "Fire Ball||de=Feuerball||vi=Cầu Lửa||@src=FireBall||@stamp=1";
        game.Skills.Add(skill);

        var monster = setup.CreateNew<MonsterDefinition>();
        monster.Number = 0;
        monster.Designation = "Bull Fighter||de=BullDE||vi=Quái Bò||@src=Bull||@stamp=1";
        monster.NpcWindow = NpcWindow.Undefined;

        var npc = setup.CreateNew<MonsterDefinition>();
        npc.Number = 253;
        npc.Designation = "Potion Girl Amy||de=AmyDE||vi=Cô Bé Thuốc||@src=Amy||@stamp=1";
        npc.NpcWindow = NpcWindow.Merchant;
        var merchantStore = setup.CreateNew<ItemStorage>();
        npc.MerchantStore = merchantStore;
        game.Monsters.Add(monster);
        game.Monsters.Add(npc);

        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia||de=LorenciaDE||vi=Thành Lorencia||@src=Lorencia||@stamp=1";
        map.IntroducedIn = GameVersion.Version097d;
        map.IsActive = true;
        map.TerrainData = new byte[ushort.MaxValue + 3];

        var spawn = setup.CreateNew<MonsterSpawnArea>();
        spawn.GameMap = map;
        spawn.MonsterDefinition = monster;
        spawn.Quantity = 2;
        spawn.X1 = 100;
        spawn.Y1 = 100;
        spawn.X2 = 110;
        spawn.Y2 = 110;
        map.MonsterSpawns.Add(spawn);

        var enterGate = setup.CreateNew<EnterGate>();
        enterGate.Number = 1;
        enterGate.TargetGate = setup.CreateNew<ExitGate>();
        enterGate.TargetGate.Map = map;
        enterGate.TargetGate.X1 = 120;
        enterGate.TargetGate.Y1 = 120;
        enterGate.TargetGate.X2 = 125;
        enterGate.TargetGate.Y2 = 125;
        map.EnterGates.Add(enterGate);

        var warp = setup.CreateNew<WarpInfo>();
        warp.Index = 1;
        warp.Name = "Lorencia Warp||de=LorenciaDE||vi=Dịch chuyển Lorencia||@src=Warp||@stamp=1";
        warp.Gate = enterGate.TargetGate;
        game.WarpList.Add(warp);

        game.Maps.Add(map);

        var drop = setup.CreateNew<DropItemGroup>();
        drop.Description = "Lorencia Drops||de=DropsDE||vi=Rớt đồ Lorencia||@src=Drops||@stamp=1";
        drop.PossibleItems.Add(item);
        game.DropItemGroups.Add(drop);

        var server = setup.CreateNew<GameServerDefinition>();
        server.ServerID = 0;
        server.Description = "Main";
        server.GameConfiguration = game;
        server.ServerConfiguration = setup.CreateNew<GameServerConfiguration>();

        var connectServer = setup.CreateNew<ConnectServerDefinition>();
        connectServer.ServerId = 0;
        connectServer.Description = "CS";

        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var players = provider.CreateNewPlayerContext(game);
        var account = players.CreateNew<Account>();
        account.LoginName = "ann";
        account.EMail = "ann@example.test";
        account.State = AccountState.Normal;
        var ch = players.CreateNew<Character>();
        ch.Name = "AnnHero";
        ch.CurrentMap = map;
        ch.Inventory = players.CreateNew<ItemStorage>();
        account.Characters.Add(ch);
        await players.SaveChangesAsync().ConfigureAwait(false);

        using var guildCtx = provider.CreateNewGuildContext();
        var guild = guildCtx.CreateNew<Guild>();
        guild.Name = "Knights";
        await guildCtx.SaveChangesAsync().ConfigureAwait(false);

        return (game, server, connectServer, account, guild, map, provider);
    }

    private static void ConfigureLeakCheckServices(
        BunitContext ui,
        GameConfiguration gameConfig,
        GameServerDefinition gameServerDef,
        Account account,
        Guild guild,
        GameMapDefinition map,
        InMemoryPersistenceContextProvider provider)
    {
        var services = ui.Services;
        services.AddLogging();
        services.AddLocalization();
        services.AddMemoryCache();
        services.AddToasts();

        var configRoot = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        services.AddSingleton<IConfiguration>(configRoot);
        services.AddAdminPanelAuth(configRoot);
        ui.AddAdministratorAuthorization();

        services.AddSingleton<IPersistenceContextProvider>(provider);
        var migratable = new Mock<IMigratableDatabaseContextProvider>();
        migratable.Setup(m => m.RepositoryProvider).Returns(provider.RepositoryProvider);
        services.AddSingleton(migratable.Object);

        var gameSource = new Mock<IDataSource<GameConfiguration>>();
        gameSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        services.AddSingleton(gameSource.Object);

        var accountContext = provider.CreateNewPlayerContext(gameConfig);
        var accountSource = new Mock<IDataSource<Account>>();
        accountSource.Setup(s => s.IsSupporting(typeof(Account))).Returns(true);
        accountSource.Setup(s => s.GetAll(typeof(Account))).Returns(new[] { account });
        accountSource.Setup(s => s.Get(account.GetId())).Returns((HNMO.Persistence.IIdentifiable)account);
        accountSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        accountSource.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        accountSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(accountContext);
        accountSource.Setup(s => s.Dispose()).Callback(accountContext.Dispose);
        services.AddSingleton<IDataSource<Account>>(_ => accountSource.Object);

        var loginMock = new Mock<ILoginServer>();
        loginMock.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        services.AddSingleton(loginMock.Object);

        var plugInManager = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        var mapInit = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var mediator = new ConfigurationChangeMediator();
        var gameContext = new GameContext(gameConfig, provider, mapInit, NullLoggerFactory.Instance, plugInManager, NullDropGenerator.Instance, mediator);
        gameContext.StopPeriodicTasks();
        services.AddSingleton(gameContext);
        mapInit.PlugInManager = plugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var gameServerMock = new Mock<IGameServer>();
        gameServerMock.Setup(s => s.Id).Returns(0);
        gameServerMock.Setup(s => s.Description).Returns("Main");
        var providerServerMock = gameServerMock.As<IGameServerContextProvider>();
        var serverContext = new HNMO.GameServer.GameServerContext(
            gameServerDef,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            loginMock.Object,
            new Mock<IFriendServer>().Object,
            provider,
            mapInit,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            mediator);
        serverContext.StopPeriodicTasks();
        services.AddSingleton(serverContext);
        providerServerMock.Setup(s => s.Context).Returns(serverContext);

        var manageableList = new List<IManageableServer> { gameServerMock.Object };
        services.AddSingleton<IList<IManageableServer>>(manageableList);
        var serverProviderMock = new Mock<IServerProvider>();
        serverProviderMock.Setup(p => p.Servers).Returns(manageableList);
        services.AddSingleton(serverProviderMock.Object);

        services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
        services.AddSingleton(plugInManager);
        services.AddSingleton<SetupService>();
        services.AddSingleton<ConfigurationSearchIndexCache>();
        services.AddSingleton<OnlinePlayerHistory>();
        services.AddSingleton<PacketAnalyzerProvider>();
        services.AddSingleton<WorldEditorDataService>();
        services.AddSingleton<IServerRestartService, NoOpServerRestartService>();
        services.AddSingleton<IHostSettingsService, HostSettingsService>();
        services.AddHttpClient();
        services.AddSingleton<HostOverviewService>();
        services.AddSingleton(new WebsiteThemePictures(null));

        var adminUsers = new Mock<IAdminUserRepository>();
        adminUsers.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<AdminUser>());
        services.AddSingleton(adminUsers.Object);
        var apiKeys = new Mock<IApiKeyRepository>();
        apiKeys.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ApiKey>());
        services.AddSingleton(apiKeys.Object);
        services.AddSingleton<IAdminAuditRepository>(new InMemoryAdminAuditRepository());

        services.AddSingleton(new Mock<IConnectServerInstanceManager>().Object);
        services.AddSingleton(new Mock<IGameServerInstanceManager>().Object);
        services.AddSingleton(new Mock<IBackupService>().Object);
        services.AddSingleton(new Mock<IDatabaseSnapshotService>().Object);
        var mapController = new Mock<IMapController>();
        mapController.Setup(c => c.Players).Returns(new ConcurrentDictionary<int, Player>());
        var mapFactory = new Mock<IMapFactory>();
        mapFactory.Setup(m => m.GetMapContainerIdentifier(It.IsAny<int>(), It.IsAny<Guid>())).Returns("map-0");
        mapFactory.Setup(m => m.CreateMapAsync(It.IsAny<HNMO.Web.Map.IObservableGameServer>(), It.IsAny<Guid>())).ReturnsAsync(mapController.Object);
        services.AddSingleton(mapFactory.Object);

        services.AddSingleton(new AdminWriteSettings { ReadOnly = false });
        services.AddSingleton(new AdminAuditSettings());
        services.AddSingleton(new AdminLogAccess { LocalFilesAvailable = false });
        services.AddSingleton(new AdminChangeConfirmation(TimeProvider.System));
        var rbac = new Mock<IAdminRbacService>();
        rbac.Setup(r => r.GetRolesAsync(default)).ReturnsAsync([]);
        rbac.Setup(r => r.GetUserRolesAsync(default)).ReturnsAsync([]);
        services.AddSingleton(rbac.Object);
        services.AddScoped<AdminOperationExecutor>(_ => AdminOperationTestServices.CreateExecutor());
        var opContext = new Mock<IAdminOperationContext>();
        opContext.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("route-sweep", "route-sweep", "panel", [AdminRoles.Administrator]));
        services.AddScoped<IAdminOperationContext>(_ => opContext.Object);

        services.AddScoped<ModalService>();
        services.AddScoped<IModalService>(sp => sp.GetRequiredService<ModalService>());
        services.AddScoped<ILookupController, PersistentObjectsLookupController>();
        services.AddScoped<CreationPanelService>();
        services.AddScoped<NavigationHistory>();
        services.AddScoped<LoadingOverlayService>();
        services.AddScoped<IChangeNotificationService, ChangeNotificationService>();
        services.AddScoped<IAdminReadModel, AdminReadModel>();
        services.AddScoped<DataUpdateService>();
        services.AddScoped<ConfigurationCaptionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<IDataService<Account>>(sp => sp.GetRequiredService<AccountService>());
        services.AddScoped<IGuildMemberEnricher, CharacterGuildMemberEnricher>();
        services.AddScoped<GuildService>();
        services.AddScoped<IGuildService>(sp => sp.GetRequiredService<GuildService>());
        services.AddScoped<IDataService<GuildListItem>>(sp => sp.GetRequiredService<GuildService>());
        services.AddScoped<PlugInController>();
        services.AddScoped<IDataService<PlugInConfigurationViewItem>>(sp => sp.GetRequiredService<PlugInController>());
        services.AddScoped<ChatCommandController>();
        services.AddScoped<IDataService<ChatCommandViewItem>>(sp => sp.GetRequiredService<ChatCommandController>());
        services.AddScoped<AdminUserManagementService>();
        services.AddScoped<CastleSiegeManagementService>();
        services.AddScoped<LoggedInAccountService>();
        services.AddScoped<IDataService<LoggedInAccount>>(sp => sp.GetRequiredService<LoggedInAccountService>());
        services.AddScoped<OfflineAccountService>();
        services.AddScoped<IDataService<OfflineAccount>>(sp => sp.GetRequiredService<OfflineAccountService>());
        services.AddScoped<BotAccountService>();
        services.AddScoped<IDataService<BotAccount>>(sp => sp.GetRequiredService<BotAccountService>());
        services.AddSingleton(new LoggingConfigurationService(Path.Combine(Path.GetTempPath(), "hnmo-routesweep-logging.json")));
        services.AddDataProtection();
        services.AddSingleton(sp => new DiscordConfigurationService(
            Path.Combine(Path.GetTempPath(), "hnmo-routesweep-discord.json"),
            configRoot,
            new WebhookSecretProtector(sp.GetRequiredService<IDataProtectionProvider>())));
        services.AddSingleton(sp => new WebsiteMailSettingsStore(
            new HNMO.GameLogic.PlugIns.HnmoStateStore(Path.Combine(Path.GetTempPath(), $"hnmo-routesweep-mail-{Guid.NewGuid():N}.json")),
            sp.GetRequiredService<IDataProtectionProvider>()));
        services.AddAdminReadOperations();

        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    private static Dictionary<string, object> BuildRouteParameters(Type pageType, Account account, Guild guild, GameMapDefinition map, ConnectServerDefinition connectServer)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var prop in pageType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetCustomAttribute<ParameterAttribute>() is null)
            {
                continue;
            }

            object? value = prop.Name switch
            {
                "LoginName" => account.LoginName,
                "GuildId" => guild.GetId(),
                "GameServerId" or "gameServerId" => 0,
                "MapId" or "mapId" => map.GetId(),
                "TypeString" or "typeString" when pageType == typeof(EditAccount) => typeof(Account).FullName,
                "TypeString" or "typeString" => typeof(GameMapDefinition).FullName,
                "Id" when pageType == typeof(EditConnectionServer) => connectServer.GetId(),
                "Id" when pageType == typeof(EditAccount) => account.GetId(),
                "Id" => map.GetId(),
                "AccountId" => account.GetId(),
                _ => null,
            };
            if (value is not null && prop.PropertyType.IsInstanceOfType(value))
            {
                result[prop.Name] = value;
            }
        }

        return result;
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
                    menu.InvokeAsync(() =>
                    {
                        var buttons = menu.FindAll(closed);
                        if (buttons.Count > 0)
                        {
                            buttons[0].Click();
                        }
                    }).GetAwaiter().GetResult();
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
