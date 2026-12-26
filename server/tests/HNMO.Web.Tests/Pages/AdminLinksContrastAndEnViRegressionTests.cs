// <copyright file="AdminLinksContrastAndEnViRegressionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using AdminResources = HNMO.Web.AdminPanel.Properties.Resources;

/// <summary>
/// Regression tests for broken/subpath-unsafe AdminPanel &amp; Shared links, dark-mode contrast rules,
/// and EN/VI-only localization on <see cref="S9Systems"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminLinksContrastAndEnViRegressionTests
{
    /// <summary>Verifies <see cref="Error"/> links to the real <c>server-logs</c> route rather than dead <c>logs</c>.</summary>
    [Test]
    public void ErrorPageLinksToServerLogsRoute()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = ctx.Render<Error>();
        var link = cut.Find("a.btn-outline-danger");
        var href = link.GetAttribute("href");

        Assert.That(href, Is.EqualTo("server-logs"));
        Assert.That(href, Does.Not.StartWith("/"));

        var serverLogsRoutes = typeof(ServerLogs)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(r => r.Template)
            .ToArray();
        Assert.That(serverLogsRoutes, Does.Contain("/server-logs"));
    }

    /// <summary>Verifies <see cref="ThemeSelector"/> navigates using a subpath-relative <c>Theme/Set?...</c> URL.</summary>
    [Test]
    public void ThemeSelectorUsesSubpathRelativeThemeSetUrl()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var nav = new SubpathNavigationManager("https://example.test/admin/", "https://example.test/admin/servers");
        ctx.Services.AddSingleton<NavigationManager>(nav);

        var cut = ctx.Render<ThemeSelector>(parameters => parameters.Add(p => p.IsDark, false));
        cut.Find("button.theme-selector").Click();

        Assert.That(nav.LastTargetUri, Is.Not.Null);
        Assert.That(nav.LastTargetUri, Does.StartWith("Theme/Set?theme=dark&redirectUri="));
        Assert.That(nav.LastTargetUri, Does.Not.StartWith("/"));
        Assert.That(nav.LastForceLoad, Is.True);

        var resolved = new Uri(new Uri(nav.BaseUri), nav.LastTargetUri);
        Assert.That(resolved.AbsolutePath, Is.EqualTo("/admin/Theme/Set"));

        using var darkCtx = new BunitContext();
        darkCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        darkCtx.JSInterop
            .SetupModule("./_content/HNMO.Web.Shared/Components/ThemeSelector.razor.js")
            .Setup<string?>("current")
            .SetResult("dark");
        var darkNav = new SubpathNavigationManager("https://example.test/admin/", "https://example.test/admin/servers");
        darkCtx.Services.AddSingleton<NavigationManager>(darkNav);

        var darkCut = darkCtx.Render<ThemeSelector>(parameters => parameters.Add(p => p.IsDark, true));
        darkCut.Find("button.theme-selector").Click();
        Assert.That(darkNav.LastTargetUri, Does.StartWith("Theme/Set?theme=light&redirectUri="));
        Assert.That(darkNav.LastTargetUri, Does.Not.StartWith("/"));
    }

    /// <summary>Verifies <see cref="AdminUsers"/>, <see cref="ApiKeys"/>, and <see cref="ServerItem"/> emit subpath-relative links.</summary>
    [Test]
    public async Task AdminUsersApiKeysAndServerItemUseSubpathRelativeLinksAsync()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<Breadcrumb>();
        ctx.ComponentFactories.AddStub<PageHelp>();

        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(AdminPanelSetupModeTests.CreateUser("admin")).ConfigureAwait(false);
        var keys = new InMemoryApiKeyRepository();
        var setupMode = AdminPanelSetupModeTests.CreateSetupMode(users, keys);
        var toasts = Mock.Of<IToastService>();
        var modal = new TestModalService();
        var availability = new AdminUserAvailabilityService(users, null!);

        var server = new Mock<IGameServer>();
        server.SetupGet(s => s.Id).Returns(4);
        server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        server.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { server.Object });

        ctx.Services.AddSingleton(setupMode);
        ctx.Services.AddSingleton(toasts);
        ctx.Services.AddSingleton<IModalService>(modal);
        ctx.Services.AddSingleton(new ApiKeyManagementService(keys, modal, toasts, setupMode));
        ctx.Services.AddSingleton(new AdminUserManagementService(null!, users, null!, availability, modal, toasts, setupMode));
        ctx.Services.AddSingleton(Mock.Of<IGameServerInstanceManager>());
        ctx.Services.AddSingleton(Mock.Of<IConnectServerInstanceManager>());
        ctx.Services.AddSingleton(Mock.Of<IPersistenceContextProvider>());
        ctx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
        ctx.Services.AddSingleton(new ServerWriteOperations(provider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings()));

        var adminUsersCut = ctx.Render<AdminUsers>();
        Assert.That(adminUsersCut.FindAll("a[href='team']"), Has.Count.EqualTo(1));
        Assert.That(adminUsersCut.FindAll("a[href='/team']"), Is.Empty);

        var apiKeysCut = ctx.Render<ApiKeys>();
        Assert.That(apiKeysCut.FindAll("a[href='team']"), Has.Count.EqualTo(1));
        Assert.That(apiKeysCut.FindAll("a[href='/team']"), Is.Empty);

        var serverItemCut = ctx.Render<ServerItem>(parameters => parameters.Add(p => p.Server, server.Object));
        var mapHref = serverItemCut.Find("a[target='_blank']").GetAttribute("href");
        Assert.That(mapHref, Is.EqualTo("gameServer/4/"));
        Assert.That(mapHref, Does.Not.StartWith("/"));
    }

    /// <summary>Verifies dark-mode contrast stylesheet is exported after <c>theme.css</c> and protects QR white and warning badges.</summary>
    [Test]
    public void DarkContrastStylesheetCoversLightBootstrapClassesSafely()
    {
        var sharedSheets = HNMO.Web.Shared.Exports.Stylesheets;
        var themeIndex = sharedSheets.IndexOf("_content/HNMO.Web.Shared/css/theme.css");
        var contrastIndex = sharedSheets.IndexOf("_content/HNMO.Web.Shared/css/dark-contrast.css");

        Assert.That(themeIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(contrastIndex, Is.GreaterThan(themeIndex));
        Assert.That(HNMO.Web.AdminPanel.Exports.Stylesheets, Does.Contain("_content/HNMO.Web.Shared/css/dark-contrast.css"));

        var css = File.ReadAllText(FindRepositoryFile("server/src/Web/Shared/wwwroot/css/dark-contrast.css"));
        var rulesOnly = Regex.Replace(css, @"/\*[\s\S]*?\*/", string.Empty);
        Assert.That(rulesOnly, Does.Contain("[data-bs-theme=dark] .table-light"));
        Assert.That(rulesOnly, Does.Contain("[data-bs-theme=dark] .text-bg-light"));
        Assert.That(rulesOnly, Does.Contain("[data-bs-theme=dark] .bg-light:not(.bg-white)"));
        Assert.That(rulesOnly, Does.Contain("[data-bs-theme=dark] .btn-outline-dark"));
        Assert.That(rulesOnly, Does.Not.Match(@"\.bg-white[^)]*\{"));
        Assert.That(rulesOnly, Does.Not.Contain(".bg-warning"));
    }

    /// <summary>Verifies <see cref="S9Systems"/> uses EN/VI-only inline localization and falls back non-VI cultures to English.</summary>
    [Test]
    public void S9SystemsUsesEnglishAndVietnameseOnly()
    {
        var razor = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/S9Systems.razor"));
        var codeBehind = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/S9Systems.razor.cs"));

        Assert.That(razor, Does.Not.Contain("zh-CN"));
        Assert.That(codeBehind, Does.Not.Contain("zh-CN"));
        Assert.That(codeBehind, Does.Not.Contain("\"de\""));
        Assert.That(Regex.IsMatch(razor, @"[\u4E00-\u9FFF]"), Is.False, "Chinese characters must not remain in S9Systems.razor.");
        Assert.That(Regex.IsMatch(codeBehind, @"[\u4E00-\u9FFF]"), Is.False, "Chinese characters must not remain in S9Systems.razor.cs.");
        Assert.That(Regex.IsMatch(codeBehind, @"\bstring\s+T\s*\([^)]*,\s*[^)]*,\s*[^)]*\)"), Is.False, "T() helper must take only EN and VI.");

        var prevUi = CultureInfo.CurrentUICulture;
        var prevAdmin = AdminResources.Culture;
        try
        {
            var german = CultureInfo.GetCultureInfo("de");
            CultureInfo.CurrentUICulture = german;
            AdminResources.Culture = german;

            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.AddAdministratorAuthorization();
            ctx.ComponentFactories.AddStub<PageHelp>();

            var persistence = new InMemoryPersistenceContextProvider();
            var dataSource = new Mock<IDataSource<GameConfiguration>>();
            dataSource.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(persistence.CreateNewContext().CreateNew<GameConfiguration>());
            var plugins = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
            var pluginOps = new PluginWriteOperations(
                persistence,
                dataSource.Object,
                plugins,
                AdminOperationTestServices.CreateExecutor(),
                new AdminChangeConfirmation(TimeProvider.System),
                new AdminWriteSettings());

            ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            ctx.Services.AddSingleton(dataSource.Object);
            ctx.Services.AddSingleton(pluginOps);
            ctx.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<S9Systems>>(NullLogger<S9Systems>.Instance);

            var cut = ctx.Render<S9Systems>();
            cut.WaitForState(() => cut.Markup.Contains("Master Tree (330)", StringComparison.Ordinal), TimeSpan.FromSeconds(5));
            Assert.That(cut.Markup, Does.Contain("Master Tree (330) &amp; General Gate"));
            Assert.That(cut.Markup, Does.Not.Contain("Master-Baum"));

            Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() is "VI" or "Tiếng Việt"), Is.False);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            AdminResources.Culture = CultureInfo.GetCultureInfo("vi");
            cut.Render();
            Assert.That(cut.Markup, Does.Contain("Bảng Master (330) &amp; Điều Khiển"));
        }
        finally
        {
            AdminResources.Culture = prevAdmin;
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    /// <summary>
    /// Verifies <see cref="DiscordSetup"/>, <see cref="TestStripeSettingsPanel"/>, <see cref="OwedCoins"/>,
    /// <see cref="TopUpMilestones"/>, and <see cref="TestTopUpSettingsPanel"/> contain no leftover <c>de</c>/<c>zh-CN</c>
    /// UI branches and fall back non-VI cultures to English.
    /// </summary>
    [Test]
    public void RemainingAdminUiPagesUseEnglishAndVietnameseOnly()
    {
        string[] files =
        [
            "server/src/Web/AdminPanel/Pages/DiscordSetup.razor.cs",
            "server/src/Web/AdminPanel/Pages/TestStripeSettingsPanel.razor",
            "server/src/Web/AdminPanel/Components/OwedCoins.razor",
            "server/src/Web/AdminPanel/Pages/TopUpMilestones.razor",
            "server/src/Web/AdminPanel/Pages/TopUpMilestones.razor.cs",
            "server/src/Web/AdminPanel/Pages/TestTopUpSettingsPanel.razor",
        ];
        foreach (var file in files)
        {
            var text = File.ReadAllText(FindRepositoryFile(file));
            Assert.That(text, Does.Not.Contain("\"de\""), file);
            Assert.That(text, Does.Not.Contain("\"zh\""), file);
            Assert.That(text, Does.Not.Contain("zh-CN"), file);
            Assert.That(text, Does.Not.Contain("Deutsch"), file);
            Assert.That(Regex.IsMatch(text, @"[\u4E00-\u9FFF]"), Is.False, $"Chinese characters must not remain in {file}.");
            Assert.That(Regex.IsMatch(text, @"\bstring\s+(?:L|Text)\s*\([^)]*,\s*[^)]*,\s*[^)]*\)"), Is.False, $"{file} helper must take only EN and VI.");
        }

        var prevUi = CultureInfo.CurrentUICulture;
        var prevAdmin = AdminResources.Culture;
        var dir = Directory.CreateTempSubdirectory("hnmo-envi-ui-");
        var previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var owed = new HNMO.GameLogic.PlugIns.Missions.UnpaidCoinGrantStore(null);
        HNMO.GameLogic.PlugIns.Missions.UnpaidCoinGrantStore.CurrentForTests = owed;
        try
        {
            owed.Add(new HNMO.GameLogic.PlugIns.Missions.CoinGrant("p1", CashShopCoinType.WCoinC, 10, "reward", "r1"), "test", DateTime.UtcNow);
            var state = HnmoStateStore.Open(Path.Combine(dir.FullName, HnmoStateStore.StateFileName))!;
            AdminPanelEnvironment.AreTestToolsAvailable = true;

            foreach (var fallbackCulture in new[] { "de", "zh-CN" })
            {
                var culture = CultureInfo.GetCultureInfo(fallbackCulture);
                CultureInfo.CurrentUICulture = culture;
                AdminResources.Culture = culture;

                using var ctx = new BunitContext();
                ctx.Services.AddSingleton(new WebsiteStripeTestSettings(state, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
                ctx.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }));

                var stripe = ctx.Render<TestStripeSettingsPanel>();
                Assert.That(stripe.Find("h3").TextContent, Is.EqualTo("Stripe Checkout"));
                Assert.That(stripe.Markup, Does.Not.Contain("Stripe-Testkarten"));

                var topUp = ctx.Render<TestTopUpSettingsPanel>();
                Assert.That(topUp.Find("h2").TextContent, Is.EqualTo("Test coin packages"));
                Assert.That(topUp.Markup, Does.Not.Contain("Test-Münzpakete"));

                var owedCut = ctx.Render<OwedCoins>();
                Assert.That(owedCut.Find("#owed-coins").TextContent, Does.Contain("Coins not added yet: 1."));
                Assert.That(owedCut.Markup, Does.Not.Contain("Noch nicht gutgeschriebene"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            AdminResources.Culture = CultureInfo.GetCultureInfo("vi");
            using var viCtx = new BunitContext();
            viCtx.Services.AddSingleton(new WebsiteStripeTestSettings(state, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
            viCtx.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }));

            Assert.That(viCtx.Render<TestStripeSettingsPanel>().Find("h3").TextContent, Is.EqualTo("Thanh toán Stripe"));
            Assert.That(viCtx.Render<TestTopUpSettingsPanel>().Find("h2").TextContent, Is.EqualTo("Gói coin thử nghiệm"));
            Assert.That(viCtx.Render<OwedCoins>().Find("#owed-coins").TextContent, Does.Contain("Coin chưa cộng được: 1."));
        }
        finally
        {
            HNMO.GameLogic.PlugIns.Missions.UnpaidCoinGrantStore.CurrentForTests = null;
            AdminPanelEnvironment.AreTestToolsAvailable = previousTestTools;
            AdminResources.Culture = prevAdmin;
            CultureInfo.CurrentUICulture = prevUi;
            if (dir.Exists)
            {
                dir.Delete(recursive: true);
            }
        }
    }

    /// <summary>Verifies <see cref="ThemeController"/> falls back to <c>~/</c> rather than <c>/</c> for missing or non-local redirect URIs.</summary>
    /// <param name="redirectUri">The invalid or missing redirect URI supplied to <see cref="ThemeController.Set"/>.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://example.invalid/")]
    [TestCase("//example.invalid/")]
    public void ThemeControllerFallbackRedirectsToAppRelativeRoot(string? redirectUri)
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(helper => helper.IsLocalUrl(It.IsAny<string>())).Returns(false);

        var controller = new ThemeController
        {
            Url = url.Object,
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = controller.Set("dark", redirectUri);

        Assert.That(result, Is.TypeOf<LocalRedirectResult>().With.Property(nameof(LocalRedirectResult.Url)).EqualTo("~/"));
        Assert.That(controller.Response.Headers.SetCookie.ToString(), Does.Contain($"{ThemeController.CookieName}=dark"));
    }

    /// <summary>Verifies <see cref="ThemeController"/> preserves a valid local redirect URI within a subpath-hosted panel.</summary>
    [Test]
    public void ThemeControllerValidLocalRedirectPreservesReturnUri()
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(helper => helper.IsLocalUrl("/admin/servers")).Returns(true);

        var controller = new ThemeController
        {
            Url = url.Object,
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = controller.Set("light", "/admin/servers");

        Assert.That(result, Is.TypeOf<LocalRedirectResult>().With.Property(nameof(LocalRedirectResult.Url)).EqualTo("/admin/servers"));
        Assert.That(controller.Response.Headers.SetCookie.ToString(), Does.Contain($"{ThemeController.CookieName}=light"));
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "server", "src", "HNMO.sln")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    private sealed class SubpathNavigationManager : NavigationManager
    {
        public SubpathNavigationManager(string baseUri, string uri)
        {
            this.Initialize(baseUri, uri);
        }

        public string? LastTargetUri { get; private set; }

        public bool LastForceLoad { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            this.LastTargetUri = uri;
            this.LastForceLoad = options.ForceLoad;
            this.Uri = new Uri(new Uri(this.BaseUri), uri).ToString();
        }
    }
}
