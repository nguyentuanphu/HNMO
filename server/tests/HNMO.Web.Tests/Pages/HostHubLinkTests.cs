// <copyright file="HostHubLinkTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Bunit.TestDoubles;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Dashboard;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Failing-first bUnit tests for AdminPanel HNMO Hub account (Google) linking UI across
/// <see cref="HostProfile"/>, <see cref="SeasonsPage"/>, and <see cref="HNMO.Web.AdminPanel.Pages.Index"/> (<c>#finish-setup-checklist</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostHubLinkTests
{
    private CultureInfo _oldCulture = null!;

    /// <summary>Captures UI culture before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores UI culture after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._oldCulture;
    }

    /// <summary>
    /// HostProfile renders the HNMO Hub account (Google) card in EN and VI without any forbidden licence words,
    /// supports start -> clickable URL -> poll -> linked -> unlink, and hides mutations when forwarded.
    /// </summary>
    /// <param name="language">UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void HostProfileRendersHubLinkCardInEnAndViAndCompletesLinkAndUnlink(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var fakeHubLink = new FakeHostHubLinkService();
        using var ctx = this.CreateHostProfileContext(fakeHubLink, forwarded: false);

        var page = ctx.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#host-hub-link").Count == 1, TimeSpan.FromSeconds(10));

        var cardText = page.Find("#host-hub-link").TextContent;
        Assert.That(cardText, Does.Contain("Google"));
        Assert.That(cardText, Does.Not.Contain("licence").IgnoreCase.And.Not.Contain("license").IgnoreCase.And.Not.Contain("giấy phép").IgnoreCase);
        Assert.That(page.Find("#hub-link-status").TextContent, Does.Contain(language == "vi" ? "Chưa liên kết" : "Not linked"));
        Assert.That(page.Find("#hub-link-signin").GetAttribute("href"), Is.EqualTo("login"));
        Assert.That(page.Find("#hub-link-signin").TextContent, Does.Contain(language == "vi" ? "Đăng nhập Google (HNMO Hub)" : "Sign in with Google (HNMO Hub)"));

        // Every button must have a non-empty title hint (EveryAdminPageHelpTests rule).
        foreach (var btn in page.FindAll("#host-hub-link button"))
        {
            Assert.That(btn.GetAttribute("title"), Is.Not.Null.And.Not.Empty);
        }

        // When linked via Hub relay sign-in, status renders masked email + safe Unlink clears without stopping servers.
        fakeHubLink.SetLinked("te***@gmail.com");
        using var linkedCtx = this.CreateHostProfileContext(fakeHubLink, forwarded: false);
        var linkedPage = linkedCtx.Render<HostProfile>();
        linkedPage.WaitForState(() => linkedPage.FindAll("#host-hub-link").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(linkedPage.Find("#hub-link-status").TextContent, Does.Contain(language == "vi" ? "Đã liên kết" : "Linked"));
        Assert.That(linkedPage.Find("#hub-link-email").TextContent, Does.Contain("te***@gmail.com"));
        Assert.That(linkedPage.Find("#host-hub-link").TextContent, Does.Not.Contain("licence").IgnoreCase.And.Not.Contain("license").IgnoreCase.And.Not.Contain("giấy phép").IgnoreCase);

        foreach (var btn in linkedPage.FindAll("#host-hub-link button"))
        {
            Assert.That(btn.GetAttribute("title"), Is.Not.Null.And.Not.Empty);
        }

        linkedPage.Find("#hub-link-unlink").Click();
        linkedPage.WaitForState(() => linkedPage.Find("#hub-link-status").TextContent.Contains(language == "vi" ? "Chưa liên kết" : "Not linked", StringComparison.Ordinal), TimeSpan.FromSeconds(10));
        Assert.That(fakeHubLink.UnlinkCalls, Is.EqualTo(1));

        // Remote/forwarded request cannot manage or unlink.
        using var remoteCtx = this.CreateHostProfileContext(fakeHubLink, forwarded: true);
        var remotePage = remoteCtx.Render<HostProfile>();
        remotePage.WaitForState(() => remotePage.FindAll("#host-hub-link").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(remotePage.FindAll("#hub-link-host-only"), Has.Count.EqualTo(1));
        Assert.That(remotePage.FindAll("#hub-link-signin"), Is.Empty);
        Assert.That(remotePage.FindAll("#hub-link-unlink"), Is.Empty);
    }

    /// <summary>SeasonsPage and Index finish-setup checklist display the subtle Hub-link status/action in EN and VI.</summary>
    /// <param name="language">UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void SeasonsPageAndDashboardChecklistShowHubLinkStatusAndAction(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var fakeHubLink = new FakeHostHubLinkService();

        using var seasonsCtx = new BunitContext();
        seasonsCtx.Services.AddSingleton<IHostSettingsService>(new StubHostSettingsService());
        seasonsCtx.Services.AddSingleton<IServerRestartService>(new NoOpServerRestartService());
        seasonsCtx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
        seasonsCtx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        seasonsCtx.Services.AddSingleton<IHostHubLinkService>(fakeHubLink);

        var seasons = seasonsCtx.Render<SeasonsPage>();
        Assert.That(seasons.FindAll("#seasons-hub-link"), Has.Count.EqualTo(1));
        Assert.That(seasons.Find("#seasons-hub-link").TextContent, Does.Contain("HNMO Hub (Google)"));
        Assert.That(seasons.Find("#seasons-hub-link").TextContent, Does.Not.Contain("licence").IgnoreCase.And.Not.Contain("license").IgnoreCase);

        // Now mark linked offline and check Index checklist renders linked email.
        fakeHubLink.SetLinked("da***@gmail.com");
        using var indexCtx = CreateIndexContext(fakeHubLink);
        var index = indexCtx.Render<HNMO.Web.AdminPanel.Pages.Index>();
        index.WaitForState(() => index.FindAll("#checklist-hub-link").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(index.Find("#checklist-hub-link").TextContent, Does.Contain("da***@gmail.com"));
        Assert.That(index.Find("#checklist-hub-link").TextContent, Does.Contain(language == "vi" ? "Đã liên kết" : "Linked"));
    }

    private BunitContext CreateHostProfileContext(IHostHubLinkService hubLink, bool forwarded)
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration configuration;
        using (var setup = provider.CreateNewContext())
        {
            configuration = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = "{}";
            configuration.PlugInConfigurations.Add(plugin);
            setup.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var writes = new PluginWriteOperations(provider, source.Object, new PlugInManager([], NullLoggerFactory.Instance, null, null), AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        var users = new InMemoryAdminUserRepository();
        var user = AdminPanelSetupModeTests.CreateUser("henry");
        user.PasswordHash = "x";
        user.SecurityStamp = "s";
        users.AddAsync(user).GetAwaiter().GetResult();

        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = ctx.Services;
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IPersistenceContextProvider>(provider);
        services.AddSingleton(writes);
        services.AddSingleton<IHostSettingsService>(new StubHostSettingsService());
        services.AddSingleton(Mock.Of<IToastService>());
        services.AddSingleton<IAdminUserRepository>(users);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AdminPanelAuthOptions()));
        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(p => p.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<CurrentAdminUserService>();
        services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded));
        services.AddSingleton(hubLink);
        var auth = ctx.AddAuthorization();
        auth.SetAuthorized("henry");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        services.AddScoped<AdminPolicyGuard>();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return ctx;
    }

    private static BunitContext CreateIndexContext(IHostHubLinkService hubLink)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = context.AddAuthorization();
        auth.SetAuthorized("user");
        auth.SetPolicies(AdminPolicies.Administrator);

        var serverProvider = TestServers.CreateProvider();
        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccountStatistics(1, 0, 0, 1));
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var guildContext = new Mock<IGuildServerContext>();
        guildContext.Setup(c => c.GetGuildStatisticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new GuildStatistics(0, 0));
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        contextProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);

        context.Services.AddSingleton(serverProvider);
        context.Services.AddSingleton(new OnlinePlayerHistory(serverProvider, NullLogger<OnlinePlayerHistory>.Instance));
        context.Services.AddSingleton(configurations.Object);
        context.Services.AddSingleton(Mock.Of<ILoginServer>());
        context.Services.AddSingleton<IAdminReadModel, TestReadModel>();
        context.Services.AddAdminReadOperations();
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new CastleSiegeManagementService(serverProvider));
        context.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        context.Services.AddSingleton(hubLink);
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>();
        return context;
    }

    private static HttpContextAccessor HostRequest(bool forwarded)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Host = new HostString("localhost", 8095);
        if (forwarded)
        {
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        }

        return new HttpContextAccessor { HttpContext = context };
    }

    private sealed class StubHostSettingsService : IHostSettingsService
    {
        private readonly HostSettings _settings = new() { DatabasePassword = "pw", PublicAddress = "play.example.com" };

        public string SettingsFilePath => "save/hnmo-settings.json";

        public HostSettings Load() => this._settings;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default", "M", "license.hnmo", false);

        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default) => Task.FromResult("license.hnmo");
    }

    private sealed class FakeHostHubLinkService : IHostHubLinkService
    {
        private HostHubLinkStatus _status = new(false, null, null, [], null, "Not linked.");

        public int UnlinkCalls { get; private set; }

        public void SetLinked(string maskedEmail)
        {
            this._status = new HostHubLinkStatus(true, maskedEmail, "acc_1", ["google"], new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero), "Verified.");
        }

        public HostHubLinkStatus GetOfflineStatus() => this._status;

        public Task<HostHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(this._status);

        public Task<HostHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new HostHubLinkStartResult(true, "sess-1", "https://hub.example/auth/client?pollId=p1", 1, null));

        public Task<HostHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            this.SetLinked("te***@gmail.com");
            return Task.FromResult(new HostHubLinkPollResult("linked", 0, this._status, null));
        }

        public Task<HostHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default)
        {
            this.UnlinkCalls++;
            this._status = new HostHubLinkStatus(false, null, null, [], null, "Unlinked.");
            return Task.FromResult(new HostHubLinkUnlinkResult(true, null));
        }
    }
}
