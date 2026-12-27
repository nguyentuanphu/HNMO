// <copyright file="SharedHostSplitPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The pages which have shared settings and data of each season: the Shared Host's panel never shows an empty list
/// without words, but leads to each season which is on and names those which are off; a season's own panel shows the
/// shared settings, but leads to the Shared Host to change them.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedHostSplitPagesTests
{
    private static readonly (Type Page, string Route, string? SeasonPart)[] Pages =
    [
        (typeof(NewsManager), "news", "news-in-seasons"),
        (typeof(GiftCodes), "gift-codes", "gift-codes-in-seasons"),
        (typeof(HNMO.Web.AdminPanel.Pages.AccountSafety), "account-safety", "safety-in-seasons"),
        (typeof(TopUpMilestones), "topup-milestones", "topup-milestones-in-seasons"),
        (typeof(ActivityLog), "activity-log", "activity-log-in-seasons"),
        (typeof(Community), "community", "community-in-seasons"),
        (typeof(EventAlerts), "event-alerts", "event-alerts-in-seasons"),
        (typeof(EmailSettings), "email-settings", null),
        (typeof(BankTopUps), "bank-topups", null),
    ];

    /// <summary>Those pages say so when a season has never started, so its game has their plug-ins here.</summary>
    private static readonly Type[] PlugIns =
    [
        typeof(HNMO.GameLogic.PlugIns.News.NewsPlugIn),
        typeof(HNMO.GameLogic.PlugIns.GiftCodes.GiftCodesPlugIn),
        typeof(HNMO.GameLogic.PlugIns.AccountSafety.AccountSafetyPlugIn),
        typeof(HNMO.GameLogic.PlugIns.TopUpMilestones.TopUpMilestonesPlugIn),
        typeof(HNMO.GameLogic.PlugIns.Community.CommunityPlugIn),
        typeof(HNMO.GameLogic.PlugIns.EventAlerts.EventAlertsPlugIn),
        typeof(HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn),
    ];

    private CultureInfo _previousUiCulture = null!;
    private string? _previousHostMode;
    private DirectoryInfo _dir = null!;

    /// <summary>A folder for the state files.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        this._dir = Directory.CreateTempSubdirectory("hnmo-split-pages-");
    }

    /// <summary>Puts the environment back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        SetProgram(this._previousHostMode);
        this._dir.Delete(recursive: true);
    }

    /// <summary>The Shared Host's panel: the settings can be changed, the season's part leads to the seasons.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="index">The page.</param>
    [Test]
    public void SharedPanelLeadsToTheSeasons([Values("en", "vi")] string culture, [Range(0, 8)] int index)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        SetProgram("shared");
        var (page, route, part) = Pages[index];
        using var context = this.CreateContext(SeasonPanels.SharedHost, route);
        var cut = Render(context, page);
        cut.WaitForState(() => cut.FindAll("button").Count > 0, TimeSpan.FromSeconds(10));
        Assert.That(cut.FindAll("#shared-settings-note"), Is.Empty);
        Assert.That(cut.FindAll("button").Where(b => string.IsNullOrWhiteSpace(b.GetAttribute("title"))).Select(b => b.OuterHtml), Is.Empty);
        if (part is null)
        {
            return;
        }

        var choice = cut.Find($"#{part}");
        Assert.Multiple(() =>
        {
            Assert.That(choice.QuerySelector("p")!.TextContent, Does.Contain(culture == "vi" ? "season" : "season").IgnoreCase);
            Assert.That(cut.Find($"#{part}-s6").GetAttribute("href"), Does.EndWith($"/{route}"));
            Assert.That(cut.Find($"#{part}-s9").GetAttribute("href"), Does.EndWith($"/{route}"));
            Assert.That(cut.FindAll($"#{part}-arena"), Is.Empty);
            Assert.That(cut.FindAll($"#{part}-classic"), Is.Empty);
            Assert.That(cut.Find($"#{part}-off").TextContent, Does.Contain(SeasonPanels.NameOf(HnmoSeasonInstance.Arena)).And.Contain(SeasonPanels.NameOf(HnmoSeasonInstance.Classic)));
        });
    }

    /// <summary>A season's own panel: its data is there, the shared settings can be changed on the Shared Host only.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="index">The page.</param>
    [Test]
    public void SeasonPanelLeadsToTheSharedSettings([Values("en", "vi")] string culture, [Range(0, 8)] int index)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        SetProgram("realm");
        var (page, route, part) = Pages[index];
        using var context = this.CreateContext(HnmoSeasonInstance.SeasonNine, route);
        var cut = Render(context, page);
        cut.WaitForState(() => cut.FindAll("#shared-settings").Count > 0, TimeSpan.FromSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#shared-settings").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("#shared-settings-note").TextContent, Does.Contain(culture == "vi" ? "dùng chung" : "Shared Host"));
            Assert.That(cut.Find("#shared-settings-link").GetAttribute("href"), Does.EndWith($"/{route}"));
            Assert.That(part is null ? 0 : cut.FindAll($"#{part}").Count, Is.Zero);
        });
    }

    /// <summary>A host without a Shared Host sees the pages as before.</summary>
    /// <param name="index">The page.</param>
    [Test]
    public void OtherHostsSeeNoDifference([Range(0, 8)] int index)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        SetProgram(null);
        var (page, route, part) = Pages[index];
        using var context = this.CreateContext(HnmoSeasonInstance.SeasonSix, route, standalone: false);
        var cut = Render(context, page);
        cut.WaitForState(() => cut.FindAll("button").Count > 0, TimeSpan.FromSeconds(10));
        Assert.That(cut.FindAll("#shared-settings, #shared-settings-note" + (part is null ? string.Empty : $", #{part}")), Is.Empty);
    }

    private static IRenderedComponent<IComponent> Render(BunitContext context, Type page)
        => context.Render<IComponent>(builder =>
        {
            builder.OpenComponent(0, page);
            builder.CloseComponent();
        });

    private static void SetProgram(string? hostMode)
        => Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, hostMode);

    private BunitContext CreateContext(string panel, string route, bool standalone = true)
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration game;
        using (var setup = provider.CreateNewContext())
        {
            game = setup.CreateNew<GameConfiguration>();
            foreach (var plugIn in PlugIns)
            {
                var row = setup.CreateNew<PlugInConfiguration>();
                row.TypeId = plugIn.GUID;
                row.IsActive = true;
                game.PlugInConfigurations.Add(row);
            }

            setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        if (panel == SeasonPanels.SharedHost)
        {
            // The Shared Host has no world.
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
        }

        var executor = AdminOperationTestServices.CreateExecutor();
        var confirmation = new AdminChangeConfirmation(TimeProvider.System);
        var writeSettings = new AdminWriteSettings { ReadOnly = false };
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).Returns(new ValueTask<Dictionary<string, byte>>(new Dictionary<string, byte>()));
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings
        {
            StandaloneSharedHostMode = standalone,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });
        var user = new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, HNMO.Persistence.AdminAuth.AdminRoles.Administrator)], "test")));
        var authentication = new Mock<AuthenticationStateProvider>();
        authentication.Setup(p => p.GetAuthenticationStateAsync()).ReturnsAsync(user);
        var authorization = new Mock<IAuthorizationService>();
        authorization.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        var state = HnmoStateStore.Open(Path.Combine(this._dir.FullName, HnmoStateStore.StateFileName))!;
        var coins = new CashShopCoinService(provider, source.Object);

        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(login.Object);
        context.Services.AddSingleton(servers.Object);
        context.Services.AddSingleton(settings.Object);
        context.Services.AddSingleton(new AdminPanelSeason(panel));
        context.Services.AddSingleton(executor);
        context.Services.AddSingleton(new NewsAdminOperations(provider, servers.Object, executor));
        context.Services.AddSingleton(new PluginWriteOperations(provider, source.Object, new PlugInManager([], NullLoggerFactory.Instance, null, null), executor, confirmation, writeSettings));
        context.Services.AddSingleton(new AdminPolicyGuard(authentication.Object, authorization.Object));
        context.Services.AddSingleton(new BankTopUpService(coins, NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(state.FilePath), provider, hostSettings: () => settings.Object.Load()));
        context.Services.AddSingleton(new WebsiteMailSettingsStore(state, DataProtectionProvider.Create(this._dir)));
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.AddAdministratorAuthorization();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(route);
        return context;
    }
}
