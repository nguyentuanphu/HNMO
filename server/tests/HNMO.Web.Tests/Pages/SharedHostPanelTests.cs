// <copyright file="SharedHostPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// The admin panel of the Shared Host (i301 row 3): it has the accounts and the settings of the whole server, but no
/// world. Its pages work without a game configuration, and a page of a season leads to the seasons instead of failing.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedHostPanelTests
{
    /// <summary>The pages the Shared Host's own panel opens; every other page has to lead to a season.</summary>
    private static readonly string[] OwnPages =
    [
        string.Empty, "access-denied", "account-safety", "account/security", "accounts", "accounts/{LoginName}/cash-shop",
        "activity-log", "admin-guide", "api-keys", "audit", "bank-topups", "bans", "brand",
        "community", "config-updates", "crash-watch", "create-host-account", "custom-branding", "db-log-retention", "discord", "domain-https", "download",
        "email-settings", "error", "event-alerts", "finish-setup", "gift-codes", "help-hub", "hnmo-update", "host", "host-profile", "hub-brain",
        "host-settings", "licence", "logfiles", "logging-configuration", "login", "management-devices", "news", "not-found", "online-guide", "party-voice-settings", "payments", "remote-support", "seasons",
        "server-control", "server-log", "server-logs", "server-plan", "setup", "smart-diagnostics", "team",
        "topup-milestones", "updates", "upgrade-readiness", "users", "video-guides", "vip", "website-appearance",
    ];

    private static readonly string[] Seasons =
    [
        HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic,
    ];

    private CultureInfo _previousUiCulture = null!;
    private string? _previousHostMode;

    /// <summary>Makes this program the Shared Host.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        SetSharedHost(true);
    }

    /// <summary>Puts the language and the host mode back.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._previousHostMode);
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Every page of the panel is either one of the Shared Host's own or leads to a season; in a season all open.</summary>
    [Test]
    public void EveryPageBelongsToTheSharedHostOrToASeason()
    {
        var templates = typeof(HNMO.Web.AdminPanel.Pages.Index).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>(false))
            .Select(route => route.Template.Trim('/'))
            .Where(template => !template.StartsWith("api/", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.That(templates, Has.Count.GreaterThan(120));

        var own = templates.Where(template => !AdminNavAccess.NeedsSeasonPanel(AddressOf(template))).ToList();
        Assert.That(own, Is.EquivalentTo(OwnPages));

        SetSharedHost(false);
        Assert.That(templates.Where(template => AdminNavAccess.NeedsSeasonPanel(AddressOf(template))), Is.Empty);
    }

    /// <summary>The menu of the Shared Host only has pages which open there.</summary>
    [Test]
    public void MenuOfTheSharedHostOnlyHasPagesWhichOpenThere()
    {
        var policies = new HashSet<string>([AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer], StringComparer.Ordinal);
        var shown = AdminNavCatalog.Groups.SelectMany(group => group.Entries).Where(entry => AdminNavAccess.IsVisible(entry, policies, true, SeasonPanels.SharedHost)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(shown, Has.Count.GreaterThan(20));
            Assert.That(shown.Where(entry => AdminNavAccess.NeedsSeasonPanel(entry.Route)).Select(entry => entry.Route), Is.Empty);
        });
    }

    /// <summary>
    /// A page with settings of the whole server says that each season still uses its own, until they are saved here. What
    /// was only taken over from the former main season isn't saved.
    /// </summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">The sentence.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "Each season still uses its own setting until you save here.")]
    [TestCase("vi", "Mỗi season vẫn dùng cài đặt riêng cho đến khi bạn lưu ở đây.")]
    public async Task PageOfSharedSettingsSaysWhenTheSeasonsUseTheirOwnAsync(string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var store = new InMemorySharedPlugInSettingsStore();
        using var registered = SharedPlugInSettingsRegistry.UseTemporarily(store);
        await store.UpsertAsync(new SharedPlugInSettingRecord(typeof(VipPlugIn).GUID, true, "{}", DateTime.UnixEpoch)).ConfigureAwait(true);
        using (var context = CreateLayoutContext(Settings()))
        {
            var layout = RenderLayout(context, "/vip");
            layout.WaitForElement("#shared-settings-note");
            Assert.That(layout.Find("#shared-settings-note").TextContent.Trim(), Is.EqualTo(text));
            Assert.That(RenderLayout(context, "/accounts").FindAll("#shared-settings-note"), Is.Empty, "a page without such settings");
        }

        await store.UpsertAsync(new SharedPlugInSettingRecord(typeof(VipPlugIn).GUID, true, "{}", DateTime.UtcNow)).ConfigureAwait(true);
        using (var context = CreateLayoutContext(Settings()))
        {
            Assert.That(RenderLayout(context, "/vip").FindAll("#shared-settings-note"), Is.Empty, "saved here");
        }

        SetSharedHost(false);
        using (var context = CreateLayoutContext(Settings()))
        {
            Assert.That(RenderLayout(context, "/news").FindAll("#shared-settings-note"), Is.Empty, "the panel of a season");
        }
    }

    /// <summary>A page of a season isn't created on the Shared Host; the seasons which are on are offered with the same address.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="title">The headline.</param>
    [TestCase("en", "This page belongs to a season")]
    [TestCase("vi", "Trang này thuộc về từng season")]
    public void PageOfASeasonLeadsToTheSeasons(string culture, string title)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = CreateLayoutContext(Settings());
        var layout = RenderLayout(context, "/world-editor/7b2f0c1e-3a55-4c3b-9a5e-0f6d3f2f1c11?tab=spawns");

        var links = layout.FindAll("#season-page-choice a");
        Assert.Multiple(() =>
        {
            Assert.That(layout.FindAll("#the-body"), Is.Empty);
            Assert.That(layout.Find("#season-page-choice").TextContent, Does.Contain(title));
            Assert.That(
                links.Select(link => link.GetAttribute("href")),
                Is.EqualTo(new[] { 8099, 8096, 8097, 8098 }.Select(port => $"http://localhost:{port}/world-editor/7b2f0c1e-3a55-4c3b-9a5e-0f6d3f2f1c11?tab=spawns")).AsCollection);
            Assert.That(links.Select(link => link.GetAttribute("target")), Is.All.EqualTo("_top"));
            Assert.That(links.Select(link => link.GetAttribute("title")), Is.All.Not.Empty);
        });
    }

    /// <summary>An account can have another id in each season's database, so its editor leads to the account list.</summary>
    [Test]
    public void AccountEditorLeadsToTheAccountListOfASeason()
    {
        using var context = CreateLayoutContext(Settings());
        var layout = RenderLayout(context, "/edit-account/7b2f0c1e-3a55-4c3b-9a5e-0f6d3f2f1c11/HNMO.DataModel.Entities.Account/7b2f0c1e-3a55-4c3b-9a5e-0f6d3f2f1c11");
        Assert.That(layout.Find("#season-page-choice-s6").GetAttribute("href"), Is.EqualTo("http://localhost:8099/accounts"));
    }

    /// <summary>Only seasons which are on and have the page are offered.</summary>
    /// <param name="address">The page.</param>
    /// <param name="arena">Whether the Arena is on.</param>
    /// <param name="classic">Whether Classic is on.</param>
    /// <param name="expected">The offered seasons.</param>
    [TestCase("/worlds", false, false, "s6,s9")]
    [TestCase("/worlds", false, true, "s6,s9,classic")]
    [TestCase("/arena", true, true, "arena")]
    public void OnlySeasonsWithThePageAreOffered(string address, bool arena, bool classic, string expected)
    {
        var settings = Settings();
        settings.ArenaEnabled = arena;
        settings.ClassicEnabled = classic;
        using var context = CreateLayoutContext(settings);
        var layout = RenderLayout(context, address);
        Assert.That(
            Seasons.Where(season => layout.FindAll($"#season-page-choice-{season}").Count == 1),
            Is.EqualTo(expected.Split(',')).AsCollection);
    }

    /// <summary>With no season on, the choice leads to the Seasons page.</summary>
    [Test]
    public void WithoutASeasonTheChoiceLeadsToTheSeasonsPage()
    {
        using var context = CreateLayoutContext(new HostSettings { StandaloneSharedHostMode = true, AdminPort = 8095, SeasonSixEnabled = false });
        var layout = RenderLayout(context, "/worlds");
        Assert.That(layout.FindAll("#season-page-choice a").Select(link => link.GetAttribute("href")), Is.EqualTo(new[] { "seasons" }).AsCollection);
    }

    /// <summary>The Shared Host's own pages open there, and every page opens in a season's panel.</summary>
    /// <param name="address">The page.</param>
    /// <param name="sharedHost">Whether this is the Shared Host.</param>
    [TestCase("/accounts", true)]
    [TestCase("/", true)]
    [TestCase("/accounts/ann/cash-shop", true)]
    [TestCase("/worlds", false)]
    [TestCase("/accounts/ann/hnmo-skills", false)]
    public void OtherPagesOpen(string address, bool sharedHost)
    {
        SetSharedHost(sharedHost);
        using var context = CreateLayoutContext(Settings());
        var layout = RenderLayout(context, address);
        Assert.Multiple(() =>
        {
            Assert.That(layout.FindAll("#the-body"), Has.Count.EqualTo(1));
            Assert.That(layout.FindAll("#season-page-choice"), Is.Empty);
        });
    }

    /// <summary>The source of the Shared Host never reads the database, which can still hold the old world of Season 6.3.</summary>
    [Test]
    public void SharedHostNeverReadsAGameConfiguration()
    {
        var provider = new Mock<IPersistenceContextProvider>(MockBehavior.Strict);
        var source = new SharedHostGameConfigurationSource(NullLogger<SharedHostGameConfigurationSource>.Instance, provider.Object);
        Assert.That(async () => await source.GetOwnerAsync().ConfigureAwait(false), Throws.TypeOf<OwnerNotFoundException>());
    }

    /// <summary>Only the Shared Host may go on without a configuration; elsewhere a missing one stays an error.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MissingConfigurationIsOnlyAcceptedOnTheSharedHostAsync()
    {
        var source = MissingConfiguration();
        Assert.That(await source.GetOwnerUnlessSharedHostAsync().ConfigureAwait(false), Is.Null);
        SetSharedHost(false);
        Assert.That(async () => await source.GetOwnerUnlessSharedHostAsync().ConfigureAwait(false), Throws.TypeOf<OwnerNotFoundException>());
    }

    /// <summary>Accounts are listed and shown; the old characters in the shared database are not.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AccountsAreShownWithoutTheOldCharactersAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var operations = new AccountReadOperations(provider, MissingConfiguration(), login.Object);

        var found = await operations.SearchAsync("ann", null, 0, 10, default).ConfigureAwait(false);
        var account = await operations.GetAsync("ann", default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(found.ToJsonString(), Does.Contain("ann"));
            Assert.That(account.ToJsonString(), Does.Contain("ann@example.test").And.Not.Contain("OldHero"));
            Assert.That(
                async () => await operations.GetCharacterAsync("OldHero", default).ConfigureAwait(false),
                Throws.TypeOf<AdminResourceNotFoundException>());
        });
    }

    /// <summary>An account can be banned and freed again; a character's ban is refused before anything is written.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AccountsCanBeBannedAndCharactersAreRefusedAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        var rows = new InMemoryHnmoPlayerStateRowBackend();
        var operations = CreateBans(provider, MissingConfiguration(), rows);

        var ban = await operations.IssueAsync(BanTargetKind.AccountBan, "ann", "Cheating", "Gian lận", null, "Ticket 1", default).ConfigureAwait(false);
        Assert.That(await StateOfAsync(provider).ConfigureAwait(false), Is.EqualTo(AccountState.Banned));
        await operations.LiftAsync(ban.Id, "Ticket 2", default).ConfigureAwait(false);
        Assert.That(await StateOfAsync(provider).ConfigureAwait(false), Is.EqualTo(AccountState.Normal));

        foreach (var kind in new[] { BanTargetKind.CharacterBan, BanTargetKind.CharacterMute })
        {
            Assert.That(
                async () => await operations.IssueAsync(kind, "OldHero", "Cheating", "Gian lận", null, "Ticket 3", default).ConfigureAwait(false),
                Throws.TypeOf<AdminOperationException>().With.Message.Contains("season"));
        }

        Assert.That(new BanManagerService(rows).Search(null, null, false, DateTime.UtcNow).Total, Is.EqualTo(1), "nothing was written for the character");
    }

    /// <summary>A character's ban in the old copy of Season 6.3 is neither shown nor lifted on the Shared Host.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OldCharacterBansAreLeftAloneAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        var rows = new InMemoryHnmoPlayerStateRowBackend();
        var old = new BanManagerService(rows).Issue(BanTargetKind.CharacterBan, "OldHero", "Cheating", "Gian lận", "admin", DateTime.UtcNow, null);
        var operations = CreateBans(provider, MissingConfiguration(), rows);

        Assert.That((await operations.SearchAsync(null, null, false, 0, 50, default).ConfigureAwait(false)).Total, Is.Zero);
        Assert.That(
            async () => await operations.LiftAsync(old.Id, "Ticket 1", default).ConfigureAwait(false),
            Throws.TypeOf<AdminOperationException>().With.Message.Contains("season"));
        Assert.That(new BanManagerService(rows).Find(old.Id)!.Active, Is.True);
    }

    /// <summary>The VIP levels can be read; the VIP of an account is in the seasons, so it's neither shown nor changed.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task VipKeepsItsSettingsAndRefusesAccountsAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var executor = AdminOperationTestServices.CreateExecutor();
        var operations = new VipAdminOperations(
            provider, MissingConfiguration(), login.Object, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false },
            NullLogger<VipAdminOperations>.Instance, TimeProvider.System, VipStateStore.CreateInMemory(), _ => { });

        var snapshot = await operations.ReadAsync(string.Empty, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.IsPerSeason, Is.True);
            Assert.That(snapshot.Accounts, Is.Empty);
            Assert.That(async () => await operations.ReadAccountStatusAsync("ann", default).ConfigureAwait(false), Is.Null);
        });
    }

    /// <summary>The account statistics of the dashboard need no configuration.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AccountStatisticsNeedNoConfigurationAsync()
    {
        var accounts = new Mock<IPlayerContext>();
        accounts.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AccountStatistics(7, 1, 0, 99));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(null!)).Returns(accounts.Object);
        var services = new ServiceCollection();
        services.AddSingleton(provider.Object);
        services.AddSingleton(MissingConfiguration());
        services.AddSingleton(Mock.Of<ILoginServer>());
        services.AddSingleton(Mock.Of<IServerProvider>());
        services.AddSingleton(Mock.Of<IAdminReadModel>());
        services.AddLogging();
        services.AddAdminReadOperations();
        await using var built = services.BuildServiceProvider();
        var statistics = await built.GetRequiredService<ServerReadOperations>().ReadAccountStatisticsAsync(7, default).ConfigureAwait(false);
        Assert.That(statistics.AccountCount, Is.EqualTo(7));
    }

    /// <summary>Coins can be given to an account.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CoinsCanBeGrantedAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        var shared = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        shared.Setup(s => s.CreateSharedPlayerContext(null)).Returns(() => provider.CreateNewPlayerContext(null!));
        var coins = new CashShopCoinService(provider, MissingConfiguration(), shared.Object);
        var (status, _) = await coins.GrantAsync("ann", CashShopCoinType.WCoinC, 50, "Test", "test:1", "admin", default).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(CashShopCoinGrantStatus.Created));
    }

    /// <summary>The website's account page, password change and welcome coins work without a world.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WebsiteAccountWorksWithoutAWorldAsync()
    {
        var provider = await CreateAccountAsync().ConfigureAwait(false);
        using (var players = provider.CreateNewPlayerContext(null!))
        {
            var account = (await players.GetAccountByLoginNameAsync("ann").ConfigureAwait(false))!;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass1");
            account.WCoinC = 70;
            await players.SaveChangesAsync().ConfigureAwait(false);
        }

        var shared = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        shared.Setup(s => s.CreateSharedPlayerContext(null)).Returns(() => provider.CreateNewPlayerContext(null!));
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var website = new WebsiteAccountController(provider, MissingConfiguration(), login.Object, servers.Object, NullLogger<WebsiteAccountController>.Instance, shared.Object)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
        };

        var overview = await website.OverviewAsync(new WebsiteAccountRequest("ann", "OldPass1")).ConfigureAwait(false);
        Assert.That(overview, Is.TypeOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        var json = System.Text.Json.JsonSerializer.Serialize(((Microsoft.AspNetCore.Mvc.OkObjectResult)overview).Value);
        Assert.That(json, Does.Contain("\"wCoinC\":70"));

        var welcome = await website.WelcomeCoinsAsync(new WebsiteAccountRequest("ann", "wrong")).ConfigureAwait(false);
        Assert.That(welcome, Is.TypeOf<Microsoft.AspNetCore.Mvc.UnauthorizedObjectResult>());

        var changed = await website.ChangePasswordAsync(new WebsitePasswordChangeRequest("ann", "OldPass1", "NewPass1")).ConfigureAwait(false);
        Assert.That(changed, Is.TypeOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        using var check = provider.CreateNewPlayerContext(null!);
        Assert.That(await check.GetAccountByLoginNameAsync("ann", "NewPass1").ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>
    /// A new host's Shared Host has no saved settings, because no season has written them there. Each shared feature
    /// can be set up all the same, starting with its default settings.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NewHostStartsWithTheDefaultSettingsAsync()
    {
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(new InMemorySharedPlugInSettingsStore());
        var provider = new InMemoryPersistenceContextProvider();
        var types = typeof(VipPlugIn).Assembly.GetTypes().Where(t => !t.IsAbstract && SharedPlugInSettingsCatalog.IsShared(t.GUID)).ToList();
        Assert.That(types, Has.Count.EqualTo(SharedPlugInSettingsCatalog.TypeIds.Count));
        foreach (var type in types)
        {
            SetSharedHost(true);
            var (exists, isActive, settings) = await SharedPlugInSettingsAccess.ReadStoredAsync<object>(provider, type).ConfigureAwait(false);
            SetSharedHost(false);
            var season = await SharedPlugInSettingsAccess.ReadStoredAsync<object>(provider, type).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(exists, Is.True, type.Name);
                Assert.That(isActive, Is.EqualTo(!typeof(HNMO.GameLogic.IDisabledByDefault).IsAssignableFrom(type)), type.Name);
                Assert.That(settings?.GetType(), Is.EqualTo(type.GetCustomConfigurationType()), type.Name);
                Assert.That(season.Exists, Is.False, type.Name);
            });
        }
    }

    /// <summary>
    /// After the move the old settings stay in use until they are saved on the Shared Host. Switching a feature off
    /// there keeps its settings, and leaves the old copy as it is.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FirstSaveStartsFromTheOldSettingsAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            var row = setup.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(VipPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = """{"Levels":[],"Marker":"old"}""";
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var writes = PlugInWrites(provider);
        var preview = await writes.SetActiveAsync(typeof(VipPlugIn).GUID, false, false, null, default).ConfigureAwait(false);
        await writes.SetActiveAsync(typeof(VipPlugIn).GUID, false, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        var saved = await shared.GetAsync(typeof(VipPlugIn).GUID).ConfigureAwait(false);
        using var check = provider.CreateNewContext();
        var old = (await check.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(saved!.IsActive, Is.False);
            Assert.That(saved.CustomConfiguration, Does.Contain("old"));
            Assert.That(old.IsActive, Is.True);
        });
    }

    /// <summary>A plug-in whose settings belong to the seasons is refused with a clear message.</summary>
    [Test]
    public void SettingsOfASeasonAreRefused()
    {
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(new InMemorySharedPlugInSettingsStore());
        var writes = PlugInWrites(new InMemoryPersistenceContextProvider());
        Assert.That(
            async () => await writes.SetActiveAsync(typeof(HNMO.GameLogic.PlugIns.BugReports.BugReportsPlugIn).GUID, false, false, null, default).ConfigureAwait(false),
            Throws.TypeOf<AdminOperationException>().With.Message.Contains("season"));
    }

    /// <summary>The setup saves the server's name on the Shared Host, which has no world, and leaves the old copy alone.</summary>
    /// <param name="hasOldRow">Whether the database still has the settings of a moved world.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SetupSavesTheNameAsync(bool hasOldRow)
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);
        var provider = new InMemoryPersistenceContextProvider();
        if (hasOldRow)
        {
            using var setup = provider.CreateNewContext();
            var row = setup.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(HNMO.GameLogic.PlugIns.GameNamePlugIn).GUID;
            row.IsActive = false;
            row.CustomConfiguration = """{"Name":"Old MU"}""";
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var adapter = new SetupWizardBrandAdapter(
            provider,
            MissingConfiguration(),
            PlugInWrites(provider),
            NullLogger<SetupWizardBrandAdapter>.Instance,
            new AdminWriteSettings { HostMode = HnmoHostMode.Shared });
        var errors = await adapter.SaveAsync(new SetupWizardBrandDraft { Name = "New MU" }, isVi: false).ConfigureAwait(false);

        var saved = await shared.GetAsync(typeof(HNMO.GameLogic.PlugIns.GameNamePlugIn).GUID).ConfigureAwait(false);
        using var check = provider.CreateNewContext();
        var old = (await check.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(saved!.IsActive, Is.True);
            Assert.That(saved.CustomConfiguration, Does.Contain("New MU"));
            Assert.That(old.Select(row => row.CustomConfiguration), Is.EqualTo(hasOldRow ? new[] { """{"Name":"Old MU"}""" } : []).AsCollection);
        });
    }

    private static PluginWriteOperations PlugInWrites(IPersistenceContextProvider provider)
        => new PluginWriteOperations(
                provider,
                MissingConfiguration(),
                new PlugInManager([], NullLoggerFactory.Instance, null, null),
                AdminOperationTestServices.CreateExecutor(),
                new AdminChangeConfirmation(TimeProvider.System),
                new AdminWriteSettings { ReadOnly = false, HostMode = HnmoHostMode.Shared });

    private static void SetSharedHost(bool value)
        => Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, value ? "shared" : null);

    private static string AddressOf(string template)
        => string.Join('/', template.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(part => part.StartsWith('{') ? "x1" : part));

    private static HostSettings Settings() => new()
    {
        StandaloneSharedHostMode = true,
        AdminPort = 8095,
        SeasonSixEnabled = true,
        SeasonNineEnabled = true,
        ArenaEnabled = true,
        ClassicEnabled = true,
    };

    private static IDataSource<GameConfiguration> MissingConfiguration()
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
        return source.Object;
    }

    private static async Task<InMemoryPersistenceContextProvider> CreateAccountAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var players = provider.CreateNewPlayerContext(null!);
        var account = players.CreateNew<Account>();
        account.LoginName = "ann";
        account.EMail = "ann@example.test";
        account.State = AccountState.Normal;
        var character = players.CreateNew<Character>();
        character.Name = "OldHero";
        account.Characters.Add(character);
        await players.SaveChangesAsync().ConfigureAwait(false);
        return provider;
    }

    private static async Task<AccountState> StateOfAsync(IPersistenceContextProvider provider)
    {
        using var players = provider.CreateNewPlayerContext(null!);
        return (await players.GetAccountByLoginNameAsync("ann").ConfigureAwait(false))!.State;
    }

    private static BanAdminOperations CreateBans(IPersistenceContextProvider provider, IDataSource<GameConfiguration> source, IHnmoPlayerStateRowBackend rows)
    {
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        return new BanAdminOperations(provider, source, login.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, rows, _ => { });
    }

    private static IRenderedComponent<MainLayout> RenderLayout(BunitContext context, string address)
    {
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return context.Render<MainLayout>(p => p.Add(x => x.Body, builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "id", "the-body");
            builder.CloseElement();
        }));
    }

    private static BunitContext CreateLayoutContext(HostSettings settings)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var settingsService = new Mock<IHostSettingsService>();
        settingsService.Setup(s => s.Load()).Returns(settings);
        context.Services.AddSingleton(settingsService.Object);
        context.Services.AddLogging();
        context.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton<LoadingOverlayService>();
        context.Services.AddSingleton(Mock.Of<IJSRuntime>());
        context.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        context.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        context.ComponentFactories.AddStub<NavMenu>();
        context.ComponentFactories.AddStub<LoginDisplay>();
        context.ComponentFactories.AddStub<ConfigurationSearch>();
        context.ComponentFactories.AddStub<CreationPanel>();
        context.ComponentFactories.AddStub<SeasonSwitcher>();
        context.ComponentFactories.AddStub<LanguageSwitch>();
        context.ComponentFactories.AddStub<HostClock>();
        context.ComponentFactories.AddStub<HostUpdateBanner>();
        context.ComponentFactories.AddStub<ToastContainer>();
        context.ComponentFactories.AddStub<ModalContainer>();
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        context.Services.AddSingleton(servers.Object);
        context.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        context.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        context.Services.AddSingleton(new HttpClient());

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies");
        var states = new Mock<AuthenticationStateProvider>();
        states.Setup(p => p.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(new ClaimsPrincipal(identity)));
        var authorization = new Mock<IAuthorizationService>();
        authorization.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        context.Services.AddSingleton(states.Object);
        context.Services.AddSingleton(authorization.Object);
        context.Services.AddSingleton(new AdminPolicyGuard(states.Object, authorization.Object));
        context.Services.AddAuthorization();
        context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }
}
