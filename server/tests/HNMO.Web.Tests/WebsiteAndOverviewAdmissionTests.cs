// <copyright file="WebsiteAndOverviewAdmissionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// Failing-first TDD tests verifying S9-only and Classic-only hosts hide Season 6.3 from
/// launcher-info, website worlds, and HostOverview problem checks, and SeasonsPage enforces
/// <see cref="ISeasonAdmissionService"/> BEFORE saving.
/// </summary>
[TestFixture]
public sealed class WebsiteAndOverviewAdmissionTests
{
    /// <summary>Season 6.3 is on but empty and stays off: players get the game port of the old season, which runs.</summary>
    /// <param name="old">The only season with characters before 1.0.8.</param>
    /// <param name="port">Its game port.</param>
    [TestCase(HnmoSeasonInstance.SeasonNine, 44506)]
    [TestCase(HnmoSeasonInstance.Classic, 44706)]
    public async Task LauncherInfoGivesTheGamePortOfTheSeasonWhichRunsAsync(string old, int port)
    {
        var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ClassicEnabled = true, ConnectServerPort = 44406, AdminPort = 8095, OnlyOldSeason = old };
        var controller = new WebsiteController(new Dictionary<int, IGameServer>(), new WorldRegistryService(), new InMemoryPersistenceContextProvider(), new FakeSettingsService(settings))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var result = (OkObjectResult)await controller.GetLauncherInfoAsync();
        var json = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.That(json.GetProperty("connectPort").GetInt32(), Is.EqualTo(port));

