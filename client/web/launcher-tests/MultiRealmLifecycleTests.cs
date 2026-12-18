// R1 multi-realm lifecycle tests: turning Season 9 / Arena on or off never stops Season 6.3,
// self-heal backoff + stop reason summary, and per-realm status snapshots.
using System.Net;
using System.Net.Sockets;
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
}
