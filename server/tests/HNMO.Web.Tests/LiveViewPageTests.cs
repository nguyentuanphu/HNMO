// <copyright file="LiveViewPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests of the admin page <see cref="LiveView"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LiveViewPageTests
{
    private string _folder = string.Empty;
    private Func<string, string?>? _previousPath;

    /// <summary>Uses an own folder for the settings.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-live-view-page-").FullName;
        this._previousPath = LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests;
        LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests = _ => Path.Combine(this._folder, "hnmo-state.json");
        LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Save(new LiveViewConfig());
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Save(new LiveViewConfig());
        LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests = this._previousPath;
        Directory.Delete(this._folder, true);
    }

    /// <summary>Nothing changes before the save; the save keeps the values within their limits.</summary>
    [Test]
    public void SavesTheValuesWithinTheirLimits()
    {
        using var context = CreateContext(isAllowed: true, out var toasts);
        var page = context.Render<LiveView>();
        Assert.That(page.Markup, Does.Not.Contain("signed in with Google").And.Not.Contain("bằng Google"));
        page.Find("#lv-enabled").Change(false);
        page.Find("#lv-watch").Change("3");
        page.Find("#lv-map").Change("0");
        page.Find("#lv-per-character").Change("9");
        page.Find("#lv-duration").Change("5");
        Assert.That(LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().Enabled, Is.True);

        page.Find("#lv-save").Click();
        page.WaitForAssertion(() => toasts.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Once()));
        var saved = LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get();
        Assert.Multiple(() =>
        {
            Assert.That(saved.Enabled, Is.False);
            Assert.That(saved.WatchLiveVipTier, Is.EqualTo(3));
            Assert.That(saved.MinimapVipTier, Is.Zero);
            Assert.That(saved.MaxSpectatorsPerCharacter, Is.EqualTo(2));
            Assert.That(saved.SpectatorMaxDurationSeconds, Is.EqualTo(LiveViewConfig.MinSpectatorDurationSeconds));
        });
    }

    /// <summary>Somebody without the right can't save.</summary>
    [Test]
    public void RefusesASaveWithoutTheRight()
    {
        using var context = CreateContext(isAllowed: false, out var toasts);
        var page = context.Render<LiveView>();
        Assert.That(page.Markup, Does.Not.Contain("signed in with Google").And.Not.Contain("bằng Google"));
        page.Find("#lv-enabled").Change(false);
        page.Find("#lv-save").Click();
        page.WaitForAssertion(() => toasts.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once()));
        Assert.That(LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().Enabled, Is.True);
    }

    private static BunitContext CreateContext(bool isAllowed, out Mock<IToastService> toasts)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        toasts = new Mock<IToastService>();
        var user = new Mock<AuthenticationStateProvider>();
        user.Setup(u => u.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity("test"))));
        var authorization = new Mock<IAuthorizationService>();
        authorization.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(isAllowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        context.Services.AddSingleton(toasts.Object);
        context.Services.AddSingleton(new AdminPolicyGuard(user.Object, authorization.Object));
        context.Services.AddLogging();

        var persistence = new InMemoryPersistenceContextProvider();
        using var setup = persistence.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();
        var row = setup.CreateNew<PlugInConfiguration>();
        row.TypeId = typeof(LiveEventStreamPlugIn).GUID;
        row.IsActive = true;
        game.PlugInConfigurations.Add(row);
        setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, LiveEventStreamPlugIn>();
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(new PluginWriteOperations(persistence, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
        return context;
    }
}
