using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>Verifies <c>/api/website/launcher-info</c> reflects live realm readiness across all four realms and the <c>VERSION</c> file.</summary>
[TestFixture]
public sealed class LauncherInfoTests
{
    /// <summary>When readiness reports S9 (and Arena/Classic) ready, launcher-info reports them online alongside VERSION.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LauncherInfo_ReflectsReadinessForAllFourRealmsAndVersionAsync()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-info-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(packageRoot, "VERSION"), "1.0.9\n");

        try
        {
            var sources = new[]
            {
                new RealmSource("s6", "http://127.0.0.1:8095", true, 44406),
                new RealmSource("s9", "http://127.0.0.1:8096", true, 44506),
                new RealmSource("arena", "http://127.0.0.1:8097", true, 44606),
                new RealmSource("classic", "http://127.0.0.1:8098", true, 44706),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            catalog.Set(RelayRoutingTests.Snapshot("s6", 10_000, RelayRoutingTests.Endpoint("GameServer", 55901, 55901, 65901)));
            catalog.Set(RelayRoutingTests.Snapshot("s9", 10_000, RelayRoutingTests.Endpoint("GameServer", 56001, 56001, 66001)));
            catalog.Set(RelayRoutingTests.Snapshot("arena", 10_000, RelayRoutingTests.Endpoint("GameServer", 56101, 56101, 66101)));
            catalog.Set(RelayRoutingTests.Snapshot("classic", 10_000, RelayRoutingTests.Endpoint("GameServer", 56201, 56201, 66201)));

            var readiness = new RealmReadiness(
                new FakeRelayChannelFactory(readyRealms: new HashSet<int> { 44506, 56001, 44606, 56101, 44706, 56201 }, portMap: new Dictionary<int, int>
                {
                    [44506] = 56001,
                    [44606] = 56101,
                    [44706] = 56201,
                }),
                catalog,
                NullLogger.Instance,
                new ProxyHeader.OffsetSetting(10_000, null));
            await readiness.ProbeAllAsync(CancellationToken.None);

            Assert.That(readiness.Get("s9").WebReady, Is.True);
            Assert.That(readiness.Get("s6").WebReady, Is.False);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            using var api = new HttpClient(new StaleUpstreamHandler());
            Portal.Map(app, CreatePortal(webRoot, api, readiness));
            app.MapGet("/api/readiness", () => Results.Json(new { realms = readiness.All() }));

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };

                var infoJson = await browser.GetStringAsync("/api/website/launcher-info");
                using var doc = JsonDocument.Parse(infoJson);
                var root = doc.RootElement;

                Assert.That(root.GetProperty("version").GetString(), Is.EqualTo("1.0.9"));
                Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("online"), "S9/Arena/Classic ready means top-level status is online.");

                var seasons = root.GetProperty("seasons").EnumerateArray().ToDictionary(
                    e => e.GetProperty("id").GetString()!,
                    e => (Online: e.GetProperty("online").GetBoolean(), Port: e.GetProperty("port").GetInt32()),
                    StringComparer.OrdinalIgnoreCase);

                Assert.That(seasons.Keys, Is.EquivalentTo(new[] { "s6", "s9", "arena", "classic" }));
                Assert.That(seasons["s6"].Online, Is.False, "S6 readiness failed probe so launcher-info must report offline.");
                Assert.That(seasons["s9"].Online, Is.True, "S9 readiness passed probe so launcher-info must report online.");
                Assert.That(seasons["arena"].Online, Is.True);
                Assert.That(seasons["classic"].Online, Is.True);
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    /// <summary>Negative control: disabled or unready realms in readiness report offline even if upstream claimed online.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LauncherInfo_NegativeControl_UnreadyOrOffRealmsReportOfflineEvenIfUpstreamClaimsOnlineAsync()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-neg-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(packageRoot, "version.json"), """{"version":"1.0.8","build":"HNMO-TEST"}""");

