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
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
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
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Checks the reusable real-money payments Beta notice (<see cref="PaymentsBetaNotice"/>) and its placement
/// on AdminPanel payment pages (i309).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PaymentsBetaNoticeTests
{
    private CultureInfo _previousCulture = null!;
    private bool _previousTestTools;

    /// <summary>Saves the current UI culture and test-tools flag.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = false;
    }

    /// <summary>Restores the UI culture and test-tools flag.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
    }

    /// <summary>Renders the Beta badge and localized EN/VI host-responsibility notice without mentioning Stripe.</summary>
    /// <param name="culture">The UI culture.</param>
    /// <param name="expectedText">Expected phrase inside the warning alert.</param>
    [TestCase("en", "you, the host, are responsible")]
    [TestCase("vi", "chủ máy chủ")]
    public void RendersLocalizedNoticeWithoutStripe(string culture, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = new BunitContext();
        var notice = context.Render<PaymentsBetaNotice>();

        Assert.That(notice.Find("span.badge.text-bg-warning").TextContent, Is.EqualTo("Beta"));
        var alert = notice.Find("div.alert.alert-warning");
        Assert.That(alert.TextContent, Does.Contain(expectedText));
        Assert.That(alert.TextContent, Does.Contain("beta").IgnoreCase);
        Assert.That(notice.Markup, Does.Not.Contain("Stripe").IgnoreCase);
    }

    /// <summary>BankTopUps, TopUpMilestones, EscrowContracts, and StripeSettings (test mode) show the Beta notice outside h1.</summary>
    /// <param name="culture">The UI culture.</param>
    /// <returns>The test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task PaymentPagesRenderBetaNoticeOutsideHeadingAsync(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var escrowFile = Path.Combine(dir.FullName, "escrow.json");
            var milestonesFile = Path.Combine(dir.FullName, "milestones.json");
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

                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var executor = AdminOperationTestServices.CreateExecutor();
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "test"))));
            var authProvider = new Mock<AuthenticationStateProvider>();
            authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
            var authService = new Mock<IAuthorizationService>();
            authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());

            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var state = HnmoStateStore.Open(Path.Combine(dir.FullName, HnmoStateStore.StateFileName))!;

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
            context.Services.AddSingleton(Mock.Of<IToastService>());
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

            var stripePage = context.Render<StripeSettings>();
            AssertNoticeOutsideHeading(stripePage, culture == "vi" ? "Thanh toán thẻ Stripe" : "Stripe card payments");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static void AssertNoticeOutsideHeading(IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> page, string expectedHeading)
    {
        var heading = page.Find("h1");
        Assert.That(heading.TextContent, Is.EqualTo(expectedHeading));
        Assert.That(heading.QuerySelector("[data-payments-beta]"), Is.Null);

        var notice = page.FindComponent<PaymentsBetaNotice>();
        Assert.That(notice.Find("span.badge.text-bg-warning").TextContent, Is.EqualTo("Beta"));
        Assert.That(notice.Markup, Does.Not.Contain("Stripe").IgnoreCase);
    }
}