        var addresses = HostAddresses.From(settings, null);
        Assert.That(addresses.ToString(), Does.Contain($"127.0.0.1:{8095 + HnmoSeasonInstance.AdminPortOffsetFor(old)}/").And.Not.Contain("127.0.0.1:8095/"));
    }

    [Test]
    public async Task LauncherInfoAndWorldsHideSeasonSixWhenSeasonSixIsDisabledAsync()
    {
        foreach (var (s9, classic, expectedKey, expectedWorldSeason) in new[]
        {
            (true, false, HnmoSeasonInstance.SeasonNine, WorldSeason.Season9),
            (false, true, HnmoSeasonInstance.Classic, WorldSeason.Classic),
        })
        {
            var settings = new FakeSettingsService(new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = s9,
                ClassicEnabled = classic,
            });
            var persistence = new InMemoryPersistenceContextProvider();
            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main-s6",
                NameEn = "Season 6.3 World",
                NameVi = "Thế giới S6",
                Season = WorldSeason.Season6,
                DatabaseName = "hnmo",
                IsRunning = true,
            });
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = $"realm-{expectedKey}",
                NameEn = expectedKey,
                NameVi = expectedKey,
                Season = expectedWorldSeason,
                DatabaseName = HnmoSeasonInstance.DatabaseNameFor(expectedKey),
                IsRunning = true,
            });

            var controller = new WebsiteController(
                new Dictionary<int, IGameServer>(),
                registry,
                persistence,
                settings);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

            var webJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var launcherResult = await controller.GetLauncherInfoAsync() as OkObjectResult;
            Assert.That(launcherResult, Is.Not.Null);
            var json = JsonSerializer.SerializeToElement(launcherResult!.Value, webJson);
            var seasonKeys = json.GetProperty("seasons").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToArray();
            Assert.That(seasonKeys, Is.EqualTo(new[] { expectedKey }), $"LauncherInfo must expose only [{expectedKey}] when S6 disabled");

            var worldsResult = await controller.GetWorldsAsync() as OkObjectResult;
            Assert.That(worldsResult, Is.Not.Null);
            var worldsJson = JsonSerializer.SerializeToElement(worldsResult!.Value, webJson);
            var worldKeys = worldsJson.GetProperty("worlds").EnumerateArray().Select(w => w.GetProperty("season").GetString()).ToArray();
            Assert.That(worldKeys, Is.EqualTo(new[] { expectedKey }), $"GetWorlds must hide s6 and return only [{expectedKey}]");
        }
    }

    [Test]
    public void HostOverviewProblemsDoNotReportMissingSeasonSixWhenSeasonSixIsDisabled()
    {
        var overview = new HostOverview(
            true,
            true,
            [new HostSeasonState("s6", false, false), new HostSeasonState("s9", true, true), new HostSeasonState("arena", false, false), new HostSeasonState("classic", false, false)],
            0,
            TimeSpan.FromMinutes(1),
            HostAddresses.From(new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true }, null),
            new LicenseStatusInfo(10, "Default license", "M", "license.hnmo", false),
            FolderSeatStatus.Off,
            "1.0.8",
            null,
            []);

        var problems = HostOverviewService.Problems(overview, []);
        Assert.That(problems, Is.Empty, "Disabled S6 background should not raise a missing-game-server problem");
    }

    [Test]
    public void SeasonsPageChecksAdmissionBeforeSavingAndBlocksUnlinkedMultiSeason()
    {
        using var ctx = new BunitContext();
        var fakeSettings = new FakeSettingsService(new HostSettings { SeasonSixEnabled = true, DatabasePassword = "pw" });
        var admission = new StubAdmissionService(unlinked: true);
        ctx.Services.AddSingleton<IHostSettingsService>(fakeSettings);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<ISeasonAdmissionService>(admission);
        ctx.Services.AddSingleton<IHttpContextAccessor>(LocalHostRequest());
        ctx.Services.AddSingleton<NavigationHistory>();

        var cut = ctx.Render<SeasonsPage>();
        cut.Find("#season-nine-enabled").Change(true);
        cut.Find("#save-seasons-btn").Click();

        Assert.Multiple(() =>
        {
            Assert.That(fakeSettings.SaveCalls, Is.EqualTo(0), "SaveAsync must NOT be called when admission denies");
            Assert.That(cut.FindAll("#seasons-errors"), Has.Count.EqualTo(1));
        });

        // Turning OFF S6 while leaving S9 ON (1 playable season) MUST pass admission and save cleanly.
        cut.Find("#season-six-enabled").Change(false);
        cut.Find("#save-seasons-btn").Click();
        Assert.Multiple(() =>
        {
            Assert.That(fakeSettings.SaveCalls, Is.EqualTo(1));
            Assert.That(fakeSettings.SavedSettings?.SeasonSixEnabled, Is.False);
            Assert.That(fakeSettings.SavedSettings?.SeasonNineEnabled, Is.True);
        });
    }

    [Test]
    public async Task LauncherInfoHidesSeasonNineAndArenaWhenDataS9IsMissingAsync()
    {
        var prevS9Data = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", "0");
            var settings = new FakeSettingsService(new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
            });
            var controller = new WebsiteController(
                new Dictionary<int, IGameServer>(),
                new WorldRegistryService(),
                new InMemoryPersistenceContextProvider(),
                settings)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var launcherResult = await controller.GetLauncherInfoAsync() as OkObjectResult;
            Assert.That(launcherResult, Is.Not.Null);
            var json = JsonSerializer.SerializeToElement(launcherResult!.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var seasonKeys = json.GetProperty("seasons").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToArray();
            Assert.That(seasonKeys, Is.Empty, "Neither S9 nor Arena may be advertised when only S9 is on and Data_S9 is missing");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", prevS9Data);
        }
    }

    [Test]
    public async Task WebsiteApiErrorLogging_LogsWithoutSecretsAndReturnsJson500Async()
    {
        var recorder = new ErrorLogRecorder();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(recorder);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseRouting();
        HNMO.Web.AdminPanel.WebApplicationExtensions.UseWebsiteApiErrorLogging(app);
        app.MapPost("/api/website/account/overview", (HttpContext _) => Task.FromException(new InvalidOperationException("boom")));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
                .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
            using var client = new System.Net.Http.HttpClient { BaseAddress = new Uri(address) };
            using var content = new System.Net.Http.StringContent("{\"loginName\":\"secretusr\",\"password\":\"secretpw\"}", System.Text.Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync("/api/website/account/overview", content);
            var body = await resp.Content.ReadAsStringAsync();

            Assert.That((int)resp.StatusCode, Is.EqualTo(500));
            Assert.That(body, Does.Contain("\"error\":\"server\""));
            Assert.That(recorder.Errors, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(recorder.Errors.Any(e => e.Contains("/api/website/account/overview", StringComparison.Ordinal)), Is.True);
            Assert.That(recorder.Errors.Any(e => e.Contains("secretusr", StringComparison.OrdinalIgnoreCase) || e.Contains("secretpw", StringComparison.Ordinal)), Is.False);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private sealed class ErrorLogRecorder : Microsoft.Extensions.Logging.ILoggerProvider
    {
        public List<string> Errors { get; } = [];

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new RecorderLogger(this.Errors);

        public void Dispose()
        {
        }

        private sealed class RecorderLogger(List<string> errors) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Error;

            public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error)
                {
                    errors.Add(formatter(state, exception));
                }
            }
        }
    }

    private static HttpContextAccessor LocalHostRequest()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Host = new HostString("localhost", 8095);
        return new HttpContextAccessor { HttpContext = context };
    }

    private sealed class StubAdmissionService(bool unlinked) : ISeasonAdmissionService
    {
        public HostHubLinkStatus GetLinkStatus() =>
            unlinked ? new HostHubLinkStatus(false, null, null, [], null, "not_linked") : new HostHubLinkStatus(true, "h@example.test", "acc", ["google"], DateTimeOffset.UtcNow, "ok");

        public SeasonAdmissionDecision EvaluateSave(HostSettings proposed, HostSettings? current, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null)
        {
            var count = HnmoSeasonInstance.EnabledPlayableSeasons(proposed).Count;
            if (count == 0) return new SeasonAdmissionDecision(false, "atLeastOneSeason", "Enable at least one season.", "Hãy bật ít nhất một season.", false, 0, 1);
            if (unlinked && count > 1) return new SeasonAdmissionDecision(false, "hubLinkRequiredForMultiSeason", "Link an HNMO Hub account to run multiple seasons.", "Liên kết tài khoản HNMO Hub để chạy nhiều season.", false, count, 1);
            return new SeasonAdmissionDecision(true, "allowed", "OK", "OK", false, count, unlinked ? 1 : 4);
        }

        public SeasonAdmissionDecision EvaluateStart(HostSettings settings, string? targetSeason = null, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null)
            => this.EvaluateSave(settings, settings, runningRealms, overrideLinkStatus);
    }

    private sealed class FakeSettingsService(HostSettings current) : IHostSettingsService
    {
        public string SettingsFilePath => "save/hnmo-settings.json";
        public HostSettings? SavedSettings { get; private set; }
        public int SaveCalls { get; private set; }
        public HostSettings Load() => current;
        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];
        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.SaveCalls++;
            this.SavedSettings = settings;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "M", "license.hnmo", false);
        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeRestartService : IServerRestartService
    {
        public bool IsSupported => true;
        public Task RequestRestartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
