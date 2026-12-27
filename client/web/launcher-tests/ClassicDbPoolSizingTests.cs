// <copyright file="ClassicDbPoolSizingTests.cs" company="HNMO">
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// C7 and U1 tests ensuring <c>HNMO_DB_PROGRAM_COUNT</c> reflects actually running programs,
/// a fourth realm restarts only the running realms whose standard pools don't fit beside it, switching off restarts none,
/// and updater admin port resolution works cleanly in Classic-only mode.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicDbPoolSizingTests
{
    private TimeSpan _savedGraceful;
    private TimeSpan _savedKill;
    private TimeSpan _savedSync;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;
    private string? _savedSealDir;
    private Func<string, Pre108ProbeResult>? _savedTriStateProbe;

    /// <summary>Shrinks wait timeouts for fast isolated process lifecycle tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedGraceful = GameLauncher.GracefulShutdownTimeout;
        this._savedKill = GameLauncher.ProcessKillWaitTimeout;
        this._savedSync = GameLauncher.ControlSyncWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        this._savedSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(Path.GetTempPath(), $"hnmo-c7-seal-{Guid.NewGuid():N}");
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new Pre108ProbeResult([], []);
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
    }

    /// <summary>Restores launcher timeouts.</summary>
    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
        GameLauncher.GracefulShutdownTimeout = this._savedGraceful;
        GameLauncher.ProcessKillWaitTimeout = this._savedKill;
        GameLauncher.ControlSyncWaitTimeout = this._savedSync;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
    }

    /// <summary>U1: ResolveUpdaterAdminPort targets Classic admin port (base + 3) in Classic-only mode.</summary>
    [Test]
    public void C6_U1_ResolveUpdaterAdminPort_UsesClassicAdminPortWhenClassicOnly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-u1-port-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                AdminPort = 8095,
                ConnectServerPort = 44406,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
            var options = new LauncherOptions
            {
                Enabled = false,
                AdminUrl = "http://127.0.0.1:8095",
                SettingsFilePath = settingsPath,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(launcher, options), Is.EqualTo(8098));
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(null, options), Is.EqualTo(8098));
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
    /// When 4 realms are configured in HostSettings but Season 9 data is absent (<c>SeasonNineDataAvailable=false</c>),
    /// only really runnable programs count, so running processes keep <c>HNMO_DB_PROGRAM_COUNT &lt;= 3</c> (standard pools)
    /// rather than compacting prematurely.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task C7_MissingDataS9_CountsReallyRunningPrograms_NotConfiguredFourAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true,
            s9DataAvailable: false).ConfigureAwait(false);

        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done));

        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var classicPid = await env.ReadCurrentPidAsync("classic").ConfigureAwait(false);
        var s6Count = await env.ReadProgramCountForPidAsync("s6", s6Pid).ConfigureAwait(false);
        var classicCount = await env.ReadProgramCountForPidAsync("classic", classicPid).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(env.ServerDir, "s9.pid")), Is.False, "S9 must not run when Data_S9 is missing");
            Assert.That(s6Count, Is.LessThan(4), "With S9 skipped, fewer than 4 programs actually run, so pools must stay standard (< 4)");
            Assert.That(classicCount, Is.LessThan(4), "Classic must receive running program count < 4 when S9 did not start");
            Assert.That(s6Count, Is.EqualTo(classicCount));
        });
    }

    /// <summary>
    /// Three realms run with standard pools (75 + 80 + 80 = 235 connections). Classic as the fourth restarts Season 9 and
    /// Arena with compact ones (75 + 3 x 55 = 240 of 247), Season 6.3 runs on. Switching Classic off, and on again,
    /// restarts none.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ThreeToFourToThreeToFour_RestartsOnlyWhatDoesNotFitAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false,
            s9DataAvailable: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(env.Launcher.DatabaseMaxConnections, Is.EqualTo(300));
        var three = await ReadPidsAsync(env, "s6", "s9", "arena").ConfigureAwait(false);
        await AssertCountsAsync(env, three, s6: 3, s9: 3, arena: 3).ConfigureAwait(false);

        // The host is told before which seasons restart: exactly those get a new process below.
        Assert.That(SeasonSwitchRestarts.Get(env.Launcher.StartedForPrograms(), ["s6", "s9", "arena", "classic"], 300), Is.EqualTo(new[] { "s9", "arena" }));
        await SyncAsync(env, classicEnabled: true).ConfigureAwait(false);
        var four = await ReadPidsAsync(env, "s6", "s9", "arena", "classic").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(four["s6"], Is.EqualTo(three["s6"]), "Season 6.3 runs on");
            Assert.That(four["s9"], Is.Not.EqualTo(three["s9"]));
            Assert.That(four["arena"], Is.Not.EqualTo(three["arena"]));
        });
        await AssertCountsAsync(env, four, s6: 3, s9: 4, arena: 4, classic: 4).ConfigureAwait(false);

        await SyncAsync(env, classicEnabled: false).ConfigureAwait(false);
        Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.False);
        await AssertSamePidsAsync(env, four, "s6", "s9", "arena").ConfigureAwait(false);

        await SyncAsync(env, classicEnabled: true).ConfigureAwait(false);
        await AssertSamePidsAsync(env, four, "s6", "s9", "arena").ConfigureAwait(false);
        var again = await ReadPidsAsync(env, "classic").ConfigureAwait(false);
        Assert.That(again["classic"], Is.Not.EqualTo(four["classic"]));
        await AssertCountsAsync(env, again, classic: 4).ConfigureAwait(false);
    }

    /// <summary>
    /// With three realms running, Arena's own restart gives it standard pools again. Classic then finds two standard
    /// ones (75 + 80 + 2 x 55 = 265 of 247): only Arena restarts.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MixedPools_TheFourthRealmRestartsOnlyOneAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false,
            s9DataAvailable: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        await SyncAsync(env, classicEnabled: true).ConfigureAwait(false);
        await SyncAsync(env, classicEnabled: false).ConfigureAwait(false);
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false), Is.True);
        var arenaStart = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
        Assert.That(arenaStart.Ok, Is.True, arenaStart.Error);
        var mixed = await ReadPidsAsync(env, "s6", "s9", "arena").ConfigureAwait(false);
        await AssertCountsAsync(env, mixed, s6: 3, s9: 4, arena: 3).ConfigureAwait(false);

        await SyncAsync(env, classicEnabled: true).ConfigureAwait(false);
        await AssertSamePidsAsync(env, mixed, "s6", "s9").ConfigureAwait(false);
        var four = await ReadPidsAsync(env, "arena", "classic").ConfigureAwait(false);
        Assert.That(four["arena"], Is.Not.EqualTo(mixed["arena"]));
        await AssertCountsAsync(env, four, arena: 4, classic: 4).ConfigureAwait(false);
    }

    /// <summary>
    /// Arena can't save when it has to make room for Classic: Classic doesn't start, Season 6.3 was never stopped, and
    /// Season 9 and Arena run again with standard pools, as three programs do.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FailedStop_StartsNoFourthRealmAndBringsTheOthersBackAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false,
            s9DataAvailable: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var three = await ReadPidsAsync(env, "s6", "s9", "arena").ConfigureAwait(false);

        await File.WriteAllTextAsync(Path.Combine(env.ServerDir, "arena.fail-save-exit"), string.Empty).ConfigureAwait(false);
        env.SaveSettings(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: true);
        using var response = await env.Http.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));

        await AssertSamePidsAsync(env, three, "s6").ConfigureAwait(false);
        var started = env.Launcher.StartedForPrograms();
        Assert.Multiple(() =>
        {
            Assert.That(started.Keys, Is.EquivalentTo(new[] { "s6", "s9", "arena" }));
            Assert.That(started.Values, Is.All.LessThan(DatabaseConnectionLimits.ProgramsPerServer));
        });
    }

    /// <summary>The status carries the database's limit, and doesn't pass "0 online" off as known for a season nobody could ask.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Status_SaysTheLimitAndWhetherThePlayersAreKnownAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: true,
            s9DataAvailable: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        using var status = JsonDocument.Parse(await env.Http.GetStringAsync("/api/control/status").ConfigureAwait(false));
        Assert.That(status.RootElement.GetProperty("databaseMaxConnections").GetInt32(), Is.EqualTo(300));
        Assert.That(Known(status.RootElement.GetProperty("realmStatuses").EnumerateArray()), Is.EqualTo(new[] { "s9", "arena" }), "nobody asked the running ones");

        var counted = env.Launcher.RealmStatusSnapshots(new Dictionary<string, int> { ["classic"] = 2 }).Select(s => JsonSerializer.SerializeToElement(s)).ToArray();
        Assert.That(Known(counted), Is.EqualTo(new[] { "s9", "arena", "classic" }));

        static string?[] Known(IEnumerable<JsonElement> realms) => realms.Where(r => r.GetProperty("onlineKnown").GetBoolean()).Select(r => r.GetProperty("season").GetString()).ToArray();
    }

    private static async Task SyncAsync(PoolTestEnv env, bool classicEnabled)
    {
        env.SaveSettings(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: classicEnabled);
        using var response = await env.Http.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    private static async Task<Dictionary<string, int>> ReadPidsAsync(PoolTestEnv env, params string[] seasons)
    {
        var pids = new Dictionary<string, int>();
        foreach (var season in seasons)
        {
            pids[season] = await env.ReadCurrentPidAsync(season).ConfigureAwait(false);
        }

        return pids;
    }

    private static async Task AssertSamePidsAsync(PoolTestEnv env, Dictionary<string, int> before, params string[] seasons)
    {
        foreach (var season in seasons)
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(season), Is.True, season);
            Assert.That(await env.ReadCurrentPidAsync(season).ConfigureAwait(false), Is.EqualTo(before[season]), $"{season} must not restart");
        }
    }

    private static async Task AssertCountsAsync(PoolTestEnv env, Dictionary<string, int> pids, int? s6 = null, int? s9 = null, int? arena = null, int? classic = null)
    {
        foreach (var (season, expected) in new[] { ("s6", s6), ("s9", s9), ("arena", arena), ("classic", classic) })
        {
            if (expected is { } count)
            {
                Assert.That(await env.ReadProgramCountForPidAsync(season, pids[season]).ConfigureAwait(false), Is.EqualTo(count), season);
            }
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class PoolTestEnv : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _upstream;
        private readonly int _baseConnectPort;
        private readonly int _baseAdminPort;
        private readonly int _dbPort;
        private readonly string _settingsPath;
        private readonly string _rootDir;
        private readonly MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController _dbController;

        private PoolTestEnv(
            string rootDir,
            string saveDir,
            string serverDir,
            int baseConnectPort,
            int baseAdminPort,
            int dbPort,
            MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController dbController,
            string settingsPath,
            GameLauncher launcher,
            WebApplication app,
            HttpClient upstream,
            HttpClient http)
        {
            this._rootDir = rootDir;
            this.SaveDir = saveDir;
            this.ServerDir = serverDir;
            this._baseConnectPort = baseConnectPort;
            this._baseAdminPort = baseAdminPort;
            this._dbPort = dbPort;
            this._dbController = dbController;
            this._settingsPath = settingsPath;
            this.Launcher = launcher;
            this._app = app;
            this._upstream = upstream;
            this.Http = http;
        }

        public string SaveDir { get; }

        public string ServerDir { get; }

        public GameLauncher Launcher { get; }

        public HttpClient Http { get; }

        public static async Task<PoolTestEnv> CreateAsync(
            bool s6Enabled,
            bool s9Enabled,
            bool arenaEnabled,
            bool classicEnabled,
            bool s9DataAvailable)
        {
            var rootDir = Path.Combine(Path.GetTempPath(), $"hnmo-c7-{Guid.NewGuid():N}");
            var saveDir = Path.Combine(rootDir, "save");
            var serverDir = Path.Combine(rootDir, "server");
            var publicDir = Path.Combine(rootDir, "public");
            var fakePgDir = Path.Combine(rootDir, "postgres", "bin");
            Directory.CreateDirectory(saveDir);
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(publicDir);
            Directory.CreateDirectory(fakePgDir);

            var fakeBuildDir = LocateFakeRealmHostBuildDir();
            CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "pg_ctl");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "initdb");
            CopyFakeRuntime(fakeBuildDir, fakePgDir, "psql");

            var (baseConnectPort, baseAdminPort, dbPort) = TestPorts.FindForAllSeasons();
            var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
            await File.WriteAllTextAsync(Path.Combine(fakePgDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
            var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = baseConnectPort,
                AdminPort = baseAdminPort,
                DatabasePort = dbPort,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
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
                HostSetupToken = "test-host-token",
                AdminUrl = $"http://127.0.0.1:{baseAdminPort}",
                ConnectServerPort = baseConnectPort,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
                SeasonNineDataAvailable = s9DataAvailable,
            };

            var launcher = new GameLauncher(options, rootDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(r => r.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 200; l.Window = TimeSpan.FromMinutes(1); }));
            var app = builder.Build();
            app.UseRateLimiter();
            var upstream = new HttpClient();
            ControlEndpoints.Map(app, launcher, null, options, rootDir, publicDir, upstream, NullLogger.Instance);
            await app.StartAsync().ConfigureAwait(false);

            var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");
            return new PoolTestEnv(rootDir, saveDir, serverDir, baseConnectPort, baseAdminPort, dbPort, dbController, settingsPath, launcher, app, upstream, http);
        }

        public void SaveSettings(bool s6Enabled, bool s9Enabled, bool arenaEnabled, bool classicEnabled)
        {
            HostSettingsStore.Save(this._settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = this._baseConnectPort,
                AdminPort = this._baseAdminPort,
                DatabasePort = this._dbPort,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
            });
        }

        private static async Task<string?> TryReadAllTextSharedAsync(string path)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync().ConfigureAwait(false);
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static async Task<List<string>> TryReadAllLinesSharedAsync(string path)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var lines = new List<string>();
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    lines.Add(line);
                }

                return lines;
            }
            catch (IOException)
            {
                return [];
            }
        }

        public async Task<int> ReadCurrentPidAsync(string season)
        {
            var pidFile = Path.Combine(this.ServerDir, $"{season}.pid");
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (File.Exists(pidFile))
                {
                    var txt = await TryReadAllTextSharedAsync(pidFile).ConfigureAwait(false);
                    if (txt is not null && int.TryParse(txt.Trim(), out var pid) && pid > 0)
                    {
                        return pid;
                    }
                }

                await Task.Delay(50).ConfigureAwait(false);
            }

            throw new TimeoutException($"Timed out waiting for {season}.pid.");
        }

        public async Task<int> ReadProgramCountForPidAsync(string season, int pid)
        {
            var eventsFile = Path.Combine(this.ServerDir, $"{season}.events.log");
            var prefix = $"PROGRAM_COUNT:{pid}:";
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (File.Exists(eventsFile))
                {
                    var lines = await TryReadAllLinesSharedAsync(eventsFile).ConfigureAwait(false);
                    var match = lines.LastOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
                    if (match is not null && int.TryParse(match[prefix.Length..], out var count))
                    {
                        return count;
                    }
                }

                await Task.Delay(50).ConfigureAwait(false);
            }

            throw new TimeoutException($"Timed out waiting for {prefix} in {eventsFile}.");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await this.Launcher.StopGameOutcomeAsync(stopCts.Token).ConfigureAwait(false);
            }
            catch
            {
            }

            foreach (var season in new[] { "s6", "s9", "arena", "classic" })
            {
                var eventsFile = Path.Combine(this.ServerDir, $"{season}.events.log");
                if (!File.Exists(eventsFile))
                {
                    continue;
                }

                try
                {
                    foreach (var line in await TryReadAllLinesSharedAsync(eventsFile).ConfigureAwait(false))
                    {
                        if (line.StartsWith("STARTED:", StringComparison.Ordinal)
                            && int.TryParse(line.Split(':')[1], out var pid))
                        {
                            try
                            {
                                using var p = Process.GetProcessById(pid);
                                if (!p.HasExited)
                                {
                                    p.Kill(entireProcessTree: true);
                                    await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            this.Http.Dispose();
            this._upstream.Dispose();
            try
            {
                await this._app.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch
            {
            }

            this._dbController.Dispose();
            if (Directory.Exists(this._rootDir))
            {
                try { Directory.Delete(this._rootDir, recursive: true); } catch { }
            }
        }

        private static string LocateFakeRealmHostBuildDir()
        {
            var projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            var tfm = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;
            var config = new DirectoryInfo(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!).Name;
            var preferred = Path.Combine(projectDir, "FakeRealmHost", "bin", config, tfm);
            if (File.Exists(Path.Combine(preferred, "FakeRealmHost.dll")))
            {
                return preferred;
            }

            var fallback = Directory.EnumerateFiles(Path.Combine(projectDir, "FakeRealmHost", "bin"), "FakeRealmHost.dll", SearchOption.AllDirectories).First();
            return Path.GetDirectoryName(fallback)!;
        }

        private static void CopyFakeRuntime(string buildDir, string destDir, string targetExeBaseName)
        {
            foreach (var asset in new[] { "FakeRealmHost.dll", "FakeRealmHost.deps.json", "FakeRealmHost.runtimeconfig.json" })
            {
                var src = Path.Combine(buildDir, asset);
                if (File.Exists(src))
                {
                    File.Copy(src, Path.Combine(destDir, asset), overwrite: true);
                }
            }

            var exeExt = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
            var srcExe = Path.Combine(buildDir, "FakeRealmHost" + exeExt);
            File.Copy(srcExe, Path.Combine(destDir, targetExeBaseName + exeExt), overwrite: true);
        }
    }
}
