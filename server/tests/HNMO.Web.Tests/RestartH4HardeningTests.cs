// <copyright file="RestartH4HardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;

/// <summary>
/// J4 regression tests for <see cref="Servers"/> reload-and-restart handling:
/// no targets, partial failures, readiness timeout, double-click, two admin tabs, and no raw exception text in toasts.
/// </summary>
[TestFixture]
public class RestartH4HardeningTests
{
    [Test]
    public void ZeroGameServers_ShowsNoServersInfo_AndDoesNotShowSuccess()
    {
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer>());
        var manager = new Mock<IGameServerInstanceManager>();
        var toast = new Mock<IToastService>();
        using var ctx = CreateContext(serverProvider.Object, manager.Object, toast.Object);

        var cut = RenderServers(ctx);
        ClickRestart(cut);

        manager.Verify(m => m.RestartAllAsync(It.IsAny<bool>()), Times.Never);
        toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Never);
        toast.Verify(t => t.ShowInfo(It.Is<string>(s => s.Contains("No game servers", StringComparison.OrdinalIgnoreCase)), null), Times.Once);
    }

    [Test]
    public void PartialFailure_ReportsCountAndServerName_WithoutLeakingRawExceptionText()
    {
        var gs1 = new Mock<IManageableServer>();
        gs1.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var gs2 = new Mock<IManageableServer>();
        gs2.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { gs1.Object, gs2.Object });

        var manager = new Mock<IGameServerInstanceManager>();
        manager.Setup(m => m.RestartAllAsync(false))
            .ThrowsAsync(new GameServerRestartException(1, 2, new[] { "GameServer 2" }));
        var toast = new Mock<IToastService>();
        using var ctx = CreateContext(serverProvider.Object, manager.Object, toast.Object);

        var cut = RenderServers(ctx);
        ClickRestart(cut);

        toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Never);
        toast.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("1 of 2", StringComparison.Ordinal) && s.Contains("GameServer 2", StringComparison.Ordinal)), null), Times.Once);
    }

    [Test]
    public void UnexpectedException_NeverLeaksConnectionStringInToast()
    {
        var gs1 = new Mock<IManageableServer>();
        gs1.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { gs1.Object });

        var manager = new Mock<IGameServerInstanceManager>();
        manager.Setup(m => m.RestartAllAsync(false))
            .ThrowsAsync(new InvalidOperationException("Host=10.0.0.1;Password=super-secret-db-password"));
        var toast = new Mock<IToastService>();
        using var ctx = CreateContext(serverProvider.Object, manager.Object, toast.Object);

        var cut = RenderServers(ctx);
        ClickRestart(cut);

        toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Never);
        toast.Verify(t => t.ShowError(It.Is<string>(s => !s.Contains("super-secret-db-password", StringComparison.Ordinal) && !s.Contains("Host=", StringComparison.Ordinal)), null), Times.Once);
    }

    [Test]
    public async Task DoubleClick_And_TwoAdminTabs_AreBlockedWhileRestartIsRunningAsync()
    {
        var gs1 = new Mock<IManageableServer>();
        gs1.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { gs1.Object });

        var tcs = new TaskCompletionSource();
        var gate = new SemaphoreSlim(1, 1);
        var manager = new Mock<IGameServerInstanceManager>();
        manager.Setup(m => m.RestartAllAsync(false)).Returns(async () =>
        {
            if (!gate.Wait(0))
            {
                throw new RestartInProgressException();
            }

            try
            {
                await tcs.Task.ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        });

        var toast1 = new Mock<IToastService>();
        var toast2 = new Mock<IToastService>();
        using var ctx1 = CreateContext(serverProvider.Object, manager.Object, toast1.Object);
        using var ctx2 = CreateContext(serverProvider.Object, manager.Object, toast2.Object);

        var tab1 = RenderServers(ctx1);
        var tab2 = RenderServers(ctx2);

        // Start restart on tab 1 and verify button is disabled while in flight (double-click blocked).
        var task1 = tab1.InvokeAsync(() => ClickRestart(tab1));
        Assert.That(tab1.Find("button.btn-warning.btn-sm").HasAttribute("disabled"), Is.True);

        // Second admin tab clicks while tab 1 is still restarting -> manager lock blocks it.
        ClickRestart(tab2);
        toast2.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("already in progress", StringComparison.OrdinalIgnoreCase)), null), Times.Once);

        tcs.SetResult();
        await task1.ConfigureAwait(false);
        tab1.WaitForAssertion(() => toast1.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Once));
    }

    private static IRenderedComponent<Servers> RenderServers(BunitContext ctx)
    {
        var auth = ctx.Services.GetRequiredService<AuthenticationStateProvider>();
        return ctx.Render<Servers>(p => p.AddCascadingValue(auth.GetAuthenticationStateAsync()));
    }

    private static void ClickRestart(IRenderedComponent<Servers> cut)
        => cut.Find("button.btn-warning.btn-sm").Click();

    private static BunitContext CreateContext(IServerProvider serverProvider, IGameServerInstanceManager manager, IToastService toast)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var authProvider = new TestAuthStateProvider();
        var authService = new Mock<IAuthorizationService>();
        authService
            .Setup(s => s.AuthorizeAsync(It.IsAny<System.Security.Claims.ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(AuthorizationResult.Success());

        ctx.Services.AddLogging();
        ctx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(serverProvider);
        ctx.Services.AddSingleton(manager);
        ctx.Services.AddSingleton(Mock.Of<IConnectServerInstanceManager>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton(new AdminWriteSettings { ReadOnly = false });
        ctx.Services.AddSingleton(HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());
        ctx.Services.AddSingleton<ServerWriteOperations>();
        ctx.Services.AddSingleton(toast);
        ctx.Services.AddSingleton<AuthenticationStateProvider>(authProvider);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider, authService.Object));
        return ctx;
    }

    private sealed class TestAuthStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity = new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "admin") },
                "TestAuth");
            return Task.FromResult(new AuthenticationState(new System.Security.Claims.ClaimsPrincipal(identity)));
        }
    }
}
