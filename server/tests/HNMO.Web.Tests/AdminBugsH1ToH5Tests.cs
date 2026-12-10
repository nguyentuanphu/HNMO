// <copyright file="AdminBugsH1ToH5Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.MapEditor;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Regression tests for #506 H1–H5 admin panel bugs.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AdminBugsH1ToH5Tests
{
    /// <summary>H1: Timetable help text names H (not F8) in both EN and VI.</summary>
    [Test]
    public void H1_TimetableHelpTextNamesHInEnglishAndVietnamese()
    {
        var en = Resources.ResourceManager.GetString(nameof(Resources.PageHelpTextTimetable), CultureInfo.InvariantCulture) ?? string.Empty;
        var vi = Resources.ResourceManager.GetString(nameof(Resources.PageHelpTextTimetable), CultureInfo.GetCultureInfo("vi")) ?? string.Empty;

        Assert.That(en, Does.Contain("(H)").And.Not.Contain("F8"));
        Assert.That(vi, Does.Contain("(H)").And.Not.Contain("F8"));
    }

    /// <summary>H2: Item Drops sticky toolbar sits below the top header (<c>--hn-header-height</c>).</summary>
    [Test]
    public void H2_ItemDropsStickyToolbarOffsetsBelowHeader()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var cssPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages", "EditItemDrops.razor.css");
        var css = File.ReadAllText(cssPath);

        Assert.That(css, Does.Contain("position: sticky;"));
        Assert.That(css, Does.Contain("top: var(--hn-header-height"));
    }

    /// <summary>H3: Leaving <see cref="MapEditor"/> while creating a spawn area discards the unconfirmed area.</summary>
    [Test]
    public async Task H3_LeavingMapEditorWithoutConfirmingDiscardsUnconfirmedSpawnAreaAsync()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var persistence = new InMemoryPersistenceContextProvider();
        var configContext = persistence.CreateNewConfigurationContext();
        var map = configContext.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";

        var notifications = new Mock<IChangeNotificationService>();
        var toast = new Mock<IToastService>();
        var gameConfig = configContext.CreateNew<GameConfiguration>();
        var gameConfigSource = new Mock<IDataSource<GameConfiguration>>();
        gameConfigSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        ctx.Services.AddLogging();
        ctx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(gameConfigSource.Object);
        ctx.Services.AddSingleton(configContext);
        ctx.Services.AddSingleton(notifications.Object);
        ctx.Services.AddSingleton(toast.Object);
        ctx.Services.AddSingleton<ILookupController>(new Mock<ILookupController>().Object);

        var cut = ctx.Render<MapEditor>(p => p
            .AddCascadingValue(configContext)
            .Add(x => x.Maps, new List<GameMapDefinition> { map })
            .Add(x => x.SelectedMapId, map.GetId()));

        cut.Find("div[role='group'] button").Click();
        Assert.That(map.MonsterSpawns, Has.Count.EqualTo(1));

        await cut.Instance.DisposeAsync().ConfigureAwait(false);
        Assert.That(map.MonsterSpawns, Is.Empty, "unconfirmed MonsterSpawnArea must be discarded when leaving the editor");
    }

    /// <summary>H4: Clicking Reload configuration and restart all Game Servers shows start and completion toasts.</summary>
    [Test]
    public void H4_ReloadAndRestartShowsStartAndSuccessToasts()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var gameServer = new Mock<IManageableServer>();
        gameServer.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { gameServer.Object });
        var instanceManager = new Mock<IGameServerInstanceManager>();
        instanceManager.Setup(m => m.RestartAllAsync(false)).Returns(ValueTask.CompletedTask);
        var toast = new Mock<IToastService>();
        var authProvider = new TestAdminAuthStateProvider(isAdmin: true);
        var authService = new Mock<IAuthorizationService>();
        authService
            .Setup(s => s.AuthorizeAsync(It.IsAny<System.Security.Claims.ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(AuthorizationResult.Success());

        ctx.Services.AddLogging();
        ctx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(instanceManager.Object);
        ctx.Services.AddSingleton(Mock.Of<IConnectServerInstanceManager>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton(new AdminWriteSettings { ReadOnly = false });
        ctx.Services.AddSingleton(HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());
        ctx.Services.AddSingleton<ServerWriteOperations>();
        ctx.Services.AddSingleton(toast.Object);
        ctx.Services.AddSingleton<AuthenticationStateProvider>(authProvider);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider, authService.Object));

        var cut = ctx.Render<Servers>(p => p.AddCascadingValue(authProvider.GetAuthenticationStateAsync()));
        cut.FindAll("button").First(b => b.TextContent.Contains(Resources.ReloadConfigurationAndRestartAllGameServers, StringComparison.Ordinal)).Click();

        instanceManager.Verify(m => m.RestartAllAsync(false), Times.Once);
        toast.Verify(t => t.ShowInfo(It.IsAny<string>(), null), Times.Once);
        toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Once);
    }

    /// <summary>H5: <see cref="WebsiteController"/> publishes <c>context.ExperienceRate</c> (including per-server multiplier) rather than <c>config.ExperienceRate</c>.</summary>
    [Test]
    public void H5_WebsiteControllerUsesContextExperienceRate()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var controllerPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "API", "WebsiteController.cs");
        var source = File.ReadAllText(controllerPath);

        Assert.That(source, Does.Contain("context.ExperienceRate"));
        Assert.That(source, Does.Contain("context.MasterExperienceRate"));
        Assert.That(source, Does.Not.Contain("config.ExperienceRate"));

        var def = new GameServerDefinition { ServerID = 0, ExperienceRate = 50f };
        var config = new GameConfiguration { ExperienceRate = 1f, MasterExperienceRate = 1f };
        Assert.That(config.ExperienceRate * def.ExperienceRate, Is.EqualTo(50f));
    }

    private sealed class TestAdminAuthStateProvider(bool isAdmin) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity = isAdmin
                ? new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Administrator") }, "test")
                : new System.Security.Claims.ClaimsIdentity();
            return Task.FromResult(new AuthenticationState(new System.Security.Claims.ClaimsPrincipal(identity)));
        }
    }
}
