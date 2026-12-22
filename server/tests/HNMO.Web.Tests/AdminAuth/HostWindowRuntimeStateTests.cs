// <copyright file="HostWindowRuntimeStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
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
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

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

    /// <summary>Verifies <c>/api/internal/host-window/snapshot</c> exposes fail-closed <c>developerMachineExempt</c>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostWindowSnapshotExposesFailClosedDeveloperMachineExemptAsync()
    {
        var oldHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        var oldState = DeveloperHub.StateFile;
        var oldMachine = DeveloperHub.MachineId;
        var oldLegacy = DeveloperHub.LegacyMachineId;
        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
            DeveloperHub.StateFile = null;
            DeveloperHub.ResetMemoryState();
            DeveloperHub.MachineId = "snap-primary-01";
            DeveloperHub.LegacyMachineId = "snap-legacy-01";

            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var pair = generator.GenerateKeyPair();
            var privateKey = (Ed25519PrivateKeyParameters)pair.Private;
            using var writer = new StringWriter();
            new PemWriter(writer).WriteObject(pair.Public);
            DeveloperHub.SetTestFeaturePolicyPublicKeyPem(Encoding.UTF8.GetBytes(writer.ToString()));

            static void Persist(Ed25519PrivateKeyParameters key, string machineId, DateTimeOffset issuedAt, DateTimeOffset expiresAt, long revision)
            {
                var claims = new JsonObject
                {
                    ["version"] = 1,
                    ["machine"] = machineId,
                    ["enforceFeatureGates"] = false,
                    ["globalDisable"] = new JsonArray(),
                    ["enabledFeatures"] = new JsonArray(),
                    ["disabledFeatures"] = new JsonArray(),
                    ["revision"] = revision,
                    ["issuedAt"] = issuedAt.ToString("O"),
                    ["expiresAt"] = expiresAt.ToString("O"),
                    ["folderLimitEnforced"] = false,
                    ["developerMachine"] = true,
                };
                var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
                byte[] signingInput = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes];
                var signer = new Ed25519Signer();
                signer.Init(true, key);
                signer.BlockUpdate(signingInput, 0, signingInput.Length);
                claims["payload"] = Convert.ToBase64String(payloadBytes);
                claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());
                DeveloperHub.ChangeState(s =>
                {
                    s.FeaturePolicy = claims;
                    s.FeaturePolicyRevision = revision;
                    s.FeaturePolicyIssuedAtUtc = issuedAt.ToString("O");
                    s.FirstHubUnreachableUtc = null;
                });
            }

            await using var app = await StartHostWindowAppAsync(this._stateFile, this._activityFile).ConfigureAwait(false);
            using var client = CreateHostClient(app);
            var now = DateTimeOffset.UtcNow;

            var initial = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(initial.GetProperty("developerMachineExempt").GetBoolean(), Is.False);

            // Valid primary-bound exemption with active Hub URL.
            Persist(privateKey, "snap-primary-01", now.AddMinutes(-1), now.AddDays(13), revision: 1);
            var exempt = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(exempt.GetProperty("developerMachineExempt").GetBoolean(), Is.True);

            // Hub switched off fails closed.
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
            var hubOff = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(hubOff.GetProperty("developerMachineExempt").GetBoolean(), Is.False);
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");

            // Unreachable past 14-day grace fails closed.
            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = DateTime.UtcNow.AddDays(-DeveloperHub.HubOfflineGraceDays));
            var pastGrace = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(pastGrace.GetProperty("developerMachineExempt").GetBoolean(), Is.False);

            // Expired policy fails closed.
            Persist(privateKey, "snap-primary-01", now.AddDays(-15), now.AddDays(-1), revision: 2);
            var expired = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(expired.GetProperty("developerMachineExempt").GetBoolean(), Is.False);

            // Legacy-machine-bound developer exemption fails closed.
            Persist(privateKey, "snap-legacy-01", now.AddMinutes(-1), now.AddDays(13), revision: 3);
            var legacy = await client.GetFromJsonAsync<JsonElement>("/api/internal/host-window/snapshot").ConfigureAwait(false);
            Assert.That(legacy.GetProperty("developerMachineExempt").GetBoolean(), Is.False);
        }
        finally
        {
            DeveloperHub.StateFile = oldState;
            DeveloperHub.ResetMemoryState();
            DeveloperHub.MachineId = oldMachine;
            DeveloperHub.LegacyMachineId = oldLegacy;
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, oldHub);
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
        await using var gameContext = new GameContext(
            config,
            persistence,
            Mock.Of<IMapInitializer>(),
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null!),
            Mock.Of<IDropGenerator>(),
            new ConfigurationChangeMediator());
        gameContext.StopPeriodicTasks();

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

    /// <summary>Hot-path calls to <see cref="HostWindowRuntimeState.GetExperienceMultiplier"/> and <see cref="HostWindowRuntimeState.IsMaintenanceModeActive"/> must not allocate per kill/login and must invalidate immediately on toggle/config updates.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GetExperienceMultiplierCachesWithoutAllocationAndInvalidatesOnUpdatesAsync()
    {
        using var scope = HostWindowRuntimeState.OverrideDefaultStateFileForTests(this._stateFile);
        var config = new GameConfiguration { ExperienceRate = 3.0f, MasterExperienceRate = 5.0f };
        var persistence = new InMemoryPersistenceContextProvider();
        await using var gameContext = new GameContext(
            config,
            persistence,
            Mock.Of<IMapInitializer>(),
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null!),
            Mock.Of<IDropGenerator>(),
            new ConfigurationChangeMediator());
        gameContext.StopPeriodicTasks();

        static long MeasureHotReads(GameContext ctx)
        {
            // Warm up JIT and initial cache load.
            for (var i = 0; i < 64; i++)
            {
                _ = HostWindowRuntimeState.GetExperienceMultiplier();
                _ = HostWindowRuntimeState.IsMaintenanceModeActive();
                _ = ctx.ExperienceRate;
                _ = ctx.MasterExperienceRate;
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            float sink = 0;
            var flag = false;
            for (var i = 0; i < 10_000; i++)
            {
                sink += HostWindowRuntimeState.GetExperienceMultiplier();
                sink += ctx.ExperienceRate;
                sink += ctx.MasterExperienceRate;
                flag ^= HostWindowRuntimeState.IsMaintenanceModeActive();
            }

            var after = GC.GetAllocatedBytesForCurrentThread();
            if (sink < 0 || flag)
            {
                Assert.That(sink, Is.GreaterThanOrEqualTo(0));
            }

            return after - before;
        }

        Assert.That(MeasureHotReads(gameContext), Is.EqualTo(0), "Steady-state multiplier reads must allocate 0 bytes.");

        HostSetupEndpoints.SetWeekendBoost(true, stateFile: null, activityLogFile: this._activityFile);
        Assert.That(HostWindowRuntimeState.GetExperienceMultiplier(), Is.EqualTo(2.0f));
        Assert.That(gameContext.ExperienceRate, Is.EqualTo(6.0f));
        Assert.That(MeasureHotReads(gameContext), Is.EqualTo(0), "Multiplier reads after weekend boost toggle must allocate 0 bytes.");

        config.ExperienceRate = 4.0f;
        Assert.That(gameContext.ExperienceRate, Is.EqualTo(8.0f));

        HostSetupEndpoints.SetWeekendBoost(false, stateFile: null, activityLogFile: this._activityFile);
        Assert.That(HostWindowRuntimeState.GetExperienceMultiplier(), Is.EqualTo(1.0f));
        Assert.That(gameContext.ExperienceRate, Is.EqualTo(4.0f));
        Assert.That(MeasureHotReads(gameContext), Is.EqualTo(0));

        // Concurrent readers & writers must stay race-free and observe only valid multiplier values.
        using var cts = new CancellationTokenSource();
        var invalidObserved = false;
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var mult = HostWindowRuntimeState.GetExperienceMultiplier();
                if (mult != 1.0f && mult != 2.0f)
                {
                    Volatile.Write(ref invalidObserved, true);
                }
            }
        })).ToArray();

        for (var i = 0; i < 40; i++)
        {
            HostWindowRuntimeState.SetWeekendBoost(i % 2 == 0);
        }

        cts.Cancel();
        await Task.WhenAll(readers).ConfigureAwait(false);
        Assert.That(invalidObserved, Is.False);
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
