// <copyright file="ClassicOnlyLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.RateLimiting;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// C2 end-to-end Classic-only lifecycle tests: pre-rebuild <c>0b0d8b6cd</c> regression checks,
/// primary Classic readiness/status routing, dynamic host-window announcements and toggles,
/// Arena + Classic-only refusal (EN/VI), real Classic-only launcher startup without S6,
/// and 4-realm repeated restarts including Classic.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicOnlyLifecycleTests
{
    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class CapturingLogger<T>(List<string> sink) : ILogger<T>
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => sink.Add($"[{logLevel}] {formatter(state, exception)}{(exception is null ? string.Empty : " | " + exception.Message)}");

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string> RequestedUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.RequestedUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true,\"realm\":\"classic\"}"),
            });
        }
    }

    private sealed class SocketChannelFactory : IRelayChannelFactory
    {
        public async Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
        {
            var client = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                await client.ConnectAsync(IPAddress.Parse(host), port, cancellationToken).ConfigureAwait(false);
                return new Channel(client);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private sealed class Channel(TcpClient client) : IRelayChannel
        {
            public Task SendAsync(byte[] packet, CancellationToken cancellationToken)
                => client.GetStream().WriteAsync(packet, cancellationToken).AsTask();

            public async Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
            {
                var stream = client.GetStream();
                var header = new byte[3];
                if (!await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                var length = header[0] is 0xC1 or 0xC3 ? header[1] : (header[1] << 8) | header[2];
                var packet = new byte[length];
                header.CopyTo(packet, 0);
                return await ReadExactlyAsync(stream, packet.AsMemory(3), cancellationToken).ConfigureAwait(false) ? packet : null;
            }

            public ValueTask DisposeAsync()
            {
                client.Dispose();
                return ValueTask.CompletedTask;
            }
        }

        private static async Task<bool> ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            try
            {
                await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is EndOfStreamException or IOException)
            {
                return false;
            }
        }
    }

    private sealed class FakeGameServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public int Port { get; }

        public FakeGameServer()
        {
            this._listener = new TcpListener(IPAddress.Loopback, 0);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._loop = Task.Run(this.AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._stop.Token).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            await stream.WriteAsync(new byte[] { 0xC1, 0x0C, 0xF1, 0x00, 0x01, 0x00, 0x01, 0x31, 0x30, 0x34, 0x30, 0x34 }, this._stop.Token).ConfigureAwait(false);
                            var buf = new byte[64];
                            _ = await stream.ReadAsync(buf, this._stop.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                        }
                    }
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            this._stop.Cancel();
            this._listener.Stop();
            try { await this._loop.ConfigureAwait(false); } catch { }
        }
    }

    private sealed class FakeConnectServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private readonly int _gamePort;

        public int Port { get; }

        public FakeConnectServer(int gamePort)
        {
            this._gamePort = gamePort;
            this._listener = new TcpListener(IPAddress.Loopback, 0);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._loop = Task.Run(this.AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._stop.Token).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            await stream.WriteAsync(new byte[] { 0xC1, 0x04, 0x00, 0x01 }, this._stop.Token).ConfigureAwait(false);
                            var header = new byte[3];
                            while (await ReadExactlyAsync(stream, header).ConfigureAwait(false))
                            {
                                var length = header[0] is 0xC1 or 0xC3 ? header[1] : (header[1] << 8) | header[2];
                                var packet = new byte[length];
                                header.CopyTo(packet, 0);
                                if (!await ReadExactlyAsync(stream, packet.AsMemory(3)).ConfigureAwait(false))
                                {
                                    break;
                                }

                                if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x06)
                                {
                                    var list = new byte[11];
                                    list[0] = 0xC2;
                                    list[1] = 0;
                                    list[2] = 11;
                                    list[3] = 0xF4;
                                    list[4] = 0x06;
                                    list[6] = 1;
                                    list[7] = 0;
                                    await stream.WriteAsync(list, this._stop.Token).ConfigureAwait(false);
                                }
                                else if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x03)
                                {
                                    var info = new byte[22];
                                    info[0] = 0xC1;
                                    info[1] = 22;
                                    info[2] = 0xF4;
                                    info[3] = 0x03;
                                    System.Text.Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(info, 4);
                                    info[20] = (byte)this._gamePort;
                                    info[21] = (byte)(this._gamePort >> 8);
                                    await stream.WriteAsync(info, this._stop.Token).ConfigureAwait(false);
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                });
            }
        }

        private async Task<bool> ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer[offset..], this._stop.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        public async ValueTask DisposeAsync()
        {
            this._stop.Cancel();
            this._listener.Stop();
            try { await this._loop.ConfigureAwait(false); } catch { }
        }
    }

    private TimeSpan _savedStepDeadline;
    private TimeSpan _savedWebReadyTimeout;
    private TimeSpan _savedGracefulShutdownTimeout;
    private TimeSpan _savedProcessKillWaitTimeout;
    private TimeSpan _savedControlSyncWaitTimeout;

    [SetUp]
    public void SetUp()
    {
        this._savedStepDeadline = RealmReadiness.StepDeadline;
        this._savedWebReadyTimeout = GameLauncher.WebReadyTimeout;
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedControlSyncWaitTimeout = GameLauncher.ControlSyncWaitTimeout;
        RealmReadiness.StepDeadline = TimeSpan.FromSeconds(2);
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(4);
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(6);
    }

    [TearDown]
    public void TearDown()
    {
        RealmReadiness.StepDeadline = this._savedStepDeadline;
        GameLauncher.WebReadyTimeout = this._savedWebReadyTimeout;
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.ControlSyncWaitTimeout = this._savedControlSyncWaitTimeout;
    }

    [Test]
    public void PreRebuild0b0d8b6cdRegression_ClassicOnlyIsEnabledAndPortFallbacksAreExact()
    {
        // Pre-rebuild 0b0d8b6cd bug 1: HnmoSeasonInstance.IsEnabled returned true even when S6 was false.
        // Pre-rebuild 0b0d8b6cd bug 2: HostSettings primary admin-port fallback handled S9 only (8096), not Classic (8098).
        var classicOnly = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.SeasonNine), Is.False);
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.Classic), Is.True);
            Assert.That(classicOnly.GetPrimarySeason(), Is.EqualTo(HnmoSeasonInstance.Classic));
            Assert.That(classicOnly.GetPrimaryAdminPort(), Is.EqualTo(8098));
            Assert.That(classicOnly.GetPrimaryConnectServerPort(), Is.EqualTo(44706));
            Assert.That(HostSettingsValidator.ValidateRealmCombination(classicOnly), Is.Empty);
        });

        var arenaWithClassicOnly = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        Assert.That(HostSettingsValidator.ValidateRealmCombination(arenaWithClassicOnly), Is.Empty);

        var arenaWithS6AndClassic = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        Assert.That(HostSettingsValidator.ValidateRealmCombination(arenaWithS6AndClassic), Is.Empty);

        var arenaWithS6Only = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };
        Assert.That(HostSettingsValidator.ValidateRealmCombination(arenaWithS6Only), Is.Empty);

        var arenaWithS9Only = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };
        Assert.That(HostSettingsValidator.ValidateRealmCombination(arenaWithS9Only), Is.Empty);

        var arenaAlone = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };
        var errorsArenaAlone = HostSettingsValidator.ValidateRealmCombination(arenaAlone);
        Assert.Multiple(() =>
        {
            Assert.That(errorsArenaAlone.Select(e => e.Key), Contains.Item("arenaRequiresBoth"));
            Assert.That(errorsArenaAlone.Single(e => e.Key == "arenaRequiresBoth").MessageEn, Is.EqualTo("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
            Assert.That(errorsArenaAlone.Single(e => e.Key == "arenaRequiresBoth").MessageVi, Is.EqualTo("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
        });
    }

    [Test]
    public async Task ControlStatusAndHostWindow_ClassicOnly_ReportsPrimaryClassicWebReadyAndAdminPortAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-c2-status-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);

        try
        {
            await using var game = new FakeGameServer();
            await using var connect = new FakeConnectServer(game.Port);
            var chat = RelayRoutingTests.Endpoint("ChatServer", 55980 - 10_000, 55980 - 10_000, 55980, "Bound");
            var baseConnect = connect.Port - HnmoSeasonInstance.ClassicPortOffset;

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = 18095,
                ConnectServerPort = baseConnect,
            });

            var sources = new[]
            {
                new RealmSource(HnmoSeasonInstance.SeasonSix, "http://127.0.0.1:18095", false, baseConnect),
                new RealmSource(HnmoSeasonInstance.SeasonNine, "http://127.0.0.1:18096", false, baseConnect + 100),
                new RealmSource(HnmoSeasonInstance.Classic, "http://127.0.0.1:18098", true, connect.Port),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            catalog.Set(RelayRoutingTests.Snapshot(HnmoSeasonInstance.Classic, 10_000, chat));
            var readiness = new RealmReadiness(new SocketChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(readiness.Get(HnmoSeasonInstance.Classic).WebReady, Is.True, "Precondition: Classic WebReady is true.");

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-host-token",
                AdminUrl = "http://127.0.0.1:18095",
                ConnectServerPort = baseConnect,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                WebReadiness = readiness,
            };

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, new HttpClient(), NullLogger.Instance, readiness: readiness);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            using var statusResp = await client.GetAsync("/api/control/status").ConfigureAwait(false);
            statusResp.EnsureSuccessStatusCode();
            using (var statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync().ConfigureAwait(false)))
            {
                Assert.Multiple(() =>
                {
                    Assert.That(statusDoc.RootElement.GetProperty("webGame").GetBoolean(), Is.True, "/api/control/status must report webGame=true when Classic is primary and ready.");
                    Assert.That(statusDoc.RootElement.GetProperty("adminUrl").GetString(), Does.Contain(":18098"));
                    Assert.That(statusDoc.RootElement.GetProperty("ports").GetProperty("admin").GetInt32(), Is.EqualTo(18098));
                    Assert.That(statusDoc.RootElement.GetProperty("ports").GetProperty("connectServer").GetInt32(), Is.EqualTo(connect.Port));
                });
            }

            using var hwResp = await client.GetAsync("/api/control/host-window/summary").ConfigureAwait(false);
            hwResp.EnsureSuccessStatusCode();
            using (var hwDoc = JsonDocument.Parse(await hwResp.Content.ReadAsStringAsync().ConfigureAwait(false)))
            {
                Assert.That(hwDoc.RootElement.GetProperty("webGame").GetBoolean(), Is.True, "/api/control/host-window/summary must report webGame=true when Classic is primary and ready.");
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

    [Test]
    public async Task HostWindowAnnouncementsAndToggles_RespectLiveClassicEnabledAndDynamicAdminPortAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-c2-hw-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);

        try
        {
            // Boot with startup ClassicEnabled=false and startup AdminUrl port 18095, then enable Classic + shift AdminPort in live settings.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
                AdminPort = 18195,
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
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            var recorder = new RecordingHandler();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
            await using var app = builder.Build();
            app.UseRateLimiter();
            ControlEndpoints.Map(app, launcher, null, options, tempDir, webRoot, new HttpClient(recorder), NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");

            using var msgResp = await client.PostAsJsonAsync("/api/control/host-window/message", new { season = "", playerName = (string?)null, message = "Hello Classic" }).ConfigureAwait(false);
            msgResp.EnsureSuccessStatusCode();
            using var msgDoc = JsonDocument.Parse(await msgResp.Content.ReadAsStringAsync().ConfigureAwait(false));
            Assert.That(msgDoc.RootElement.GetProperty("sent").GetInt32(), Is.EqualTo(1), "Announcement must reach live Classic even when startup ClassicEnabled was false.");
            Assert.That(recorder.RequestedUrls, Does.Contain("http://127.0.0.1:18198/api/internal/host-window/message"));

            recorder.RequestedUrls.Clear();
            using var maintResp = await client.PostAsJsonAsync("/api/control/host-window/maintenance", new { enabled = true }).ConfigureAwait(false);
            maintResp.EnsureSuccessStatusCode();
            Assert.That(recorder.RequestedUrls, Does.Contain("http://127.0.0.1:18198/api/internal/host-window/maintenance"));

            recorder.RequestedUrls.Clear();
            using var boostResp = await client.PostAsJsonAsync("/api/control/host-window/weekend-boost", new { enabled = true }).ConfigureAwait(false);
            boostResp.EnsureSuccessStatusCode();
            Assert.That(recorder.RequestedUrls, Does.Contain("http://127.0.0.1:18198/api/internal/host-window/weekend-boost"));

            // Turning Classic OFF in live settings with startup options.ClassicEnabled=true must NOT target disabled Classic.
            options.ClassicEnabled = true;
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = false,
                AdminPort = 18195,
                ConnectServerPort = 44406,
            });
            recorder.RequestedUrls.Clear();
            using var offMsgResp = await client.PostAsJsonAsync("/api/control/host-window/message", new { season = HnmoSeasonInstance.Classic, playerName = (string?)null, message = "Should skip" }).ConfigureAwait(false);
            offMsgResp.EnsureSuccessStatusCode();
            Assert.That(recorder.RequestedUrls, Is.Empty);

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
    public async Task ClassicOnlyRealLauncherStart_NeverStartsSeasonSixAndSignalsClassicReadinessAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-c2-launch-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var serverDir = Path.Combine(tempDir, "server");
        var fakePgDir = Path.Combine(tempDir, "postgres", "bin");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(fakePgDir);

        try
        {
            var fakeBuildDir = LocateFakeRealmHostBuildDir();
            CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "pg_ctl");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "initdb");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "psql");

            var (baseConnectPort, baseAdminPort, dbPort) = TestPorts.FindForAllSeasons();
            using var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
            await File.WriteAllTextAsync(Path.Combine(fakePgDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
            var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = baseConnectPort,
                AdminPort = baseAdminPort,
                DatabasePort = dbPort,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = serverDir,
                ServerProgram = "FakeRealmHost",
                PostgresPath = fakePgDir,
                DatabasePort = dbPort,
                DatabasePassword = "test-db-password",
                SettingsFilePath = settingsPath,
                ConnectServerPort = baseConnectPort,
                AdminUrl = $"http://127.0.0.1:{baseAdminPort}",
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };

            // Point WebReadiness at a real FakeConnectServer/FakeGameServer running or let readiness observe Classic vs S6:
            // Even when S6 is stopped and ONLY Classic becomes WebReady, LaunchAsync must probe "classic", never "s6"!
            await using var game = new FakeGameServer();
            await using var connect = new FakeConnectServer(game.Port);
            var chat = RelayRoutingTests.Endpoint("ChatServer", 55980 - 10_000, 55980 - 10_000, 55980, "Bound");
            var sources = new[]
            {
                new RealmSource(HnmoSeasonInstance.SeasonSix, $"http://127.0.0.1:{baseAdminPort}", false, baseConnectPort),
                new RealmSource(HnmoSeasonInstance.SeasonNine, $"http://127.0.0.1:{baseAdminPort + 1}", false, baseConnectPort + 100),
                new RealmSource(HnmoSeasonInstance.Classic, $"http://127.0.0.1:{baseAdminPort + 3}", true, connect.Port),
            };
            var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
            catalog.Set(RelayRoutingTests.Snapshot(HnmoSeasonInstance.Classic, 10_000, chat));
            var readiness = new RealmReadiness(new SocketChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));

            var logs = new List<string>();
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), new CapturingLogger<GameLauncher>(logs))
            {
                WebReadiness = readiness,
            };

            var previousFakePgDir = Environment.GetEnvironmentVariable("FAKE_PG_DATA_DIR");
            var savedDbStart = GameLauncher.DatabaseStartTimeout;
            var savedDbStop = GameLauncher.DatabaseStopTimeout;
            var savedDbAnswer = GameLauncher.DatabaseAnswerTimeout;
            var savedServerStart = GameLauncher.ServerStartTimeout;
            var savedSecondaryStart = GameLauncher.SecondaryStartTimeout;
            var savedSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
            var savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
            GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(tempDir, "grandfather-seal");
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new Pre108ProbeResult([], []);
            GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
            GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
            Environment.SetEnvironmentVariable("FAKE_PG_DATA_DIR", Path.Combine(saveDir, "fake_db"));
            try
            {
                var launchMethod = typeof(GameLauncher).GetMethod("LaunchUnlockedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                    ?? throw new MissingMethodException(nameof(GameLauncher), "LaunchUnlockedAsync");
                using var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await ((Task)launchMethod.Invoke(launcher, [testCts.Token, false])!).ConfigureAwait(false);

                var createdDbs = File.Exists(Path.Combine(saveDir, "fake_db", "databases.txt"))
                    ? File.ReadAllText(Path.Combine(saveDir, "fake_db", "databases.txt"))
                    : string.Empty;
                var logDump = string.Join(Environment.NewLine, logs);

                Assert.Multiple(() =>
                {
                    Assert.That(launcher.Stage, Is.EqualTo(global::StartupStage.Ready), $"Classic-only launcher did not reach Ready (error: {launcher.LastError})\nLogs:\n{logDump}");
                    Assert.That(File.Exists(Path.Combine(serverDir, "s6.events.log")), Is.False, "Season 6.3 must NEVER be started in Classic-only mode.");
                    Assert.That(File.Exists(Path.Combine(serverDir, "classic.events.log")), Is.True, $"Classic must start in Classic-only mode.\nLogs:\n{logDump}");
                    Assert.That(readiness.Get(HnmoSeasonInstance.SeasonSix).WebReady, Is.False);
                    Assert.That(readiness.Get(HnmoSeasonInstance.Classic).WebReady, Is.True);
                    Assert.That(launcher.WebIssue, Is.Null, "Classic-only LaunchAsync must evaluate WebReadiness against Classic, not disabled S6.");
                    Assert.That(createdDbs, Does.Contain("hnmo"), "Shared hnmo database must still be initialized when S6 is off.");
                    Assert.That(createdDbs, Does.Contain("hnmo_classic"), "Classic database hnmo_classic must be created.");
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable("FAKE_PG_DATA_DIR", previousFakePgDir);
                GrandfatherSealStore.StoreDirectoryOverrideForTests = savedSealDir;
                GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = savedTriStateProbe;
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await launcher.StopGameOutcomeAsync(stopCts.Token).ConfigureAwait(false); } catch { }
                GameLauncher.DatabaseStartTimeout = savedDbStart;
                GameLauncher.DatabaseStopTimeout = savedDbStop;
                GameLauncher.DatabaseAnswerTimeout = savedDbAnswer;
                GameLauncher.ServerStartTimeout = savedServerStart;
                GameLauncher.SecondaryStartTimeout = savedSecondaryStart;
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    private static string LocateFakeRealmHostBuildDir()
    {
        var program = OperatingSystem.IsWindows() ? "FakeRealmHost.exe" : "FakeRealmHost";
        var tfm = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;
        var config = new DirectoryInfo(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!).Name;
        var projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        var preferred = Path.Combine(projectDir, "FakeRealmHost", "bin", config, tfm);
        if (File.Exists(Path.Combine(preferred, "FakeRealmHost.dll")) && File.Exists(Path.Combine(preferred, program)))
        {
            return preferred;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "FakeRealmHost");
            if (Directory.Exists(candidate))
            {
                foreach (var dll in Directory.GetFiles(candidate, "FakeRealmHost.dll", SearchOption.AllDirectories))
                {
                    // The obj folder has the library too, but not the program.
                    if (File.Exists(Path.Combine(Path.GetDirectoryName(dll)!, program)))
                    {
                        return Path.GetDirectoryName(dll)!;
                    }
                }
            }

            current = current.Parent;
        }

        return AppContext.BaseDirectory;
    }

    private static void CopyFakeRuntime(string fakeBuildDir, string destDir, string targetBaseName)
    {
        Directory.CreateDirectory(destDir);
        foreach (var asset in new[] { "FakeRealmHost.dll", "FakeRealmHost.deps.json", "FakeRealmHost.runtimeconfig.json" })
        {
            var src = Path.Combine(fakeBuildDir, asset);
            if (File.Exists(src))
            {
                File.Copy(src, Path.Combine(destDir, asset), overwrite: true);
            }
        }

        var exeExt = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        var srcExe = Path.Combine(fakeBuildDir, "FakeRealmHost" + exeExt);
        File.Copy(srcExe, Path.Combine(destDir, targetBaseName + exeExt), overwrite: true);
    }
}