        try
        {
            var sources = new[]
            {
                new RealmSource("s6", "http://127.0.0.1:8095", true, 44406),
                new RealmSource("s9", "http://127.0.0.1:8096", false, 44506),
                new RealmSource("arena", "http://127.0.0.1:8097", true, 44606),
                new RealmSource("classic", "http://127.0.0.1:8098", true, 44706),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            var readiness = new RealmReadiness(
                new FakeRelayChannelFactory(readyRealms: new HashSet<int>(), portMap: new Dictionary<int, int>()),
                catalog,
                NullLogger.Instance,
                new ProxyHeader.OffsetSetting(10_000, null));
            await readiness.ProbeAllAsync(CancellationToken.None);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            using var api = new HttpClient(new ClaimingAllOnlineUpstreamHandler());
            Portal.Map(app, CreatePortal(webRoot, api, readiness));

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };
                using var doc = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info"));
                var root = doc.RootElement;

                Assert.That(root.GetProperty("version").GetString(), Is.EqualTo("1.0.8"));
                Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("offline"));
                foreach (var entry in root.GetProperty("seasons").EnumerateArray())
                {
                    Assert.That(entry.GetProperty("online").GetBoolean(), Is.False, $"Realm {entry.GetProperty("id").GetString()} must be offline.");
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    /// <summary>When upstream fails before any good answer and no host identity is known, returns 502 instead of inventing HNMO Server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LauncherInfo_UpstreamDownWithoutPriorGoodAnswer_Returns502Async()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-502-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(packageRoot, "VERSION"), "1.0.9\n");

        try
        {
            var sources = new[]
            {
                new RealmSource("s9", "http://127.0.0.1:8096", true, 44506),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            catalog.Set(RelayRoutingTests.Snapshot("s9", 10_000, RelayRoutingTests.Endpoint("GameServer", 56001, 56001, 66001)));
            var readiness = new RealmReadiness(
                new FakeRelayChannelFactory(readyRealms: new HashSet<int> { 44506, 56001 }, portMap: new Dictionary<int, int> { [44506] = 56001 }),
                catalog,
                NullLogger.Instance,
                new ProxyHeader.OffsetSetting(10_000, null));
            await readiness.ProbeAllAsync(CancellationToken.None);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            using var api = new HttpClient(new SwitchableUpstreamHandler(null));
            Portal.Map(app, CreatePortal(webRoot, api, readiness));

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };
                using var response = await browser.GetAsync("/api/website/launcher-info");
                Assert.That((int)response.StatusCode, Is.EqualTo(502));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    /// <summary>When upstream goes down after a good answer, fallback keeps the host's real serverId, name, and description.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LauncherInfo_UpstreamDownAfterGoodAnswer_PreservesServerIdAndNameAsync()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-keepid-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(packageRoot, "VERSION"), "1.0.9\n");

        try
        {
            const string hostName = "Valhalla Realms";
            const string expectedServerId = "a1b2c3d4e5f60708";
            var sources = new[]
            {
                new RealmSource("s6", "http://127.0.0.1:8095", true, 44406),
                new RealmSource("s9", "http://127.0.0.1:8096", true, 44506),
                new RealmSource("arena", "http://127.0.0.1:8097", true, 44606),
                new RealmSource("classic", "http://127.0.0.1:8098", true, 44706),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            catalog.Set(RelayRoutingTests.Snapshot("s9", 10_000, RelayRoutingTests.Endpoint("GameServer", 56001, 56001, 66001)));
            var readiness = new RealmReadiness(
                new FakeRelayChannelFactory(readyRealms: new HashSet<int> { 44506, 56001 }, portMap: new Dictionary<int, int> { [44506] = 56001 }),
                catalog,
                NullLogger.Instance,
                new ProxyHeader.OffsetSetting(10_000, null));
            await readiness.ProbeAllAsync(CancellationToken.None);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            var handler = new SwitchableUpstreamHandler(new
            {
                serverId = expectedServerId,
                name = hostName,
                description = "",
                news = Array.Empty<string>(),
                logoUrl = string.Empty,
                status = "online",
                maintenanceNote = string.Empty,
                playersOnline = 0,
                version = "1.0.9",
                connectPort = 44406,
                seasons = new[]
                {
                    new { id = "s6", name = "Season 6.3", port = 44406, online = false },
                    new { id = "s9", name = "Season 9", port = 44506, online = true },
                    new { id = "arena", name = "Arena", port = 44606, online = false },
                    new { id = "classic", name = "Classic 0.97d", port = 44706, online = false },
                },
            });
            using var api = new HttpClient(handler);
            Portal.Map(app, CreatePortal(webRoot, api, readiness));

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };

                using var first = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info"));
                Assert.That(first.RootElement.GetProperty("serverId").GetString(), Is.EqualTo(expectedServerId));
                Assert.That(first.RootElement.GetProperty("name").GetString(), Is.EqualTo(hostName));

                // Now upstream admin goes down: fallback must preserve the exact serverId and name.
                handler.UpstreamDown = true;
                using var second = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info"));
                Assert.That(second.RootElement.GetProperty("serverId").GetString(), Is.EqualTo(expectedServerId));
                Assert.That(second.RootElement.GetProperty("name").GetString(), Is.EqualTo(hostName));
                Assert.That(second.RootElement.GetProperty("description").GetString(), Is.Not.EqualTo("MU Online"));
                Assert.That(second.RootElement.GetProperty("status").GetString(), Is.EqualTo("online"));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    private sealed class SwitchableUpstreamHandler(object? initialPayload) : HttpMessageHandler
    {
        public bool UpstreamDown { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (this.UpstreamDown || initialPayload is null)
            {
                throw new HttpRequestException("Upstream admin unreachable.");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(initialPayload),
            });
        }
    }

    [Test]
    public async Task FallbackLauncherInfo_UsesConfiguredVersionAndConfiguredRealmsWithoutHardcodedDefaultsAsync()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-fallback-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        var saveDir = Path.Combine(packageRoot, "save");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(saveDir);
        try
        {
            // As in a package: the version lies next to the web folder. No real version, so that the one of this checkout can't pass.
            File.WriteAllText(Path.Combine(packageRoot, "VERSION"), "7.8.9");
            var settingsPath = Path.Combine(saveDir, HNMO.Interfaces.HostSettingsStore.FileName);
            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, new HNMO.Interfaces.HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
                ConnectServerPort = 44410,
            });

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            using var api = new HttpClient(new SwitchableUpstreamHandler(null) { UpstreamDown = true });
            var portal = new Portal(
                new PortalOptions
                {
                    ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
                    ConnectServerPort = 44410,
                    SettingsFilePath = settingsPath,
                },
                webRoot,
                api,
                NullLogger<Portal>.Instance);
            Portal.Map(app, portal);

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };
                using var doc = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info"));

