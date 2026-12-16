// <copyright file="SeasonArenaRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Track 2 tests: independent Season 6.3 / Season 9, Arena requires both, primary S9-only bridge routing, and EN/VI HTTP refusals.
/// </summary>
[TestFixture]
public sealed class SeasonArenaRuleTests
{
    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string> RequestedUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.RequestedUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true,\"servers\":[]}"),
            });
        }
    }

    [TestCase(true, false, false, false, false, true)]
    [TestCase(false, true, false, false, true, false)]
    [TestCase(true, true, false, true, true, true)]
    [TestCase(true, true, true, true, false, false)]
    public void RealmStartStopGuardsEnforceSeasonAndArenaRules(
        bool s6,
        bool s9,
        bool arena,
        bool expectedCanStartArena,
        bool expectedCanStopS6,
        bool expectedCanStopS9)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-track2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = s6,
                SeasonNineEnabled = s9,
                ArenaEnabled = arena,
            });
            var launcher = new GameLauncher(
                new LauncherOptions
                {
                    Enabled = true,
                    SavePath = Path.Combine(tempDir, "save"),
                    ServerPath = Path.Combine(tempDir, "server"),
                    SettingsFilePath = settingsPath,
                    SeasonSixEnabled = s6,
                    SeasonNineEnabled = s9,
                    ArenaEnabled = arena,
                    AdminUrl = "http://127.0.0.1:8095",
                    ConnectServerPort = 44406,
                },
                tempDir,
                new StubLifetime(),
                NullLogger<GameLauncher>.Instance);

            var startArena = launcher.CheckStartRealm(HnmoSeasonInstance.Arena);
            Assert.That(startArena.Allowed, Is.EqualTo(expectedCanStartArena));
            if (!(s6 && s9))
            {
                Assert.That(startArena.MessageKey, Is.EqualTo("arenaRequiresBoth"));
                Assert.That(startArena.MessageEn, Does.Contain("both Season 6.3 and Season 9"));
                Assert.That(startArena.MessageVi, Does.Contain("cả Season 6.3 và Season 9"));
            }

            var stopS6 = launcher.CheckStopRealm(HnmoSeasonInstance.SeasonSix);
            var stopS9 = launcher.CheckStopRealm(HnmoSeasonInstance.SeasonNine);
            var stopArena = launcher.CheckStopRealm(HnmoSeasonInstance.Arena);
            Assert.That(stopS6.Allowed, Is.EqualTo(expectedCanStopS6));
            Assert.That(stopS9.Allowed, Is.EqualTo(expectedCanStopS9));
            Assert.That(stopArena.Allowed, Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    [Test]
    public void SeasonNineSoloRoutesPrimaryUrlsTo8096AndReportsSeasonSixOff()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-s9solo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                AdminPort = 8095,
                ConnectServerPort = 44406,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
            };
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8096"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44506));

            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            Assert.That(launcher.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8096"));
            Assert.That(launcher.PrimaryConnectServerPort, Is.EqualTo(44506));

            var json = JsonSerializer.Serialize(launcher.RealmStatusSnapshots());
            using var doc = JsonDocument.Parse(json);
            var s6 = doc.RootElement.EnumerateArray().First(e => e.GetProperty("season").GetString() == "s6");
            Assert.That(s6.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(s6.GetProperty("state").GetString(), Is.EqualTo("off"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    [Test]
    public async Task ControlEndpointsRefuseInvalidRealmStopsAndArenaStartWithEnViMessagesAndRouteS9PrimaryAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-ep-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                AdminPort = 18095,
                ConnectServerPort = 44406,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-host-token",
                AdminUrl = "http://127.0.0.1:18095",
                ConnectServerPort = 44406,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
            };
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18095",
                ResolveApiBaseUrl = () => options.PrimaryAdminUrl,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();

            using var handler = new RecordingHandler();
            using var upstream = new HttpClient(handler);
            Website.Map(
                app,
                portalOptions,
                new FixedClientFactory(upstream),
                resolveSeasonNineApiBaseUrl: () => options.SeasonNineEnabled ? options.SeasonNineAdminUrl : null,
                resolveArenaApiBaseUrl: () => options.ArenaEnabled && options.SeasonSixEnabled && options.SeasonNineEnabled ? options.ArenaAdminUrl : null);
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, upstream, NullLogger.Instance, portalOptions);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            // 1. Refuses arena/start when S9 is off.
            using var arenaStartResp = await client.PostAsJsonAsync("/api/control/realms/arena/start", new { }).ConfigureAwait(false);
            Assert.That(arenaStartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var arenaBody = await arenaStartResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(arenaBody, Does.Contain("arenaRequiresBoth"));
            Assert.That(arenaBody, Does.Contain("Đấu trường (Arena)"));

            // 2. Refuses s6/stop when S9 is off (last regular season).
            using var stopS6Resp = await client.PostAsJsonAsync("/api/control/realms/s6/stop", new { }).ConfigureAwait(false);
            Assert.That(stopS6Resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var stopS6Body = await stopS6Resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(stopS6Body, Does.Contain("atLeastOneSeasonRequired"));
            Assert.That(stopS6Body, Does.Contain("ít nhất một máy chủ chính"));

            // 3. Refuses seasons/sync if settings file holds invalid (s6=false, s9=false).
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = false, AdminPort = 18095 });
            using var invalidSyncResp = await client.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
            Assert.That(invalidSyncResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // 4. Switch to S9-only (s6=false, s9=true): sync succeeds and Website.Map routes primary /website/server-guide & /website/data/s9 to 18096 (NEVER 18095!).
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = false, AdminPort = 18095, ConnectServerPort = 44406 });
            using var validSyncResp = await client.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
            Assert.That(validSyncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var guideResp = await client.GetAsync("/website/server-guide").ConfigureAwait(false);
            Assert.That(guideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var s9DataResp = await client.GetAsync("/website/data/s9").ConfigureAwait(false);
            Assert.That(s9DataResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(handler.RequestedUrls.Any(u => u.StartsWith("http://127.0.0.1:18096/api/website/server-guide", StringComparison.Ordinal)), Is.True);
            Assert.That(handler.RequestedUrls.Any(u => u.StartsWith("http://127.0.0.1:18096/api/website", StringComparison.Ordinal)), Is.True);
            Assert.That(handler.RequestedUrls.Any(u => u.Contains("18095", StringComparison.Ordinal)), Is.False, "Must never hit S6 AdminUrl 18095 when S6 is off");

            await app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
