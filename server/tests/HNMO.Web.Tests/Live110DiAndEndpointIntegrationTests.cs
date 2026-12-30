// <copyright file="Live110DiAndEndpointIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.DevQa;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.ItemTrail;
using HNMO.GameLogic.LiveReload;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Live DI &amp; endpoint integration tests verifying every 1.1.0 service is resolved from real DI,
/// persisted config is shared between AdminPanel and portal endpoints, and DQB/WebsiteController wiring works fail-closed.
/// </summary>
[TestFixture]
public sealed class Live110DiAndEndpointIntegrationTests
{
    private string _tempDir = null!;
    private string _settingsPath = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-110-di-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._settingsPath = Path.Combine(this._tempDir, QuirksAndFunSettingsStore.DefaultFileName);
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = this._settingsPath;
    }

    [TearDown]
    public void TearDown()
    {
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = null;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void AdminPanelStartup_ResolvesAll110ServicesFromRealDi()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddSingleton<IDictionary<int, IGameServer>>(new Dictionary<int, IGameServer>());
        services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider());
        services.AddSingleton<HNMO.DataModel.Configuration.GameConfiguration>(_ => new HNMO.DataModel.Configuration.GameConfiguration());
        services.AddSingleton<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>, HNMO.Persistence.GameConfigurationDataSource>();

        var startup = new Startup(config);
        startup.ConfigureServices(services);

        using var provider = services.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetService<QuirksAndFunAdminService>(), Is.Not.Null);
            Assert.That(provider.GetService<MapStudioLaunchpadService>(), Is.Not.Null);
            Assert.That(provider.GetService<HubBrainLaunchpadService>(), Is.Not.Null);
            Assert.That(provider.GetService<IPublicItemTrailConfigStore>(), Is.TypeOf<PersistedPublicItemTrailConfigStore>());
            Assert.That(provider.GetService<PublicItemTrailWriter>(), Is.Not.Null);
            Assert.That(provider.GetService<PublicItemTrailRateLimiter>(), Is.Not.Null);
            Assert.That(provider.GetService<PlayerInspectService>(), Is.Not.Null);
            Assert.That(provider.GetService<IPortalEventsScheduleProvider>(), Is.Not.Null);
            Assert.That(provider.GetService<FunLuckyModeService>(), Is.Not.Null);
            Assert.That(provider.GetService<FunClonePurgeService>(), Is.Not.Null);
            Assert.That(provider.GetService<DevQaSwarmGuard>(), Is.Not.Null);
            Assert.That(provider.GetService<DevQaBotStudioHostService>(), Is.Not.Null);
            Assert.That(provider.GetService<IHubFeatureGate>(), Is.Not.Null);
        });
    }

    [Test]
    public async Task PublicItemTrail_AdminSavePersistsToSharedStoreAndReachesEndpointAsync()
    {
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            true,
            true,
            [],
            [QuirksAndFunAdminService.PublicItemTrailHubKey],
            [],
            1,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1),
            "Valid");

        var adminService = new QuirksAndFunAdminService(this._settingsPath, () => policy);
        var saved = adminService.TrySavePublicItemTrail(
            new QuirksAndFunAdminService.PublicItemTrailConfig
            {
                Enabled = true,
                MaskCharacterNames = true,
                RetentionDays = 14,
            },
            "s6",
            isVi: false,
            out var error);

        Assert.That(saved, Is.True, error);

        var store = new PersistedPublicItemTrailConfigStore(this._settingsPath);
        using var writer = new PublicItemTrailWriter(
            baseDirectory: Path.Combine(this._tempDir, "trail"),
            configStore: store,
            isHubEnabled: () => true);

        Assert.That(writer.IsActiveForRealm("s6"), Is.True);
        Assert.That(writer.IsActiveForRealm("classic"), Is.False);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(writer);
        services.AddSingleton(new PublicItemTrailRateLimiter());
        using var sp = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = sp,
        };
        var controller = new WebsiteController(new Dictionary<int, IGameServer>())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var result = await controller.GetPublicItemTrailAsync(realm: "s6");
        await result.ExecuteAsync(httpContext);
        Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    [Test]
    public async Task DevQaBotStudioEndpoint_IsFailClosedWhenHubSwitchOffAsync()
    {
        var guard = new DevQaSwarmGuard(isIsolatedTestMode: false);
        var hostService = new DevQaBotStudioHostService(
            guard,
            () => HubFeatureGate.Default.IsFeatureAllowed(DevQaLeaseVerifier.RequiredFeatureSwitch),
            this._tempDir);

        var services = new ServiceCollection();
        services.AddLogging();
        using var sp = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        var result = await DevQaBotStudioEndpoints.HandleStatusAsync(httpContext, hostService);
        await result.ExecuteAsync(httpContext);

        Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
    }

    [Test]
    public async Task WebsiteController_ForwardsInspectAndEventsTimetableFailClosedAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDictionary<int, IGameServer>>(new Dictionary<int, IGameServer>());
        services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider());
        services.AddSingleton<HNMO.DataModel.Configuration.GameConfiguration>(_ => new HNMO.DataModel.Configuration.GameConfiguration());
        services.AddSingleton<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>, HNMO.Persistence.GameConfigurationDataSource>();
        services.AddPortalQolServices();
        using var sp = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = sp,
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("account", "player1"),
                new Claim("character", "DarkKnight"),
            ], "TestAuth")),
        };

        var controller = new WebsiteController(new Dictionary<int, IGameServer>())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var inspectResult = await controller.InspectPlayerAsync(realm: "s6", target: "OtherPlayer");
        await inspectResult.ExecuteAsync(httpContext);
        Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var eventsContext = new DefaultHttpContext
        {
            RequestServices = sp,
            User = httpContext.User,
        };
        controller.ControllerContext = new ControllerContext { HttpContext = eventsContext };
        var eventsResult = await controller.GetEventsTimetableAsync(realm: "s6");
        await eventsResult.ExecuteAsync(eventsContext);
        Assert.That(eventsContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Bridge-authenticated API key without X-HNMO-Player-Login must fail closed with 401.
        var bridgeNoPlayerContext = new DefaultHttpContext
        {
            RequestServices = sp,
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("hnmo:api-client-id", Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Name, "Website"),
            ], "HNMO.ApiKey")),
        };
        controller.ControllerContext = new ControllerContext { HttpContext = bridgeNoPlayerContext };
        var unauthInspect = await controller.InspectPlayerAsync(realm: "s6", target: "OtherPlayer");
        await unauthInspect.ExecuteAsync(bridgeNoPlayerContext);
        Assert.That(bridgeNoPlayerContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // Bridge-authenticated API key with X-HNMO-Player-Login passes auth (reaches Hub gate -> 403 when Hub off).
        var bridgeWithPlayerContext = new DefaultHttpContext
        {
            RequestServices = sp,
            User = bridgeNoPlayerContext.User,
        };
        bridgeWithPlayerContext.Request.Headers["X-HNMO-Player-Login"] = "player1";
        controller.ControllerContext = new ControllerContext { HttpContext = bridgeWithPlayerContext };
        var authInspect = await controller.InspectPlayerAsync(realm: "s6", target: "OtherPlayer");
        await authInspect.ExecuteAsync(bridgeWithPlayerContext);
        Assert.That(bridgeWithPlayerContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
    }
}
