// <copyright file="SeasonPanelsNextToSharedHostTests.cs" company="HNMO">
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
/// The panels of a host whose seasons run next to a Shared Host (i301): each season's own panel leads to the shared
/// settings, the Seasons page shows the Shared Host and the right ports, and the login page says which panel it is.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonPanelsNextToSharedHostTests
{
    private static readonly string[] AllPolicies =
    [
        AdminPolicies.Administrator,
        AdminPolicies.Operator,
        AdminPolicies.CashShop,
        AdminPolicies.Viewer,
    ];

    private CultureInfo _previousUiCulture = null!;
    private string? _previousHostMode;

    /// <summary>Remembers the language and the host mode.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, null);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Puts the language and the host mode back.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._previousHostMode);
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>The menu of a season's panel leads to the Shared Host only where there is one.</summary>
    /// <param name="season">The panel.</param>
    /// <param name="withSharedHost">Whether the seasons run next to a Shared Host.</param>
    /// <param name="hasLink">Whether the link is expected.</param>
    [TestCase("s6", true, true)]
    [TestCase("s9", true, true)]
    [TestCase("arena", true, true)]
    [TestCase("classic", true, true)]
    [TestCase("shared", true, false)]
    [TestCase("s6", false, false)]
    [TestCase("s9", false, false)]
    [TestCase("arena", false, false)]
    [TestCase("classic", false, false)]
    public void MenuOfASeasonLeadsToTheSharedHost(string season, bool withSharedHost, bool hasLink)
    {
        using var context = CreateNavMenuContext(season, Settings(withSharedHost), hasGameConfiguration: true);
        var menu = context.Render<NavMenu>();
        menu.WaitForState(() => menu.FindAll(".oi-clock").Count == 0, TimeSpan.FromSeconds(10));

        Assert.That(
            menu.FindAll("#nav-shared-host-link").Select(a => a.GetAttribute("href")),
            Is.EqualTo(hasLink ? new[] { "http://localhost:8095/" } : []));
    }

    /// <summary>The Seasons page shows the Shared Host, the ports each panel really has, and the way there.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="sharedHost">The Shared Host's name in it.</param>
    [TestCase("en", "Shared Host")]
    [TestCase("vi", "Máy chủ dùng chung")]
    public void SeasonsPageShowsTheSharedHostAndItsPorts(string culture, string sharedHost)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using (var context = CreateSeasonsPageContext("shared", Settings(true)))
        {
            var page = context.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(page.Find("#season-card-shared").TextContent, Does.Contain(sharedHost).And.Contain("8095"));
                Assert.That(page.Find("#season-card-s6").TextContent, Does.Contain("8099").And.Not.Contain("8095"));
                Assert.That(page.FindAll("#season-shared-open"), Is.Empty);
                Assert.That(page.FindAll("#seasons-shared-host-hint"), Is.Empty);
            });
        }

        using (var context = CreateSeasonsPageContext("s9", Settings(true)))
        {
            var page = context.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(page.Find("#seasons-shared-host-hint").TextContent, Does.Contain(sharedHost));
                Assert.That(page.Find("#seasons-shared-host-link").GetAttribute("href"), Is.EqualTo("http://localhost:8095/seasons"));
                Assert.That(page.Find("#season-shared-open").GetAttribute("href"), Is.EqualTo("http://localhost:8095/"));
            });
        }
    }

    /// <summary>Without a Shared Host the Seasons page stays as it is.</summary>
    [Test]
    public void SeasonsPageWithoutSharedHostStaysAsItIs()
    {
        using var context = CreateSeasonsPageContext("s6", Settings(false));
        var page = context.Render<SeasonsPage>();
        Assert.Multiple(() =>
        {
            Assert.That(page.FindAll("#season-card-shared"), Is.Empty);
            Assert.That(page.FindAll("#seasons-shared-host-hint"), Is.Empty);
            Assert.That(page.Find("#season-card-s6").TextContent, Does.Contain("8095"));
        });
    }

    /// <summary>The login page names its panel and the account which opens it.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="season">The panel.</param>
    /// <param name="expected">What the note names.</param>
    [TestCase("en", "shared", "Shared Host")]
    [TestCase("vi", "shared", "Máy chủ dùng chung")]
    [TestCase("en", "s6", "Season 6.3")]
    [TestCase("en", "s9", "Season 9")]
    [TestCase("en", "arena", "Arena")]
    [TestCase("en", "classic", "Classic 0.97d")]
    [TestCase("vi", "classic", "Cổ điển 0.97d")]
    public void LoginNamesThePanel(string culture, string season, string expected)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = CreateLoginContext(season, Settings(true));
        var note = context.Render<Login>().Find("#shared-host-login-note").TextContent;
        Assert.That(note, Does.Contain(expected).And.Contain(culture == "vi" ? "Máy chủ dùng chung" : "Shared Host"));
    }

    /// <summary>Without a Shared Host the login page has no such note.</summary>
    [Test]
    public void LoginWithoutSharedHostHasNoNote()
    {
        using var context = CreateLoginContext("s9", Settings(false));
        Assert.That(context.Render<Login>().FindAll("#shared-host-login-note"), Is.Empty);
    }

    private static HostSettings Settings(bool withSharedHost) => new()
    {
        StandaloneSharedHostMode = withSharedHost,
        AdminPort = 8095,
        SeasonSixEnabled = true,
        SeasonNineEnabled = true,
        ArenaEnabled = true,
        ClassicEnabled = true,
    };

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
}