                Assert.That(doc.RootElement.GetProperty("version").GetString(), Is.EqualTo("7.8.9"));
                var seasons = doc.RootElement.GetProperty("seasons").EnumerateArray()
                    .Select(s => (Id: s.GetProperty("id").GetString()!, Port: s.GetProperty("port").GetInt32()))
                    .ToList();
                Assert.That(seasons, Is.EqualTo(new[] { ("s9", 44510), ("classic", 44710) }));
                Assert.That(doc.RootElement.GetProperty("connectPort").GetInt32(), Is.EqualTo(44510), "the port of the season which runs first");
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    [Test]
    public async Task FallbackLauncherInfo_And_MergedUpstream_OmitHiddenSeasonsAsync()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), "hnmo-launcher-hidden-" + Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(packageRoot, "web");
        var saveDir = Path.Combine(packageRoot, "save");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(saveDir);
        try
        {
            var settingsPath = Path.Combine(saveDir, HNMO.Interfaces.HostSettingsStore.FileName);
            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, new HNMO.Interfaces.HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
                HiddenSeasons = ["s9"],
                ConnectServerPort = 44410,
            });

            var upstream = new SwitchableUpstreamHandler(new
            {
                serverId = "abc",
                name = "HNMO",
                status = "online",
                version = "1.0.9",
                connectPort = 44410,
                seasons = new[]
                {
                    new { id = "s6", name = "Season 6.3", port = 44410, online = true },
                    new { id = "s9", name = "Season 9", port = 44510, online = true },
                    new { id = "classic", name = "Classic 0.97d", port = 44710, online = true },
                },
            }) { UpstreamDown = true };
            using var api = new HttpClient(upstream);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 1000; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRouting();
            app.UseRateLimiter();

            var portal = new Portal(
                new PortalOptions
                {
                    ApiBaseUrl = "http://api.test/",
                    ApiKeyFile = Path.Combine(saveDir, "api-key.txt"),
                    ConnectServerPort = 44410,
                    SettingsFilePath = settingsPath,
                },
                webRoot,
                api,
                NullLogger<Portal>.Instance);
            Portal.Map(app, portal);

            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var browser = new HttpClient { BaseAddress = new Uri(address) };

                // 1. Fallback path omits hidden s9 while keeping s6 and classic.
                using (var fallbackDoc = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info")))
                {
                    var ids = fallbackDoc.RootElement.GetProperty("seasons").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToList();
                    Assert.That(ids, Is.EqualTo(new[] { "s6", "classic" }));
                }

                // 2. Upstream merge path also omits hidden s9 even when upstream lists it.
                upstream.UpstreamDown = false;
                using (var mergedDoc = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info")))
                {
                    var ids = mergedDoc.RootElement.GetProperty("seasons").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToList();
                    Assert.That(ids, Is.EqualTo(new[] { "s6", "classic" }));
                }

                // 3. Making s9 visible again restores it.
                var restored = HNMO.Interfaces.HostSettingsStore.LoadToSave(settingsPath);
                restored.SetSeasonVisible("s9", true);
                HNMO.Interfaces.HostSettingsStore.Save(settingsPath, restored);
                using (var shownDoc = JsonDocument.Parse(await browser.GetStringAsync("/api/website/launcher-info")))
                {
                    var ids = shownDoc.RootElement.GetProperty("seasons").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToList();
                    Assert.That(ids, Is.EqualTo(new[] { "s6", "s9", "classic" }));
                }
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(packageRoot, true);
        }
    }

    private static Portal CreatePortal(string webRoot, HttpClient api, RealmReadiness readiness) =>
        new(new PortalOptions { ApiBaseUrl = "http://api.test/", ApiKeyFile = "key" }, webRoot, api, NullLogger<Portal>.Instance, readiness);

    private sealed class ClaimingAllOnlineUpstreamHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = new
            {
                serverId = "abc123",
                name = "HNMO Server",
                status = "online",
                version = "1.0.0",
                connectPort = 44406,
                seasons = new[]
                {
                    new { id = "s6", name = "Season 6.3", port = 44406, online = true },
                    new { id = "s9", name = "Season 9", port = 44506, online = true },
                    new { id = "arena", name = "Arena", port = 44606, online = true },
                    new { id = "classic", name = "Classic 0.97d", port = 44706, online = true },
                },
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload),
            });
        }
    }

    private sealed class StaleUpstreamHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = new
            {
                serverId = "abc123",
                name = "HNMO Server",
                description = "Test",
                news = Array.Empty<string>(),
                logoUrl = string.Empty,
                status = "offline",
                maintenanceNote = string.Empty,
                playersOnline = 0,
                version = "1.0.0",
                connectPort = 44406,
                seasons = new[]
                {
                    new { id = "s6", name = "Season 6.3", port = 44406, online = true },
                    new { id = "s9", name = "Season 9", port = 44506, online = false },
                },
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload),
            });
        }
    }

    private sealed class FakeRelayChannelFactory(HashSet<int> readyRealms, Dictionary<int, int> portMap) : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
        {
            if (!readyRealms.Contains(port))
            {
                throw new InvalidOperationException($"Port {port} offline");
            }

            if (!encrypted)
            {
                var gamePort = portMap.GetValueOrDefault(port, 55901);
                return Task.FromResult<IRelayChannel>(new ConnectChannel(gamePort));
            }

            return Task.FromResult<IRelayChannel>(new GameChannel());
        }

        private sealed class ConnectChannel(int gamePort) : IRelayChannel
        {
            private readonly Queue<byte[]> _outbound = new(new[] { new byte[] { 0xC1, 0x04, 0x00, 0x01 } });

            public Task SendAsync(byte[] packet, CancellationToken cancellationToken)
            {
                if (packet.Length >= 4 && packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x06)
                {
                    var list = new byte[11];
                    list[0] = 0xC2; list[1] = 0; list[2] = 11; list[3] = 0xF4; list[4] = 0x06; list[6] = 1;
                    this._outbound.Enqueue(list);
                }
                else if (packet.Length >= 4 && packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x03)
                {
                    var info = new byte[22];
                    info[0] = 0xC1; info[1] = 22; info[2] = 0xF4; info[3] = 0x03;
                    System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(info, 4);
                    info[20] = (byte)gamePort;
                    info[21] = (byte)(gamePort >> 8);
                    this._outbound.Enqueue(info);
                }

                return Task.CompletedTask;
            }

            public Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken) =>
                Task.FromResult<byte[]?>(this._outbound.Count > 0 ? this._outbound.Dequeue() : null);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private sealed class GameChannel : IRelayChannel
        {
            private bool _sentGreeting;

            public Task SendAsync(byte[] packet, CancellationToken cancellationToken) => Task.CompletedTask;

            public Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
            {
                if (this._sentGreeting)
                {
                    return Task.FromResult<byte[]?>(null);
                }

                this._sentGreeting = true;
                return Task.FromResult<byte[]?>(new byte[] { 0xC1, 0x0C, 0xF1, 0x00, 0x01, 0x00, 0x01, 0x31, 0x30, 0x34, 0x30, 0x34 });
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
