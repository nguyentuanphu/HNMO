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
/// transitions between standard (1–3 running) and compact (4 running) pools restart-apply across running realms,
/// and updater admin port resolution works cleanly in Classic-only mode.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicDbPoolSizingTests
{
    private TimeSpan _savedGraceful;
    private TimeSpan _savedKill;
    private TimeSpan _savedSync;

    /// <summary>Shrinks wait timeouts for fast isolated process lifecycle tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedGraceful = GameLauncher.GracefulShutdownTimeout;
        this._savedKill = GameLauncher.ProcessKillWaitTimeout;
        this._savedSync = GameLauncher.ControlSyncWaitTimeout;
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(25);
    }

    /// <summary>Restores launcher timeouts.</summary>
    [TearDown]
    public void TearDown()
    {
        GameLauncher.GracefulShutdownTimeout = this._savedGraceful;
        GameLauncher.ProcessKillWaitTimeout = this._savedKill;
        GameLauncher.ControlSyncWaitTimeout = this._savedSync;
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
    /// Turning Classic ON via <c>/api/control/seasons/sync</c> while 3 realms already run (standard 30/20/5/10/5)
    /// must recompute pools to 4 programs and restart-apply the 3 running realms onto compact pools (20/12/4/7/4)
    /// instead of leaving 290/300 connections; turning Classic back OFF must restore standard pools across remaining 3.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task C7_TurningClassicOnWhileThreeRealmsRun_RestartsRunningRealmsWithCompactPools_InsteadOf290ConnectionsAsync()
    {
        await using var env = await PoolTestEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false,
            s9DataAvailable: true).ConfigureAwait(false);

        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done));

        var pidsPhase1 = new Dictionary<string, int>
        {
            ["s6"] = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false),
            ["s9"] = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false),
            ["arena"] = await env.ReadCurrentPidAsync("arena").ConfigureAwait(false),
        };
        foreach (var (season, pid) in pidsPhase1)
        {
            Assert.That(await env.ReadProgramCountForPidAsync(season, pid).ConfigureAwait(false), Is.EqualTo(3), $"{season} initial 3-realm start must use HNMO_DB_PROGRAM_COUNT=3");
        }

        // The host was told before which seasons restart: exactly those get a new process below.
        Assert.That(SeasonSwitchRestarts.Get(env.Launcher.StartedForPrograms(), ["s6", "s9", "arena", "classic"]), Is.EqualTo(new[] { "s6", "s9", "arena" }));
        Assert.That(SeasonSwitchRestarts.Get(env.Launcher.StartedForPrograms(), ["s6", "s9"]), Is.Empty);

        // Enable Classic 0.97d in live HostSettings and sync via /api/control/seasons/sync.
        env.SaveSettings(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: true);
        using var enableResp = await env.Http.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
        var enableBody = await enableResp.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(enableResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"4-realm sync failed: {enableBody}");

        var pidsPhase2 = new Dictionary<string, int>
        {
            ["s6"] = await env.WaitForNewPidAsync("s6", pidsPhase1["s6"]).ConfigureAwait(false),
            ["s9"] = await env.WaitForNewPidAsync("s9", pidsPhase1["s9"]).ConfigureAwait(false),
            ["arena"] = await env.WaitForNewPidAsync("arena", pidsPhase1["arena"]).ConfigureAwait(false),
            ["classic"] = await env.ReadCurrentPidAsync("classic").ConfigureAwait(false),
        };
        foreach (var (season, pid) in pidsPhase2)
        {
            if (season != "classic")
            {
                Assert.That(pid, Is.Not.EqualTo(pidsPhase1[season]), $"{season} must restart onto compact pool profile when 4th realm starts");
            }

            Assert.That(await env.ReadProgramCountForPidAsync(season, pid).ConfigureAwait(false), Is.EqualTo(4), $"{season} must run with compact HNMO_DB_PROGRAM_COUNT=4");
        }

        // Disable Classic back to 3 running realms: Classic stops and remaining 3 restore standard pool count (3).
        env.SaveSettings(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: false);
        using var disableResp = await env.Http.PostAsJsonAsync("/api/control/seasons/sync", new { }).ConfigureAwait(false);
        var disableBody = await disableResp.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(disableResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"3-realm shrink sync failed: {disableBody}");

        foreach (var season in new[] { "s6", "s9", "arena" })
        {
            var pidPhase3 = await env.WaitForNewPidAsync(season, pidsPhase2[season]).ConfigureAwait(false);
            Assert.That(pidPhase3, Is.Not.EqualTo(pidsPhase2[season]), $"{season} must restart to restore standard pool profile after Classic stops");
            Assert.That(await env.ReadProgramCountForPidAsync(season, pidPhase3).ConfigureAwait(false), Is.EqualTo(3), $"{season} after Classic stops must run with HNMO_DB_PROGRAM_COUNT=3");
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

        private PoolTestEnv(
            string rootDir,
            string saveDir,
            string serverDir,
            int baseConnectPort,
            int baseAdminPort,
            int dbPort,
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

            var baseConnectPort = ReserveFreePortBlock([0, 100, 200, 300]);
            var baseAdminPort = ReserveFreePortBlock([0, 1, 2, 3]);
            var dbPort = ReserveFreePortBlock([0]);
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

            var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            http.DefaultRequestHeaders.Add("X-HNMO-Host-Token", "test-host-token");
            return new PoolTestEnv(rootDir, saveDir, serverDir, baseConnectPort, baseAdminPort, dbPort, settingsPath, launcher, app, upstream, http);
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

        public async Task<int> WaitForNewPidAsync(string season, int previousPid)
        {
            var pidFile = Path.Combine(this.ServerDir, $"{season}.pid");
            for (var attempt = 0; attempt < 300; attempt++)
            {
                if (File.Exists(pidFile))
                {
                    var txt = await TryReadAllTextSharedAsync(pidFile).ConfigureAwait(false);
                    if (txt is not null && int.TryParse(txt.Trim(), out var pid) && pid > 0 && pid != previousPid)
                    {
                        return pid;
                    }
                }

                await Task.Delay(50).ConfigureAwait(false);
            }

            throw new TimeoutException($"Timed out waiting for {season}.pid to move off {previousPid}.");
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
                await this.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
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
                                    await p.WaitForExitAsync().ConfigureAwait(false);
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
            await this._app.DisposeAsync().ConfigureAwait(false);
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

        private static int ReserveFreePortBlock(int[] offsets)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                var candidate = 47000 + Random.Shared.Next(0, 12000);
                var bound = new List<TcpListener>();
                try
                {
                    foreach (var offset in offsets)
                    {
                        var listener = new TcpListener(IPAddress.Loopback, candidate + offset);
                        listener.Start();
                        bound.Add(listener);
                    }

                    return candidate;
                }
                catch (SocketException)
                {
                }
                finally
                {
                    foreach (var listener in bound)
                    {
                        listener.Stop();
                    }
                }
            }

            throw new InvalidOperationException("Could not reserve free ports for ClassicDbPoolSizingTests.");
        }
    }
}
