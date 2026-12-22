// <copyright file="PaymentsBetaNoticeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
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
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using AdminResources = HNMO.Web.AdminPanel.Properties.Resources;

/// <summary>
/// Checks the reusable real-money payments Beta notice (<see cref="PaymentsBetaNotice"/>) and its placement
/// on AdminPanel payment, shop, VIP, market, lucky number, and server plan pages (i309).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PaymentsBetaNoticeTests
{
    private CultureInfo _previousCulture = null!;
    private CultureInfo? _previousResourcesCulture;
    private bool _previousTestTools;

    /// <summary>Saves the current UI culture and test-tools flag.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousResourcesCulture = AdminResources.Culture;
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = false;
    }

    /// <summary>Restores the UI culture and test-tools flag.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminResources.Culture = this._previousResourcesCulture;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
    }

    /// <summary>Renders the Beta badge and localized EN/VI host-responsibility notice without mentioning Stripe.</summary>
    /// <param name="culture">The UI culture.</param>
    /// <param name="expectedText">Expected phrase inside the warning alert.</param>
    [TestCase("en", "you, the host, are responsible")]
    [TestCase("vi", "chủ máy chủ")]
    public void RendersLocalizedNoticeWithoutStripe(string culture, string expectedText)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentUICulture = info;
        AdminResources.Culture = info;
        using var context = new BunitContext();
        var notice = context.Render<PaymentsBetaNotice>();

        var expectedBadge = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? "Thử nghiệm (Beta)"
            : "Beta";
        Assert.That(notice.Find("span.badge.text-bg-warning").TextContent, Is.EqualTo(expectedBadge));
        var alert = notice.Find("div.alert.alert-warning");
        Assert.That(alert.TextContent, Does.Contain(expectedText));
        Assert.That(alert.TextContent, Does.Contain("beta").IgnoreCase);
        Assert.That(notice.Markup, Does.Not.Contain("Stripe").IgnoreCase);
    }

    /// <summary>Renders the host-plan Beta wording on Server plan without player-payment liability text or Stripe mentions.</summary>
    /// <param name="culture">The UI culture.</param>
    /// <param name="expectedText">Expected phrase inside the warning alert.</param>
    /// <param name="forbiddenPlayerText">Player-payment liability phrase that must not appear on Server plan.</param>
    [TestCase("en", "Server plan billing is in beta", "you, the host, are responsible")]
    [TestCase("vi", "Thanh toán gói máy chủ đang ở giai đoạn thử nghiệm (Beta)", "mọi giao dịch, hoàn tiền")]
    public void RendersHostPlanNoticeWithoutPlayerLiabilityText(string culture, string expectedText, string forbiddenPlayerText)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentUICulture = info;
        AdminResources.Culture = info;
        using var context = new BunitContext();
        var notice = context.Render<PaymentsBetaNotice>(p => p.Add(c => c.HostPlan, true));

        var expectedBadge = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? "Thử nghiệm (Beta)"
            : "Beta";
        Assert.That(notice.Find("span.badge.text-bg-warning").TextContent, Is.EqualTo(expectedBadge));
        var alert = notice.Find("div.alert.alert-warning");
        Assert.That(alert.TextContent, Does.Contain(expectedText));
        Assert.That(alert.TextContent, Does.Not.Contain(forbiddenPlayerText));
        Assert.That(notice.Markup, Does.Not.Contain("Stripe").IgnoreCase);
    }

    /// <summary>All payment, shop, VIP, market, lucky number, and server plan pages show the Beta notice outside h1 without Stripe text across all seasons.</summary>
    /// <param name="culture">The UI culture.</param>
    /// <param name="season">The active season instance.</param>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PaymentPagesRenderBetaNoticeOutsideHeadingAsync(
        [Values("en", "vi")] string culture,
        [Values(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic)] string season)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentUICulture = info;
        AdminResources.Culture = info;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var escrowFile = Path.Combine(dir.FullName, "escrow.json");
            var milestonesFile = Path.Combine(dir.FullName, "milestones.json");
            var marketFile = Path.Combine(dir.FullName, "market.json");
            var luckyFile = Path.Combine(dir.FullName, "lucky.json");
            var paymentsFile = Path.Combine(dir.FullName, "payments.json");
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var bankPlug = setup.CreateNew<PlugInConfiguration>();
                bankPlug.TypeId = typeof(BankTopUpPlugIn).GUID;
                bankPlug.IsActive = false;
                bankPlug.CustomConfiguration = JsonSerializer.Serialize(new BankTopUpConfiguration());
                config.PlugInConfigurations.Add(bankPlug);

                var milestonePlug = setup.CreateNew<PlugInConfiguration>();
                milestonePlug.TypeId = typeof(TopUpMilestonesPlugIn).GUID;
                milestonePlug.IsActive = false;
                milestonePlug.CustomConfiguration = JsonSerializer.Serialize(new TopUpMilestonesConfiguration { FileName = milestonesFile });
                config.PlugInConfigurations.Add(milestonePlug);

                var escrowPlug = setup.CreateNew<PlugInConfiguration>();
                escrowPlug.TypeId = typeof(EscrowContractsPlugIn).GUID;
                escrowPlug.IsActive = false;
                escrowPlug.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = false, FileName = escrowFile });
                config.PlugInConfigurations.Add(escrowPlug);

                var marketPlug = setup.CreateNew<PlugInConfiguration>();
                marketPlug.TypeId = typeof(MarketPlugIn).GUID;
                marketPlug.IsActive = false;
                marketPlug.CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { FileName = marketFile });
                config.PlugInConfigurations.Add(marketPlug);

                var luckyPlug = setup.CreateNew<PlugInConfiguration>();
                luckyPlug.TypeId = typeof(LuckyNumberPlugIn).GUID;
                luckyPlug.IsActive = false;
                luckyPlug.CustomConfiguration = JsonSerializer.Serialize(new LuckyNumberConfiguration { FileName = luckyFile });
                config.PlugInConfigurations.Add(luckyPlug);

                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var executor = AdminOperationTestServices.CreateExecutor();
            var confirmations = new AdminChangeConfirmation(TimeProvider.System);
            var writeSettings = new AdminWriteSettings { ReadOnly = false };
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, confirmations, writeSettings);
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);
            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.GetSnapshotAsync()).Returns(new ValueTask<Dictionary<string, byte>>(new Dictionary<string, byte>()));

            var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "test"))));
            var authProvider = new Mock<AuthenticationStateProvider>();
            authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
            var authService = new Mock<IAuthorizationService>();
            authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());

            var state = HnmoStateStore.Open(Path.Combine(dir.FullName, HnmoStateStore.StateFileName))!;
            var paymentsStore = BankTopUpPendingStore.Open(paymentsFile);
            var cashShopCoins = new CashShopCoinService(provider, source.Object);
            var hostSettings = new Mock<IHostSettingsService>();
            hostSettings.Setup(s => s.Load()).Returns(new HostSettings());
            hostSettings.Setup(s => s.GetLicenseStatus(It.IsAny<string>())).Returns(new LicenseStatusInfo(50, string.Empty, "TEST-MACHINE", string.Empty, Exists: false));

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton(Mock.Of<ILookupController>());
            context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
            context.Services.AddSingleton(new AdminPanelSeason(season));
            context.Services.AddSingleton(cashShopCoins);
            context.Services.AddSingleton(new BankTopUpService(cashShopCoins, NullLogger<BankTopUpService>.Instance, paymentsStore, provider));
            context.Services.AddSingleton(new CashShopCoinDelivery(loginServer.Object, serverProvider.Object));
            context.Services.AddSingleton(new VipAdminOperations(provider, source.Object, loginServer.Object, executor, confirmations, writeSettings, NullLogger<VipAdminOperations>.Instance, TimeProvider.System, VipStateStore.Open(state)));
            context.Services.AddSingleton(hostSettings.Object);
            context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            context.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var bankPage = context.Render<BankTopUps>();
            AssertNoticeOutsideHeading(bankPage, culture == "vi" ? "Nạp qua ngân hàng" : "Bank top-ups");

            var milestonesPage = context.Render<TopUpMilestones>();
            AssertNoticeOutsideHeading(milestonesPage, culture == "vi" ? "Thưởng mốc nạp" : "Top-up milestones");

            var escrowPage = context.Render<EscrowContracts>();
            AssertNoticeOutsideHeading(escrowPage, culture == "vi" ? "Hợp đồng ký gửi" : "Escrow contracts");

            var catalogPage = context.Render<CashShopCatalog>();
            AssertNoticeOutsideHeading(catalogPage, AdminResources.CashShopCatalog);

            var coinsPage = context.Render<CashShopCoins>(p => p.Add(c => c.LoginName, "player1"));
            AssertNoticeOutsideHeading(coinsPage, string.Format(AdminResources.CashShopCoinsOf, "player1"));

            var vipPage = context.Render<VipManager>();
            AssertNoticeOutsideHeading(vipPage, AdminResources.VipManagerTitle);

            var luckyPage = context.Render<LuckyNumber>();
            AssertNoticeOutsideHeading(luckyPage, culture == "vi" ? "Con số may mắn" : "Daily Lucky Number");

            var marketPage = context.Render<Market>();
            AssertNoticeOutsideHeading(marketPage, culture == "vi" ? "Chợ vật phẩm" : "Item market");

            AdminPanelEnvironment.AreTestToolsAvailable = false;
            var paymentsPage = context.Render<PaymentsOverview>(p => p.Add(c => c.Store, paymentsStore));
            AssertNoticeOutsideHeading(paymentsPage, culture == "vi" ? "Tổng quan thanh toán" : "Payments overview");
            Assert.That(paymentsPage.Find("#payments-other-methods").TextContent, Does.Not.Contain("Stripe").IgnoreCase);

            var licencePage = context.Render<Licence>();
            Assert.That(licencePage.Find("h1").TextContent, Is.EqualTo(ServerPlanText.Name(culture == "vi")));
            Assert.That(licencePage.FindComponents<PaymentsBetaNotice>(), Is.Empty, "unlicensed Community plan omits host-plan payment notice");

            hostSettings.Setup(s => s.GetLicenseStatus(It.IsAny<string>())).Returns(new LicenseStatusInfo(200, "Licensed.", "TEST-MACHINE", "license.hnmo", true, true, "Friends", new DateOnly(2027, 5, 1), ["s6"]));
            var paidLicencePage = context.Render<Licence>();
            AssertNoticeOutsideHeading(paidLicencePage, ServerPlanText.Name(culture == "vi"), hostPlan: true);

            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var stripePage = context.Render<StripeSettings>();
            AssertNoticeOutsideHeading(stripePage, culture == "vi" ? "Thanh toán thẻ Stripe" : "Stripe card payments");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static void AssertNoticeOutsideHeading(IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> page, string expectedHeading, bool hostPlan = false)
    {
        var heading = page.Find("h1");
        Assert.That(heading.TextContent, Is.EqualTo(expectedHeading));
        Assert.That(heading.QuerySelector("[data-payments-beta]"), Is.Null);

        var notice = page.FindComponent<PaymentsBetaNotice>();
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var expectedBadge = isVi ? "Thử nghiệm (Beta)" : "Beta";
        Assert.That(notice.Find("span.badge.text-bg-warning").TextContent, Is.EqualTo(expectedBadge));
        Assert.That(notice.Instance.HostPlan, Is.EqualTo(hostPlan));
        if (hostPlan)
        {
            Assert.That(notice.Find("div.alert.alert-warning").TextContent, Does.Contain(isVi ? "Thanh toán gói máy chủ" : "Server plan billing"));
            Assert.That(notice.Find("div.alert.alert-warning").TextContent, Does.Not.Contain(isVi ? "mọi giao dịch, hoàn tiền" : "you, the host, are responsible"));
        }
        else
        {
            Assert.That(notice.Find("div.alert.alert-warning").TextContent, Does.Contain(isVi ? "chủ máy chủ" : "you, the host, are responsible"));
        }

        Assert.That(notice.Markup, Does.Not.Contain("Stripe").IgnoreCase);
    }

    /// <summary>Server plan page renders the host-plan Beta notice while a purchase is waiting, even before a paid plan file is active.</summary>
    /// <param name="culture">The UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ServerPlanRendersBetaNoticeWhenWaitingForPurchase(string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentUICulture = info;
        AdminResources.Culture = info;
        var dir = Directory.CreateTempSubdirectory();
        var oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        var oldState = DeveloperHub.StateFile;
        try
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
            DeveloperHub.StateFile = Path.Combine(dir.FullName, "developer-hub.json");
            DeveloperHub.ResetMemoryState();
            DeveloperHub.ChangeState(s => s.Purchase = new DeveloperHubPurchase
            {
                PackageId = "standard-year",
                Provider = "bank",
                StartedUtc = DateTime.UtcNow,
            });

            var hostSettings = new Mock<IHostSettingsService>();
            hostSettings.Setup(s => s.Load()).Returns(new HostSettings());
            hostSettings.Setup(s => s.GetLicenseStatus(It.IsAny<string>())).Returns(new LicenseStatusInfo(10, string.Empty, "TEST-MACHINE", string.Empty, Exists: false));

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddLogging();
            context.Services.AddToasts();
            context.Services.AddSingleton(hostSettings.Object);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var waitingPage = context.Render<Licence>();
            AssertNoticeOutsideHeading(waitingPage, ServerPlanText.Name(culture == "vi"), hostPlan: true);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", oldHub);
            DeveloperHub.StateFile = oldState;
            DeveloperHub.ResetMemoryState();
            dir.Delete(recursive: true);
        }
    }
}
