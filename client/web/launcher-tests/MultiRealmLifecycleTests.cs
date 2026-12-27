// R1 multi-realm lifecycle tests: turning Season 9 / Arena on or off never stops Season 6.3,
// self-heal backoff + stop reason summary, and per-realm status snapshots.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public class MultiRealmLifecycleTests
{
    private TimeSpan _savedSyncWait;
    private TimeSpan _savedGracefulShutdownTimeout;
    private TimeSpan _savedProcessKillWaitTimeout;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;
    private string? _savedSealStoreDir;
    private Func<string, HNMO.Interfaces.Pre108ProbeResult>? _savedTriStateProbe;
    private string? _sealDir;

    /// <summary>On a busy computer a start takes longer than the 15 seconds after which the launcher answers "accepted".</summary>
    [SetUp]
    public void WaitLongerForAStart()
    {
        this._savedSyncWait = GameLauncher.ControlSyncWaitTimeout;
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        this._savedSealStoreDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;

        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(120);
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);

        this._sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-seal-multi-{Guid.NewGuid():N}");
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._sealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
    }

    /// <summary>Sets the usual wait again.</summary>
    [TearDown]
    public void WaitAsUsual()
    {
        GameLauncher.ControlSyncWaitTimeout = this._savedSyncWait;
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealStoreDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
        if (this._sealDir is { Length: > 0 } && Directory.Exists(this._sealDir))
        {
            try { Directory.Delete(this._sealDir, recursive: true); } catch { }
        }
    }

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
                ClassicEnabled = false,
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
                ClassicEnabled = false,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-r1", ["google"], DateTimeOffset.UtcNow, "ok");
            var snapshots = launcher.RealmStatusSnapshots()
                .Select(item => System.Text.Json.JsonSerializer.SerializeToElement(item))
                .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
            Assert.That(snapshots.Keys, Is.EqualTo(new[]
            {
                HnmoSeasonInstance.SeasonSix,
                HnmoSeasonInstance.SeasonNine,
                HnmoSeasonInstance.Arena,
                HnmoSeasonInstance.Classic,
            }));
            Assert.Multiple(() =>
            {
                Assert.That(snapshots[HnmoSeasonInstance.SeasonSix].GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(snapshots[HnmoSeasonInstance.SeasonSix].GetProperty("connectServerPort").GetInt32(), Is.EqualTo(44406));
                Assert.That(snapshots[HnmoSeasonInstance.SeasonNine].GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(snapshots[HnmoSeasonInstance.SeasonNine].GetProperty("connectServerPort").GetInt32(), Is.EqualTo(44506));
                Assert.That(snapshots[HnmoSeasonInstance.Arena].GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(snapshots[HnmoSeasonInstance.Arena].GetProperty("state").GetString(), Is.EqualTo("off"));
                Assert.That(snapshots[HnmoSeasonInstance.Classic].GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(snapshots[HnmoSeasonInstance.Classic].GetProperty("state").GetString(), Is.EqualTo("off"));
                Assert.That(snapshots[HnmoSeasonInstance.Classic].GetProperty("connectServerPort").GetInt32(), Is.EqualTo(44706));
            });

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = 44406,
                AdminPort = 8095,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
            var updated = launcher.RealmStatusSnapshots()
                .Select(item => System.Text.Json.JsonSerializer.SerializeToElement(item))
                .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
            Assert.That(updated[HnmoSeasonInstance.Classic].GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(updated[HnmoSeasonInstance.Classic].GetProperty("state").GetString(), Is.EqualTo("stopped"));
            Assert.That(updated[HnmoSeasonInstance.Classic].GetProperty("connectServerPort").GetInt32(), Is.EqualTo(44706));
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
    public async Task I264_RestartRealmAndGracefulShutdown_DoNotDeadlockOnNestedLock_AcrossClassicAndSiblingsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i264-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "save"));
        Directory.CreateDirectory(Path.Combine(tempDir, "server"));
        var settingsPath = Path.Combine(tempDir, "save", HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = 44406,
                AdminPort = 18995,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = Path.Combine(tempDir, "save"),
                ServerPath = Path.Combine(tempDir, "server"),
                PostgresPath = Path.Combine(tempDir, "missing-pg", "bin"),
                SettingsFilePath = settingsPath,
                ConnectServerPort = 44406,
                AdminUrl = "http://127.0.0.1:18995",
                SeasonSixEnabled = true,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };

            // 1. Pre-fix bug (nested lock): RestartRealmAsync("s6") holds _lifecycleLock and calls EnsureDatabaseRunningAsync(),
            // which deadlocks on _lifecycleLock.WaitAsync() until canceled instead of entering EnsureDatabaseRunningUnlockedAsync().
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            Exception? caught = null;
            try
            {
                await launcher.RestartRealmAsync(HnmoSeasonInstance.SeasonSix, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                caught = ex;
            }

            Assert.That(caught, Is.Not.TypeOf<OperationCanceledException>(), "RestartRealmAsync(s6) must not deadlock waiting on its own _lifecycleLock");

            // 2. Graceful shutdown helper must exist for S6 alongside secondary shutdown.
            var s6ShutdownMethod = typeof(GameLauncher).GetMethod("StopPrimaryUnlockedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var gracefulHelper = typeof(GameLauncher).GetMethod("StopProcessGracefullyAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.That(s6ShutdownMethod, Is.Not.Null, "Season 6.3 primary stop/restart must route through StopPrimaryUnlockedAsync");
            Assert.That(gracefulHelper, Is.Not.Null, "All realms must stop gracefully via StopProcessGracefullyAsync (/api/internal/shutdown)");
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

    [Test]
    public async Task I264_ControlStartAndRestartEndpoints_ReportRealFailureInsteadOfBlindOkAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i264-http-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        var webRoot = Path.Combine(tempDir, "public");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(Path.Combine(tempDir, "server"));
        await File.WriteAllTextAsync(Path.Combine(tempDir, "server", "HNMO.Startup.dll"), string.Empty).ConfigureAwait(false);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            await using var occupiedClassicPort = LoopbackProbeServer.Start();
            var basePort = occupiedClassicPort.Port - HnmoSeasonInstance.ClassicPortOffset;

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = basePort,
                AdminPort = 18995,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = Path.Combine(tempDir, "server"),
                PostgresPath = Path.Combine(tempDir, "missing-pg", "bin"),
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-host-token",
                ConnectServerPort = basePort,
                AdminUrl = "http://127.0.0.1:18995",
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                SeasonNineDataAvailable = false,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };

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

            // Failing preflight (occupied port) must return non-OK with status="failed" and explicit error key.
            using var classicStartResp = await client.PostAsync("/api/control/realms/classic/start", null).ConfigureAwait(false);
            var classicBody = await classicStartResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = System.Text.Json.JsonDocument.Parse(classicBody);
            Assert.Multiple(() =>
            {
                Assert.That(classicStartResp.IsSuccessStatusCode, Is.False, classicBody);
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False, classicBody);
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("failed"), classicBody);
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("portInUse"), classicBody);
            });

            // When starting S9 without Data_S9 fails, preflight returns non-OK with status="failed" and s9DataMissing.
            using var s9RestartResp = await client.PostAsync("/api/control/realms/s9/restart", null).ConfigureAwait(false);
            var s9Body = await s9RestartResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var s9Doc = System.Text.Json.JsonDocument.Parse(s9Body);
            Assert.Multiple(() =>
            {
                Assert.That(s9RestartResp.IsSuccessStatusCode, Is.False, s9Body);
                Assert.That(s9Doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("failed"), s9Body);
                Assert.That(s9Doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"), s9Body);
            });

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
    /// i264 real-process lifecycle proof across all four realms (S6.3, S9, Arena, Classic):
    /// repeated per-realm restart preserves sibling PIDs, waits for delayed save + old PID exit
    /// before starting replacement, keeps PG up while siblings run, enforces fail-closed graceful stop,
    /// honors save-restore markers, checks PG readiness &amp; pg_ctl stop errors, and guards stale generation Exited callbacks.
    /// </summary>
    [Test]
    public async Task RealProcessMultiRealmLifecycle_AllFourRealms_RepeatedRestartSaveOrderPgAndChaosAsync()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-i264-real-").FullName;
        var hostBinDir = EnsureFakeProcessHostBuilt();
        try
        {
            var serverDir = Path.Combine(tempDir, "server");
            var pgDir = Path.Combine(tempDir, "pg", "bin");
            var saveDir = Path.Combine(tempDir, "save");
            var dbDir = Path.Combine(saveDir, "database");
            var webRoot = Path.Combine(tempDir, "wwwroot");
            var webContentDir = Path.Combine(tempDir, "web");
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(pgDir);
            Directory.CreateDirectory(dbDir);
            Directory.CreateDirectory(webRoot);
            Directory.CreateDirectory(webContentDir);

            CopyFakeHostAs(hostBinDir, serverDir, "FakeRealmHost");
            CopyFakeHostAs(hostBinDir, pgDir, "pg_ctl");
            CopyFakeHostAs(hostBinDir, pgDir, "psql");

            await File.WriteAllTextAsync(Path.Combine(dbDir, "PG_VERSION"), "16").ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(dbDir, "postmaster.pid"), "99999").ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(dbDir, "pg_running.flag"), "1").ConfigureAwait(false);

            var (baseConnectPort, baseAdminPort, dbPort) = TestPorts.FindForAllSeasons();
            using var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
            using (var ctrlClient = new TcpClient())
            {
                ctrlClient.Connect(IPAddress.Loopback, dbController.ControlPort);
                var bytes = Encoding.ASCII.GetBytes("START\n");
                ctrlClient.GetStream().Write(bytes, 0, bytes.Length);
                ctrlClient.GetStream().Flush();
                var ack = new byte[8];
                _ = ctrlClient.GetStream().Read(ack, 0, ack.Length);
            }

            await File.WriteAllTextAsync(Path.Combine(dbDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(serverDir, "connect-base-port.txt"), baseConnectPort.ToString()).ConfigureAwait(false);

            var settingsPath = Path.Combine(saveDir, "HostSettings.json");
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                ConnectServerPort = baseConnectPort,
                AdminPort = baseAdminPort,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = serverDir,
                ServerProgram = "FakeRealmHost",
                PostgresPath = pgDir,
                SettingsFilePath = settingsPath,
                HostSetupToken = "i264-host-token",
                ConnectServerPort = baseConnectPort,
                DatabasePort = dbPort,
                AdminUrl = $"http://127.0.0.1:{baseAdminPort}",
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                SeasonNineDataAvailable = true,
            };

            var launcher = new GameLauncher(options, webContentDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var eventsLogPath = Path.Combine(serverDir, "events.log");
            static bool SnapshotRunning(GameLauncher l, string season)
                => l.RealmStatusSnapshots()
                    .Select(item => JsonSerializer.SerializeToElement(item))
                    .Single(el => string.Equals(el.GetProperty("season").GetString(), season, StringComparison.OrdinalIgnoreCase))
                    .GetProperty("running").GetBoolean();
            static int CountStarted(string eventsPath, string season)
            {
                if (!File.Exists(eventsPath))
                {
                    return 0;
                }

                var prefix = $"started|{season}|";
                return ReadEventLines(eventsPath).Count(line => line.StartsWith(prefix, StringComparison.Ordinal));
            }
            static string[] ReadEventLines(string eventsPath)
            {
                if (!File.Exists(eventsPath))
                {
                    return [];
                }

                for (var attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        using var fs = new FileStream(eventsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var sr = new StreamReader(fs);
                        return sr.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(10);
                    }
                }

                return [];
            }
            static async Task<int> WaitForStartedPidAsync(string eventsPath, string season, int minOccurrences = 1)
            {
                var prefix = $"started|{season}|";
                var deadline = DateTime.UtcNow.AddSeconds(15);
                while (DateTime.UtcNow < deadline)
                {
                    var lines = ReadEventLines(eventsPath);
                    var matches = lines.Where(line => line.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                    if (matches.Length >= minOccurrences)
                    {
                        return int.Parse(matches[^1][prefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
                    }

                    await Task.Delay(50).ConfigureAwait(false);
                }

                throw new TimeoutException($"Timed out waiting for {minOccurrences} '{prefix}' markers in {eventsPath}. Contents:\n{string.Join('\n', ReadEventLines(eventsPath))}");
            }
            static int LatestStartedPid(string eventsPath, string season)
            {
                var prefix = $"started|{season}|";
                var match = ReadEventLines(eventsPath).LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"No started marker for {season} in {eventsPath}");
                return int.Parse(match[prefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
            }

            try
            {
                // 1. Start all 4 realms (S6.3, S9, Arena, Classic) cleanly via StartGameOutcomeAsync.
                var startResult = await launcher.StartGameOutcomeAsync().ConfigureAwait(false);
                Assert.That(startResult.State, Is.EqualTo(RealmOperationState.Done), startResult.MessageEn);

                var s6Pid = await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
                var s9Pid = await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
                var arenaPid = await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Arena).ConfigureAwait(false);
                var classicPid = await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Classic).ConfigureAwait(false);
                Assert.That(new[] { s6Pid, s9Pid, arenaPid, classicPid }.Distinct().Count(), Is.EqualTo(4));
                Assert.That(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }.All(s => SnapshotRunning(launcher, s)), Is.True);

                // 2. Inject a 300ms save delay on Classic, then repeat RestartRealmOutcomeAsync across all 4 realms!
                await File.WriteAllTextAsync(Path.Combine(serverDir, "save-delay-classic.flag"), "300").ConfigureAwait(false);
                foreach (var realm in new[] { HnmoSeasonInstance.Classic, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.SeasonSix })
                {
                    var beforeOthers = new Dictionary<string, int>
                    {
                        [HnmoSeasonInstance.SeasonSix] = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.SeasonSix),
                        [HnmoSeasonInstance.SeasonNine] = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.SeasonNine),
                        [HnmoSeasonInstance.Arena] = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.Arena),
                        [HnmoSeasonInstance.Classic] = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.Classic),
                    };

                    var baseCount = CountStarted(eventsLogPath, realm);
                    var restart1 = await launcher.RestartRealmOutcomeAsync(realm).ConfigureAwait(false);
                    Assert.That(restart1.State, Is.EqualTo(RealmOperationState.Done), $"{realm} restart #1 failed: {restart1.MessageEn}");
                    var after1 = await WaitForStartedPidAsync(eventsLogPath, realm, baseCount + 1).ConfigureAwait(false);
                    var restart2 = await launcher.RestartRealmOutcomeAsync(realm).ConfigureAwait(false);
                    Assert.That(restart2.State, Is.EqualTo(RealmOperationState.Done), $"{realm} restart #2 failed: {restart2.MessageEn}");
                    var after2 = await WaitForStartedPidAsync(eventsLogPath, realm, baseCount + 2).ConfigureAwait(false);

                    Assert.Multiple(() =>
                    {
                        Assert.That(after1, Is.Not.EqualTo(beforeOthers[realm]), $"{realm} PID must rotate on restart #1.");
                        Assert.That(after2, Is.Not.EqualTo(after1), $"{realm} PID must rotate on restart #2.");
                        Assert.That(File.Exists(Path.Combine(dbDir, "pg_running.flag")), Is.True, $"PostgreSQL must stay up while restarting {realm}.");
                        foreach (var sibling in beforeOthers.Keys.Where(k => k != realm))
                        {
                            Assert.That(LatestStartedPid(eventsLogPath, sibling), Is.EqualTo(beforeOthers[sibling]), $"Sibling {sibling} PID changed when restarting {realm}.");
                            Assert.That(SnapshotRunning(launcher, sibling), Is.True, $"Sibling {sibling} must remain running when restarting {realm}.");
                        }
                    });
                }

                // Verify save proof: events.log shows saved|classic|{oldPid} strictly BEFORE started|classic|{newPid}!
                var events = ReadEventLines(eventsLogPath);
                var oldClassicSaveIdx = Array.FindIndex(events, l => l == $"saved|classic|{classicPid}");
                Assert.That(oldClassicSaveIdx, Is.GreaterThanOrEqualTo(0), "Old Classic process must have written saved marker.");
                var nextClassicStartIdx = Array.FindIndex(events, oldClassicSaveIdx + 1, l => l.StartsWith("started|classic|", StringComparison.Ordinal));
                Assert.That(nextClassicStartIdx, Is.GreaterThan(oldClassicSaveIdx), "Replacement Classic process must only start AFTER old Classic saved & exited.");

                // Every one of these stops told the server that it starts again, so that the folder keeps its place on the computer.
                foreach (var saved in events.Where(l => l.StartsWith("saved|", StringComparison.Ordinal)))
                {
                    Assert.That(events, Does.Contain("again|" + saved["saved|".Length..]));
                }

                // 3. Stopping a single realm keeps PG up; if PG crashed externally while siblings stay up, starting a realm recovers PG via DatabaseRunningAsync!
                var arenaCountBeforeStop = CountStarted(eventsLogPath, HnmoSeasonInstance.Arena);
                var stoppedArenaPid = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.Arena);
                var stopArena = await launcher.StopRealmOutcomeAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
                Assert.That(ReadEventLines(eventsLogPath), Does.Contain($"saved|arena|{stoppedArenaPid}").And.Not.Contain($"again|arena|{stoppedArenaPid}"), "a real stop gives the place back");
                Assert.That(stopArena.State, Is.EqualTo(RealmOperationState.Done), stopArena.MessageEn);
                Assert.That(File.Exists(Path.Combine(dbDir, "pg_running.flag")), Is.True, "Stopping Arena must NOT stop PG while S6/S9/Classic run.");

                File.Delete(Path.Combine(dbDir, "pg_running.flag"));
                var startArenaAfterPgDrop = await launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
                Assert.That(startArenaAfterPgDrop.State, Is.EqualTo(RealmOperationState.Done), startArenaAfterPgDrop.MessageEn);
                Assert.That(File.Exists(Path.Combine(dbDir, "pg_running.flag")), Is.True, "StartRealm must check DatabaseRunningAsync and bring PG back up when down.");
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Arena, arenaCountBeforeStop + 1).ConfigureAwait(false);

                // 4. IsSaveRestorePending blocks RestartRealmOutcomeAsync for Classic (returns saveRestorePending).
                var pendingUpdateDir = Path.Combine(saveDir, "updates", "9.9.9");
                var versionJsonPath = Path.Combine(tempDir, "version.json");
                const string fromVersion = "1.0.8";
                await File.WriteAllTextAsync(versionJsonPath, $$"""{"version":"{{fromVersion}}"}""").ConfigureAwait(false);
                Directory.CreateDirectory(pendingUpdateDir);
                await File.WriteAllTextAsync(
                    Path.Combine(pendingUpdateDir, "plan.json"),
                    JsonSerializer.Serialize(new UpdatePlan(tempDir, fromVersion, "9.9.9", pendingUpdateDir, Path.Combine(pendingUpdateDir, "backup"), [], [], "backup.zip", 8080, baseAdminPort))).ConfigureAwait(false);
                UpdateApplier.WriteVerifyMarker(
                    pendingUpdateDir,
                    new UpdateApplier.VerifyMarker(1, Environment.ProcessId, fromVersion, "9.9.9", Started: true, Confirmed: false, FilesBack: true, SaveBack: false));
                try
                {
                    var blockedRestart = await launcher.RestartRealmOutcomeAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);
                    Assert.Multiple(() =>
                    {
                        Assert.That(blockedRestart.State, Is.EqualTo(RealmOperationState.Failed));
                        Assert.That(blockedRestart.MessageKey, Is.EqualTo("saveRestorePending"));
                    });
                }
                finally
                {
                    File.Delete(versionJsonPath);
                    Directory.Delete(Path.Combine(saveDir, "updates"), recursive: true);
                }

                // 5. Failed graceful shutdown (HTTP 500) aborts Classic restart & RestartGameOutcomeAsync cleanly without spawning replacement or losing S9 sibling.
                var prevGracefulSave = GameLauncher.GracefulSaveTimeout;
                GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(3);
                var failSaveFlag = Path.Combine(serverDir, "fail-shutdown-classic.flag");
                await File.WriteAllTextAsync(failSaveFlag, "1").ConfigureAwait(false);
                var preFailClassicPid = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.Classic);
                var preFailS9Pid = LatestStartedPid(eventsLogPath, HnmoSeasonInstance.SeasonNine);
                try
                {
                    var failedClassicRestart = await launcher.RestartRealmOutcomeAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);
                    Assert.Multiple(() =>
                    {
                        Assert.That(failedClassicRestart.State, Is.EqualTo(RealmOperationState.Failed));
                        Assert.That(failedClassicRestart.MessageKey, Is.EqualTo("gracefulStopFailed"));
                        Assert.That(LatestStartedPid(eventsLogPath, HnmoSeasonInstance.Classic), Is.EqualTo(preFailClassicPid), "Must NOT start replacement Classic when graceful save failed.");
                        Assert.That(LatestStartedPid(eventsLogPath, HnmoSeasonInstance.SeasonNine), Is.EqualTo(preFailS9Pid));
                        Assert.That(SnapshotRunning(launcher, HnmoSeasonInstance.Classic), Is.False, "Failed save kill must exit old process and clear handle.");
                        Assert.That(SnapshotRunning(launcher, HnmoSeasonInstance.SeasonNine), Is.True);
                    });

                    // Restore Classic, inject fail-shutdown on S9, and verify RestartGameOutcomeAsync reports gracefulStopFailed without spawning new S9.
                    File.Delete(failSaveFlag);
                    var classicRecover = await launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);
                    Assert.That(classicRecover.State, Is.EqualTo(RealmOperationState.Done), classicRecover.MessageEn);
                    var failS9Flag = Path.Combine(serverDir, "fail-shutdown-s9.flag");
                    await File.WriteAllTextAsync(failS9Flag, "1").ConfigureAwait(false);
                    try
                    {
                        var failedAllRestart = await launcher.RestartGameOutcomeAsync().ConfigureAwait(false);
                        Assert.Multiple(() =>
                        {
                            Assert.That(failedAllRestart.State, Is.EqualTo(RealmOperationState.Failed));
                            Assert.That(failedAllRestart.MessageKey, Is.EqualTo("gracefulStopFailed"));
                            Assert.That(LatestStartedPid(eventsLogPath, HnmoSeasonInstance.SeasonNine), Is.EqualTo(preFailS9Pid));
                        });
                    }
                    finally
                    {
                        if (File.Exists(failS9Flag))
                        {
                            File.Delete(failS9Flag);
                        }
                    }

                    // Bring all 4 realms cleanly back online before step 6 HTTP concurrency tests.
                    var bringBack = await launcher.StartGameOutcomeAsync().ConfigureAwait(false);
                    Assert.That(bringBack.State, Is.EqualTo(RealmOperationState.Done), bringBack.MessageEn);
                }
                finally
                {
                    GameLauncher.GracefulSaveTimeout = prevGracefulSave;
                    if (File.Exists(failSaveFlag))
                    {
                        File.Delete(failSaveFlag);
                    }
                }

                // 6. ControlEndpoints concurrency: double-click Classic restart + continuous RestartGameWithResultAsync lock + StopGameAsync pg_ctl stop failure.
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddHttpClient();
                builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));
                await using var app = builder.Build();
                app.UseRateLimiter();
                ControlEndpoints.Map(app, launcher, null, options, webContentDir, webRoot, new HttpClient(), NullLogger.Instance);
                await app.StartAsync().ConfigureAwait(false);

                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "i264-host-token");

                var classicPreHttpCount = CountStarted(eventsLogPath, HnmoSeasonInstance.Classic);
                var doubleClickTasks = new[]
                {
                    client.PostAsync("/api/control/realms/classic/restart", null),
                    client.PostAsync("/api/control/realms/classic/restart", null),
                };
                var responses = await Task.WhenAll(doubleClickTasks).ConfigureAwait(false);
                var statusCodes = responses.Select(r => (int)r.StatusCode).ToArray();
                var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync())).ConfigureAwait(false);
                Assert.That(statusCodes.Count(s => s is 200 or 202), Is.EqualTo(1), $"Double-click should produce one 200/202 winner and one 409 conflict, got [{string.Join(", ", statusCodes)}] ({string.Join(" | ", bodies)})");
                Assert.That(statusCodes.Count(s => s == 409), Is.EqualTo(1));

                var acceptedIdx = Array.FindIndex(statusCodes, s => s is 200 or 202);
                using var opDoc = System.Text.Json.JsonDocument.Parse(bodies[acceptedIdx]);
                var opId = opDoc.RootElement.GetProperty("operationId").GetString()!;
                var expectedInitial = statusCodes[acceptedIdx] == 202 ? "accepted" : "done";
                Assert.That(opDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo(expectedInitial));

                // Poll operationId until "done".
                var deadline = DateTime.UtcNow.AddSeconds(30);
                string? finalStatus = null;
                while (DateTime.UtcNow < deadline)
                {
                    var pollJson = await client.GetStringAsync($"/api/control/operations/{opId}").ConfigureAwait(false);
                    using var pollDoc = System.Text.Json.JsonDocument.Parse(pollJson);
                    finalStatus = pollDoc.RootElement.GetProperty("status").GetString();
                    if (finalStatus is "done" or "failed")
                    {
                        Assert.That(finalStatus, Is.EqualTo("done"), pollJson);
                        break;
                    }

                    await Task.Delay(50).ConfigureAwait(false);
                }

                Assert.That(finalStatus, Is.EqualTo("done"));
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Classic, classicPreHttpCount + 1).ConfigureAwait(false);

                // Concurrent RestartGameOutcomeAsync + RestartRealmOutcomeAsync("classic"): host restart wins cleanly
                // while overlapping Classic restart is either serialized cleanly or rejected with operationInProgress (409),
                // and a follow-up Classic restart immediately succeeds without leaked locks.
                var classicPreConcurrentCount = CountStarted(eventsLogPath, HnmoSeasonInstance.Classic);
                var s9PreConcurrentCount = CountStarted(eventsLogPath, HnmoSeasonInstance.SeasonNine);
                var arenaPreConcurrentCount = CountStarted(eventsLogPath, HnmoSeasonInstance.Arena);
                var s6PreConcurrentCount = CountStarted(eventsLogPath, HnmoSeasonInstance.SeasonSix);
                var fullRestartTask = launcher.RestartGameOutcomeAsync();
                var realmRestartTask = launcher.RestartRealmOutcomeAsync(HnmoSeasonInstance.Classic);
                var concurrentResults = await Task.WhenAll(fullRestartTask, realmRestartTask).ConfigureAwait(false);
                var hostResult = concurrentResults[0];
                var realmResult = concurrentResults[1];
                Assert.Multiple(() =>
                {
                    Assert.That(hostResult.State, Is.EqualTo(RealmOperationState.Done), hostResult.MessageEn);
                    Assert.That(
                        realmResult.State == RealmOperationState.Done || realmResult.MessageKey == "operationInProgress",
                        Is.True,
                        $"Unexpected overlapping Classic restart outcome: {realmResult.State} ({realmResult.MessageKey}: {realmResult.MessageEn})");
                });
                var expectedClassicStarts = classicPreConcurrentCount + (realmResult.State == RealmOperationState.Done ? 2 : 1);
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.SeasonSix, s6PreConcurrentCount + 1).ConfigureAwait(false);
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.SeasonNine, s9PreConcurrentCount + 1).ConfigureAwait(false);
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Arena, arenaPreConcurrentCount + 1).ConfigureAwait(false);
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Classic, expectedClassicStarts).ConfigureAwait(false);

                var postConcurrentClassicRestart = await launcher.RestartRealmOutcomeAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);
                Assert.That(postConcurrentClassicRestart.State, Is.EqualTo(RealmOperationState.Done), postConcurrentClassicRestart.MessageEn);
                await WaitForStartedPidAsync(eventsLogPath, HnmoSeasonInstance.Classic, expectedClassicStarts + 1).ConfigureAwait(false);
                Assert.That(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }.All(s => SnapshotRunning(launcher, s)), Is.True);

                // StopAll checks pg_ctl stop failure properly (returns failed instead of falsely reporting stopped).
                var failPgStop = Path.Combine(dbDir, "fail_pg_stop.flag");
                await File.WriteAllTextAsync(failPgStop, "1").ConfigureAwait(false);
                var stopWithBadPgStop = await launcher.StopGameOutcomeAsync().ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(stopWithBadPgStop.State, Is.EqualTo(RealmOperationState.Failed));
                    Assert.That(stopWithBadPgStop.MessageKey, Is.EqualTo("gracefulStopFailed"));
                });
                File.Delete(failPgStop);
                var stopAfterCleanPg = await launcher.StopGameOutcomeAsync().ConfigureAwait(false);
                Assert.That(stopAfterCleanPg.State, Is.EqualTo(RealmOperationState.Done), stopAfterCleanPg.MessageEn);

                // 7. Stop during StartGame aborts cleanly with zero orphan processes left alive.
                await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
                await File.WriteAllTextAsync(Path.Combine(serverDir, "slow-start-classic.flag"), "600").ConfigureAwait(false);
                var slowLauncher = new GameLauncher(options, webContentDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
                {
                    OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
                };
                using var startCts = new CancellationTokenSource();
                var startInFlight = slowLauncher.StartGameOutcomeAsync(startCts.Token);
                await Task.Delay(150).ConfigureAwait(false);
                await slowLauncher.StopGameOutcomeAsync(CancellationToken.None).ConfigureAwait(false);
                var stopDuringStart = await startInFlight.ConfigureAwait(false);
                Assert.That(stopDuringStart.State is RealmOperationState.Done or RealmOperationState.Failed, Is.True);
                Assert.That(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }.Any(s => SnapshotRunning(slowLauncher, s)), Is.False, "No realm process may remain running after Stop during Start.");

                await app.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await launcher.StopAsync(stopCts.Token).ConfigureAwait(false);
                }
                catch
                {
                }

                try { dbController.Dispose(); } catch { }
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

    private static string EnsureFakeProcessHostBuilt()
    {
        var outDir = Path.Combine(Path.GetTempPath(), "hnmo-i264-fakehost-bin-3");
        var exe = Path.Combine(outDir, OperatingSystem.IsWindows() ? "FakeRealmHost.exe" : "FakeRealmHost");
        if (File.Exists(exe) && File.Exists(Path.Combine(outDir, "FakeRealmHost.dll")))
        {
            return outDir;
        }

        var srcDir = Path.Combine(Path.GetTempPath(), $"hnmo-i264-fakehost-src-{Guid.NewGuid():N}");
        Directory.CreateDirectory(srcDir);
        try
        {
            File.WriteAllText(
                Path.Combine(srcDir, "FakeRealmHost.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <UseAppHost>true</UseAppHost>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(srcDir, "Program.cs"),
                """
                using System.Net;
                using System.Net.Sockets;
                using System.Text;

                static void TellCtrl(string dbDir, string command)
                {
                    var ctrlFile = Path.Combine(dbDir, "pg.ctrl.port");
                    if (!File.Exists(ctrlFile) || !int.TryParse(File.ReadAllText(ctrlFile).Trim(), out var ctrlPort) || ctrlPort <= 0)
                    {
                        return;
                    }

                    using var client = new TcpClient();
                    client.Connect(IPAddress.Loopback, ctrlPort);
                    var bytes = Encoding.ASCII.GetBytes(command + "\n");
                    var stream = client.GetStream();
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                    var buf = new byte[8];
                    _ = stream.Read(buf, 0, buf.Length);
                }

                var exeName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty).ToLowerInvariant();
                if (exeName == "pg_ctl")
                {
                    var action = args.Length > 0 ? args[0] : string.Empty;
                    var dirIdx = Array.IndexOf(args, "-D");
                    var dbDir = dirIdx >= 0 && dirIdx + 1 < args.Length ? args[dirIdx + 1] : ".";
                    var runningFlag = Path.Combine(dbDir, "pg_running.flag");
                    var pidFile = Path.Combine(dbDir, "postmaster.pid");
                    if (action == "status")
                    {
                        if (File.Exists(pidFile) && File.Exists(runningFlag))
                        {
                            return 0;
                        }

                        TellCtrl(dbDir, "STOP");
                        return 3;
                    }

                    if (action == "start")
                    {
                        Directory.CreateDirectory(dbDir);
                        File.WriteAllText(pidFile, "999999");
                        File.WriteAllText(runningFlag, "1");
                        TellCtrl(dbDir, "START");
                        return 0;
                    }

                    if (action == "stop")
                    {
                        if (File.Exists(Path.Combine(dbDir, "fail_pg_stop.flag")))
                        {
                            Console.Error.WriteLine("simulated pg_ctl stop failure");
                            return 1;
                        }

                        if (File.Exists(runningFlag)) File.Delete(runningFlag);
                        if (File.Exists(pidFile)) File.Delete(pidFile);
                        TellCtrl(dbDir, "STOP");
                        return 0;
                    }

                    return 0;
                }

                if (exeName == "psql")
                {
                    var cmdIdx = Array.IndexOf(args, "-c");
                    var sql = cmdIdx >= 0 && cmdIdx + 1 < args.Length ? args[cmdIdx + 1] : string.Empty;
                    if (sql.Contains("max_connections", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("200");
                    }
                    else if (sql.Contains("pg_database", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("1");
                    }

                    return 0;
                }

                var season = (Environment.GetEnvironmentVariable("HNMO_SEASON") ?? "s6").Trim().ToLowerInvariant();
                var adminUrl = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:18095";
                var shutdownToken = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? string.Empty;
                var cwd = Directory.GetCurrentDirectory();
                var baseConnect = int.Parse(File.ReadAllText(Path.Combine(cwd, "connect-base-port.txt")).Trim());
                var portOffset = season switch { "s9" => 100, "arena" => 200, "classic" => 300, _ => 0 };
                var connectPort = baseConnect + portOffset;

                var slowStartFile = Path.Combine(cwd, $"slow-start-{season}.flag");
                if (File.Exists(slowStartFile) && int.TryParse(File.ReadAllText(slowStartFile).Trim(), out var slowMs))
                {
                    await Task.Delay(slowMs);
                }

                using var tcp = new TcpListener(IPAddress.Loopback, connectPort);
                tcp.Start();
                using var http = new HttpListener();
                http.Prefixes.Add(adminUrl.TrimEnd('/') + "/");
                http.Start();

                var eventsLockPath = Path.Combine(cwd, "events.log");
                AppendEvent(eventsLockPath, $"started|{season}|{Environment.ProcessId}");

                var done = new TaskCompletionSource();
                _ = Task.Run(async () =>
                {
                    while (http.IsListening)
                    {
                        HttpListenerContext ctx;
                        try
                        {
                            ctx = await http.GetContextAsync();
                        }
                        catch
                        {
                            break;
                        }

                        var path = ctx.Request.Url?.AbsolutePath ?? "/";
                        if (path == "/api/internal/endpoints")
                        {
                            var body = Encoding.UTF8.GetBytes($"{{\"realm\":\"{season}\"}}");
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentType = "application/json";
                            ctx.Response.OutputStream.Write(body, 0, body.Length);
                            ctx.Response.Close();
                        }
                        else if (path == "/api/internal/shutdown")
                        {
                            var hdr = ctx.Request.Headers["X-HNMO-Shutdown-Token"] ?? string.Empty;
                            if (!string.Equals(hdr, shutdownToken, StringComparison.Ordinal))
                            {
                                ctx.Response.StatusCode = 403;
                                ctx.Response.Close();
                                continue;
                            }

                            if (File.Exists(Path.Combine(cwd, $"fail-shutdown-{season}.flag")))
                            {
                                ctx.Response.StatusCode = 500;
                                ctx.Response.Close();
                                continue;
                            }

                            var delayFile = Path.Combine(cwd, $"save-delay-{season}.flag");
                            if (File.Exists(delayFile) && int.TryParse(File.ReadAllText(delayFile).Trim(), out var delayMs))
                            {
                                await Task.Delay(delayMs);
                            }

                            File.WriteAllText(Path.Combine(cwd, $"saved-{season}-{Environment.ProcessId}.flag"), "ok");
                            if (ctx.Request.Headers["X-HNMO-Starts-Again"] is not null)
                            {
                                AppendEvent(eventsLockPath, $"again|{season}|{Environment.ProcessId}");
                            }

                            AppendEvent(eventsLockPath, $"saved|{season}|{Environment.ProcessId}");
                            ctx.Response.StatusCode = 200;
                            ctx.Response.Close();
                            done.TrySetResult();
                            break;
                        }
                        else
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.Close();
                        }
                    }
                });

                await done.Task;
                tcp.Stop();
                http.Stop();
                return 0;

                static void AppendEvent(string path, string line)
                {
                    var keyBytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToLowerInvariant()));
                    using var mutex = new Mutex(false, "hnmo-i264-evt-" + Convert.ToHexString(keyBytes));
                    var acquired = false;
                    try
                    {
                        try
                        {
                            acquired = mutex.WaitOne(5000);
                        }
                        catch (AbandonedMutexException)
                        {
                            acquired = true;
                        }

                        for (var i = 0; i < 40; i++)
                        {
                            try
                            {
                                using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                                using var sw = new StreamWriter(fs, Encoding.UTF8);
                                sw.WriteLine(line);
                                return;
                            }
                            catch (IOException)
                            {
                                Thread.Sleep(10);
                            }
                        }
                    }
                    finally
                    {
                        if (acquired)
                        {
                            try { mutex.ReleaseMutex(); } catch { }
                        }
                    }
                }
                """);

            Directory.CreateDirectory(outDir);
            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "dotnet",
                ["build", Path.Combine(srcDir, "FakeRealmHost.csproj"), "-c", "Release", "-o", outDir, "--nologo"])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.That(proc.ExitCode, Is.Zero, $"Failed to build FakeRealmHost:\n{stdout}\n{stderr}");
            return outDir;
        }
        finally
        {
            try { Directory.Delete(srcDir, recursive: true); } catch { }
        }
    }

    private static void CopyFakeHostAs(string srcDir, string dstDir, string targetName)
    {
        var ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        File.Copy(Path.Combine(srcDir, "FakeRealmHost" + ext), Path.Combine(dstDir, targetName + ext), overwrite: true);
        File.Copy(Path.Combine(srcDir, "FakeRealmHost.dll"), Path.Combine(dstDir, "FakeRealmHost.dll"), overwrite: true);
        File.Copy(Path.Combine(srcDir, "FakeRealmHost.runtimeconfig.json"), Path.Combine(dstDir, "FakeRealmHost.runtimeconfig.json"), overwrite: true);
        File.Copy(Path.Combine(srcDir, "FakeRealmHost.deps.json"), Path.Combine(dstDir, "FakeRealmHost.deps.json"), overwrite: true);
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
