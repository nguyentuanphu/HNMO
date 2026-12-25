// <copyright file="HostOverviewServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// The Host page's pure parts: the addresses and the list of problems.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostOverviewServiceTests
{
    private string? _oldHub;
    private string? _oldHostToken;

    /// <summary>Saves environment variables modified by tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._oldHostToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
    }

    /// <summary>Restores environment variables after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._oldHub);
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", this._oldHostToken);
    }
    /// <summary>The addresses follow the host settings; an empty admin path means off.</summary>
    [Test]
    public void BuildsTheAddresses()
    {
        var settings = new HostSettings { PublicAddress = " play.example.com ", GameAddress = " public ", GameAddressRefreshSeconds = 120, WebPort = 8080, AdminPort = 8095 };

        var on = HostAddresses.From(settings, "/admin-abc/", advertisedIp: " 198.51.100.42 ");
        var off = HostAddresses.From(settings, string.Empty);

        Assert.That(on.PlayUrl, Is.EqualTo("http://play.example.com:8080/"));
        Assert.That(on.AdminUrl, Is.EqualTo("http://127.0.0.1:8095/"));
        Assert.That(on.AdminPathUrl, Is.EqualTo("http://play.example.com:8080/admin-abc/"));
        Assert.That(on.AdminPathIsLocalOnly, Is.False);
        Assert.That(on.GameAddress, Is.EqualTo("public"));
        Assert.That(on.GameAddressRefreshSeconds, Is.EqualTo(120));
        Assert.That(on.AdvertisedIp, Is.EqualTo("198.51.100.42"));
        Assert.That(off.AdminPathUrl, Is.Null);
        Assert.That(HostAddresses.From(new HostSettings(), "x").AdminPathIsLocalOnly, Is.True, "localhost");
    }

    /// <summary>Closed ports, a folder without a seat, a bad licence and unacknowledged crashes are problems.</summary>
    [Test]
    public void ListsWhatNeedsAttention()
    {
        var overview = new HostOverview(
            false,
            false,
            [new HostSeasonState("s6", true, false), new HostSeasonState("s9", true, false), new HostSeasonState("arena", false, false)],
            0,
            TimeSpan.Zero,
            HostAddresses.From(new HostSettings(), null),
            new LicenseStatusInfo(10, "bad signature", "m", "license.hnmo", true),
            new FolderSeatStatus(true, false, 1, "m", ["other"]),
            "1.0.1",
            null,
            []);
        var crashes = new[]
        {
            new CrashIncident { OccurredAtUtc = DateTimeOffset.UtcNow, OccurredAtSydney = "29/11/2026 10:00", ExitCode = 7, Acknowledged = false },
            new CrashIncident { OccurredAtUtc = DateTimeOffset.UtcNow, ExitCode = 8, Acknowledged = true },
        };

        var problems = HostOverviewService.Problems(overview, crashes);

        Assert.That(problems.Select(p => p.Link), Is.EqualTo(new[] { "server-logs?tab=files", "servers", "servers", "seasons", "server-plan", "server-plan", "crash-watch" }));
        Assert.That(problems.Last().TextEn, Does.Contain("exit code 7"));
        Assert.That(HostOverviewService.Problems(overview with { DatabaseUp = true, ConnectServerUp = true, Seasons = [], FolderSeat = FolderSeatStatus.Off, Licence = overview.Licence with { Exists = false } }, []), Is.Empty);
    }

    /// <summary>A database that listens on 127.0.0.1 only (the packaged one) is running when the host name is "localhost".</summary>
    [Test]
    public async Task LocalhostFindsAListenerOnIpv4Only()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Assert.That(await HostOverviewService.ProbeAsync("localhost", port, CancellationToken.None), Is.True);
        Assert.That(await HostOverviewService.ProbeAsync("127.0.0.1", port, CancellationToken.None), Is.True);

        listener.Stop();
        Assert.That(await HostOverviewService.ProbeAsync("localhost", port, CancellationToken.None), Is.False, "nothing listens any more");
    }

    /// <summary>Asking <c>/api/control/updates</c> attaches <c>X-HNMO-Host-Token</c> so the launcher returns 200 instead of 403.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GetLatestAsyncSendsHostTokenAndReturnsLatestVersion()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-host-token");

        string? seenToken = null;
        var loggerProvider = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(loggerProvider));
        services.AddSingleton(CreateSettings(18080));
        services.AddSingleton(CreateHttpFactory(req =>
        {
            Assert.That(req.RequestUri!.ToString(), Is.EqualTo("http://127.0.0.1:18080/api/control/updates"));
            seenToken = req.Headers.TryGetValues("X-HNMO-Host-Token", out var vals) ? vals.SingleOrDefault() : null;
            if (!string.Equals(seenToken, "secret-host-token", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"latestTag":"1.0.7","publishedAtSydney":"17/12/2026 20:00","downloadUrl":"https://hnmo.au/releases/1.0.7","isUpdateAvailable":true}"""),
            };
        }));
        services.AddSingleton<HostOverviewService>();

        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<HostOverviewService>();

        var result = await service.GetLatestAsync(forceRefresh: true);

        Assert.That(seenToken, Is.EqualTo("secret-host-token"));
        Assert.That(result.Known, Is.True);
        Assert.That(result.Latest?.LatestTag, Is.EqualTo("1.0.7"));
        Assert.That(result.Latest?.IsUpdateAvailable, Is.True);
    }

    /// <summary>When <c>/api/control/updates</c> returns 403 or fails, a warning naming 403 is logged instead of swallowing silently.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GetLatestAsyncWhenLauncherReturns403LogsWarning()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-host-token");

        var loggerProvider = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(loggerProvider));
        services.AddSingleton(CreateSettings(18080));
        services.AddSingleton(CreateHttpFactory(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        services.AddSingleton<HostOverviewService>();

        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<HostOverviewService>();

        var result = await service.GetLatestAsync(forceRefresh: true);

        Assert.That(result.Known, Is.False);
        Assert.That(
            loggerProvider.Messages,
            Has.Some.Matches<(LogLevel Level, string Message)>(m => m.Level == LogLevel.Warning && m.Message.Contains("403", StringComparison.Ordinal)),
            "Expected a warning log mentioning HTTP 403");
    }

    /// <summary>When <c>/api/control/updates</c> throws an HTTP failure or invalid JSON, a warning is logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GetLatestAsyncWhenHttpFailsOrJsonInvalidLogsWarning()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-host-token");

        var loggerProvider = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(loggerProvider));
        services.AddSingleton(CreateSettings(18080));
        services.AddSingleton(CreateHttpFactory(_ => throw new HttpRequestException("connection refused")));
        services.AddSingleton<HostOverviewService>();

        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<HostOverviewService>();

        var result = await service.GetLatestAsync(forceRefresh: true);

        Assert.That(result.Known, Is.False);
        Assert.That(
            loggerProvider.Messages,
            Has.Some.Matches<(LogLevel Level, string Message)>(m => m.Level == LogLevel.Warning),
            "Expected a warning log on HTTP failure");
    }

    /// <summary>Season 6.3-only single-realm settings still load overview and check for updates with <c>X-HNMO-Host-Token</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoadAndGetLatestAsyncWorkForSeasonSixOnlySingleRealmSettings()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "classic-token");

        var classicDir = Directory.CreateTempSubdirectory();
        try
        {
            var settingsMock = new Mock<IHostSettingsService>();
            settingsMock.Setup(s => s.Load()).Returns(new HostSettings
            {
                WebPort = 18080,
                AdminPort = 18095,
                DatabasePort = 1,
                ConnectServerPort = 1,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
            });
            settingsMock.Setup(s => s.SettingsFilePath).Returns(Path.Combine(classicDir.FullName, "hnmo-settings.json"));
            settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
                .Returns(new LicenseStatusInfo(10, "ok", "m", "license.hnmo", false));

            string? seenToken = null;
            var service = new HostOverviewService(
                settingsMock.Object,
                CreateHttpFactory(req =>
                {
                    seenToken = req.Headers.TryGetValues("X-HNMO-Host-Token", out var vals) ? vals.SingleOrDefault() : null;
                    if (!string.Equals(seenToken, "classic-token", StringComparison.Ordinal))
                    {
                        return new HttpResponseMessage(HttpStatusCode.Forbidden);
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"latestTag":"1.0.7","publishedAtSydney":"17/12/2026 20:00","downloadUrl":"https://hnmo.au/releases/1.0.7","isUpdateAvailable":true}"""),
                    };
                }));

            var overview = await service.LoadAsync([], null);
            var latest = await service.GetLatestAsync(forceRefresh: true);

            Assert.That(overview.Seasons.Where(s => s.Enabled).Select(s => s.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix }));
            Assert.That(seenToken, Is.EqualTo("classic-token"));
            Assert.That(latest.Known, Is.True);
            Assert.That(latest.Latest?.LatestTag, Is.EqualTo("1.0.7"));
        }
        finally
        {
            classicDir.Delete(recursive: true);
        }
    }

    private static IHostSettingsService CreateSettings(int webPort)
    {
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { WebPort = webPort });
        return settings.Object;
    }

    private static IHttpClientFactory CreateHttpFactory(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new DelegateHandler(respond)));
        return factory.Object;
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    /// <summary>Disabled Season 6.3 never triggers a missing-server problem and routes HostAddresses to Season 9.</summary>
    [Test]
    public void DisabledSeasonSixIsNotReportedAsProblemAndRoutesAddressesToSeasonNine()
    {
        var s9Solo = new HostSettings { AdminPort = 8095, PublicAddress = "localhost", WebPort = 8080, SeasonSixEnabled = false, SeasonNineEnabled = true };
        var addresses = HostAddresses.From(s9Solo, null);
        Assert.That(addresses.AdminUrl, Is.EqualTo("http://127.0.0.1:8096/"));

        var overview = new HostOverview(
            true,
            true,
            [new HostSeasonState("s6", false, false), new HostSeasonState("s9", true, true), new HostSeasonState("arena", false, false)],
            0,
            TimeSpan.Zero,
            addresses,
            new LicenseStatusInfo(10, "ok", "m", "license.hnmo", false),
            FolderSeatStatus.Off,
            "1.0.8",
            null,
            []);
        Assert.That(HostOverviewService.Problems(overview, []), Is.Empty);
    }

    /// <summary>On Season 9 solo, LoadAsync probes GetPrimaryConnectServerPort() (ConnectServerPort + 100) rather than closed S6 port.</summary>
    [Test]
    public async Task LoadAsync_ProbesPrimaryConnectServerPortOnSeasonNineSoloAsync()
    {
        using var dbListener = new TcpListener(IPAddress.Loopback, 0);
        dbListener.Start();
        var dbPort = ((IPEndPoint)dbListener.LocalEndpoint).Port;

        var (s6Port, s9Listener) = AllocateClosedBasePortWithOpenOffset(HnmoSeasonInstance.SeasonNinePortOffset);
        using var _ = s9Listener;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-overview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
            var settings = new HostSettings
            {
                DatabaseHost = "127.0.0.1",
                DatabasePort = dbPort,
                ConnectServerPort = s6Port,
                AdminPort = 18095,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
            };
            var service = new HostOverviewService(new StubHostSettingsService(settingsPath, settings), new StubHttpClientFactory());
            var overview = await service.LoadAsync([], null, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(overview.DatabaseUp, Is.True);
                Assert.That(overview.ConnectServerUp, Is.True);
                Assert.That(overview.Problems.Any(p => p.TextEn.Contains("connect server", StringComparison.OrdinalIgnoreCase)), Is.False);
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

    /// <summary>
    /// Verifies N4 (pending 1.0.7 Arena auto-disable notice) and Owner 19:05 (active shared-account DB outage banner)
    /// are exposed by <see cref="HostOverviewService.LoadAsync"/> cleanly and clear on save/recovery.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LoadAsync_ExposesPendingArenaAutoDisableNoticeAndSharedAccountOutageAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-overview-n4-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var settingsPath = Path.Combine(dir, HostSettingsStore.FileName);
        try
        {
            const string legacyJson = """{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ClassicEnabled":false,"ArenaEnabled":true,"AdminPort":59200,"ConnectServerPort":59210}""";
            await File.WriteAllTextAsync(settingsPath, legacyJson).ConfigureAwait(false);
            var settings = HostSettingsStore.LoadOrMigrate(settingsPath, Path.Combine(dir, "missing.json"), Path.Combine(dir, "missing.xml"));

            HNMO.Persistence.SharedAccountHealth.RecordOutage(new TimeoutException("pg down"));
            HNMO.Persistence.SharedAccountHealth.RecordLoginCaseConflicts("localhost:5432/hnmo", ["Test1", "test1"], 1);
            var service = new HostOverviewService(new StubHostSettingsService(settingsPath, settings), new StubHttpClientFactory());
            var overview = await service.LoadAsync([], string.Empty).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(overview.ArenaDisabledByRuleNotice, Is.True);
                Assert.That(overview.SharedAccountOutage, Is.Not.Null);
                Assert.That(overview.SharedAccountOutage!.Detail, Is.EqualTo(nameof(TimeoutException)));
                Assert.That(overview.AccountLoginCaseConflicts, Is.Not.Null);
                Assert.That(overview.AccountLoginCaseConflicts!.ClashingLogins, Is.EquivalentTo(new[] { "Test1", "test1" }));
                Assert.That(overview.Problems.Any(p => p.Link == "accounts" && p.TextEn.Contains("2 accounts", StringComparison.Ordinal)), Is.True);
                Assert.That(File.ReadAllText(settingsPath), Is.EqualTo(legacyJson));
            });

            HostSettingsStore.Save(settingsPath, settings);
            HNMO.Persistence.SharedAccountHealth.RecordSuccess();
            HNMO.Persistence.SharedAccountHealth.ClearAllLoginCaseConflicts();
            var cleared = await service.LoadAsync([], string.Empty).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(cleared.ArenaDisabledByRuleNotice, Is.False);
                Assert.That(cleared.SharedAccountOutage, Is.Null);
                Assert.That(cleared.AccountLoginCaseConflicts, Is.Null);
            });
        }
        finally
        {
            HNMO.Persistence.SharedAccountHealth.RecordSuccess();
            HNMO.Persistence.SharedAccountHealth.ClearAllLoginCaseConflicts();
            Directory.Delete(dir, true);
        }
    }

    private static (int BasePort, TcpListener OffsetListener) AllocateClosedBasePortWithOpenOffset(int offset)
    {
        for (var candidate = 25000; candidate < 55000; candidate += 200)
        {
            TcpListener? baseProbe = null;
            TcpListener? offsetListener = null;
            try
            {
                baseProbe = new TcpListener(IPAddress.Loopback, candidate);
                baseProbe.Start();
                offsetListener = new TcpListener(IPAddress.Loopback, candidate + offset);
                offsetListener.Start();
                baseProbe.Stop();
                return (candidate, offsetListener);
            }
            catch (SocketException)
            {
                baseProbe?.Stop();
                offsetListener?.Stop();
            }
        }

        throw new InvalidOperationException("No free port pair found for ConnectServer probe test.");
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Messages);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (this.IsEnabled(logLevel))
                {
                    messages.Enqueue((logLevel, formatter(state, exception)));
                }
            }
        }
    }

    private sealed class StubHostSettingsService(string settingsPath, HostSettings settings) : IHostSettingsService
    {
        public string SettingsFilePath => settingsPath;

        public HostSettings Load() => settings;

        public IReadOnlyList<string> Validate(HostSettings value, IReadOnlySet<int>? currentlyBoundPorts = null) => [];

        public Task SaveAsync(HostSettings value, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);

        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default) => Task.FromResult("license.hnmo");
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    /// <summary>Verifies that AdvertisedIp is resolved per enabled realm across s6, s9, arena, and classic and populates host fallback when current process is backgrounded.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task LoadAsync_MultiRealm_ResolvesAdvertisedIpPerRealmAndBackgroundFallbackAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-host-adv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var settingsPath = Path.Combine(dir, "hnmo-settings.json");
            var settings = new HostSettings
            {
                WebPort = 8080,
                AdminPort = 8095,
                DatabasePort = 5432,
                ConnectServerPort = 44406,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                GameAddress = "public",
            };
            HostSettingsStore.Save(settingsPath, settings);

            var service = new HostOverviewService(
                new StubHostSettingsService(settingsPath, settings),
                new StubHttpClientFactory(),
                inspectRemoteRealm: (realm, adminPort, _) => Task.FromResult<(bool, string?)>(realm switch
                {
                    HnmoSeasonInstance.SeasonNine => (true, "198.51.100.9"),
                    HnmoSeasonInstance.Arena => (true, "198.51.100.12"),
                    HnmoSeasonInstance.Classic => (true, "198.51.100.97"),
                    _ => (false, null),
                }));

            var overview = await service.LoadAsync([], string.Empty).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(overview.Seasons.Single(s => s.Season == HnmoSeasonInstance.SeasonSix).AdvertisedIp, Is.Null);
                Assert.That(overview.Seasons.Single(s => s.Season == HnmoSeasonInstance.SeasonNine).AdvertisedIp, Is.EqualTo("198.51.100.9"));
                Assert.That(overview.Seasons.Single(s => s.Season == HnmoSeasonInstance.Arena).AdvertisedIp, Is.EqualTo("198.51.100.12"));
                Assert.That(overview.Seasons.Single(s => s.Season == HnmoSeasonInstance.Classic).AdvertisedIp, Is.EqualTo("198.51.100.97"));
                Assert.That(overview.Addresses.AdvertisedIp, Is.EqualTo("198.51.100.9"));
            });
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>Verifies FetchRealmAdvertisedIpAsync parses GameServer advertisedHost ahead of ChatServer from /api/internal/endpoints.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task FetchRealmAdvertisedIpAsync_PrefersGameServerEndpointAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-host-ep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var settingsPath = Path.Combine(dir, "hnmo-settings.json");
            var settings = new HostSettings();
            var handler = new StubEndpointsHandler("""
                {
                  "realm": "classic",
                  "endpoints": [
                    { "role": "ConnectServer", "advertisedHost": null },
                    { "role": "ChatServer", "advertisedHost": "203.0.113.10" },
                    { "role": "GameServer", "advertisedHost": "203.0.113.20" }
                  ]
                }
                """);
            var service = new HostOverviewService(
                new StubHostSettingsService(settingsPath, settings),
                new DelegateHttpClientFactory(handler));

            var ip = await service.FetchRealmAdvertisedIpAsync(8098, CancellationToken.None).ConfigureAwait(false);
            Assert.That(ip, Is.EqualTo("203.0.113.20"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class DelegateHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubEndpointsHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
    }

    /// <summary>On Classic solo, LoadAsync probes ConnectServerPort + 300 and AdminPort + 3 and reports no Season 6.3 problem.</summary>
    [Test]
    public async Task LoadAsync_ClassicSoloProbes44706And8098AndReportsNoSeasonSixProblemAsync()
    {
        using var dbListener = new TcpListener(IPAddress.Loopback, 0);
        dbListener.Start();
        var dbPort = ((IPEndPoint)dbListener.LocalEndpoint).Port;

        var (s6Port, classicListener) = AllocateClosedBasePortWithOpenOffset(HnmoSeasonInstance.ClassicPortOffset);
        using var _ = classicListener;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-overview-classic-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
            var settings = new HostSettings
            {
                DatabaseHost = "127.0.0.1",
                DatabasePort = dbPort,
                ConnectServerPort = s6Port,
                AdminPort = 18095,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var addresses = HostAddresses.From(settings, null);
            Assert.That(addresses.AdminUrl, Is.EqualTo("http://127.0.0.1:18098/"));

            var service = new HostOverviewService(new StubHostSettingsService(settingsPath, settings), new StubHttpClientFactory());
            var overview = await service.LoadAsync([], null, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(overview.DatabaseUp, Is.True);
                Assert.That(overview.ConnectServerUp, Is.True);
                Assert.That(overview.Problems.Any(p => p.TextEn.Contains("Season 6.3", StringComparison.OrdinalIgnoreCase)), Is.False);
                Assert.That(overview.Problems.Any(p => p.TextEn.Contains("connect server", StringComparison.OrdinalIgnoreCase)), Is.False);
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

    /// <summary>i326: remote calls to <see cref="HostOverviewService.LoadAsync"/> sanitize <see cref="FolderSeatStatus.OtherHolders"/> to folder names only.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LoadAsync_SanitizesOtherHoldersForRemoteRequestsAndPreservesForHostAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-overview-i326-{Guid.NewGuid():N}");
        var seatDir = Path.Combine(tempDir, "seats");
        Directory.CreateDirectory(seatDir);
        var previousStateFile = DeveloperHub.StateFile;
        var previousMachineId = DeveloperHub.MachineId;
        try
        {
            DeveloperHub.StateFile = null;
            DeveloperHub.ResetMemoryState();
            DeveloperHub.MachineId = "mach-overview-i326";
            LicensedPlayerLimit.Reset();
            LicensedPlayerLimit.ResetVerification();
            FolderSeat.Reset();

            var now = DateTime.UtcNow;
            var holderPath = string.Join('\\', ["D" + ":", "SecretParent", "RC-TEST"]);
            var selfPath = string.Join('\\', ["D" + ":", "SecretParent", "SELF"]);
            var holder = new FolderSeats(seatDir, "mach-overview-i326", "0000000000000001", holderPath, () => now, now.AddHours(-2));
            Assert.That(holder.Refresh(1).HasSeat, Is.True);
            FolderSeat.Configure(new FolderSeats(seatDir, "mach-overview-i326", "0000000000000002", selfPath, () => now, now.AddMinutes(-1)), null);
            Assert.That(FolderSeat.Evaluate(now).IsBlocked, Is.True);

            var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
            var settings = new HostSettings { DatabaseHost = "127.0.0.1", DatabasePort = 1, ConnectServerPort = 1, AdminPort = 18095 };
            var service = new HostOverviewService(new StubHostSettingsService(settingsPath, settings), new StubHttpClientFactory());

            var remoteOverview = await service.LoadAsync([], null, CancellationToken.None, isHostComputer: false).ConfigureAwait(false);
            var defaultOverview = await service.LoadAsync([], null, CancellationToken.None).ConfigureAwait(false);
            var hostOverview = await service.LoadAsync([], null, CancellationToken.None, isHostComputer: true).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(remoteOverview.FolderSeat.IsBlocked, Is.True);
                Assert.That(remoteOverview.FolderSeat.Allowed, Is.EqualTo(1));
                Assert.That(remoteOverview.FolderSeat.MachineId, Is.EqualTo("machoverviewi326"));
                Assert.That(remoteOverview.FolderSeat.OtherHolders, Is.EqualTo(new[] { "RC-TEST" }));
                Assert.That(defaultOverview.FolderSeat.OtherHolders, Is.EqualTo(new[] { "RC-TEST" }));
                Assert.That(hostOverview.FolderSeat.OtherHolders, Is.EqualTo(new[] { holderPath }));
            });
        }
        finally
        {
            FolderSeat.Reset();
            LicensedPlayerLimit.Reset();
            LicensedPlayerLimit.ResetVerification();
            DeveloperHub.StateFile = previousStateFile;
            DeveloperHub.MachineId = previousMachineId;
            DeveloperHub.ResetMemoryState();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
