// <copyright file="HostWindowRuntimeStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for F-11: persistent backing and live runtime enforcement of host-window maintenance and weekend boost toggles.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostWindowRuntimeStateTests
{
    private string _stateFile = null!;
    private string _activityFile = null!;
    private string? _previousToken;

    /// <summary>Sets up isolated temporary store files.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-host-token");
        ActivityLogStore.ResetForTests();
        HostWindowRuntimeState.ResetCacheForTests();
        this._stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-hostwindow-state-{Guid.NewGuid():N}.json");
        this._activityFile = Path.Combine(Path.GetTempPath(), $"hnmo-hostwindow-act-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up temporary store files and restores environment state.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        ActivityLogStore.ResetForTests();
        HostWindowRuntimeState.ResetCacheForTests();
        TryDelete(this._stateFile);
        TryDelete(this._stateFile + ".bak");
        TryDelete(this._activityFile);
        TryDelete(this._activityFile + ".bak");
    }

    /// <summary>Toggling maintenance mode and weekend boost via HTTP persists to <see cref="HnmoStateStore"/> across application restarts.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostWindowTogglesPersistAcrossHostRestartsAsync()
    {
        await using (var app1 = await StartHostWindowAppAsync(this._stateFile, this._activityFile).ConfigureAwait(false))
        {
            using var client1 = CreateHostClient(app1);

            using var maintRes = await client1.PostAsJsonAsync("/api/internal/host-window/maintenance", new { enabled = true }).ConfigureAwait(false);
            Assert.That(maintRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var boostRes = await client1.PostAsJsonAsync("/api/internal/host-window/weekend-boost", new { enabled = true }).ConfigureAwait(false);
            Assert.That(boostRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var snap1 = await client1.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(snap1.GetProperty("maintenanceMode").GetBoolean(), Is.True);
            Assert.That(snap1.GetProperty("weekendBoost").GetBoolean(), Is.True);
        }

            // Start a brand-new host instance AND inspect raw persisted JSON on disk to confirm restart survival.
        var diskStore = new HnmoStateStore(this._stateFile);
        var diskState = diskStore.ReadSection<HostWindowToggleState>(HostWindowRuntimeState.SectionKey, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.That(diskState?.MaintenanceMode, Is.True);
        Assert.That(diskState?.WeekendBoost, Is.True);

        await using (var app2 = await StartHostWindowAppAsync(this._stateFile, this._activityFile).ConfigureAwait(false))
        {
            using var client2 = CreateHostClient(app2);
            var snap2 = await client2.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(snap2.GetProperty("maintenanceMode").GetBoolean(), Is.True);
            Assert.That(snap2.GetProperty("weekendBoost").GetBoolean(), Is.True);

            using var clearMaint = await client2.PostAsJsonAsync("/api/internal/host-window/maintenance", new { enabled = false }).ConfigureAwait(false);
            Assert.That(clearMaint.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var snapAfter = await client2.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(snapAfter.GetProperty("maintenanceMode").GetBoolean(), Is.False);
            Assert.That(snapAfter.GetProperty("weekendBoost").GetBoolean(), Is.True);
        }
    }

    /// <summary>Weekend boost doubles <see cref="GameContext.ExperienceRate"/> and <see cref="GameContext.MasterExperienceRate"/>, and maintenance mode blocks logins cleanly.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TogglesEnforceWeekendExpAndMaintenanceLoginGateAsync()
    {
        using var scope = HostWindowRuntimeState.OverrideDefaultStateFileForTests(this._stateFile);
        var config = new GameConfiguration { ExperienceRate = 3.0f, MasterExperienceRate = 5.0f };
        var persistence = new InMemoryPersistenceContextProvider();
        using var gameContext = new GameContext(
            config,
            persistence,
            Mock.Of<IMapInitializer>(),
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null!),
            Mock.Of<IDropGenerator>(),
            Mock.Of<IConfigurationChangeMediator>());

        Assert.That(gameContext.ExperienceRate, Is.EqualTo(3.0f));
        Assert.That(gameContext.MasterExperienceRate, Is.EqualTo(5.0f));

        HostSetupEndpoints.SetWeekendBoost(true, stateFile: null, activityLogFile: this._activityFile);
        Assert.That(gameContext.ExperienceRate, Is.EqualTo(6.0f));
        Assert.That(gameContext.MasterExperienceRate, Is.EqualTo(10.0f));

        HostSetupEndpoints.SetWeekendBoost(false, stateFile: null, activityLogFile: this._activityFile);
        Assert.That(gameContext.ExperienceRate, Is.EqualTo(3.0f));

        // Maintenance mode blocks LoginAction immediately.
        var loginView = new Mock<IShowLoginResultPlugIn>();
        var customPlugIns = new HNMO.Web.Map.Map.CustomPlugInContainer<IViewPlugIn>();
        customPlugIns.RegisterPlugIn(loginView.Object);
        var player = new TestLoginPlayer(gameContext, customPlugIns);

        HostSetupEndpoints.SetMaintenanceMode(true, stateFile: null, activityLogFile: this._activityFile);
        var loginAction = new LoginAction();
        await loginAction.LoginAsync(player, "player1", "pw").ConfigureAwait(false);
        loginView.Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
    }

    private static async Task<WebApplication> StartHostWindowAppAsync(string stateFile, string activityFile)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:HostWindowStateFile"] = stateFile,
            ["AdminPanel:ActivityLogFile"] = activityFile,
        });
        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddSingleton<IAdminUserRepository, InMemoryAdminUserRepository>();
        builder.Services.AddSingleton<IApiKeyRepository, InMemoryApiKeyRepository>();
        builder.Services.AddAdminPanelAuth(builder.Configuration);
        builder.Services.AddRouting();

        var app = builder.Build();
        app.UseRouting();
        app.UseAdminPanelEdgeProtection();
        app.MapHostSetupEndpoints();
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static HttpClient CreateHostClient(WebApplication app)
    {
        var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(app.Urls.Single()),
        };
        client.DefaultRequestHeaders.Add(HostSetupEndpoints.TokenHeaderName, "test-host-token");
        return client;
    }

    private static void TryDelete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private sealed class TestLoginPlayer : Player
    {
        private readonly ICustomPlugInContainer<IViewPlugIn> _viewPlugIns;

        public TestLoginPlayer(IGameContext gameContext, ICustomPlugInContainer<IViewPlugIn> viewPlugIns)
            : base(gameContext)
        {
            this._viewPlugIns = viewPlugIns;
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => this._viewPlugIns;
    }
}
