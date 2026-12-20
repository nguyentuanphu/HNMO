// <copyright file="I301Al3SharedHostUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// bUnit and service integration tests for i301 Slice AL-3: 0-season Shared Host navigation hiding,
/// standalone realm shared-route hiding across <c>s6</c>/<c>s9</c>/<c>arena</c>/<c>classic</c>,
/// EN/VI Shared Host and <c>hnmo_s6</c> labels, login wording, and <see cref="SeasonPanels"/> integration.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class I301Al3SharedHostUiTests
{
    private static readonly string[] AllPolicies =
    [
        AdminPolicies.Administrator,
        AdminPolicies.Operator,
        AdminPolicies.CashShop,
        AdminPolicies.Viewer,
    ];

    private static readonly string[] RealmMenuGroups =
    [
        "players",
        "shops",
        "events",
        "rules",
        "items",
        "skills",
        "world",
    ];

    private CultureInfo _previousUiCulture = null!;
    private CultureInfo _previousCulture = null!;
    private string? _previousHostMode;
    private Func<string?>? _previousLauncherUrlHook;

    /// <summary>Saves culture, host mode environment variable, and test hooks.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        this._previousLauncherUrlHook = ServerControl.LauncherUrlForTests;
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, null);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores culture, host mode environment variable, and test hooks.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._previousHostMode);
        ServerControl.LauncherUrlForTests = this._previousLauncherUrlHook;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
    }

    /// <summary>
    /// Verifies that 0-season Shared Host mode (<see cref="HnmoHostMode.Shared"/> via <see cref="AdminPanelSeason"/>
    /// or <c>HNMO_HOST_MODE=shared</c>) hides all realm/world menus and raw config editors while keeping host and
    /// shared groups visible even when no <c>GameConfiguration</c> exists.
    /// </summary>
    /// <param name="viaEnvironmentVariable">Whether to activate Shared Host mode via <c>HNMO_HOST_MODE=shared</c> instead of DI.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void SharedHostZeroSeasonNavMenuHidesRealmAndWorldMenus(bool viaEnvironmentVariable)
    {
        if (viaEnvironmentVariable)
        {
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
        }

        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
        };

        using var context = CreateNavMenuContext(
            viaEnvironmentVariable ? null : "shared",
            settings,
            hasGameConfiguration: false);

        var menu = context.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(10));
        OpenAllGroups(menu);

        var renderedGroups = menu.FindAll("li[data-nav-group]")
            .Select(li => li.GetAttribute("data-nav-group") ?? string.Empty)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(renderedGroups, Does.Contain("dashboard").And.Contain("profile").And.Contain("shared").And.Contain("help"));
            foreach (var realmGroup in RealmMenuGroups)
            {
                Assert.That(renderedGroups, Does.Not.Contain(realmGroup), $"Shared Host must hide realm group '{realmGroup}'.");
            }

            var hrefs = menu.FindAll(".hn-nav-group__items a.nav-link[href]")
                .Select(a => a.GetAttribute("href") ?? string.Empty)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.That(hrefs, Does.Contain("")
                .And.Contain("host-profile")
                .And.Contain("website-appearance")
                .And.Contain("bank-topups")
                .And.Contain("topup-milestones")
                .And.Contain("seasons")
                .And.Contain("server-control"));
            Assert.That(hrefs, Does.Contain("accounts").And.Contain("bans").And.Contain("news"));
            Assert.That(hrefs, Does.Not.Contain("guilds")
                .And.Not.Contain("market")
                .And.Not.Contain("timetable")
                .And.Not.Contain("servers")
                .And.Not.Contain("item-definitions")
                .And.Not.Contain("worlds")
                .And.Not.Contain("logged-in")
                .And.Not.Contain("economy-dashboard")
                .And.Not.Contain("setup")
                .And.Not.Contain("create-game-server"));
            Assert.That(menu.FindAll(".hn-nav-raw"), Is.Empty);
            Assert.That(menu.FindAll("a.nav-link[href='setup']"), Is.Empty);
            Assert.That(menu.FindAll("#nav-shared-host-hint"), Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that standalone realm panels (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) hide all routes
    /// classified by <see cref="SeasonPanels.IsSharedHostSettingsRoute"/> and render a clean link/redirect hint back
    /// to <see cref="SeasonPanels.SharedHostSettingsUrl"/>.
    /// </summary>
    /// <param name="realmSeason">Target canonical realm season key.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public void StandaloneRealmNavMenuHidesSharedRoutesAndShowsSharedHostHint(string realmSeason)
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "realm");
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        using var context = CreateNavMenuContext(realmSeason, settings, hasGameConfiguration: true);
        var menu = context.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll("#nav-group-players").Count == 1 && menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(10));
        OpenAllGroups(menu);

        var renderedHrefs = menu.FindAll(".hn-nav-group__items a.nav-link[href]")
            .Select(a => a.GetAttribute("href") ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var sharedRoutesInCatalog = AdminNavCatalog.Entries
            .Where(e => SeasonPanels.IsSharedHostSettingsRoute(e.Route))
            .Select(e => e.Route)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(sharedRoutesInCatalog, Does.Contain("host-profile")
                .And.Contain("website-appearance")
                .And.Contain("bank-topups")
                .And.Contain("topup-milestones"));
            foreach (var sharedRoute in sharedRoutesInCatalog)
            {
                Assert.That(renderedHrefs, Does.Not.Contain(sharedRoute), $"[{realmSeason}] must hide shared route '{sharedRoute}'.");
            }

            Assert.That(renderedHrefs, Does.Not.Contain("host-profile")
                .And.Not.Contain("website-appearance")
                .And.Not.Contain("bank-topups")
                .And.Not.Contain("topup-milestones"));

            Assert.That(renderedHrefs, Does.Contain("guilds").And.Contain("servers").And.Contain("worlds").And.Contain("item-definitions"));
            if (realmSeason is HnmoSeasonInstance.SeasonSix or HnmoSeasonInstance.SeasonNine)
            {
                Assert.That(renderedHrefs, Does.Contain("market"));
            }
            else if (realmSeason == HnmoSeasonInstance.Arena)
            {
                Assert.That(renderedHrefs, Does.Contain("arena"));
            }

            Assert.That(menu.Find("#nav-shared-host-link").GetAttribute("href"), Is.EqualTo("http://localhost:8095/accounts"));
        });

        // Navigating to a shared host route on a realm panel surfaces the route-specific redirect hint back to SharedHostSettingsUrl.
        var nav = context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("http://localhost/vip");
        menu.WaitForState(() => menu.FindAll("#nav-shared-host-redirect-link").Count == 1, TimeSpan.FromSeconds(5));
        Assert.That(menu.Find("#nav-shared-host-redirect-link").GetAttribute("href"), Is.EqualTo("http://localhost:8095/vip"));
    }

    /// <summary>
    /// Verifies EN/VI localized labels for <c>"shared"</c> vs realm IDs in <see cref="SeasonChooser"/>
    /// and <see cref="SeasonSwitcher"/> without duplicating the Shared Host button.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="expectedSharedLabel">Expected localized Shared Host label.</param>
    [TestCase("en", "Shared Host")]
    [TestCase("vi", "Máy chủ dùng chung")]
    public void SeasonChooserAndSwitcherDistinguishSharedFromRealmsInEnAndVi(string cultureName, string expectedSharedLabel)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var settingsService = new Mock<IHostSettingsService>();
        settingsService.Setup(s => s.Load()).Returns(settings);

        using var sharedCtx = new BunitContext();
        sharedCtx.Services.AddSingleton(settingsService.Object);
        sharedCtx.Services.AddSingleton(new AdminPanelSeason("shared"));

        var chooser = sharedCtx.Render<SeasonChooser>();
        var switcher = sharedCtx.Render<SeasonSwitcher>();

        Assert.Multiple(() =>
        {
            Assert.That(chooser.FindAll("#season-button-shared"), Has.Count.EqualTo(1));
            Assert.That(chooser.Find("#season-button-shared .season-button-name").TextContent, Is.EqualTo(expectedSharedLabel));
            Assert.That(chooser.Find("#season-button-shared").ClassList, Does.Contain("is-current"));
            Assert.That(chooser.Find("#season-button-s6 .season-button-name").TextContent, Is.EqualTo("Season 6.3"));
            Assert.That(chooser.Find("#season-button-s9 .season-button-name").TextContent, Is.EqualTo("Season 9"));
            Assert.That(chooser.Find("#season-button-arena .season-button-name").TextContent, Is.EqualTo(cultureName == "vi" ? "Đấu trường" : "Arena"));
            Assert.That(chooser.Find("#season-button-classic .season-button-name").TextContent, Is.EqualTo(cultureName == "vi" ? "Cổ điển 0.97d" : "Classic 0.97d"));

            Assert.That(switcher.Find("#season-switch-shared").TextContent, Is.EqualTo(expectedSharedLabel));
            Assert.That(switcher.Find("#season-switch-shared").GetAttribute("aria-current"), Is.EqualTo("page"));
            Assert.That(chooser.Find("#season-button-s6").GetAttribute("href"), Is.EqualTo("http://localhost:8099/"));
            Assert.That(switcher.Find("#season-switch-s6").GetAttribute("href"), Is.EqualTo("http://localhost:8099/"));
            Assert.That(switcher.Find("#season-switch-s9").GetAttribute("href"), Is.EqualTo("http://localhost:8096/"));
            Assert.That(switcher.Find("#season-switch-arena").GetAttribute("href"), Is.EqualTo("http://localhost:8097/"));
            Assert.That(switcher.Find("#season-switch-classic").GetAttribute("href"), Is.EqualTo("http://localhost:8098/"));
        });

        // Standalone Classic realm panel with S6 off points Shared switcher/chooser back to pinned Shared Host and marks Classic current.
        settings.SeasonSixEnabled = false;
        using var classicCtx = new BunitContext();
        classicCtx.Services.AddSingleton(settingsService.Object);
        classicCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));

        var classicChooser = classicCtx.Render<SeasonChooser>();
        var classicSwitcher = classicCtx.Render<SeasonSwitcher>();
        Assert.Multiple(() =>
        {
            Assert.That(classicChooser.Find("#season-button-shared").GetAttribute("href"), Is.EqualTo("http://localhost:8095/"));
            Assert.That(classicChooser.Find("#season-button-classic").ClassList, Does.Contain("is-current"));
            Assert.That(classicSwitcher.Find("#season-switch-shared").GetAttribute("href"), Is.EqualTo("http://localhost:8095/"));
            Assert.That(classicSwitcher.Find("#season-switch-classic").GetAttribute("aria-current"), Is.EqualTo("page"));
            Assert.That(classicSwitcher.Find("#season-switch-s6").TagName, Is.EqualTo("SPAN"));
        });
    }

    /// <summary>
    /// Verifies <see cref="SeasonsPage"/> renders the Shared Host card, <c>hnmo_s6</c> database label,
    /// and realm-to-Shared-Host redirect link in both English and Vietnamese.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="expectedSharedLabel">Expected Shared Host heading.</param>
    [TestCase("en", "Shared Host")]
    [TestCase("vi", "Máy chủ dùng chung")]
    public void SeasonsPageShowsSharedHostCardHnmoS6AndRealmHint(string cultureName, string expectedSharedLabel)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            SharedHostDatabaseName = "hnmo",
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
        };

        using var sharedCtx = CreateSeasonsPageContext("shared", settings);
        var sharedCut = sharedCtx.Render<SeasonsPage>();
        Assert.Multiple(() =>
        {
            Assert.That(sharedCut.Find("#season-card-shared").TextContent, Does.Contain(expectedSharedLabel));
            Assert.That(sharedCut.Find("#season-card-shared").TextContent, Does.Contain("8095"));
            Assert.That(sharedCut.Find("#season-card-s6").TextContent, Does.Contain("8099"));
            Assert.That(sharedCut.Find("#season-s6-db").TextContent, Does.Contain("hnmo_s6"));
            Assert.That(sharedCut.Find("#season-s9-db").TextContent, Does.Contain("hnmo_s9"));
            Assert.That(sharedCut.Find("#season-classic-db").TextContent, Does.Contain("hnmo_classic"));
            Assert.That(sharedCut.FindAll("#seasons-shared-host-hint"), Is.Empty);
        });

        using var s9Ctx = CreateSeasonsPageContext(HnmoSeasonInstance.SeasonNine, settings);
        var s9Cut = s9Ctx.Render<SeasonsPage>();
        Assert.Multiple(() =>
        {
            Assert.That(s9Cut.Find("#seasons-shared-host-hint").TextContent, Does.Contain(expectedSharedLabel));
            Assert.That(s9Cut.Find("#seasons-shared-host-link").GetAttribute("href"), Is.EqualTo("http://localhost:8095/seasons"));
        });
    }

    /// <summary>
    /// Verifies <see cref="Login"/> shows localized EN/VI wording for Shared Host vs standalone realm panels
    /// (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) and preserves legacy wording in AllInOne mode.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="expectedSharedTerm">Expected localized Shared Host text.</param>
    [TestCase("en", "Shared Host")]
    [TestCase("vi", "Máy chủ dùng chung")]
    public void LoginShowsSharedHostAndRealmWordingInEnAndVi(string cultureName, string expectedSharedTerm)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var standaloneSettings = new HostSettings { StandaloneSharedHostMode = true, AdminPort = 8095 };

        using (var sharedCtx = CreateLoginContext("shared", standaloneSettings))
        {
            var sharedCut = sharedCtx.Render<Login>();
            Assert.That(sharedCut.Find("#shared-host-login-note").TextContent, Does.Contain(expectedSharedTerm));
            Assert.That(sharedCut.FindAll("#secondary-login-note"), Is.Empty);
        }

        foreach (var (realmKey, expectedRealmName) in new[]
        {
            (HnmoSeasonInstance.SeasonSix, "Season 6.3"),
            (HnmoSeasonInstance.SeasonNine, "Season 9"),
            (HnmoSeasonInstance.Arena, "Arena"),
            (HnmoSeasonInstance.Classic, "Classic 0.97d"),
        })
        {
            using var realmCtx = CreateLoginContext(realmKey, standaloneSettings);
            var realmCut = realmCtx.Render<Login>();
            var note = realmCut.Find("#secondary-login-note").TextContent;
            Assert.That(note, Does.Contain(expectedSharedTerm).And.Contain(expectedRealmName), realmKey);
        }

        using var legacyCtx = CreateLoginContext(HnmoSeasonInstance.SeasonNine, new HostSettings { StandaloneSharedHostMode = false });
        var legacyCut = legacyCtx.Render<Login>();
        Assert.That(legacyCut.Find("#secondary-login-note").TextContent, Does.Contain("Season 6.3"));
    }

    /// <summary>
    /// Verifies <see cref="ServerControl"/> distinguishes <c>"shared"</c> from playable realm IDs and
    /// localizes <c>hnmo</c> vs <c>hnmo_s6</c> in EN/VI backup realm summaries.
    /// </summary>
    [Test]
    public void ServerControlDistinguishesSharedFromRealmsAndFormatsHnmoS6()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.That(
            ServerControl.RealmsText(["hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic"]),
            Is.EqualTo("Shared Host, Season 6.3, Season 9, Arena, Classic 0.97d"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        Assert.That(
            ServerControl.RealmsText(["hnmo", "hnmo_s6", "hnmo_s9"]),
            Is.EqualTo("Máy chủ dùng chung, Season 6.3, Season 9"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.That(
            ServerControl.RealmsText(["hnmo", "hnmo_s9"]),
            Is.EqualTo("Season 6.3, Season 9"));

        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        const string statusJson = """
            {"webGame":true,"database":true,"gameServer":false,"launcherEnabled":true,"isLaunching":false,"autoStartEnabled":false,"serviceInstalled":false,"hubLinked":false,"maxConcurrentSeasons":1,"backupTotalBytes":0,"backups":[],
             "realmStatuses":[
               {"season":"shared","name":"Shared Host","enabled":true,"running":true,"webReady":true,"state":"ready"},
               {"season":"s6","name":"Season 6.3","enabled":true,"running":false,"webReady":false,"state":"stopped"},
               {"season":"s9","name":"Season 9","enabled":true,"running":false,"webReady":false,"state":"stopped"}]}
            """;
        using var client = new HttpClient(new StaticJsonHandler(statusJson));
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<StopHnmoPanel>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-realm='s6']"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-realm='shared']"), Is.Empty);
            Assert.That(cut.Find("#realm-start-s6").HasAttribute("disabled"), Is.False, "Shared Host must not consume the 1-realm unlinked quota.");
        });
    }

    /// <summary>
    /// Verifies <see cref="SeasonPanels"/> integration across <c>shared</c>, <c>s6</c>, <c>s9</c>, <c>arena</c>,
    /// and <c>classic</c> in standalone Shared Host mode.
    /// </summary>
    [Test]
    public void SeasonPanelsIntegrationRoutesSharedHostAndRealmsExplicitly()
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var fromShared = SeasonPanels.ForRequest("shared", settings, "http://localhost:8095/", "http://localhost:8095/");
        var webFromS6 = SeasonPanels.ForWebsite("s6", settings, "https://example.test/admin/s6/");
        var directFromSplitS6 = SeasonPanels.ForRequest("s6", settings, "http://localhost:8099/", "http://localhost:8099/");
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRealm.SharedHostRealmId, Is.EqualTo("shared"));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true), Is.EqualTo(4));
            Assert.That(SeasonPanels.RealmAdminUrl(HnmoSeasonInstance.SeasonSix, settings, "http", "localhost"), Is.EqualTo("http://localhost:8099/"));
            Assert.That(fromShared.Select(p => p.Season), Is.EqualTo(new[] { "shared", "s6", "s9", "arena", "classic" }));
            Assert.That(fromShared.Single(p => p.IsCurrent).Season, Is.EqualTo("shared"));
            Assert.That(fromShared.Single(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://localhost:8099/"));
            Assert.That(webFromS6[0], Is.EqualTo(new SeasonPanel("shared", "https://example.test/admin/", false)));
            Assert.That(webFromS6.Single(p => p.Season == HnmoSeasonInstance.SeasonSix), Is.EqualTo(new SeasonPanel("s6", "https://example.test/admin/s6/", true)));
            Assert.That(directFromSplitS6[0].Url, Is.EqualTo("http://localhost:8095/"));
            Assert.That(directFromSplitS6.Single(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://localhost:8099/"));
            Assert.That(SeasonPanels.SharedHostSettingsUrl("shared", settings, "http", "localhost", "website"), Is.EqualTo("website"));
        });

        foreach (var realm in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
        {
            var fromRealm = SeasonPanels.ForRequest(realm, settings, "http://localhost:8095/", "http://localhost:8095/");
            Assert.Multiple(() =>
            {
                Assert.That(fromRealm.Single(p => p.IsCurrent).Season, Is.EqualTo(realm));
                Assert.That(SeasonPanels.SharedHostSettingsUrl(realm, settings, "http", "localhost", "accounts"), Is.EqualTo("http://localhost:8095/accounts"));
                Assert.That(SeasonPanels.IsSharedHostSettingsRoute("/accounts"), Is.True);
                Assert.That(SeasonPanels.IsSharedHostSettingsRoute("/guilds"), Is.False);
            });
        }
    }

    private static BunitContext CreateNavMenuContext(string? season, HostSettings settings, bool hasGameConfiguration)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("admin");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AllPolicies);

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(hasGameConfiguration ? Guid.NewGuid() : null));
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var settingsService = new Mock<IHostSettingsService>();
        settingsService.Setup(s => s.Load()).Returns(settings);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton(settingsService.Object);
        context.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IPacketCaptureService>());
        if (!string.IsNullOrWhiteSpace(season))
        {
            context.Services.AddSingleton(new AdminPanelSeason(season));
        }

        return context;
    }

    private static BunitContext CreateSeasonsPageContext(string panelSeason, HostSettings settings)
    {
        var ctx = new BunitContext();
        var settingsService = new Mock<IHostSettingsService>();
        settingsService.Setup(s => s.Load()).Returns(settings);
        settingsService.Setup(s => s.SettingsFilePath).Returns("save/hnmo-settings.json");
        settingsService.Setup(s => s.IsHubAccountLinked()).Returns(true);

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);

        ctx.Services.AddSingleton(settingsService.Object);
        ctx.Services.AddSingleton<IServerRestartService, NoOpServerRestartService>();
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(new AdminPanelSeason(panelSeason));
        return ctx;
    }

    private static BunitContext CreateLoginContext(string panelSeason, HostSettings settings)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<PageHelp>();

        var dp = new EphemeralDataProtectionProvider();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var hasher = new BCryptPasswordHasher();
        var options = Options.Create(new AdminPanelAuthOptions { Google = new AdminGoogleAuthOptions { Mode = AdminGoogleSignInMode.Disabled } });
        var users = new InMemoryAdminUserRepository();
        users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "host", NormalizedLoginName = "HOST", Email = "host@example.test", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).GetAwaiter().GetResult();

        var bootstrap = new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var availability = new AdminUserAvailabilityService(users, bootstrap);
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Host = new HostString("127.0.0.1", 8095);

        var settingsService = new Mock<IHostSettingsService>();
        settingsService.Setup(s => s.Load()).Returns(settings);

        ctx.Services.AddSingleton<IDataProtectionProvider>(dp);
        ctx.Services.AddSingleton<IAdminUserRepository>(users);
        ctx.Services.AddSingleton<IAdminUserExternalLoginRepository>(new InMemoryAdminUserExternalLoginRepository(users));
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton(protector);
        ctx.Services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        ctx.Services.AddSingleton(bootstrap);
        ctx.Services.AddSingleton(availability);
        ctx.Services.AddSingleton<SignInTicketService>();
        ctx.Services.AddSingleton<TrustedBrowserService>();
        ctx.Services.AddSingleton(new AdminGoogleAuthStateStore(dp));
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        ctx.Services.AddScoped<AdminUserStore>();
        ctx.Services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        ctx.Services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddSingleton(new AdminAuditSettings());
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        ctx.Services.AddSingleton(Mock.Of<IHttpClientFactory>());
        ctx.Services.AddScoped<AdminGoogleAuthService>();
        ctx.Services.AddSingleton(settingsService.Object);
        ctx.Services.AddSingleton(new AdminPanelSeason(panelSeason));
        return ctx;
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

    private sealed class StaticJsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
