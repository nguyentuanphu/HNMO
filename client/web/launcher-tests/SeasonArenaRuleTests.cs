// <copyright file="SeasonArenaRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Track 2 tests: independent Season 6.3 / Season 9, Arena requires one other season, primary S9-only bridge routing, and EN/VI HTTP refusals.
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

    [TestCase(true, false, false, false, false, false, true, true)]
    [TestCase(false, true, false, false, false, true, false, true)]
    [TestCase(true, true, false, false, false, true, true, true)]
    [TestCase(true, true, true, false, true, true, true, true)]
    [TestCase(false, false, true, true, true, true, true, false)]
    [TestCase(true, false, true, false, true, false, true, true)]
    [TestCase(false, true, true, false, true, true, false, true)]
    [TestCase(false, false, true, false, false, false, false, false)]
    public void RealmStartStopGuardsEnforceSeasonAndArenaRules(
        bool s6,
        bool s9,
        bool arena,
        bool classic,
        bool expectedCanStartArena,
        bool expectedCanStopS6,
        bool expectedCanStopS9,
        bool expectedCanStopClassic)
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
                ClassicEnabled = classic,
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
                    ClassicEnabled = classic,
                    AdminUrl = "http://127.0.0.1:8095",
                    ConnectServerPort = 44406,
                },
                tempDir,
                new StubLifetime(),
                NullLogger<GameLauncher>.Instance);

            var startArena = launcher.CheckStartRealm(HnmoSeasonInstance.Arena);
            Assert.That(startArena.Allowed, Is.EqualTo(expectedCanStartArena));
            if (!HnmoSeasonInstance.HasArenaDependencies(s6, s9, classic))
            {
                Assert.That(startArena.MessageKey, Is.EqualTo("arenaRequiresBoth"));
                Assert.That(startArena.MessageEn, Is.EqualTo("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
                Assert.That(startArena.MessageVi, Is.EqualTo("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
            }
            else if (!arena)
            {
                Assert.That(startArena.MessageKey, Is.EqualTo("seasonDisabled"));
            }

            var stopS6 = launcher.CheckStopRealm(HnmoSeasonInstance.SeasonSix);
            var stopS9 = launcher.CheckStopRealm(HnmoSeasonInstance.SeasonNine);
            var stopArena = launcher.CheckStopRealm(HnmoSeasonInstance.Arena);
            var stopClassic = launcher.CheckStopRealm(HnmoSeasonInstance.Classic);
            Assert.That(stopS6.Allowed, Is.EqualTo(expectedCanStopS6));
            Assert.That(stopS9.Allowed, Is.EqualTo(expectedCanStopS9));
            Assert.That(stopArena.Allowed, Is.True);
            Assert.That(stopClassic.Allowed, Is.EqualTo(expectedCanStopClassic));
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
    public void SeasonNineWithMissingDataDoesNotSatisfyArenaDependenciesInLauncherOrResolver()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-s9-missing-arena-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "hnmo-settings.json");
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
                AdminPort = 8095,
                ConnectServerPort = 44406,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = tempDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                SeasonNineDataAvailable = false,
                ArenaEnabled = true,
                ClassicEnabled = false,
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
            };

            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            var startArena = launcher.CheckStartRealm(HnmoSeasonInstance.Arena);
            var resolver = Program.BuildSecondaryApiBaseUrlResolver(
                () => HostSettingsStore.TryLoad(settingsPath),
                options,
                (offset, adminPort) => $"http://127.0.0.1:{(adminPort ?? 8095) + offset}");

            Assert.Multiple(() =>
            {
                Assert.That(launcher.IsArenaEnabled(), Is.False);
                Assert.That(launcher.ActiveProgramCount(), Is.EqualTo(0));
                Assert.That(GameLauncher.ActiveProgramCount(options), Is.EqualTo(0));
                Assert.That(startArena.Allowed, Is.False);
                Assert.That(startArena.MessageKey, Is.EqualTo("arenaRequiresBoth"));
                Assert.That(resolver(HnmoSeasonInstance.SeasonNine), Is.Null);
                Assert.That(resolver(HnmoSeasonInstance.Arena), Is.Null);
            });

            // S6.3 + S9(missing Data_S9) + Arena: stopping S6.3 must be refused because S9 lacks Data_S9.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
                AdminPort = 8095,
                ConnectServerPort = 44406,
            });
            var stopS6 = launcher.CheckStopRealm(HnmoSeasonInstance.SeasonSix);
            Assert.Multiple(() =>
            {
                Assert.That(launcher.IsArenaEnabled(), Is.True);
                Assert.That(stopS6.Allowed, Is.False);
                Assert.That(stopS6.MessageKey, Is.EqualTo("atLeastOneSeasonRequired"));
            });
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
                resolveArenaApiBaseUrl: () => options.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(options.SeasonSixEnabled, options.SeasonNineEnabled, options.ClassicEnabled) ? options.ArenaAdminUrl : null);
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, upstream, NullLogger.Instance, portalOptions);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            // 1. Refuses arena/start when Arena is alone (no other season enabled).
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = true, ClassicEnabled = false, AdminPort = 18095, ConnectServerPort = 44406 });
            using var arenaStartResp = await client.PostAsJsonAsync("/api/control/realms/arena/start", new { }).ConfigureAwait(false);
            Assert.That(arenaStartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var arenaBody = await arenaStartResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(arenaBody, Does.Contain("arenaRequiresBoth"));
            Assert.That(arenaBody, Does.Contain("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
            Assert.That(arenaBody, Does.Contain("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));

            // 2. Refuses s6/stop when S6 is the only regular season enabled.
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, AdminPort = 18095, ConnectServerPort = 44406 });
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

    [Test]
    public async Task HostAccountEndpoints_UsePrimaryAdminUrlOnSeasonNineSoloAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hostacct-s9-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);

        // Bind S9 AdminPanel listener at basePort + 1, leaving basePort (S6) unbound so any 8095/basePort call fails.
        int s6Port = 0;
        int s9Port = 0;
        WebApplication? s9Admin = null;
        List<string>? s9AdminHitPaths = null;
        for (var attempt = 0; attempt < 25; attempt++)
        {
            var (connectPort, adminBasePort, _) = TestPorts.FindForAllSeasons();
            _ = connectPort;
            s6Port = adminBasePort;
            s9Port = s6Port + 1;

            var builderAdmin = WebApplication.CreateBuilder();
            builderAdmin.WebHost.UseUrls($"http://127.0.0.1:{s9Port}");
            var candidate = builderAdmin.Build();
            var candidateHits = new List<string>();
            candidate.MapGet("/api/host-setup/first-account", () =>
            {
                candidateHits.Add("GET:first-account");
                return Results.Json(new { databaseReady = true, needsFirstAccount = true });
            });
            candidate.MapPost("/api/host-setup/first-account", () =>
            {
                candidateHits.Add("POST:first-account");
                return Results.Json(new { status = "Done", websiteKey = "s9-generated-api-key-1234", signInToken = "tok-abc" });
            });
            candidate.MapPost("/api/host-setup/reset-password", () =>
            {
                candidateHits.Add("POST:reset-password");
                return Results.Json(new { status = "Done" });
            });
            candidate.MapGet("/api/status", (HttpRequest req) =>
            {
                candidateHits.Add("GET:status");
                var key = req.Headers["X-Api-Key"].ToString();
                return key == "stale-s6-key" ? Results.Unauthorized() : Results.Json(new { ok = true });
            });

            try
            {
                await candidate.StartAsync().ConfigureAwait(false);
                s9Admin = candidate;
                s9AdminHitPaths = candidateHits;
                break;
            }
            catch (Exception) when (attempt < 24)
            {
                await candidate.DisposeAsync().ConfigureAwait(false);
            }
        }

        await using var boundS9Admin = s9Admin!;
        var hitPaths = s9AdminHitPaths!;

        var options = new LauncherOptions
        {
            Enabled = true,
            HostSetupToken = "test-host-token",
            AdminUrl = $"http://127.0.0.1:{s6Port}",
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
        };

        var bridgeBuilder = WebApplication.CreateBuilder();
        bridgeBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var bridge = bridgeBuilder.Build();
        var websiteKeyPath = Path.Combine(saveDir, "api-key.txt");
        // Seed a stale key so WebsiteKeyFile.SaveIfMissing invokes IsKeyAccepted against PrimaryAdminUrl/api/status.
        File.WriteAllText(websiteKeyPath, "stale-s6-key");
        HostAccountEndpoints.Map(bridge, options, new HttpClient(), websiteKeyPath, saveDir);
        await bridge.StartAsync().ConfigureAwait(false);

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(bridge.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            var state = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account").ConfigureAwait(false);
            Assert.That(state.GetProperty("adminReachable").GetBoolean(), Is.True, "S9-only must reach PrimaryAdminUrl, not unbound S6 port");
            Assert.That(state.GetProperty("databaseReady").GetBoolean(), Is.True);
            Assert.That(state.GetProperty("needsFirstAccount").GetBoolean(), Is.True);
            Assert.That(state.GetProperty("adminUrl").GetString(), Is.EqualTo($"http://127.0.0.1:{s9Port}"));

            using var createResp = await client.PostAsJsonAsync("/api/control/host-account", new { name = "admin", email = "host@example.com", password = "ValidPassword123!" }).ConfigureAwait(false);
            Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(File.Exists(websiteKeyPath), Is.True);
            Assert.That(File.ReadAllText(websiteKeyPath), Is.EqualTo("s9-generated-api-key-1234"));

            using var resetResp = await client.PostAsJsonAsync("/api/control/host-account/reset", new { name = "admin", password = "NewPassword123!" }).ConfigureAwait(false);
            Assert.That(resetResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(hitPaths, Does.Contain("GET:first-account"));
            Assert.That(hitPaths, Does.Contain("POST:first-account"));
            Assert.That(hitPaths, Does.Contain("POST:reset-password"));
            Assert.That(hitPaths, Does.Contain("GET:status"));
        }
        finally
        {
            await bridge.StopAsync().ConfigureAwait(false);
            await boundS9Admin.StopAsync().ConfigureAwait(false);
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    [Test]
    public async Task ControlEndpoints_RejectStartAndRestartOnDisabledRealmsWithExplicitErrorAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-offrealm-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            // Case A: S6 disabled (S9 solo) -> /realms/s6/start & /restart must fail with 400 seasonDisabled.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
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
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, new HttpClient(), NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            var s6Check = launcher.CheckStartRealm(HnmoSeasonInstance.SeasonSix);
            Assert.That(s6Check.Allowed, Is.False);
            Assert.That(s6Check.MessageKey, Is.EqualTo("seasonDisabled"));

            using var s6StartResp = await client.PostAsJsonAsync("/api/control/realms/s6/start", new { }).ConfigureAwait(false);
            Assert.That(s6StartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var s6Body = await s6StartResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(s6Body, Does.Contain("seasonDisabled"));
            Assert.That(s6Body, Does.Contain("Admin Panel"));

            using var s6RestartResp = await client.PostAsJsonAsync("/api/control/realms/s6/restart", new { }).ConfigureAwait(false);
            Assert.That(s6RestartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Case B: S6 on, S9 off -> /realms/s9/start must fail with 400 seasonDisabled.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                AdminPort = 18095,
                ConnectServerPort = 44406,
            });
            using var s9StartResp = await client.PostAsJsonAsync("/api/control/realms/s9/start", new { }).ConfigureAwait(false);
            Assert.That(s9StartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await s9StartResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("seasonDisabled"));

            // Case C: S6 on, S9 on, Arena off -> /realms/arena/start must fail with 400 seasonDisabled.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                AdminPort = 18095,
                ConnectServerPort = 44406,
            });
            using var arenaStartResp = await client.PostAsJsonAsync("/api/control/realms/arena/start", new { }).ConfigureAwait(false);
            Assert.That(arenaStartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await arenaStartResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("seasonDisabled"));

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

    [Test]
    public void ResolveUpdaterAdminPort_UsesPrimaryAdminUrlWhenSeasonSixDisabled()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-updport-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                AdminPort = 18095,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                AdminUrl = "http://127.0.0.1:18095",
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(launcher, options), Is.EqualTo(18096));
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(null, options), Is.EqualTo(18096));

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                AdminPort = 18095,
            });
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(launcher, options), Is.EqualTo(18095));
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
    public async Task TestOutside_ProbesPrimaryConnectServerPortOnSeasonNineSoloAsync()
    {
        using var webListener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        webListener.Start();
        var webPort = ((IPEndPoint)webListener.LocalEndpoint).Port;

        var (s6Port, s9ConnectListener) = AllocateClosedBasePortWithOpenOffset(HnmoSeasonInstance.SeasonNinePortOffset);
        using var _ = s9ConnectListener;
        var s9Port = s6Port + HnmoSeasonInstance.SeasonNinePortOffset;

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-outside-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                GameAddress = "127.0.0.1",
                WebPort = webPort,
                ConnectServerPort = s6Port,
                AdminPort = 18095,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-host-token",
                WebPort = webPort,
                AdminUrl = "http://127.0.0.1:18095",
                ConnectServerPort = s6Port,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(launcher, options), Is.EqualTo(s9Port));
            Assert.That(
                ControlEndpoints.ResolvePrimaryConnectServerPort(
                    null,
                    new LauncherOptions { ConnectServerPort = s6Port, SeasonSixEnabled = true, SeasonNineEnabled = true },
                    new HostSettings { ConnectServerPort = s6Port, SeasonSixEnabled = true, SeasonNineEnabled = true }),
                Is.EqualTo(s6Port));

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, new HttpClient(), NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            using var resp = await client.PostAsJsonAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("reachable").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("lanOnly").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("en").GetString(), Does.Contain("home network only").And.Contain(s9Port.ToString()));
                Assert.That(doc.RootElement.GetProperty("vi").GetString(), Does.Contain("mạng nhà").And.Contain(s9Port.ToString()));
            });

            // With a public IP, test-outside probes webPort and the S9 primary connect port (s9Port).
            var probed = new List<(string Host, int Port)>();
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                GameAddress = "203.0.113.10",
                WebPort = webPort,
                ConnectServerPort = s6Port,
                AdminPort = 18095,
            });
            ControlEndpoints.ProbeTcpForTests = (host, port, _) =>
            {
                probed.Add((host, port));
                return Task.FromResult(true);
            };
            try
            {
                using var pubResp = await client.PostAsJsonAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(false);
                Assert.That(pubResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var pubDoc = JsonDocument.Parse(await pubResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.Multiple(() =>
                {
                    Assert.That(pubDoc.RootElement.GetProperty("reachable").GetBoolean(), Is.True);
                    Assert.That(probed, Is.EqualTo(new[] { ("203.0.113.10", webPort), ("203.0.113.10", s9Port) }));
                });
            }
            finally
            {
                ControlEndpoints.ProbeTcpForTests = null;
            }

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

    private static (int BasePort, System.Net.Sockets.TcpListener OffsetListener) AllocateClosedBasePortWithOpenOffset(int offset)
    {
        for (var candidate = 26000; candidate < 55000; candidate += 200)
        {
            System.Net.Sockets.TcpListener? baseProbe = null;
            System.Net.Sockets.TcpListener? offsetListener = null;
            try
            {
                baseProbe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, candidate);
                baseProbe.Start();
                offsetListener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, candidate + offset);
                offsetListener.Start();
                baseProbe.Stop();
                return (candidate, offsetListener);
            }
            catch (System.Net.Sockets.SocketException)
            {
                baseProbe?.Stop();
                offsetListener?.Stop();
            }
        }

        throw new InvalidOperationException("No free port pair found.");
    }

    /// <summary>
    /// Ensures <c>/api/control/seasons/sync</c> refuses Classic-only when
    /// <see cref="HnmoSeasonInstance.SupportsClassicStandalone"/> is false (N3) while still rejecting all-realms-off.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SeasonsSync_RefusesClassicOnlyWithoutClassicRuntimeAndAllPlayableRealmsOffAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-classic-sync-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-host-token",
                AdminUrl = "http://127.0.0.1:18095",
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, new HttpClient(), NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            File.WriteAllText(settingsPath, """{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false}""");
            using var allOffResp = await client.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
            Assert.That(allOffResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await allOffResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("atLeastOneSeasonRequired"));

            File.WriteAllText(settingsPath, """{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false,"ClassicEnabled":true}""");
            using var classicOnlyResp = await client.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
            if (HnmoSeasonInstance.SupportsClassicStandalone)
            {
                Assert.That(classicOnlyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            else
            {
                Assert.That(classicOnlyResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(await classicOnlyResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("classicStandaloneUnsupported"));
            }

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

    /// <summary>
    /// Neg-S6-off: when Season 6.3 is disabled and Season 9 is primary, explicit <c>?season=s6</c> requests to
    /// <c>/portal/account/vip/*</c> must return <c>404 season-not-connected</c> with zero requests forwarded to S9.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Portal_WhenSeasonSixDisabled_ExplicitSeasonSixOnVipReturns404WithZeroS9RequestsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-portal-s6off-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "test-api-key-value");
        try
        {
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18096",
                ResolveApiBaseUrl = () => "http://127.0.0.1:18096",
                ResolveSecondaryApiBaseUrl = season => season == HnmoSeasonInstance.SeasonNine ? "http://127.0.0.1:18096" : null,
                ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
            };

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();

            using var handler = new RecordingHandler();
            using var upstream = new HttpClient(handler);
            Portal.Map(app, new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance));
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            foreach (var action in new[] { "state", "purchase", "daily" })
            {
                using var s6Resp = await client.PostAsJsonAsync($"/portal/account/vip/{action}?season=s6", new { }).ConfigureAwait(false);
                Assert.That(s6Resp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"/portal/account/vip/{action}?season=s6 must not fall through to S9 primary");
                var body = await s6Resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("season-not-connected"));
                Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
            }

            Assert.That(handler.RequestedUrls, Is.Empty, "S9 upstream must receive 0 requests when explicit ?season=s6 is disconnected.");

            using var defaultResp = await client.PostAsJsonAsync("/portal/account/vip/state", new { }).ConfigureAwait(false);
            Assert.That(defaultResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(handler.RequestedUrls, Has.Count.EqualTo(1));
            Assert.That(handler.RequestedUrls[0], Does.StartWith("http://127.0.0.1:18096/api/website/account/vip/state"));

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

    [Test]
    public async Task ClassicSolo_AllowsS6StopAndS9StopRefusesClassicStopAndRoutesPrimaryTo8098Async()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-classic-solo-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);

            Assert.Multiple(() =>
            {
                Assert.That(launcher.CheckStopRealm(HnmoSeasonInstance.SeasonSix).Allowed, Is.True, "stopping S6 when Classic is active must be allowed");
                Assert.That(launcher.CheckStopRealm(HnmoSeasonInstance.Classic).Allowed, Is.False, "stopping last active Classic realm must be refused");
                Assert.That(launcher.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8098"));
                Assert.That(launcher.PrimaryConnectServerPort, Is.EqualTo(44706));
                Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(launcher, options), Is.EqualTo(44706));
            });

            await Task.CompletedTask;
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
    public async Task ControlEndpoints_LiveTogglesUpdateAdminGatewayAndAnnouncementsWithoutRestartAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-live-classic-{Guid.NewGuid():N}");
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
                ClassicEnabled = false,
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
                ClassicEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                // Two seasons at once need a linked Hub account.
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var handler = new RecordingHandler();
            using var httpClient = new HttpClient(handler);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, httpClient, NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            // Toggle Classic ON at runtime without restarting bridge, and sync.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = 18095,
                ConnectServerPort = 44406,
            });

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");
            await client.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);

            handler.RequestedUrls.Clear();
            await client.PostAsJsonAsync("/api/control/host-window/message", new { season = "classic", message = "Hello Classic" }).ConfigureAwait(false);
            Assert.That(handler.RequestedUrls, Has.Some.Contains("127.0.0.1:18098/api/internal/host-window/message"));

            handler.RequestedUrls.Clear();
            await client.PostAsJsonAsync("/api/control/host-window/maintenance", new { enabled = true }).ConfigureAwait(false);
            Assert.That(handler.RequestedUrls, Has.Some.Contains("127.0.0.1:18098/api/internal/host-window/maintenance"));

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
    [Test]
    public async Task PortalLauncherInfo_OverlaysCrossProcessRealmReadinessOnlineStateAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-portal-info-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "test-api-key");
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                ConnectServerPort = 44406,
                AdminUrl = "http://127.0.0.1:18195",
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18195",
                ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
            };

            // Upstream AdminPanel returns classic online=false (cross-process default), while Bridge RealmReadiness has classic WebReady=true.
            using var handler = new LauncherInfoStubHandler(
                adminUrl: "http://127.0.0.1:18195",
                responseJson: """{"name":"Test MU","connectPort":44406,"seasons":[{"id":"s6","port":44406,"online":true},{"id":"classic","port":44706,"online":false}]}""");
            using var httpClient = new HttpClient(handler);
            var catalog = new RealmEndpointCatalog(
                () =>
                [
                    new RealmSource("s6", "http://127.0.0.1:18195", true, 44406),
                    new RealmSource("classic", "http://127.0.0.1:18198", true, 44706),
                ],
                http: null,
                token: () => null);
            var readiness = new RealmReadiness(
                new ReadyRelayChannelFactory(44706, 44707),
                catalog,
                NullLogger<RealmReadiness>.Instance,
                new HNMO.Network.ProxyHeader.OffsetSetting(20000, null));
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(readiness.IsWebReady("classic"), Is.True);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(readiness);
            var portal = new Portal(
                portalOptions,
                tempDir,
                httpClient,
                NullLogger<Portal>.Instance,
                resolveSecondaryApiBaseUrl: season => season == HnmoSeasonInstance.Classic ? "http://127.0.0.1:18198" : null);

            await using var app = builder.Build();
            Portal.Map(app, portal);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var json = await client.GetStringAsync("/api/website/launcher-info").ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var classicEntry = doc.RootElement.GetProperty("seasons").EnumerateArray().First(s => s.GetProperty("id").GetString() == "classic");
            Assert.That(classicEntry.GetProperty("online").GetBoolean(), Is.True, "Portal.LauncherInfoAsync must overlay Bridge RealmReadiness online state onto classic");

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

    private sealed class ReadyRelayChannelFactory(int connectPort, int gamePort) : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
            => Task.FromResult<IRelayChannel>(new ReadyRelayChannel(port == connectPort, gamePort));
    }

    private sealed class ReadyRelayChannel(bool isConnectServer, int gamePort) : IRelayChannel
    {
        private readonly Queue<byte[]?> _out = isConnectServer
            ? new([[0xC1, 0x04, 0x00, 0x01]])
            : new([[0xC1, 0x04, 0xF1, 0x00]]);

        public Task SendAsync(byte[] packet, CancellationToken cancellationToken)
        {
            if (isConnectServer && packet.Length >= 4 && packet[2] == 0xF4 && packet[3] == 0x06)
            {
                this._out.Enqueue([0xC2, 0x00, 0x0B, 0xF4, 0x06, 0x00, 0x01, 0x01, 0x00, 0x00, 0x00]);
            }
            else if (isConnectServer && packet.Length >= 4 && packet[2] == 0xF4 && packet[3] == 0x03)
            {
                var info = new byte[22];
                info[0] = 0xC1;
                info[1] = 22;
                info[2] = 0xF4;
                info[3] = 0x03;
                System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(info, 4);
                info[20] = (byte)(gamePort & 0xFF);
                info[21] = (byte)(gamePort >> 8);
                this._out.Enqueue(info);
            }

            return Task.CompletedTask;
        }

        public Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
            => Task.FromResult(this._out.Count > 0 ? this._out.Dequeue() : null);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class LauncherInfoStubHandler(string adminUrl, string responseJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.ToString().StartsWith(adminUrl, StringComparison.OrdinalIgnoreCase) == true)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, System.Text.Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    /// <summary>
    /// Claim 5 (Classic primary, S6 off): explicit <c>?season=s6</c>, <c>season6</c>, and <c>season6.3</c>
    /// portal requests must fail closed with HTTP 404 JSON (<c>season-not-connected</c>) and zero upstream
    /// requests to Classic (both with secondary resolver wired and with resolver null), while
    /// <c>?season=classic</c> and omitted <c>?season=</c> route cleanly to Classic.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Portal_WhenSeasonSixDisabledAndClassicEnabled_SeasonSixAliasesReturn404WithZeroClassicRequestsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-portal-classic-s6off-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "test-api-key-value");
        try
        {
            var hostSettings = new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = 18095,
            };
            var classicPrimaryAdminUrl = $"http://127.0.0.1:{hostSettings.GetPrimaryAdminPort()}";
            Assert.That(classicPrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:18098"));

            // Case A: Production-like ResolveSecondaryApiBaseUrl where only Classic resolves and S6 is null.
            {
                var portalOptions = new PortalOptions
                {
                    ApiBaseUrl = classicPrimaryAdminUrl,
                    ResolveApiBaseUrl = () => classicPrimaryAdminUrl,
                    ResolveSecondaryApiBaseUrl = season => season == HnmoSeasonInstance.Classic ? classicPrimaryAdminUrl : null,
                    ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
                };
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddHttpClient();
                builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
                await using var app = builder.Build();
                app.UseRateLimiter();

                using var handler = new RecordingHandler();
                using var upstream = new HttpClient(handler);
                Portal.Map(app, new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance));
                await app.StartAsync().ConfigureAwait(false);

                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                foreach (var alias in new[] { "s6", "season6", "season6.3" })
                {
                    foreach (var route in new[] { "/portal/account/overview", "/portal/account/vip/state", "/portal/account/vip/purchase", "/portal/account/vip/daily" })
                    {
                        using var resp = await client.PostAsJsonAsync($"{route}?season={alias}", new { }).ConfigureAwait(false);
                        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"{route}?season={alias} must return 404 when S6 is disabled.");
                        var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        using var doc = JsonDocument.Parse(body);
                        Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("season-not-connected"));
                        Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
                    }
                }

                Assert.That(handler.RequestedUrls, Is.Empty, "S6 disabled queries must reach Classic zero times.");

                using var classicExplicitResp = await client.PostAsJsonAsync("/portal/account/vip/state?season=classic", new { }).ConfigureAwait(false);
                Assert.That(classicExplicitResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var classicDefaultResp = await client.PostAsJsonAsync("/portal/account/vip/state", new { }).ConfigureAwait(false);
                Assert.That(classicDefaultResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(handler.RequestedUrls, Has.Count.EqualTo(2));
                Assert.That(handler.RequestedUrls, Is.All.StartsWith(classicPrimaryAdminUrl));
            }

            // Case B: ResolveSecondaryApiBaseUrl is null (fallback branch must never forward ?season=s6 to Classic primary).
            {
                var portalOptions = new PortalOptions
                {
                    ApiBaseUrl = classicPrimaryAdminUrl,
                    ResolveApiBaseUrl = () => classicPrimaryAdminUrl,
                    ResolveSecondaryApiBaseUrl = null,
                    ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
                };
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddHttpClient();
                builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
                await using var app = builder.Build();
                app.UseRateLimiter();

                using var handler = new RecordingHandler();
                using var upstream = new HttpClient(handler);
                Portal.Map(app, new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance));
                await app.StartAsync().ConfigureAwait(false);

                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                foreach (var alias in new[] { "s6", "season6", "season6.3" })
                {
                    using var resp = await client.PostAsJsonAsync($"/portal/account/vip/state?season={alias}", new { }).ConfigureAwait(false);
                    Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                }

                Assert.That(handler.RequestedUrls, Is.Empty, "Fallback branch without secondary resolver must still block ?season=s6.");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that Website public/sub-page endpoints (<c>/website/community</c>, <c>/website/test-topup</c>,
    /// <c>/website/event-alerts*</c>, <c>/website/content</c>, <c>/website/news</c>) and Portal account/security routes
    /// (<c>/portal/account/password</c>, <c>/portal/account/test-topup/orders</c>, <c>/portal/account/email/*</c>,
    /// <c>/portal/account/tracker/privacy</c>, <c>/portal/safety/*</c>) honor <c>?season=classic</c> and return
    /// 404 when Classic is disabled.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task WebsiteAndPortalParityRoutes_HonorSecondaryClassicRoutingAndDisable404Async()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-parity-sec-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "parity-api-key");
        try
        {
            var baseAdminPort = 19295;
            var s6AdminUrl = $"http://127.0.0.1:{baseAdminPort}";
            var classicAdminUrl = $"http://127.0.0.1:{baseAdminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic)}";
            var classicEnabled = true;
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = s6AdminUrl,
                ResolveApiBaseUrl = () => s6AdminUrl,
                ResolveSecondaryApiBaseUrl = season => season == HnmoSeasonInstance.Classic && classicEnabled ? classicAdminUrl : null,
                ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
            };

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 200; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();

            using var handler = new SeasonRoutingHandler(s6AdminUrl, classicAdminUrl);
            using var upstream = new HttpClient(handler);
            Website.Map(app, portalOptions, new FixedUpstreamClientFactory(upstream), resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl);
            Portal.Map(app, new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance, resolveSecondaryApiBaseUrl: portalOptions.ResolveSecondaryApiBaseUrl));
            await app.StartAsync().ConfigureAwait(false);

            using var cookieHandler = new HttpClientHandler { UseCookies = true };
            using var client = new HttpClient(cookieHandler) { BaseAddress = new Uri(app.Urls.Single()) };

            using (var loginReq = new HttpRequestMessage(HttpMethod.Post, "/portal/session")
            {
                Content = JsonContent.Create(new { loginName = "alice", password = "pw" }),
            })
            {
                loginReq.Headers.Add("Origin", app.Urls.Single());
                loginReq.Headers.Add("X-HNMO-Session", "1");
                using var loginResp = await client.SendAsync(loginReq).ConfigureAwait(false);
                Assert.That(loginResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            foreach (var getRoute in new[]
            {
                "/website/community?season=classic",
                "/website/test-topup?season=classic",
                "/website/event-alerts?season=classic",
                "/website/content?season=classic",
                "/website/news?season=classic",
            })
            {
                using var resp = await client.GetAsync(getRoute).ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), getRoute);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"), getRoute);
            }

            foreach (var postWebsiteRoute in new[]
            {
                "/website/event-alerts/subscribe?season=classic",
                "/website/event-alerts/unsubscribe?season=classic",
            })
            {
                using var resp = await client.PostAsJsonAsync(postWebsiteRoute, new { }).ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), postWebsiteRoute);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"), postWebsiteRoute);
            }

            foreach (var postPortalRoute in new[]
            {
                "/portal/account/password?season=classic",
                "/portal/account/test-topup/orders?season=classic",
                "/portal/account/email/state?season=classic",
                "/portal/account/tracker/privacy?season=classic",
                "/portal/safety/account?season=classic",
                "/portal/safety/pin?season=classic",
                "/portal/safety/item?season=classic",
            })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, postPortalRoute)
                {
                    Content = JsonContent.Create(new { loginName = "alice", password = "pw", newPassword = "pw2" }),
                };
                req.Headers.Add("Origin", app.Urls.Single());
                if (postPortalRoute.Contains("test-topup/orders", StringComparison.Ordinal))
                {
                    req.Headers.Add("X-HNMO-Session", "1");
                }

                using var resp = await client.SendAsync(req).ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), postPortalRoute);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"), postPortalRoute);
            }

            classicEnabled = false;
            using (var offWebResp = await client.GetAsync("/website/news?season=classic").ConfigureAwait(false))
            {
                Assert.That(offWebResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            }

            using (var offPortalResp = await client.PostAsJsonAsync("/portal/safety/account?season=classic", new { loginName = "alice", password = "pw" }).ConfigureAwait(false))
            {
                Assert.That(offPortalResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            }

            await app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="Program.BuildSecondaryApiBaseUrlResolver"/> routes <c>?season=classic</c> on both
    /// <c>/website/settings</c> (exposing <c>vipEnabled</c>) and <c>/portal/account/vip/state</c> plus Website
    /// routes (<c>/website/server-guide</c> with <c>classic</c> and <c>season6.3</c> aliases) when Classic is secondary,
    /// and reacts to live host-settings toggles without caching stale routes.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task ProgramResolveSecondaryApiBaseUrl_WhenClassicEnabledAsSecondary_ResolvesWebsiteSettingsVipAndPortalVipStateAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-prog-sec-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "test-api-key-value");
        try
        {
            var baseAdminPort = 19095;
            var s6AdminUrl = $"http://127.0.0.1:{baseAdminPort}";
            var classicAdminUrl = $"http://127.0.0.1:{baseAdminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic)}";
            var liveSettings = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = baseAdminPort,
            };
            var launcherOptions = new LauncherOptions
            {
                AdminUrl = s6AdminUrl,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = s6AdminUrl,
                ResolveApiBaseUrl = () => s6AdminUrl,
                ResolveSecondaryApiBaseUrl = Program.BuildSecondaryApiBaseUrlResolver(
                    () => liveSettings,
                    launcherOptions,
                    (offset, overridePort) => $"http://127.0.0.1:{(overridePort ?? baseAdminPort) + offset}"),
                ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
            };

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();

            using var handler = new SeasonRoutingHandler(s6AdminUrl, classicAdminUrl);
            using var upstream = new HttpClient(handler);
            var clientFactory = new FixedUpstreamClientFactory(upstream);
            Website.Map(app, portalOptions, clientFactory);
            Portal.Map(app, new Portal(portalOptions, tempDir, upstream, NullLogger<Portal>.Instance));
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            using (var settingsResp = await client.GetAsync("/website/settings?season=classic").ConfigureAwait(false))
            {
                Assert.That(settingsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), "/website/settings?season=classic must resolve Classic secondary.");
                using var doc = JsonDocument.Parse(await settingsResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("vipEnabled").GetBoolean(), Is.True);
            }

            using (var vipResp = await client.PostAsJsonAsync("/portal/account/vip/state?season=classic", new { }).ConfigureAwait(false))
            {
                Assert.That(vipResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), "/portal/account/vip/state?season=classic must route to Classic secondary.");
                using var doc = JsonDocument.Parse(await vipResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
            }

            using (var guideClassicResp = await client.GetAsync("/website/server-guide?season=classic").ConfigureAwait(false))
            {
                Assert.That(guideClassicResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await guideClassicResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
            }

            using (var dataClassicResp = await client.GetAsync("/website/data/classic").ConfigureAwait(false))
            {
                Assert.That(dataClassicResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await dataClassicResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
            }

            using (var guideS6AliasResp = await client.GetAsync("/website/server-guide?season=season6.3").ConfigureAwait(false))
            {
                Assert.That(guideS6AliasResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await guideS6AliasResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("s6"));
            }

            liveSettings = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = false,
                AdminPort = baseAdminPort,
            };

            using (var disabledResp = await client.PostAsJsonAsync("/portal/account/vip/state?season=classic", new { }).ConfigureAwait(false))
            {
                Assert.That(disabledResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                using var doc = JsonDocument.Parse(await disabledResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("season-not-connected"));
                Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("classic"));
            }

            await app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// End-to-end unmocked <c>HNMO.dll</c> (<c>Program.cs</c>) bridge test: starts the compiled bridge binary
    /// with <c>S6=true, Classic=true</c> and live S6/Classic stub HTTP admin servers on consecutive admin ports,
    /// verifying <c>/website/settings?season=classic</c>, <c>/portal/account/vip/state?season=classic</c>,
    /// and <c>/website/server-guide?season=season6.3</c> resolve to the expected backend realms.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task RealBridgeProcess_WhenClassicEnabledAsSecondary_ServesWebsiteSettingsVipAndPortalVipStateAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-real-bridge-{Guid.NewGuid():N}");
        var webRoot = Path.Combine(tempDir, "webroot");
        var dataDir = Path.Combine(tempDir, "data");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "api-key.txt"), "bridge-e2e-api-key");

        var s6Hits = 0;
        var classicHits = 0;
        WebApplication? s6Server = null;
        WebApplication? classicServer = null;
        var adminBasePort = 0;

        for (var attempt = 0; attempt < 20; attempt++)
        {
            var probe = ReserveFreeLoopbackPort();
            var classicPort = probe + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic);
            try
            {
                s6Server = BuildStubAdminServer(probe, "s6", vipEnabled: false, () => Interlocked.Increment(ref s6Hits));
                classicServer = BuildStubAdminServer(classicPort, "classic", vipEnabled: true, () => Interlocked.Increment(ref classicHits));
                await s6Server.StartAsync().ConfigureAwait(false);
                await classicServer.StartAsync().ConfigureAwait(false);
                adminBasePort = probe;
                break;
            }
            catch
            {
                if (classicServer is not null) { await classicServer.DisposeAsync().ConfigureAwait(false); classicServer = null; }
                if (s6Server is not null) { await s6Server.DisposeAsync().ConfigureAwait(false); s6Server = null; }
            }
        }

        Assert.That(adminBasePort, Is.GreaterThan(0), "Could not bind paired S6 and Classic admin loopback ports.");

        var webPort = ReserveFreeLoopbackPort();
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        var hostSettings = new HostSettings
        {
            LauncherEnabled = false,
            WebUrls = $"http://127.0.0.1:{webPort}",
            AdminPort = adminBasePort,
            ConnectServerPort = 44406,
            SavePath = saveDir,
            WebRoot = webRoot,
            DataPath = dataDir,
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };
        HostSettingsStore.Save(settingsPath, hostSettings);

        var bridgeDll = typeof(Portal).Assembly.Location;
        Assert.That(File.Exists(bridgeDll), Is.True, $"Missing bridge assembly at {bridgeDll}");

        var psi = new ProcessStartInfo("dotnet", $"\"{bridgeDll}\" --contentRoot \"{tempDir}\" --urls \"http://127.0.0.1:{webPort}\" --Launcher:Enabled=false --Launcher:WebPort={webPort} --Portal:ApiKeyFile=\"{Path.Combine(saveDir, "api-key.txt")}\" --HNMO:WebRoot=\"{webRoot}\" --HNMO:DataPath=\"{dataDir}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";

        using var bridge = Process.Start(psi)!;
        var stdoutTask = bridge.StandardOutput.ReadToEndAsync();
        var stderrTask = bridge.StandardError.ReadToEndAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{webPort}"), Timeout = TimeSpan.FromSeconds(5) };
            var ready = false;
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline && !bridge.HasExited)
            {
                try
                {
                    using var health = await client.GetAsync("/health").ConfigureAwait(false);
                    if (health.IsSuccessStatusCode)
                    {
                        ready = true;
                        break;
                    }
                }
                catch
                {
                }

                await Task.Delay(150).ConfigureAwait(false);
            }

            if (!ready)
            {
                var err = bridge.HasExited ? await stderrTask.ConfigureAwait(false) : "(still running)";
                var outLog = bridge.HasExited ? await stdoutTask.ConfigureAwait(false) : "(still running)";
                Assert.Fail($"Real bridge process did not become healthy. exited={bridge.HasExited}, stdout={outLog}, stderr={err}");
            }

            using (var settingsResp = await client.GetAsync("/website/settings?season=classic").ConfigureAwait(false))
            {
                Assert.That(settingsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await settingsResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("vipEnabled").GetBoolean(), Is.True, "Real bridge /website/settings?season=classic must return Classic's vipEnabled=true.");
            }

            using (var vipResp = await client.PostAsJsonAsync("/portal/account/vip/state?season=classic", new { loginName = "alice", password = "pw" }).ConfigureAwait(false))
            {
                Assert.That(vipResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await vipResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
            }

            using (var dataClassicResp = await client.GetAsync("/website/data/classic").ConfigureAwait(false))
            {
                Assert.That(dataClassicResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await dataClassicResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("classic"));
            }

            using (var guideResp = await client.GetAsync("/website/server-guide?season=season6.3").ConfigureAwait(false))
            {
                Assert.That(guideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await guideResp.Content.ReadAsStringAsync().ConfigureAwait(false));
                Assert.That(doc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("s6"));
            }

            Assert.That(classicHits, Is.GreaterThanOrEqualTo(2));
            Assert.That(s6Hits, Is.GreaterThanOrEqualTo(1));
        }
        finally
        {
            if (!bridge.HasExited)
            {
                bridge.Kill(entireProcessTree: true);
                await bridge.WaitForExitAsync().ConfigureAwait(false);
            }

            if (classicServer is not null) { await classicServer.DisposeAsync().ConfigureAwait(false); }
            if (s6Server is not null) { await s6Server.DisposeAsync().ConfigureAwait(false); }
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    private static int ReserveFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static WebApplication BuildStubAdminServer(int port, string realm, bool vipEnabled, Action onHit)
    {
        var b = WebApplication.CreateBuilder();
        b.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var srv = b.Build();
        srv.MapGet("/api/website/settings/public", () =>
        {
            onHit();
            return Results.Json(new
            {
                googleClientId = string.Empty,
                requireWebsiteLogin = false,
                theme = "classic",
                brand = new Dictionary<string, string>(),
                vipEnabled,
                hostTimeZoneId = "Australia/Sydney",
            });
        });
        srv.MapPost("/api/website/account/vip/state", () =>
        {
            onHit();
            return Results.Json(new { realm, vipEnabled });
        });
        srv.MapGet("/api/website/server-guide", () =>
        {
            onHit();
            return Results.Json(new { realm });
        });
        srv.MapGet("/api/website", () =>
        {
            onHit();
            return Results.Json(new { realm });
        });
        return srv;
    }

    private sealed class FixedUpstreamClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class SeasonRoutingHandler(string s6Base, string classicBase) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            var isClassic = url.StartsWith(classicBase, StringComparison.OrdinalIgnoreCase);
            var isS6 = url.StartsWith(s6Base, StringComparison.OrdinalIgnoreCase);
            if (!isClassic && !isS6)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }

            if (url.EndsWith("/api/website/settings/public", StringComparison.OrdinalIgnoreCase))
            {
                var payload = JsonSerializer.Serialize(new
                {
                    googleClientId = string.Empty,
                    requireWebsiteLogin = false,
                    theme = "classic",
                    brand = new Dictionary<string, string>(),
                    vipEnabled = isClassic,
                    hostTimeZoneId = "Australia/Sydney",
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { realm = isClassic ? "classic" : "s6", loginName = "alice" }), System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }
}
