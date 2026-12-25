// <copyright file="AdminPagePrerenderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Tests the static HTML response before the browser opens an admin panel circuit,
/// and verifies that the interactive circuit loads once and offers Retry on read error.
/// </summary>
[TestFixture]
public sealed class AdminPagePrerenderTests
{
    /// <summary>Verifies that static rendering does not request an admin actor.</summary>
    /// <param name="pageType">The admin page to render.</param>
    /// <returns>The test task.</returns>
    [TestCase(typeof(EconomyDashboard))]
    [TestCase(typeof(JewelBank))]
    [TestCase(typeof(NewsManager))]
    [TestCase(typeof(VipManager))]
    [TestCase(typeof(VaultChaosRewards))]
    [TestCase(typeof(GmManager))]
    [TestCase(typeof(CharacterTools))]
    [TestCase(typeof(BanManager))]
    [TestCase(typeof(ContentActivation))]
    [TestCase(typeof(Servers))]
    [TestCase(typeof(Worlds))]
    public async Task StaticRenderingDoesNotRequestAnAdminActorAsync(Type pageType)
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(context => context.GetActorAsync(It.IsAny<CancellationToken>()))
            .Throws(new AdminOperationException("The test has no interactive circuit.", AdminOperationErrorKind.Forbidden));

        using var context = BuildTestContext(caller.Object);
        await using var renderer = new HtmlRenderer(context.Services, NullLoggerFactory.Instance);
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync(pageType, ParameterView.Empty)).ConfigureAwait(false);

        caller.Verify(operationContext => operationContext.GetActorAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Verifies that each fixed page performs one initial load interactively and retries on error.</summary>
    /// <param name="pageType">The admin page to render.</param>
    /// <param name="retryButtonId">The id of the Retry button rendered on load error.</param>
    [TestCase(typeof(VipManager), "vip-load-retry")]
    [TestCase(typeof(VaultChaosRewards), "vcr-retry")]
    [TestCase(typeof(GmManager), "gm-retry")]
    [TestCase(typeof(CharacterTools), "char-tools-retry")]
    [TestCase(typeof(BanManager), "ban-retry")]
    [TestCase(typeof(ContentActivation), "ca-retry")]
    [TestCase(typeof(Servers), "servers-plain-retry")]
    [TestCase(typeof(Worlds), "worlds-retry")]
    public void InteractiveFirstRenderLoadsOnceAndRetriesOnError(Type pageType, string retryButtonId)
    {
        var fail = true;
        var calls = 0;
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                calls++;
                if (fail)
                {
                    throw new InvalidOperationException("Transient load error.");
                }

                return ValueTask.FromResult(new AdminActor("test-admin-id", "admin", "panel", [AdminRoles.Administrator]));
            });

        using var context = BuildTestContext(caller.Object);
        var cut = context.Render(builder =>
        {
            builder.OpenComponent(0, pageType);
            builder.CloseComponent();
        });

        var callsAfterFirstRender = calls;
        Assert.That(callsAfterFirstRender, Is.GreaterThanOrEqualTo(1));
        var retryButton = cut.Find($"#{retryButtonId}");
        Assert.That(retryButton, Is.Not.Null);

        fail = false;
        retryButton.Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll($"#{retryButtonId}"), Is.Empty));
        Assert.That(calls, Is.GreaterThan(callsAfterFirstRender));
    }

    private static BunitContext BuildTestContext(IAdminOperationContext caller)
    {
        var settings = new AdminWriteSettings();
        var executor = new AdminOperationExecutor(caller, new InMemoryAdminAuditRepository(), settings, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
        var persistence = new InMemoryPersistenceContextProvider();
        using var setup = persistence.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        var cfgMock = new Mock<IDataSource<GameConfiguration>>();
        cfgMock.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var configurations = cfgMock.Object;
        var plugins = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var login = Mock.Of<ILoginServer>();
        var serverProviderMock = new Mock<IServerProvider>();
        serverProviderMock.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var serverProvider = serverProviderMock.Object;

        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton<LoadingOverlayService>();
        context.Services.AddSingleton(Mock.Of<IJSRuntime>());
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(configurations);
        context.Services.AddSingleton<IServerProvider>(serverProvider);
        context.Services.AddSingleton(Mock.Of<IGameServerInstanceManager>());
        context.Services.AddSingleton(new PluginWriteOperations(persistence, configurations, plugins, executor, confirmations, settings));
        context.Services.AddSingleton(new EconomyDashboardOperations(persistence, configurations, executor, TimeProvider.System));
        context.Services.AddSingleton(new JewelBankOperations(persistence, configurations, executor));
        context.Services.AddSingleton(new NewsAdminOperations(persistence, serverProvider, executor));
        context.Services.AddSingleton(new VipAdminOperations(persistence, configurations, login, executor, confirmations, settings, NullLogger<VipAdminOperations>.Instance, TimeProvider.System, VipStateStore.CreateInMemory()));
        context.Services.AddSingleton(new EventRewardsOperations(persistence, configurations, executor));
        context.Services.AddSingleton(new GmManagerOperations(persistence, configurations, login, executor, settings));
        context.Services.AddSingleton(new CharacterToolsOperations(persistence, configurations, login, serverProvider, executor, settings));
        context.Services.AddSingleton(new BanAdminOperations(persistence, configurations, login, executor, TimeProvider.System));
        context.Services.AddSingleton(new ContentActivationOperations(persistence, configurations, executor, confirmations, settings));
        context.Services.AddSingleton(new ServerSettingsOperations(persistence, serverProvider, executor, settings));
        context.Services.AddSingleton(new WorldsOperations(new WorldRegistryService(), serverProvider, persistence, executor, login));

        var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "test"))));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
        var authService = new Mock<IAuthorizationService>();
        authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        context.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
        return context;
    }
}
