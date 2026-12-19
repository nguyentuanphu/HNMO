// R1 multi-realm lifecycle tests: turning Season 9 / Arena on or off never stops Season 6.3,
// self-heal backoff + stop reason summary, and per-realm status snapshots.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public class MultiRealmLifecycleTests
{
    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class LoopbackProbeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;

        private LoopbackProbeServer(TcpListener listener, int port)
        {
            this._listener = listener;
            this.Port = port;
        }

        public int Port { get; }

        public static LoopbackProbeServer Start()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            return new LoopbackProbeServer(listener, port);
        }

        public ValueTask DisposeAsync()
        {
            this._listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    [Test]
    public async Task TurningSeasonNineAndArenaOnAndOffKeepsSeasonSixRegisteredAndAnsweringAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-r1-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        Directory.CreateDirectory(Path.Combine(tempDir, "server"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            await using var s6Connect = LoopbackProbeServer.Start();
            await using var s6Game = LoopbackProbeServer.Start();

            var settings = new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = s6Connect.Port,
                AdminPort = 18995,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
            };
            HostSettingsStore.Save(settingsPath, settings);

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                PostgresPath = Path.Combine(tempDir, "postgres", "bin"),
                SettingsFilePath = settingsPath,
                ConnectServerPort = s6Connect.Port,
                AdminUrl = "http://127.0.0.1:18995",
                SeasonNineDataAvailable = false, // Prevents spawning real HNMO.Startup.exe in unit test while exercising SyncSecondaryProgramsAsync
            };

            var offsetSetting = new ProxyHeader.OffsetSetting(0, null);
            var catalog = RelayRoutingTests.Catalog(
                RelayRoutingTests.Snapshot(
                    HnmoSeasonInstance.SeasonSix,
                    0,
                    RelayRoutingTests.Endpoint("ConnectServer", s6Connect.Port, s6Connect.Port, s6Connect.Port, "Bound"),
                    RelayRoutingTests.Endpoint("GameServer", s6Game.Port, s6Game.Port, s6Game.Port, "Bound")));

            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-r1", ["google"], DateTimeOffset.UtcNow, "ok");

            async Task AssertS6StaysUpAsync(string phase)
            {
                var decision = RelayRouting.Decide(IPAddress.Loopback, s6Connect.Port, true, true, offsetSetting, catalog, _ => false);
                Assert.That(decision.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, s6Connect.Port)), $"{phase}: S6 ConnectServer must remain registered in /relay ({decision.Refusal})");
                Assert.That(decision.Realm, Is.EqualTo(HnmoSeasonInstance.SeasonSix), $"{phase}: S6 realm");
                Assert.That(await GameLauncher.IsPortOpenAsync(s6Connect.Port, CancellationToken.None).ConfigureAwait(false), Is.True, $"{phase}: S6 ConnectServer must keep answering");
                Assert.That(launcher.DownReason, Is.Null, $"{phase}: S6 must not have a down reason");
            }

            await AssertS6StaysUpAsync("initial");

            // Turn Season 9 ON
            settings.SeasonNineEnabled = true;
            HostSettingsStore.Save(settingsPath, settings);
            await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            await AssertS6StaysUpAsync("after S9 on");

            // Turn Arena ON
            settings.ArenaEnabled = true;
            HostSettingsStore.Save(settingsPath, settings);
            await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            await AssertS6StaysUpAsync("after Arena on");

            // Turn Arena OFF, then S9 OFF
            settings.ArenaEnabled = false;
            HostSettingsStore.Save(settingsPath, settings);
            await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            await AssertS6StaysUpAsync("after Arena off");

            settings.SeasonNineEnabled = false;
            HostSettingsStore.Save(settingsPath, settings);
            await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            await AssertS6StaysUpAsync("after S9 off");

            // Negative control: if S6's endpoint is unregistered (only S9 is registered, simulating the old shutdown bug),
            // the exact same /relay assertion catches the failure.
            var missingS6Catalog = RelayRoutingTests.Catalog(
                RelayRoutingTests.Snapshot(
                    HnmoSeasonInstance.SeasonNine,
                    0,
                    RelayRoutingTests.Endpoint("ConnectServer", s6Connect.Port + 100, s6Connect.Port + 100, s6Connect.Port + 100, "Bound")));
            var brokenDecision = RelayRouting.Decide(IPAddress.Loopback, s6Connect.Port, true, true, offsetSetting, missingS6Catalog, _ => false);
            Assert.That(brokenDecision.Target, Is.Null, "Negative control: cleared S6 endpoint must fail /relay resolution");

            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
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
    public void SelfHealBackoffIncreasesAndReasonSummarizesLastLogLine()
    {
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(1), Is.EqualTo(2));
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(2), Is.EqualTo(5));
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(3), Is.EqualTo(10));
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(4), Is.EqualTo(20));
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(5), Is.EqualTo(30));
        Assert.That(GameLauncher.ComputeSelfHealBackoffSeconds(9), Is.EqualTo(30));

        var reason = GameLauncher.SummarizeStopReason(["", "Server is shutting down. Stopping listener...", "  "], 0);
        Assert.That(reason, Is.EqualTo("Server is shutting down. Stopping listener..."));

        var fallback = GameLauncher.SummarizeStopReason([], 0);
        Assert.That(fallback, Is.EqualTo("process exited with code 0"));
    }

    [Test]
    public void RealmStatusSnapshotsReportAllFourRealms()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-r1-status-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = 44406,
                AdminPort = 8095,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                PostgresPath = Path.Combine(tempDir, "postgres", "bin"),
                SettingsFilePath = settingsPath,
                ConnectServerPort = 44406,
                AdminUrl = "http://127.0.0.1:8095",
                SeasonNineEnabled = true,
                ArenaEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-r1", ["google"], DateTimeOffset.UtcNow, "ok");
            var snapshots = launcher.RealmStatusSnapshots();
            var serialized = System.Text.Json.JsonSerializer.SerializeToElement(snapshots);
            var seasons = serialized.EnumerateArray().Select(e => e.GetProperty("season").GetString()).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(snapshots, Has.Count.EqualTo(4));
                Assert.That(
                    seasons,
                    Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }));
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task FourRealmIsolation_TurningStoppingOrFailingAnyRealm_KeepsOtherThreeReadyAndRoutedAsync()
    {
        var savedDeadline = RealmReadiness.StepDeadline;
        RealmReadiness.StepDeadline = TimeSpan.FromSeconds(2);
        try
        {
            await using var s6Game = FakeGameServer.Start(AllocateBridgeSafePort());
            await using var s9Game = FakeGameServer.Start(AllocateBridgeSafePort());
            await using var arenaGame = FakeGameServer.Start(AllocateBridgeSafePort());
            await using var classicGame = FakeGameServer.Start(AllocateBridgeSafePort());

            await using var s6Connect = FakeConnectServer.StartOnPort(AllocateBridgeSafePort(), s6Game.Port);
            await using var s9Connect = FakeConnectServer.StartOnPort(AllocateBridgeSafePort(), s9Game.Port);
            await using var arenaConnect = FakeConnectServer.StartOnPort(AllocateBridgeSafePort(), arenaGame.Port);
            await using var classicConnect = FakeConnectServer.StartOnPort(AllocateBridgeSafePort(), classicGame.Port);

            var enabled = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [HnmoSeasonInstance.SeasonSix] = true,
                [HnmoSeasonInstance.SeasonNine] = true,
                [HnmoSeasonInstance.Arena] = true,
                ["classic"] = true,
            };

            var connectPorts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [HnmoSeasonInstance.SeasonSix] = s6Connect.Port,
                [HnmoSeasonInstance.SeasonNine] = s9Connect.Port,
                [HnmoSeasonInstance.Arena] = arenaConnect.Port,
                ["classic"] = classicConnect.Port,
            };

            var gamePorts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [HnmoSeasonInstance.SeasonSix] = s6Game.Port,
                [HnmoSeasonInstance.SeasonNine] = s9Game.Port,
                [HnmoSeasonInstance.Arena] = arenaGame.Port,
                ["classic"] = classicGame.Port,
            };

            var pids = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [HnmoSeasonInstance.SeasonSix] = 1001,
                [HnmoSeasonInstance.SeasonNine] = 1002,
                [HnmoSeasonInstance.Arena] = 1003,
                ["classic"] = 1004,
            };

            var bridgeErrors = new Dictionary<string, string?>(StringComparer.Ordinal);
            var adminUrls = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [HnmoSeasonInstance.SeasonSix] = "http://s6.local:18095",
                [HnmoSeasonInstance.SeasonNine] = "http://s9.local:18096",
                [HnmoSeasonInstance.Arena] = "http://arena.local:18097",
                ["classic"] = "http://classic.local:18098",
            };

            using var snapshotHttp = new HttpClient(new SnapshotHandler(adminUrls, pids, connectPorts, gamePorts, bridgeErrors));
            var catalog = new RealmEndpointCatalog(
                () => enabled.Keys.Select(r => new RealmSource(r, adminUrls[r], enabled[r], connectPorts[r])).ToList(),
                snapshotHttp,
                () => "test-token");
            var offset = new ProxyHeader.OffsetSetting(10_000, null);
            var readiness = new RealmReadiness(new PlainSocketChannelFactory(), catalog, NullLogger.Instance, offset);

            void AssertReadyAndRouted(params string[] readyRealms)
            {
                foreach (var realm in readyRealms)
                {
                    var state = readiness.Get(realm);
                    Assert.That(state.WebReady, Is.True, $"{realm} should remain web-ready: {state.Reason}");
                    Assert.That(state.State, Is.EqualTo(ReadinessStates.Ready), $"{realm} state");

                    var csDecision = RelayRouting.Decide(IPAddress.Loopback, connectPorts[realm], true, true, offset, catalog, _ => false);
                    Assert.That(csDecision.Realm, Is.EqualTo(realm), $"{realm} ConnectServer routing");
                    Assert.That(csDecision.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, connectPorts[realm] + 10_000)));

                    var gsDecision = RelayRouting.Decide(IPAddress.Loopback, gamePorts[realm], true, true, offset, catalog, _ => false);
                    Assert.That(gsDecision.Realm, Is.EqualTo(realm), $"{realm} GameServer routing");
                    Assert.That(gsDecision.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, gamePorts[realm] + 10_000)));
                }
            }

            void AssertNotRouted(string realm, string expectedState)
            {
                var state = readiness.Get(realm);
                Assert.That(state.WebReady, Is.False, $"{realm} should not be web-ready");
                Assert.That(state.State, Is.EqualTo(expectedState), $"{realm} state");
                if (expectedState == ReadinessStates.Off)
                {
                    Assert.That(RelayRouting.Decide(IPAddress.Loopback, connectPorts[realm], true, true, offset, catalog, _ => false).Target, Is.Null);
                    Assert.That(RelayRouting.Decide(IPAddress.Loopback, gamePorts[realm], true, true, offset, catalog, _ => false).Target, Is.Null);
                }
            }

            // 1) All 4 realms (s6, s9, arena, classic) ready and registered in RelayRouting simultaneously.
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, "classic");

            // 2) Turn Classic OFF -> s6, s9, arena remain ready and routed.
            enabled["classic"] = false;
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertNotRouted("classic", ReadinessStates.Off);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena);

            // 3) Re-enable Classic, turn Arena OFF -> s6, s9, classic remain ready and routed.
            enabled["classic"] = true;
            enabled[HnmoSeasonInstance.Arena] = false;
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertNotRouted(HnmoSeasonInstance.Arena, ReadinessStates.Off);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, "classic");

            // 4) Re-enable Arena, fail Season 9 GameServer -> only s9 degrades while s6, arena, classic remain ready and routed.
            enabled[HnmoSeasonInstance.Arena] = true;
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            await s9Game.DisposeAsync().ConfigureAwait(false);
            bridgeErrors[HnmoSeasonInstance.SeasonNine] = "bind 127.0.0.1 failed: simulated s9 outage";
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertNotRouted(HnmoSeasonInstance.SeasonNine, ReadinessStates.Degraded);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Arena, "classic");

            // 5) Restore Season 9, fail Season 6.3 GameServer -> s9, arena, classic remain ready and routed.
            bridgeErrors.Remove(HnmoSeasonInstance.SeasonNine);
            await using var s9GameRecovered = FakeGameServer.Start(s9Game.Port);
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, "classic");

            await s6Game.DisposeAsync().ConfigureAwait(false);
            bridgeErrors[HnmoSeasonInstance.SeasonSix] = "bind 127.0.0.1 failed: simulated s6 outage";
            await readiness.ProbeAllAsync(CancellationToken.None).ConfigureAwait(false);
            AssertNotRouted(HnmoSeasonInstance.SeasonSix, ReadinessStates.Degraded);
            AssertReadyAndRouted(HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, "classic");
        }
        finally
        {
            RealmReadiness.StepDeadline = savedDeadline;
        }
    }

    private sealed class SnapshotHandler(
        Dictionary<string, string> adminUrls,
        Dictionary<string, int> pids,
        Dictionary<string, int> connectPorts,
        Dictionary<string, int> gamePorts,
        Dictionary<string, string?> bridgeErrors) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var host = $"{request.RequestUri!.Scheme}://{request.RequestUri.Host}:{request.RequestUri.Port}";
            var match = adminUrls.FirstOrDefault(kv => string.Equals(kv.Value, host, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(match.Key))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            var realm = match.Key;
            var err = bridgeErrors.GetValueOrDefault(realm);
            var bridgeState = err is null ? "Bound" : "Retrying";
            var payload = new
            {
                realm,
                processId = pids[realm],
                processStartedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc),
                bridgePortOffset = 10_000,
                bridgePortOffsetError = (string?)null,
                endpoints = new[]
                {
                    new
                    {
                        role = "ConnectServer",
                        serverId = (int?)0,
                        clientVariant = realm,
                        primaryBindAddress = "0.0.0.0",
                        primaryPort = connectPorts[realm],
                        primaryState = "Bound",
                        advertisedHost = "127.0.0.1",
                        advertisedPort = connectPorts[realm],
                        bridgeBindAddress = "127.0.0.1",
                        bridgePort = connectPorts[realm] + 10_000,
                        bridgeState = "Bound",
                        bridgeError = (string?)null,
                        bridgeAttempts = 1,
                        bridgeBoundUtc = (DateTime?)DateTime.UtcNow,
                    },
                    new
                    {
                        role = "GameServer",
                        serverId = (int?)0,
                        clientVariant = realm,
                        primaryBindAddress = "0.0.0.0",
                        primaryPort = gamePorts[realm],
                        primaryState = "Bound",
                        advertisedHost = "127.0.0.1",
                        advertisedPort = gamePorts[realm],
                        bridgeBindAddress = "127.0.0.1",
                        bridgePort = gamePorts[realm] + 10_000,
                        bridgeState,
                        bridgeError = err,
                        bridgeAttempts = 1,
                        bridgeBoundUtc = (DateTime?)DateTime.UtcNow,
                    },
                },
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class PlainSocketChannelFactory : IRelayChannelFactory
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
            public Task SendAsync(byte[] packet, CancellationToken cancellationToken) =>
                client.GetStream().WriteAsync(packet, cancellationToken).AsTask();

            public Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken) =>
                ReadPacketAsync(client.GetStream(), cancellationToken);

            public ValueTask DisposeAsync()
            {
                client.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static async Task<byte[]?> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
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

    private static async Task<bool> ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private abstract class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        protected FakeServer(int port)
        {
            this._listener = new TcpListener(IPAddress.Loopback, port);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._loop = Task.Run(this.AcceptLoopAsync);
        }

        public int Port { get; }

        public async ValueTask DisposeAsync()
        {
            if (this._stop.IsCancellationRequested)
            {
                return;
            }

            this._stop.Cancel();
            this._listener.Stop();
            try
            {
                await this._loop.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        protected abstract Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken);

        private async Task AcceptLoopAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._stop.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await this.ServeAsync(client.GetStream(), this._stop.Token).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                        }
                    }
                });
            }
        }
    }

    private sealed class FakeGameServer(int port) : FakeServer(port)
    {
        public static FakeGameServer Start(int port = 0) => new(port);

        protected override async Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(new byte[] { 0xC1, 0x0C, 0xF1, 0x00, 0x01, 0x00, 0x01, 0x31, 0x30, 0x34, 0x30, 0x34 }, cancellationToken).ConfigureAwait(false);
            await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    private static int AllocateBridgeSafePort()
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var port = Random.Shared.Next(24_000, 44_000);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
            }
        }

        throw new InvalidOperationException("Could not allocate a low test port with room for bridge offset.");
    }

    private sealed class FakeConnectServer(int port, int[] gamePorts) : FakeServer(port)
    {
        public static FakeConnectServer Start(params int[] gamePorts) => new(0, gamePorts);

        public static FakeConnectServer StartOnPort(int port, params int[] gamePorts) => new(port, gamePorts);

        protected override async Task ServeAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(new byte[] { 0xC1, 0x04, 0x00, 0x01 }, cancellationToken).ConfigureAwait(false);
            while (await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false) is { } packet)
            {
                if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x06)
                {
                    var list = new byte[7 + (gamePorts.Length * 4)];
                    list[0] = 0xC2;
                    list[1] = (byte)(list.Length >> 8);
                    list[2] = (byte)list.Length;
                    list[3] = 0xF4;
                    list[4] = 0x06;
                    list[6] = (byte)gamePorts.Length;
                    for (var i = 0; i < gamePorts.Length; i++)
                    {
                        list[7 + (i * 4)] = (byte)i;
                    }

                    await stream.WriteAsync(list, cancellationToken).ConfigureAwait(false);
                }
                else if (packet[0] == 0xC1 && packet[2] == 0xF4 && packet[3] == 0x03)
                {
                    var id = packet[4] | (packet[5] << 8);
                    var info = new byte[22];
                    info[0] = 0xC1;
                    info[1] = 22;
                    info[2] = 0xF4;
                    info[3] = 0x03;
                    Encoding.ASCII.GetBytes("127.0.0.1").CopyTo(info, 4);
                    info[20] = (byte)gamePorts[id];
                    info[21] = (byte)(gamePorts[id] >> 8);
                    await stream.WriteAsync(info, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
