// <copyright file="RestartRealmAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public sealed class RestartRealmAuditTests
{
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

    [SetUp]
    public void SetUp()
    {
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        this._savedSealStoreDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;

        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);

        this._sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-seal-audit-{Guid.NewGuid():N}");
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._sealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
    }

    [TearDown]
    public void TearDown()
    {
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

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static (int ConnectPort, int AdminPort, int DbPort, int WebPort) ReservePortGroup() => TestPorts.FindForAllSeasonsAndWeb();

    [Test]
    public async Task I264_RestartEachRealmRepeatedly_SavesPlayers_KeepsSiblingsAndPostgres_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        try
        {
            var readiness = CreateReadiness();
            var launcher = env.CreateLauncher(readiness);

            await launcher.StartGameAsync(CancellationToken.None);
            Assert.That(launcher.LastError, Is.Null, "Initial StartGameAsync must succeed");

            // Simulate all 3 realms completing readiness probes cleanly before testing per-realm restarts.
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonSix, env.ConnectPort);
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonNine, env.S9ConnectPort);
            MarkRealmReady(readiness, HnmoSeasonInstance.Arena, env.ArenaConnectPort);

            var s6Pid0 = ReadPid(env.SaveDir, "server.pid");
            var s9Pid0 = ReadPid(env.SaveDir, "server-s9.pid");
            var arenaPid0 = ReadPid(env.SaveDir, "server-arena.pid");

            // Restart S9 repeatedly (x2): S9 saves players & shuts down gracefully cleanly; S6 & Arena keep exact PIDs & readiness; PG keeps running.
            for (var round = 1; round <= 2; round++)
            {
                var beforePid = ReadPid(env.SaveDir, "server-s9.pid");
                var restarted = await launcher.RestartRealmAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
                Assert.That(restarted, Is.True, $"S9 restart #{round} must succeed");

                var afterPid = ReadPid(env.SaveDir, "server-s9.pid");
                Assert.That(afterPid, Is.Not.EqualTo(beforePid), $"S9 restart #{round} must launch new process");
                Assert.That(ReadPid(env.SaveDir, "server.pid"), Is.EqualTo(s6Pid0), "S6 PID must stay untouched during S9 restart");
                Assert.That(ReadPid(env.SaveDir, "server-arena.pid"), Is.EqualTo(arenaPid0), "Arena PID must stay untouched during S9 restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.SeasonSix), Is.True, "S6 readiness must stay true during S9 restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.Arena), Is.True, "Arena readiness must stay true during S9 restart");
                Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None), Is.True, "S9 ConnectServer must answer after restart");

                var events = ReadEventsText(env.ServerEventsPath);
                Assert.That(events, Does.Contain($"SAVED:s9:{beforePid}:PG_UP"), $"S9 restart #{round} must save players while PG is up");
                Assert.That(events, Does.Contain($"SHUTDOWN:s9:{beforePid}:PG_UP"), $"S9 restart #{round} must stop gracefully via internal shutdown");
                Assert.That(File.Exists(env.PgRunningFlagPath), Is.True, "PostgreSQL must stay running after S9 restart");
                Assert.That(ReadEventsText(env.PgLogPath), Does.Not.Contain("PG_STOP"), "pg_ctl stop must never run on single-realm restart");
            }

            // Update S9 readiness after its restarts; then restart Arena repeatedly (x2).
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonNine, env.S9ConnectPort);
            var s9PidAfter = ReadPid(env.SaveDir, "server-s9.pid");

            for (var round = 1; round <= 2; round++)
            {
                var beforePid = ReadPid(env.SaveDir, "server-arena.pid");
                var restarted = await launcher.RestartRealmAsync(HnmoSeasonInstance.Arena, CancellationToken.None);
                Assert.That(restarted, Is.True, $"Arena restart #{round} must succeed");

                var afterPid = ReadPid(env.SaveDir, "server-arena.pid");
                Assert.That(afterPid, Is.Not.EqualTo(beforePid), $"Arena restart #{round} must launch new process");
                Assert.That(ReadPid(env.SaveDir, "server.pid"), Is.EqualTo(s6Pid0), "S6 PID must stay untouched during Arena restart");
                Assert.That(ReadPid(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9PidAfter), "S9 PID must stay untouched during Arena restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.SeasonSix), Is.True, "S6 readiness must stay true during Arena restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.SeasonNine), Is.True, "S9 readiness must stay true during Arena restart");
                Assert.That(await GameLauncher.IsPortOpenAsync(env.ArenaConnectPort, CancellationToken.None), Is.True, "Arena ConnectServer must answer after restart");

                var events = ReadEventsText(env.ServerEventsPath);
                Assert.That(events, Does.Contain($"SAVED:arena:{beforePid}:PG_UP"), $"Arena restart #{round} must save players while PG is up");
                Assert.That(events, Does.Contain($"SHUTDOWN:arena:{beforePid}:PG_UP"), $"Arena restart #{round} must stop gracefully");
            }

            // Mark Arena ready again, then restart S6.3 repeatedly (x2): must save players & shut down gracefully without touching S9/Arena!
            MarkRealmReady(readiness, HnmoSeasonInstance.Arena, env.ArenaConnectPort);
            var arenaPidAfter = ReadPid(env.SaveDir, "server-arena.pid");

            for (var round = 1; round <= 2; round++)
            {
                var beforePid = ReadPid(env.SaveDir, "server.pid");
                var restarted = await launcher.RestartRealmAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None);
                Assert.That(restarted, Is.True, $"S6.3 restart #{round} must succeed");

                var afterPid = ReadPid(env.SaveDir, "server.pid");
                Assert.That(afterPid, Is.Not.EqualTo(beforePid), $"S6.3 restart #{round} must launch new process");
                Assert.That(ReadPid(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9PidAfter), "S9 PID must stay untouched during S6.3 restart");
                Assert.That(ReadPid(env.SaveDir, "server-arena.pid"), Is.EqualTo(arenaPidAfter), "Arena PID must stay untouched during S6.3 restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.SeasonNine), Is.True, "S9 readiness must stay true during S6.3 restart");
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.Arena), Is.True, "Arena readiness must stay true during S6.3 restart");
                Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPort, CancellationToken.None), Is.True, "S6.3 ConnectServer must answer after restart");

                var events = ReadEventsText(env.ServerEventsPath);
                Assert.That(events, Does.Contain($"SAVED:s6:{beforePid}:PG_UP"), $"S6.3 restart #{round} must save players before exit (not abrupt Kill)");
                Assert.That(events, Does.Contain($"SHUTDOWN:s6:{beforePid}:PG_UP"), $"S6.3 restart #{round} must use graceful internal shutdown before Kill");
            }

            // Stopping just S6.3 leaves S9/Arena and PostgreSQL running cleanly.
            var s6PidBeforeStop = ReadPid(env.SaveDir, "server.pid");
            Assert.That(await launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None), Is.True);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
            Assert.That(ReadPid(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9PidAfter));
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.True, "PG must remain up while S9/Arena run");
            Assert.That(ReadEventsText(env.ServerEventsPath), Does.Contain($"SHUTDOWN:s6:{s6PidBeforeStop}:PG_UP"));

            Assert.That(await launcher.StartRealmAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None), Is.True);
            var s6FinalPid = ReadPid(env.SaveDir, "server.pid");

            // Full StopGameAsync must gracefully save & stop all 3 realms BEFORE stopping PostgreSQL.
            await launcher.StopGameAsync(CancellationToken.None);
            var allEvents = ReadEventsText(env.ServerEventsPath);
            Assert.That(allEvents, Does.Contain($"SHUTDOWN:s6:{s6FinalPid}:PG_UP"));
            Assert.That(allEvents, Does.Contain($"SHUTDOWN:s9:{s9PidAfter}:PG_UP"));
            Assert.That(allEvents, Does.Contain($"SHUTDOWN:arena:{arenaPidAfter}:PG_UP"));
            Assert.That(ReadEventsText(env.PgLogPath), Does.Contain("PG_STOP"));
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
        }
    }

    [Test]
    public async Task I264_ControlApiReportsAcceptedDoneFailedTruthfullyAndDetectsEarlyFailuresAsync()
    {
        // 1) Missing Data_S9: /api/control/realms/s9/restart and /start must report failed (never ok:true!).
        using (var missingDataEnv = CreateStubMultiRealmEnv(s9DataAvailable: false))
        {
            var launcher = missingDataEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, missingDataEnv);

            using var restartResp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            var restartBody = await restartResp.Content.ReadAsStringAsync();
            using var restartJson = JsonDocument.Parse(restartBody);
            Assert.That(restartResp.IsSuccessStatusCode, Is.False, $"Missing Data_S9 must not return 2xx success: {restartBody}");
            Assert.That(GetBool(restartJson.RootElement, "ok"), Is.False, restartBody);
            Assert.That(GetString(restartJson.RootElement, "state"), Is.EqualTo("failed"), restartBody);

            using var startResp = await host.Client.PostAsync("/api/control/realms/s9/start", null);
            var startBody = await startResp.Content.ReadAsStringAsync();
            using var startJson = JsonDocument.Parse(startBody);
            Assert.That(startResp.IsSuccessStatusCode, Is.False, startBody);
            Assert.That(GetBool(startJson.RootElement, "ok"), Is.False, startBody);
            Assert.That(GetString(startJson.RootElement, "state"), Is.EqualTo("failed"), startBody);
        }

        // 2) Port already in use on S9 ConnectServer port: restart must fail truthfully (not ok:true!).
        using (var portBusyEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var launcher = portBusyEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, portBusyEnv);
            using var occupier = new TcpListener(IPAddress.Loopback, portBusyEnv.S9ConnectPort);
            occupier.Start();

            using var resp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Assert.That(resp.IsSuccessStatusCode, Is.False, $"Port in use must not return 2xx: {body}");
            Assert.That(GetBool(doc.RootElement, "ok"), Is.False, body);
            Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("failed"), body);
        }

        // 3) Process crashes immediately after launch: restart must detect early exit and report failed (not ok:true!).
        using (var crashEnv = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:crash"))
        {
            var launcher = crashEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, crashEnv);

            using var resp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            if (resp.StatusCode == HttpStatusCode.Accepted)
            {
                var opId = GetString(doc.RootElement, "operationId");
                Assert.That(opId, Is.Not.Null.And.Not.Empty);
                var terminal = await PollOperationTerminalAsync(host.Client, opId!);
                Assert.That(GetString(terminal.RootElement, "state"), Is.EqualTo("failed"));
                Assert.That(GetBool(terminal.RootElement, "ok"), Is.False);
            }
            else
            {
                Assert.That(resp.IsSuccessStatusCode, Is.False, $"Immediate process crash must fail: {body}");
                Assert.That(GetBool(doc.RootElement, "ok"), Is.False, body);
                Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("failed"), body);
            }
        }

        // 4) Slow-starting S9 (>500ms before opening ConnectServer port): HTTP POST returns 202 "accepted" (ok:false), then /api/control/operations/{id} transitions to "done" (ok:true) once listening!
        using (var slowEnv = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:600"))
        {
            var launcher = slowEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, slowEnv);

            using var resp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), $"Slow startup must return 202 Accepted before work completes: {body}");
            Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("accepted"), body);
            Assert.That(GetBool(doc.RootElement, "ok"), Is.False, "In-flight accepted operation must not falsely claim ok:true");
            var opId = GetString(doc.RootElement, "operationId");
            Assert.That(opId, Is.Not.Null.And.Not.Empty);

            var terminal = await PollOperationTerminalAsync(host.Client, opId!);
            Assert.That(GetString(terminal.RootElement, "state"), Is.EqualTo("done"));
            Assert.That(GetBool(terminal.RootElement, "ok"), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(slowEnv.S9ConnectPort, CancellationToken.None), Is.True);

            await launcher.StopGameAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task I264_ConcurrentRestartAllAndCancelledCallsSerializeSafelyWithoutLockDeadlockAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:250");
        var launcher = env.CreateLauncher();

        await launcher.StartGameAsync(CancellationToken.None);
        var s6PidInitial = ReadPid(env.SaveDir, "server.pid");
        var arenaPidInitial = ReadPid(env.SaveDir, "server-arena.pid");

        // Pre-cancelled call must cancel cleanly without touching running realms.
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            Assert.CatchAsync<OperationCanceledException>(() => launcher.RestartRealmAsync(HnmoSeasonInstance.Arena, preCancelled.Token));
        }

        Assert.That(ReadPid(env.SaveDir, "server-arena.pid"), Is.EqualTo(arenaPidInitial), "Cancelled call must leave running Arena untouched");

        // Concurrent RestartGameAsync (Restart All) + RestartRealmAsync("s9") + SyncSecondaryProgramsAsync must serialize without interleaving between Stop & Start!
        var eventsStartLen = ReadEventsText(env.ServerEventsPath).Length;
        var restartAllTask = launcher.RestartGameAsync(CancellationToken.None);
        await Task.Delay(50);
        var s9ConcurrentTask = launcher.RestartRealmAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
        var syncConcurrentTask = launcher.SyncSecondaryProgramsAsync(CancellationToken.None);

        await Task.WhenAll(restartAllTask, s9ConcurrentTask, syncConcurrentTask);

        Assert.That(await s9ConcurrentTask, Is.True);
        var s6After = ReadPid(env.SaveDir, "server.pid");
        Assert.That(s6After, Is.Not.EqualTo(s6PidInitial));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPort, CancellationToken.None), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ArenaConnectPort, CancellationToken.None), Is.True);

        // Verify RestartGameAsync did not interleave another realm start between its Shutdowns and new Starts!
        var trace = ReadEventsText(env.ServerEventsPath)[eventsStartLen..];
        var lines = trace.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var firstShutdownIdx = Array.FindIndex(lines, l => l.StartsWith($"SHUTDOWN:s6:{s6PidInitial}:", StringComparison.Ordinal));
        var s6RestartStartIdx = Array.FindIndex(lines, l => l == $"STARTED:s6:{s6After}");
        Assert.That(firstShutdownIdx, Is.GreaterThanOrEqualTo(0));
        Assert.That(s6RestartStartIdx, Is.GreaterThan(firstShutdownIdx));

        await launcher.StopGameAsync(CancellationToken.None);
    }

    [Test]
    public async Task I264_FallbackKillAndDatabaseStopVerifyExitCodeAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:hang-shutdown");
        var prevStopTimeout = GameLauncher.GracefulStopTimeout;
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(1.5);
        try
        {
            var launcher = env.CreateLauncher();
            await launcher.StartGameAsync(CancellationToken.None);

            var hungPid = ReadPid(env.SaveDir, "server-s9.pid");
            // S9 ignores graceful shutdown by hanging: launcher must attempt graceful shutdown first, fall back to Kill, confirm exit,
            // keep PostgreSQL intact, AND report failed (never ok:true on timeout!).
            var (stoppedOk, stopErr) = await launcher.StopRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            Assert.That(stoppedOk, Is.False, "Timed-out graceful stop requiring fallback kill must report failed, never ok:true");
            Assert.That(stopErr, Does.Contain("did not stop gracefully"));
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            Assert.That(ProcessHasExited(hungPid), Is.True, "Hung S9 process must genuinely exit after fallback kill");
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.True, "PG must remain up when S9 stops");

            // Now force pg_ctl stop to exit 1: StopGameAsync must notice pg_ctl stop failure and record LastError instead of silently ignoring!
            File.WriteAllText(env.PgFailStopFlagPath, "1");
            var (allOk, allErr) = await launcher.StopGameDetailedAsync(CancellationToken.None);
            Assert.That(allOk, Is.False);
            Assert.That(allErr ?? launcher.LastError, Does.Contain("database").Or.Contain("pg_ctl"), $"StopDatabase failure must not be silently swallowed ({hungPid})");
        }
        finally
        {
            GameLauncher.GracefulStopTimeout = prevStopTimeout;
        }
    }

    [Test]
    public async Task I264_S6OnlyStopKeepsPrimaryFlagSeparate_SecondarySelfHeals_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 1,
        });

        var launcher = env.CreateLauncher();
        await launcher.StartGameAsync(CancellationToken.None);

        var s6Pid = ReadPid(env.SaveDir, "server.pid");
        var s9Pid0 = ReadPid(env.SaveDir, "server-s9.pid");

        // Stop ONLY Season 6.3: _primaryIntentionalStop must NOT suppress S9 self-heal!
        Assert.That(await launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None), Is.True);
        Assert.That(ProcessHasExited(s6Pid), Is.True);
        Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);

        // Crash S9 externally while S6.3 is intentionally stopped.
        using (var s9Proc = Process.GetProcessById(s9Pid0))
        {
            s9Proc.Kill(entireProcessTree: true);
            s9Proc.WaitForExit(3000);
        }

        // Wait up to 12s for CrashWatch self-heal.
        var deadline = DateTime.UtcNow.AddSeconds(90);
        var healedPid = s9Pid0;
        while (DateTime.UtcNow < deadline)
        {
            var pidPath = Path.Combine(env.SaveDir, "server-s9.pid");
            if (File.Exists(pidPath))
            {
                healedPid = ReadPid(env.SaveDir, "server-s9.pid");
                if (healedPid != s9Pid0 && await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None))
                {
                    break;
                }
            }

            await Task.Delay(100);
        }

        Assert.That(healedPid, Is.Not.EqualTo(s9Pid0), "S9 must self-heal after unexpected exit even when only S6.3 was stopped");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None), Is.True);
        Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False, "S6.3 must remain intentionally stopped");

        await launcher.StopGameAsync(CancellationToken.None);
    }

    [Test]
    public async Task I264_EnsureDatabaseRunningChecksRealPostgresStatusAndGuardsSaveRestorePending_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var launcher = env.CreateLauncher();
        await launcher.StartGameAsync(CancellationToken.None);

        var pgStartCountBefore = CountOccurrences(ReadEventsText(env.PgLogPath), "PG_START");
        // Simulate PostgreSQL dying externally while cached _databaseStarted was true.
        File.Delete(env.PgRunningFlagPath);
        Assert.That(await launcher.RestartRealmAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None), Is.True);
        Assert.That(File.Exists(env.PgRunningFlagPath), Is.True, "EnsureDatabaseRunningUnlockedAsync must probe real PG status and restart PostgreSQL");
        Assert.That(CountOccurrences(ReadEventsText(env.PgLogPath), "PG_START"), Is.GreaterThan(pgStartCountBefore));

        // Now place a pending save-restore marker on disk: RestartRealmAsync / StartRealmAsync / RestartGameAsync MUST refuse to bypass it!
        var rootDir = Path.GetFullPath(Path.Combine(env.WebDir, ".."));
        await File.WriteAllTextAsync(Path.Combine(rootDir, "version.json"), """{"version":"1.0.7"}""");
        var updateFolder = Path.Combine(env.SaveDir, "updates", "1.0.8");
        Directory.CreateDirectory(updateFolder);
        UpdateApplier.WriteVerifyMarker(
            updateFolder,
            new UpdateApplier.VerifyMarker(
                UpdateApplier.VerifyMarker.CurrentVersion,
                Environment.ProcessId,
                "1.0.7",
                "1.0.8",
                Started: true,
                Confirmed: false,
                FilesBack: true,
                SaveBack: false));
        await File.WriteAllTextAsync(
            Path.Combine(updateFolder, "plan.json"),
            JsonSerializer.Serialize(new UpdatePlan(
                rootDir,
                "1.0.7",
                "1.0.8",
                updateFolder,
                Path.Combine(updateFolder, "backup"),
                [],
                [],
                "backup-before-1.0.8.zip",
                env.Options.WebPort,
                8095)));

        var s9Before = ReadPid(env.SaveDir, "server-s9.pid");
        var (s9RestartOk, s9RestartErr) = await launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
        Assert.That(s9RestartOk, Is.False);
        Assert.That(s9RestartErr, Does.Contain("backup-before-1.0.8.zip"));
        Assert.That(ReadPid(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9Before));

        var (s6RestartOk, s6RestartErr) = await launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None);
        Assert.That(s6RestartOk, Is.False);
        Assert.That(s6RestartErr, Does.Contain("backup-before-1.0.8.zip"));

        var (allRestartOk, allRestartErr) = await launcher.RestartGameDetailedAsync(CancellationToken.None);
        Assert.That(allRestartOk, Is.False);
        Assert.That(allRestartErr, Does.Contain("backup-before-1.0.8.zip"));

        await launcher.StopGameAsync(CancellationToken.None);
    }

    [Test]
    public async Task I264_SaveFailureAbortsRestartAndReportsFailed_Async()
    {
        var prevGracefulSave = GameLauncher.GracefulSaveTimeout;
        GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(3);
        try
        {
            using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:save-fail");
            var launcher = env.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, env);
            await launcher.StartGameAsync(CancellationToken.None);

            var oldS9Pid = ReadPid(env.SaveDir, "server-s9.pid");
            using var resp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            JsonDocument? finalDoc = null;
            if (resp.StatusCode == HttpStatusCode.Accepted)
            {
                var opId = GetString(doc.RootElement, "operationId")!;
                finalDoc = await PollOperationTerminalAsync(host.Client, opId);
            }

            var terminalRoot = finalDoc?.RootElement ?? doc.RootElement;
            try
            {
                Assert.That(GetBool(terminalRoot, "ok"), Is.False, $"Failed save during restart must NEVER return ok:true: {terminalRoot}");
                Assert.That(GetString(terminalRoot, "state"), Is.EqualTo("failed"), terminalRoot.ToString());
                Assert.That(GetString(terminalRoot, "error"), Does.Contain("save-players").Or.Contain("500"));
            }
            finally
            {
                finalDoc?.Dispose();
            }

            // Restart must have aborted before starting a replacement S9 process.
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            var afterStartCount = CountOccurrences(ReadEventsText(env.ServerEventsPath), "STARTED:s9:");
            Assert.That(afterStartCount, Is.EqualTo(1), "Aborted restart on failed save must not launch replacement S9 process");
            Assert.That(ProcessHasExited(oldS9Pid), Is.True);

            await launcher.StopGameAsync(CancellationToken.None);
        }
        finally
        {
            GameLauncher.GracefulSaveTimeout = prevGracefulSave;
        }
    }

    [Test]
    public async Task I264_Durability_DoubleClick_StopDuringStart_And_RestartAllDuringRealmRestart_Async()
    {
        // Scenario 1: Double-click Restart + Double-click Start on real OS child processes.
        using (var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:250"))
        {
            var launcher = env.CreateLauncher();
            await launcher.StartGameAsync(CancellationToken.None);

            var r1 = launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var r2 = launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var results = await Task.WhenAll(r1, r2);
            Assert.That(results.All(x => x.Ok), Is.True, "Double-click Restart must serialize cleanly and succeed both rounds");
            var s9Pid = ReadPid(env.SaveDir, "server-s9.pid");
            Assert.That(ProcessHasExited(s9Pid), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None), Is.True);

            var st1 = launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var st2 = launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var stResults = await Task.WhenAll(st1, st2);
            Assert.That(stResults.All(x => x.Ok), Is.True, "Double-click Start when running must remain idempotent with no duplicate child");
            Assert.That(ReadPid(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9Pid));

            await launcher.StopGameAsync(CancellationToken.None);
        }

        // Scenario 2: Stop during Start (both single realm S9 and StopGame during StartGame).
        using (var stopDuringStartEnv = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:4000\ns6:delay:4000"))
        {
            var launcher = stopDuringStartEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, stopDuringStartEnv);

            var sw = Stopwatch.StartNew();
            var startAllTask = host.Client.PostAsync("/api/control/start", null);
            await Task.Delay(250);
            var stopAllTask = host.Client.PostAsync("/api/control/stop", null);

            using var startResp = await startAllTask;
            using var stopResp = await stopAllTask;
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3.5)), "Stop during Start must cancel launch promptly rather than waiting full startup timeout");
            Assert.That(stopResp.IsSuccessStatusCode, Is.True);
            var stopBody = await stopResp.Content.ReadAsStringAsync();
            using (var stopJson = JsonDocument.Parse(stopBody))
            {
                if (stopResp.StatusCode == HttpStatusCode.Accepted)
                {
                    using var term = await PollOperationTerminalAsync(host.Client, GetString(stopJson.RootElement, "operationId")!);
                    Assert.That(GetBool(term.RootElement, "ok"), Is.True);
                }
            }

            if (startResp.StatusCode == HttpStatusCode.Accepted)
            {
                using var startJson = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
                using var term = await PollOperationTerminalAsync(host.Client, GetString(startJson.RootElement, "operationId")!);
                Assert.That(GetBool(term.RootElement, "ok"), Is.False, "Start cancelled by Stop must never report ok:true");
                Assert.That(GetString(term.RootElement, "state"), Is.EqualTo("failed"));
            }

            Assert.That(File.Exists(Path.Combine(stopDuringStartEnv.SaveDir, "server.pid")), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(stopDuringStartEnv.ConnectPort, CancellationToken.None), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(stopDuringStartEnv.S9ConnectPort, CancellationToken.None), Is.False);
        }

        // Also test StopRealm during slow StartRealm on S9 while S6 stays alive!
        using (var realmStopEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var launcher = realmStopEnv.CreateLauncher();
            await launcher.StartGameAsync(CancellationToken.None);
            var s6Pid = ReadPid(realmStopEnv.SaveDir, "server.pid");
            Assert.That(await launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None), Is.True);

            File.WriteAllText(realmStopEnv.BehaviorPath, "s9:delay:4000");
            var sw = Stopwatch.StartNew();
            var s9StartTask = launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            await Task.Delay(250);
            var s9StopTask = launcher.StopRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var (startOk, _) = await s9StartTask;
            var (stopOk, _) = await s9StopTask;
            sw.Stop();

            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3.5)), "StopRealm during StartRealm must interrupt wait cleanly");
            Assert.That(startOk, Is.False, "Interrupted StartRealm must not claim success");
            Assert.That(stopOk, Is.True);
            Assert.That(ReadPid(realmStopEnv.SaveDir, "server.pid"), Is.EqualTo(s6Pid), "S6.3 must remain running");
            Assert.That(await GameLauncher.IsPortOpenAsync(realmStopEnv.S9ConnectPort, CancellationToken.None), Is.False);
            await launcher.StopGameAsync(CancellationToken.None);
        }

        // Scenario 3: Restart-all triggered while a single-realm restart (S9) is already in progress.
        using (var raceEnv = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:450"))
        {
            var launcher = raceEnv.CreateLauncher();
            await using var host = await StartControlHostAsync(launcher, raceEnv);
            await launcher.StartGameAsync(CancellationToken.None);
            var initialS6 = ReadPid(raceEnv.SaveDir, "server.pid");
            var initialS9 = ReadPid(raceEnv.SaveDir, "server-s9.pid");
            var initialArena = ReadPid(raceEnv.SaveDir, "server-arena.pid");

            using var s9Resp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            Assert.That(s9Resp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            using var s9Doc = JsonDocument.Parse(await s9Resp.Content.ReadAsStringAsync());
            var s9OpId = GetString(s9Doc.RootElement, "operationId")!;

            await Task.Delay(120);
            using var allResp = await host.Client.PostAsync("/api/control/restart", null);
            using var allDoc = JsonDocument.Parse(await allResp.Content.ReadAsStringAsync());
            var allOpId = GetString(allDoc.RootElement, "operationId");

            using var s9Term = await PollOperationTerminalAsync(host.Client, s9OpId);
            Assert.That(GetBool(s9Term.RootElement, "ok"), Is.True, $"In-flight S9 restart failed: {s9Term.RootElement}");

            if (allResp.StatusCode == HttpStatusCode.Accepted)
            {
                using var allTerm = await PollOperationTerminalAsync(host.Client, allOpId!);
                Assert.That(GetBool(allTerm.RootElement, "ok"), Is.True, $"Queued Restart-all failed: {allTerm.RootElement}");
            }
            else
            {
                Assert.That(GetBool(allDoc.RootElement, "ok"), Is.True);
            }

            var finalS6 = ReadPid(raceEnv.SaveDir, "server.pid");
            var finalS9 = ReadPid(raceEnv.SaveDir, "server-s9.pid");
            var finalArena = ReadPid(raceEnv.SaveDir, "server-arena.pid");
            Assert.That(finalS6, Is.Not.EqualTo(initialS6));
            Assert.That(finalS9, Is.Not.EqualTo(initialS9));
            Assert.That(finalArena, Is.Not.EqualTo(initialArena));
            Assert.That(ProcessHasExited(initialS6), Is.True);
            Assert.That(ProcessHasExited(initialS9), Is.True);
            Assert.That(ProcessHasExited(initialArena), Is.True);
            Assert.That(ProcessHasExited(finalS6), Is.False);
            Assert.That(ProcessHasExited(finalS9), Is.False);
            Assert.That(ProcessHasExited(finalArena), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(raceEnv.ConnectPort, CancellationToken.None), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(raceEnv.S9ConnectPort, CancellationToken.None), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(raceEnv.ArenaConnectPort, CancellationToken.None), Is.True);

            await launcher.StopGameAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task ShouldFix5_ForceKillExplicitlyReportsRealmAndPossibleUnsavedProgressInEnAndVi_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:hang-shutdown");
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromMilliseconds(250);
        try
        {
            var readiness = CreateReadiness();
            var launcher = env.CreateLauncher(readiness);
            await launcher.StartGameAsync(CancellationToken.None);
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonSix, env.ConnectPort);
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonNine, env.S9ConnectPort);

            // Force-killing S9 after hung graceful shutdown must report failure AND explicitly warn in EN/VI about lost unsaved progress.
            var (ok, err) = await launcher.StopRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            Assert.That(ok, Is.False);
            Assert.That(err, Is.Not.Null.And.Not.Empty);
            Assert.That(err, Does.Contain("Season 9"));
            Assert.That(err, Does.Contain("force-killed").IgnoreCase);
            Assert.That(err, Does.Contain("unsaved progress").IgnoreCase);
            Assert.That(err, Does.Contain("buộc dừng").IgnoreCase);
            Assert.That(err, Does.Contain("chưa lưu").IgnoreCase);

            // Restart another round with S9 hung again, then test full StopGameDetailedAsync honest reporting too.
            await launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var (stopAllOk, stopAllErr) = await launcher.StopGameDetailedAsync(CancellationToken.None);
            Assert.That(stopAllOk, Is.False);
            Assert.That(stopAllErr, Does.Contain("Season 9"));
            Assert.That(stopAllErr, Does.Contain("unsaved progress").IgnoreCase);
            Assert.That(stopAllErr, Does.Contain("chưa lưu").IgnoreCase);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task MustFix1a_LiveUnkillableRealmAbortsRestoreAndLeavesProcessAndSaveUntouched_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s6:hang-shutdown");
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromMilliseconds(200);
        GameLauncher? launcher = null;
        try
        {
            var readiness = CreateReadiness();
            launcher = env.CreateLauncher(readiness);
            await launcher.StartGameAsync(CancellationToken.None);

            var s6Pid = ReadPid(env.SaveDir, "server.pid");
            var sentinelPath = Path.Combine(env.SaveDir, "live-sentinel.txt");
            File.WriteAllText(sentinelPath, "live-before-restore");
            var dumpFile = Path.Combine(env.SaveDir, "tmp-dump.sql");
            File.WriteAllText(dumpFile, "-- UNREACHABLE_DB_RESTORE\n");
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, dumpFile, utcNow: new DateTimeOffset(2026, 12, 17, 2, 30, 0, TimeSpan.Zero));
            File.Delete(dumpFile);
            File.WriteAllText(sentinelPath, "must-remain-untouched");

            // Simulate graceful stop failure AND fallback Kill failure: Season 6.3 remains alive on its OS PID.
            launcher.KillProcessForTests = _ => false;
            await using var host = await StartControlHostAsync(launcher, env);
            using var resp = await host.Client.PostAsJsonAsync("/api/control/restore", new { fileName = backup.FileName });
            var body = await resp.Content.ReadAsStringAsync();

            Assert.That((int)resp.StatusCode, Is.EqualTo(409), $"Restore must abort with 409 when a realm cannot stop: {body}");
            Assert.That(body, Does.Contain("restoreRealmsStillRunning"));
            Assert.That(ProcessHasExited(s6Pid), Is.False, "Unstoppable realm process must still be running untouched");
            Assert.That(File.ReadAllText(sentinelPath), Is.EqualTo("must-remain-untouched"), "Live save files must not be overwritten while realm runs");
        }
        finally
        {
            if (launcher is not null)
            {
                launcher.KillProcessForTests = null;

                // With the short timeout still set: this season never answers, and the normal one waits for minutes.
                await launcher.StopGameAsync(CancellationToken.None);
            }

            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task Shutdown2352a_ShutdownDuringActiveRestartSerializesAndSavesCleanly_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var readiness = CreateReadiness();
            var launcher = env.CreateLauncher(readiness);
            await launcher.StartGameAsync(CancellationToken.None);
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonSix, env.ConnectPort);
            MarkRealmReady(readiness, HnmoSeasonInstance.SeasonNine, env.S9ConnectPort);
            MarkRealmReady(readiness, HnmoSeasonInstance.Arena, env.ArenaConnectPort);

            var eventsBefore = ReadEventsText(env.ServerEventsPath).Length;

            // Slow down S9 graceful shutdown AND startup so /api/control/shutdown reliably arrives mid-i264 restart.
            File.WriteAllText(env.BehaviorPath, "s9:shutdown-delay:450\ns9:delay:300");
            await using var host = await StartControlHostAsync(launcher, env);
            using var restartResp = await host.Client.PostAsync("/api/control/realms/s9/restart", null);
            Assert.That(restartResp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));

            await Task.Delay(120);
            using var shutdownResp = await host.Client.PostAsync("/api/control/shutdown", null);
            var shutdownBody = await shutdownResp.Content.ReadAsStringAsync();

            Assert.That((int)shutdownResp.StatusCode, Is.EqualTo(200), $"Expected serialized shutdown to succeed, got {(int)shutdownResp.StatusCode}: {shutdownBody}");

            // Shutdown HTTP response must NOT return until realms + PostgreSQL are actually stopped.
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.False, "PostgreSQL must already be stopped before /api/control/shutdown returns HTTP 200");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False, "Season 6.3 must already be exited before /api/control/shutdown returns");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False, "Season 9 must already be exited before /api/control/shutdown returns");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False, "Arena must already be exited before /api/control/shutdown returns");

            using var doc = JsonDocument.Parse(shutdownBody);
            Assert.That(GetBool(doc.RootElement, "ok"), Is.True, shutdownBody);
            Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("done"), shutdownBody);
            Assert.That(GetBool(doc.RootElement, "realmsSaved"), Is.True, shutdownBody);
            Assert.That(GetBool(doc.RootElement, "allRealmsExited"), Is.True, shutdownBody);
            Assert.That(GetBool(doc.RootElement, "databaseStopped"), Is.True, shutdownBody);

            var tailEvents = ReadEventsText(env.ServerEventsPath)[eventsBefore..];
            Assert.That(tailEvents, Does.Contain("SAVED:s9:"), "In-flight S9 restart must finish graceful save without mid-restart Kill");
            Assert.That(tailEvents, Does.Contain("SHUTDOWN:s9:"), "In-flight S9 restart must complete graceful shutdown");
            Assert.That(tailEvents, Does.Contain("SAVED:s6:"), "Shutdown must save Season 6.3 players cleanly");
            Assert.That(tailEvents, Does.Contain("SHUTDOWN:s6:"), "Shutdown must stop Season 6.3 gracefully");
            Assert.That(tailEvents, Does.Contain("SAVED:arena:"), "Shutdown must save Arena players cleanly");
            Assert.That(tailEvents, Does.Contain("SHUTDOWN:arena:"), "Shutdown must stop Arena gracefully");
            Assert.That(ReadEventsText(env.PgLogPath), Does.Contain("PG_STOP"));

            var lastShutdownFile = Path.Combine(env.SaveDir, "last-shutdown.json");
            Assert.That(File.Exists(lastShutdownFile), Is.True, "last-shutdown.json must persist shutdown outcome");
            await using var inspectHost = await StartControlHostAsync(launcher, env);
            var statusJson = await inspectHost.Client.GetStringAsync("/api/control/status");
            using var statusDoc = JsonDocument.Parse(statusJson);
            Assert.That(statusDoc.RootElement.TryGetProperty("lastShutdown", out var lastShutdownEl), Is.True, statusJson);
            Assert.That(GetBool(lastShutdownEl, "ok"), Is.True, statusJson);
            Assert.That(GetBool(lastShutdownEl, "realmsSaved"), Is.True, statusJson);
            Assert.That(GetBool(lastShutdownEl, "databaseStopped"), Is.True, statusJson);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task Shutdown2352b_ShutdownReportsRealmSaveFailureAndPostgresStopFailureTruthfully_Async()
    {
        // Part 1: Hung realm forced kill -> must NOT report ok:true, and must surface exact failure to status & last-shutdown.json
        using (var hangEnv = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:hang-shutdown"))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromMilliseconds(250);
            try
            {
                var launcher = hangEnv.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                await using var host = await StartControlHostAsync(launcher, hangEnv);

                using var resp = await host.Client.PostAsync("/api/control/shutdown", null);
                var body = await resp.Content.ReadAsStringAsync();

                Assert.That((int)resp.StatusCode, Is.EqualTo(409), $"Shutdown with hung realm must not return 200 ok:true: {body}");
                using var doc = JsonDocument.Parse(body);
                Assert.That(GetBool(doc.RootElement, "ok"), Is.False, body);
                Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("failed"), body);
                Assert.That(GetBool(doc.RootElement, "realmsSaved"), Is.False, body);
                Assert.That(GetBool(doc.RootElement, "databaseStopped"), Is.True, body);
                Assert.That(body, Does.Contain("Season 9"));

                await using var inspectHost = await StartControlHostAsync(launcher, hangEnv);
                var statusBody = await inspectHost.Client.GetStringAsync("/api/control/status");
                using var statusDoc = JsonDocument.Parse(statusBody);
                Assert.That(statusDoc.RootElement.TryGetProperty("lastShutdown", out var lastShutdownEl), Is.True, statusBody);
                Assert.That(GetBool(lastShutdownEl, "ok"), Is.False, statusBody);
                Assert.That(GetBool(lastShutdownEl, "realmsSaved"), Is.False, statusBody);
                Assert.That(GetBool(lastShutdownEl, "databaseStopped"), Is.True, statusBody);
                Assert.That(GetString(lastShutdownEl, "error") ?? string.Empty, Does.Contain("Season 9"));
                Assert.That(File.Exists(Path.Combine(hangEnv.SaveDir, "last-shutdown.json")), Is.True);

                var trayRoot = Path.GetDirectoryName(hangEnv.SaveDir)!;
                var trayRecord = HNMO.Tray.TrayState.ReadLastShutdown(trayRoot);
                Assert.That(trayRecord, Is.Not.Null);
                Assert.That(HNMO.Tray.TrayState.FormatLastShutdownNotice(trayRecord, "en"), Does.Contain("Season 9"));
                Assert.That(HNMO.Tray.TrayState.FormatLastShutdownNotice(trayRecord, "vi"), Does.Contain("Season 9"));
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
            }
        }

        // Part 2: PostgreSQL pg_ctl stop failure -> must surface realmsSaved:true, databaseStopped:false truthfully
        using (var pgFailEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
            try
            {
                var launcher = pgFailEnv.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                File.WriteAllText(pgFailEnv.PgFailStopFlagPath, "FAIL");
                await using var host = await StartControlHostAsync(launcher, pgFailEnv);

                using var resp = await host.Client.PostAsync("/api/control/shutdown", null);
                var body = await resp.Content.ReadAsStringAsync();

                Assert.That((int)resp.StatusCode, Is.EqualTo(409), $"Shutdown when pg_ctl stop fails must not return 200 ok:true: {body}");
                using var doc = JsonDocument.Parse(body);
                Assert.That(GetBool(doc.RootElement, "ok"), Is.False, body);
                Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("failed"), body);
                Assert.That(GetBool(doc.RootElement, "realmsSaved"), Is.True, body);
                Assert.That(GetBool(doc.RootElement, "allRealmsExited"), Is.True, body);
                Assert.That(GetBool(doc.RootElement, "databaseStopped"), Is.False, body);
                Assert.That(GetString(doc.RootElement, "error") ?? string.Empty, Does.Contain("pg_ctl"));

                await using var inspectHost = await StartControlHostAsync(launcher, pgFailEnv);
                var statusBody = await inspectHost.Client.GetStringAsync("/api/control/status");
                using var statusDoc = JsonDocument.Parse(statusBody);
                Assert.That(statusDoc.RootElement.TryGetProperty("lastShutdown", out var lastShutdownEl), Is.True, statusBody);
                Assert.That(GetBool(lastShutdownEl, "ok"), Is.False, statusBody);
                Assert.That(GetBool(lastShutdownEl, "realmsSaved"), Is.True, statusBody);
                Assert.That(GetBool(lastShutdownEl, "databaseStopped"), Is.False, statusBody);
                Assert.That(File.Exists(Path.Combine(pgFailEnv.SaveDir, "last-shutdown.json")), Is.True);

                var trayRoot = Path.GetDirectoryName(pgFailEnv.SaveDir)!;
                var trayRecord = HNMO.Tray.TrayState.ReadLastShutdown(trayRoot);
                Assert.That(trayRecord, Is.Not.Null);
                Assert.That(HNMO.Tray.TrayState.FormatLastShutdownNotice(trayRecord, "en"), Does.Contain("PostgreSQL").And.Contain("pg_ctl"));
                Assert.That(HNMO.Tray.TrayState.FormatLastShutdownNotice(trayRecord, "vi"), Does.Contain("PostgreSQL").And.Contain("pg_ctl"));
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
            }
        }
    }

    [Test]
    public async Task ShouldFix7806671252_AbortingHttpRequestMidRestartOrSyncStillCompletesCleanly_Async()
    {
        // Part 1: Aborting the browser/HTTP request mid-S6.3 restart (after stop/save begins) must NOT leave S6.3 down with _primaryIntentionalStop=true.
        using (var s6Env = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            var prevWaitWindow = GameLauncher.EndpointWaitWindow;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
            GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(5);
            try
            {
                var launcher = s6Env.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                var initialS6Pid = ReadPid(s6Env.SaveDir, "server.pid");
                var eventsOffset = ReadEventsText(s6Env.ServerEventsPath).Length;

                File.WriteAllText(s6Env.BehaviorPath, "s6:shutdown-delay:500\ns6:delay:300");
                await using var host = await StartControlHostAsync(launcher, s6Env);

                using var reqCts = new CancellationTokenSource();
                var postTask = host.Client.PostAsync("/api/control/realms/s6/restart", null, reqCts.Token);

                // Deterministically wait until S6.3 save/stop step is actually underway before aborting the HTTP connection.
                var reachedStopDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < reachedStopDeadline)
                {
                    var tail = ReadEventsText(s6Env.ServerEventsPath)[eventsOffset..];
                    if (tail.Contains("SAVED:s6:", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                reqCts.Cancel();
                try
                {
                    using var _ = await postTask;
                }
                catch (OperationCanceledException)
                {
                }

                // Wait for background restart operation to finish cleanly despite HTTP client abort.
                var deadline = DateTime.UtcNow.AddSeconds(10);
                var restarted = false;
                while (DateTime.UtcNow < deadline)
                {
                    var pidPath = Path.Combine(s6Env.SaveDir, "server.pid");
                    if (File.Exists(pidPath))
                    {
                        var currentPid = ReadPidOr(pidPath, initialS6Pid);
                        if (currentPid != initialS6Pid && await GameLauncher.IsPortOpenAsync(s6Env.ConnectPort, CancellationToken.None))
                        {
                            restarted = true;
                            break;
                        }
                    }

                    await Task.Delay(50);
                }

                Assert.That(restarted, Is.True, "Season 6.3 must finish restarting to a new listening PID even when HTTP request aborts mid-restart");
                Assert.That(ProcessHasExited(initialS6Pid), Is.True, "Old Season 6.3 process must have exited");
                await launcher.StopGameAsync(CancellationToken.None);
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
                GameLauncher.EndpointWaitWindow = prevWaitWindow;
            }
        }

        // Part 2: Aborting the HTTP request mid-/api/control/seasons/sync must NOT cancel starting the secondary realm mid-sync.
        using (var syncEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            try
            {
                var launcher = syncEnv.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                Assert.That(await launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None), Is.True);

                File.WriteAllText(syncEnv.BehaviorPath, "s9:delay:500");
                await using var host = await StartControlHostAsync(launcher, syncEnv);
                using (var syncCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(120)))
                {
                    try
                    {
                        using var _ = await host.Client.PostAsync("/api/control/seasons/sync", null, syncCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }

                // Wait for S9 secondary startup started by /seasons/sync to finish despite HTTP abort.
                var deadline = DateTime.UtcNow.AddSeconds(10);
                var s9Started = false;
                while (DateTime.UtcNow < deadline)
                {
                    if (File.Exists(Path.Combine(syncEnv.SaveDir, "server-s9.pid"))
                        && await GameLauncher.IsPortOpenAsync(syncEnv.S9ConnectPort, CancellationToken.None))
                    {
                        s9Started = true;
                        break;
                    }

                    await Task.Delay(50);
                }

                Assert.That(s9Started, Is.True, "/api/control/seasons/sync must not bind its lifecycle startup to ctx.RequestAborted");
                await launcher.StopGameAsync(CancellationToken.None);
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
            }
        }
    }

    [Test]
    public async Task NitA_ExecuteBackupRestoreClearsActiveRestoreRunIdOnEarlyValidationFailure_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var launcher = env.CreateLauncher();
        Directory.CreateDirectory(env.SaveDir);

        // Create a backup archive whose database.sql fails InspectDumpSectionsAsync (unterminated/disallowed section) BEFORE inner try.
        var badSql = Path.Combine(env.SaveDir, "bad-restore-dump.sql");
        File.WriteAllText(badSql, "-- HNMO_DB_BEGIN evil_not_allowlisted\nSELECT 1;\n-- HNMO_DB_END evil_not_allowlisted\n");
        var backup = ControlOperations.CreateBackupZip(env.SaveDir, badSql, utcNow: new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        File.Delete(badSql);

        var thrown = Assert.ThrowsAsync<InvalidDataException>(() =>
            launcher.ExecuteBackupRestoreAsync(env.SaveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, CancellationToken.None));
        Assert.That(thrown, Is.Not.Null);
        Assert.That(launcher.IsRestoreInProgress, Is.False);
        Assert.That(launcher.ActiveRestoreRunId, Is.Null, "ActiveRestoreRunId must be cleared in outer finally even on early validation exception");
    }

    [Test]
    public async Task NitB_RestartAllRefusedAfterShutdownCompletedInSameEpoch_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());
            await launcher.StartGameAsync(CancellationToken.None);
            await using var host = await StartControlHostAsync(launcher, env);

            using var shutdownResp = await host.Client.PostAsync("/api/control/shutdown", null);
            Assert.That((int)shutdownResp.StatusCode, Is.EqualTo(200), await shutdownResp.Content.ReadAsStringAsync());

            await using var postHost = await StartControlHostAsync(launcher, env);
            using var restartResp = await postHost.Client.PostAsync("/api/control/restart", null);
            var restartBody = await restartResp.Content.ReadAsStringAsync();

            Assert.That((int)restartResp.StatusCode, Is.EqualTo(409), $"restart-all after shutdown must be refused: {restartBody}");
            using var doc = JsonDocument.Parse(restartBody);
            Assert.That(GetBool(doc.RootElement, "ok"), Is.False, restartBody);
            Assert.That(GetString(doc.RootElement, "state"), Is.EqualTo("failed"), restartBody);
            Assert.That(GetString(doc.RootElement, "error") ?? string.Empty, Does.Contain("shutdown").IgnoreCase);

            var (directOk, directErr) = await launcher.RestartGameDetailedAsync(CancellationToken.None);
            Assert.That(directOk, Is.False);
            Assert.That(directErr, Does.Contain("shutdown").IgnoreCase);
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.False, "Refused restart-all must keep PostgreSQL stopped");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task NitC_RequestAbortedDecoupled_S9Restart_RestartAll_AndCrashWatchSelfHeal_Async()
    {
        // Part 1: /api/control/realms/s9/restart with HTTP client abort mid-restart completes cleanly and preserves S6 PID.
        using (var s9Env = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            var prevWaitWindow = GameLauncher.EndpointWaitWindow;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
            GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(5);
            try
            {
                var launcher = s9Env.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                var s6PidBefore = ReadPid(s9Env.SaveDir, "server.pid");
                var s9PidBefore = ReadPid(s9Env.SaveDir, "server-s9.pid");
                var offset = ReadEventsText(s9Env.ServerEventsPath).Length;

                File.WriteAllText(s9Env.BehaviorPath, "s9:shutdown-delay:500\ns9:delay:300");
                await using var host = await StartControlHostAsync(launcher, s9Env);

                using var cts = new CancellationTokenSource();
                var postTask = host.Client.PostAsync("/api/control/realms/s9/restart", null, cts.Token);
                var waitDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < waitDeadline)
                {
                    var text = ReadEventsText(s9Env.ServerEventsPath);
                    if (text.Length > offset && text[offset..].Contains("SAVED:s9:", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                cts.Cancel();
                try { using var _ = await postTask; } catch (OperationCanceledException) { }

                var deadline = DateTime.UtcNow.AddSeconds(10);
                var s9Restarted = false;
                while (DateTime.UtcNow < deadline)
                {
                    var pidPath = Path.Combine(s9Env.SaveDir, "server-s9.pid");
                    if (File.Exists(pidPath))
                    {
                        var pid = ReadPidOr(pidPath, s9PidBefore);
                        if (pid != s9PidBefore && await GameLauncher.IsPortOpenAsync(s9Env.S9ConnectPort, CancellationToken.None))
                        {
                            s9Restarted = true;
                            break;
                        }
                    }

                    await Task.Delay(50);
                }

                Assert.That(s9Restarted, Is.True, "S9 restart must finish even when HTTP request aborts mid-restart");
                Assert.That(ReadPid(s9Env.SaveDir, "server.pid"), Is.EqualTo(s6PidBefore), "S6 PID must remain unchanged");
                await launcher.StopGameAsync(CancellationToken.None);
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
                GameLauncher.EndpointWaitWindow = prevWaitWindow;
            }
        }

        // Part 2: /api/control/restart (restart-all) with HTTP client abort mid-restart restarts all realms cleanly.
        using (var allEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            var prevWaitWindow = GameLauncher.EndpointWaitWindow;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
            GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(5);
            try
            {
                var launcher = allEnv.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                var s6Before = ReadPid(allEnv.SaveDir, "server.pid");
                var s9Before = ReadPid(allEnv.SaveDir, "server-s9.pid");
                var arenaBefore = ReadPid(allEnv.SaveDir, "server-arena.pid");
                var offset = ReadEventsText(allEnv.ServerEventsPath).Length;

                File.WriteAllText(allEnv.BehaviorPath, "s6:shutdown-delay:500\ns6:delay:250");
                await using var host = await StartControlHostAsync(launcher, allEnv);
                using var cts = new CancellationTokenSource();
                var postTask = host.Client.PostAsync("/api/control/restart", null, cts.Token);
                var waitDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < waitDeadline)
                {
                    var text = ReadEventsText(allEnv.ServerEventsPath);
                    if (text.Length > offset && text[offset..].Contains("SAVED:s6:", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                cts.Cancel();
                try { using var _ = await postTask; } catch (OperationCanceledException) { }

                var deadline = DateTime.UtcNow.AddSeconds(90);
                var allRestarted = false;
                while (DateTime.UtcNow < deadline)
                {
                    var s6Path = Path.Combine(allEnv.SaveDir, "server.pid");
                    var s9Path = Path.Combine(allEnv.SaveDir, "server-s9.pid");
                    var arenaPath = Path.Combine(allEnv.SaveDir, "server-arena.pid");
                    if (File.Exists(s6Path) && File.Exists(s9Path) && File.Exists(arenaPath))
                    {
                        var s6Now = ReadPid(allEnv.SaveDir, "server.pid");
                        var s9Now = ReadPid(allEnv.SaveDir, "server-s9.pid");
                        var arenaNow = ReadPid(allEnv.SaveDir, "server-arena.pid");
                        if (s6Now != s6Before && s9Now != s9Before && arenaNow != arenaBefore
                            && await GameLauncher.IsPortOpenAsync(allEnv.ConnectPort, CancellationToken.None)
                            && await GameLauncher.IsPortOpenAsync(allEnv.S9ConnectPort, CancellationToken.None)
                            && await GameLauncher.IsPortOpenAsync(allEnv.ArenaConnectPort, CancellationToken.None))
                        {
                            allRestarted = true;
                            break;
                        }
                    }

                    await Task.Delay(50);
                }

                Assert.That(allRestarted, Is.True, "restart-all must complete for S6.3, S9, and Arena despite HTTP client abort mid-restart");
                await launcher.StopGameAsync(CancellationToken.None);
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
                GameLauncher.EndpointWaitWindow = prevWaitWindow;
            }
        }

        // Part 3: After HTTP-aborted S6.3 restart completes, CrashWatch must still self-heal S6.3 (never left with _primaryIntentionalStop=true).
        using (var healEnv = CreateStubMultiRealmEnv(s9DataAvailable: true))
        {
            MaintenanceSettings.Save(healEnv.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = true,
                MaxCrashRestartsPerHour = 10,
                CrashRestartDelaySeconds = 1,
            });
            var prevWebReady = GameLauncher.WebReadyTimeout;
            var prevGraceful = GameLauncher.GracefulStopTimeout;
            var prevWaitWindow = GameLauncher.EndpointWaitWindow;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
            GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(5);
            try
            {
                var launcher = healEnv.CreateLauncher(CreateReadiness());
                await launcher.StartGameAsync(CancellationToken.None);
                var s6Pid0 = ReadPid(healEnv.SaveDir, "server.pid");
                var offset = ReadEventsText(healEnv.ServerEventsPath).Length;

                File.WriteAllText(healEnv.BehaviorPath, "s6:shutdown-delay:450\ns6:delay:250");
                await using var host = await StartControlHostAsync(launcher, healEnv);
                using var cts = new CancellationTokenSource();
                var postTask = host.Client.PostAsync("/api/control/realms/s6/restart", null, cts.Token);
                var waitDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < waitDeadline)
                {
                    var text = ReadEventsText(healEnv.ServerEventsPath);
                    if (text.Length > offset && text[offset..].Contains("SAVED:s6:", StringComparison.Ordinal))
                    {
                        break;
                    }

                    await Task.Delay(25);
                }

                cts.Cancel();
                try { using var _ = await postTask; } catch (OperationCanceledException) { }

                var restartedPid = s6Pid0;
                var restartDeadline = DateTime.UtcNow.AddSeconds(15);
                while (DateTime.UtcNow < restartDeadline)
                {
                    var pidPath = Path.Combine(healEnv.SaveDir, "server.pid");
                    var recent = launcher.RecentOperations();
                    var opDone = recent.Any(o => o.Action == "restart" && o.Season == "s6" && o.State == "done");
                    if (opDone && File.Exists(pidPath))
                    {
                        var candidate = ReadPidOr(pidPath, s6Pid0);
                        if (candidate != s6Pid0 && await GameLauncher.IsPortOpenAsync(healEnv.ConnectPort, CancellationToken.None))
                        {
                            restartedPid = candidate;
                            break;
                        }
                    }

                    await Task.Delay(50);
                }

                Assert.That(restartedPid, Is.Not.EqualTo(s6Pid0));
                File.WriteAllText(healEnv.BehaviorPath, string.Empty);

                // Kill the newly restarted S6.3 process: CrashWatch must self-heal it to a fresh PID!
                using (var proc = Process.GetProcessById(restartedPid))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }

                var healedPid = restartedPid;
                var healDeadline = DateTime.UtcNow.AddSeconds(25);
                while (DateTime.UtcNow < healDeadline)
                {
                    var pidPath = Path.Combine(healEnv.SaveDir, "server.pid");
                    if (File.Exists(pidPath))
                    {
                        var candidate = ReadPidOr(pidPath, restartedPid);
                        if (candidate != restartedPid && await GameLauncher.IsPortOpenAsync(healEnv.ConnectPort, CancellationToken.None))
                        {
                            healedPid = candidate;
                            break;
                        }
                    }

                    await Task.Delay(100);
                }

                Assert.That(healedPid, Is.Not.EqualTo(restartedPid), "CrashWatch must self-heal S6.3 after HTTP-aborted restart");
                Assert.That(await GameLauncher.IsPortOpenAsync(healEnv.ConnectPort, CancellationToken.None), Is.True);
                await launcher.StopGameAsync(CancellationToken.None);
            }
            finally
            {
                GameLauncher.WebReadyTimeout = prevWebReady;
                GameLauncher.GracefulStopTimeout = prevGraceful;
                GameLauncher.EndpointWaitWindow = prevWaitWindow;
            }
        }
    }

    [Test]
    public async Task RestoreEndpoint_RestartsEnabledRealmsRespectingArenaRules_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());
            await launcher.StartGameAsync(CancellationToken.None);

            // Save a backup where S6 is disabled, S9 is enabled, and Arena is enabled (Arena runs with any one other season).
            var settingsPath = env.Options.SettingsFilePath!;
            var settings = HostSettingsStore.TryLoad(settingsPath)!;
            settings.SeasonSixEnabled = false;
            settings.SeasonNineEnabled = true;
            settings.ArenaEnabled = true;
            settings.ClassicEnabled = false;
            HostSettingsStore.Save(settingsPath, settings);
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, utcNow: new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero));

            // Restore S6+S9+Arena on disk before calling /api/control/restore so restore brings back Season 9 and the Arena only.
            settings.SeasonSixEnabled = true;
            HostSettingsStore.Save(settingsPath, settings);

            await using var host = await StartControlHostAsync(launcher, env);
            using var resp = await host.Client.PostAsJsonAsync("/api/control/restore", new { fileName = backup.FileName });
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That((int)resp.StatusCode, Is.EqualTo(200), body);
            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("restarted").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Realms restarted.").And.Not.Contain("Start HNMO"));

            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.True, "Enabled S9 must restart after restore.");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False, "Disabled S6 must stay stopped.");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.True, "The Arena must restart with Season 9, its one other season.");
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task RestoreEndpoint_DoesNotReportRealmsRestarted_WhenEnabledRealmFailsToStayUp_Async()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());
            await launcher.StartGameAsync(CancellationToken.None);

            var settingsPath = env.Options.SettingsFilePath!;
            var settings = HostSettingsStore.TryLoad(settingsPath)!;
            settings.SeasonSixEnabled = true;
            settings.SeasonNineEnabled = true;
            settings.ArenaEnabled = false;
            settings.ClassicEnabled = false;
            HostSettingsStore.Save(settingsPath, settings);
            var backup = ControlOperations.CreateBackupZip(env.SaveDir, utcNow: new DateTimeOffset(2026, 12, 22, 2, 0, 0, TimeSpan.Zero));

            // Make S9 crash on startup after restore so S6 starts but S9 is not up.
            File.WriteAllText(env.BehaviorPath, "s9:crash");

            await using var host = await StartControlHostAsync(launcher, env);
            using var resp = await host.Client.PostAsJsonAsync("/api/control/restore", new { fileName = backup.FileName });
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That((int)resp.StatusCode, Is.EqualTo(200), body);
            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("restarted").GetBoolean(), Is.False);
            var msg = doc.RootElement.GetProperty("message").GetString()!;
            Assert.That(msg, Does.Not.Contain("Realms restarted."));
            Assert.That(msg, Does.Contain("s9"));
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    private static string ReadEventsText(string path)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                return sr.ReadToEnd();
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(15);
            }
        }

        return string.Empty;
    }

    private static bool ProcessHasExited(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static RealmReadiness CreateReadiness() =>
        new(new NoopRelayFactory(), new RealmEndpointCatalog(() => [], new HttpClient(), () => null), NullLogger.Instance, new ProxyHeader.OffsetSetting(0, null));

    private static void MarkRealmReady(RealmReadiness readiness, string season, int connectPort)
    {
        readiness.Store(new RealmReadinessState(
            season,
            ReadinessStates.Ready,
            true,
            true,
            true,
            connectPort,
            DateTime.UtcNow,
            DateTime.UtcNow,
            null,
            [],
            [],
            null,
            null,
            null,
            null));
    }

    /// <summary>Reads the program's id while the launcher may write the file just now: then the given one, and the caller looks again.</summary>
    private static int ReadPidOr(string path, int otherwise)
    {
        try
        {
            return int.TryParse(File.ReadAllText(path).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), out var pid) ? pid : otherwise;
        }
        catch (IOException)
        {
            return otherwise;
        }
    }

    private static int ReadPid(string saveDir, string fileName)
    {
        var path = Path.Combine(saveDir, fileName);
        Assert.That(File.Exists(path), Is.True, $"Expected PID file {fileName} to exist");
        var first = File.ReadAllText(path).Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return int.Parse(first);
    }

    private static bool GetBool(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static async Task<JsonDocument> PollOperationTerminalAsync(HttpClient client, string opId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            using var resp = await client.GetAsync($"/api/control/operations/{Uri.EscapeDataString(opId)}");
            Assert.That((int)resp.StatusCode, Is.EqualTo(200), "Operation status endpoint must return 200 for tracked op");
            var body = await resp.Content.ReadAsStringAsync();
            var doc = JsonDocument.Parse(body);
            var state = GetString(doc.RootElement, "state");
            if (state is "done" or "failed")
            {
                return doc;
            }

            doc.Dispose();
            await Task.Delay(50);
        }

        throw new TimeoutException($"Operation {opId} remained pending past deadline");
    }

    private static async Task<ControlHostHandle> StartControlHostAsync(GameLauncher launcher, StubMultiRealmEnv env)
    {
        var hostSecret = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
        env.Options.HostSetupToken = hostSecret;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, env.Options, env.WebDir, env.WebDir, http, NullLogger.Instance);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);
        return new ControlHostHandle(app, client, http);
    }

    private sealed class ControlHostHandle(WebApplication app, HttpClient client, HttpClient innerHttp) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            innerHttp.Dispose();
        }
    }

    private sealed class NoopRelayFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static StubMultiRealmEnv CreateStubMultiRealmEnv(bool s9DataAvailable, string? behaviorLine = null)
    {
        var work = Path.Combine(Path.GetTempPath(), "hnmo-i264-" + Guid.NewGuid().ToString("N"));
        var webDir = Path.Combine(work, "web");
        var saveDir = Path.Combine(work, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(work, "server");
        var pgBin = Path.Combine(work, "postgres", "bin");
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(pgBin);

        var (connectPort, adminPort, dbPort, webPort) = ReservePortGroup();
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
        });

        var eventsPath = Path.Combine(work, "server-events.log");
        var pgLogPath = Path.Combine(work, "pg.log");
        var pgRunningFlag = Path.Combine(dbDir, "db-running.flag");
        var pgFailStopFlag = Path.Combine(work, "pg-fail-stop.flag");
        var behaviorPath = Path.Combine(serverDir, "stub-behavior.txt");
        if (!string.IsNullOrWhiteSpace(behaviorLine))
        {
            File.WriteAllText(behaviorPath, behaviorLine);
        }

        File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
        File.WriteAllText(
            Path.Combine(serverDir, "stub-config.txt"),
            $"{eventsPath}\n{adminPort}\n{connectPort}\n{pgRunningFlag}\n{behaviorPath}\n");

        var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
        CompileStubExe(
            pgBin,
            "pg_ctl.exe",
            $$"""
            using System;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;
            class Program {
                static void Tell(int port, string command) {
                    using (var client = new TcpClient()) {
                        client.Connect(IPAddress.Loopback, port);
                        var bytes = Encoding.ASCII.GetBytes(command + "\n");
                        var stream = client.GetStream();
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                        var buf = new byte[8];
                        stream.Read(buf, 0, buf.Length);
                    }
                }
                static int Main(string[] args) {
                    string cmd = args.Length > 0 ? args[0] : "";
                    string flag = @"{{pgRunningFlag}}";
                    string log = @"{{pgLogPath}}";
                    string failStop = @"{{pgFailStopFlag}}";
                    int ctrlPort = {{dbController.ControlPort}};
                    if (cmd == "start") {
                        File.WriteAllText(flag, "RUNNING");
                        Tell(ctrlPort, "START");
                        File.AppendAllText(log, "PG_START\n");
                        return 0;
                    }
                    if (cmd == "status") {
                        if (File.Exists(flag)) return 0;
                        try { Tell(ctrlPort, "STOP"); } catch { }
                        return 1;
                    }
                    if (cmd == "stop") {
                        if (File.Exists(failStop)) {
                            File.AppendAllText(log, "PG_STOP_FAILED\n");
                            Console.Error.WriteLine("simulated pg_ctl stop failure");
                            return 1;
                        }
                        if (File.Exists(flag)) File.Delete(flag);
                        Tell(ctrlPort, "STOP");
                        File.AppendAllText(log, "PG_STOP\n");
                        return 0;
                    }
                    return 0;
                }
            }
            """);

        CompileStubExe(
            pgBin,
            "psql.exe",
            $$"""
            using System;
            using System.IO;
            class Program {
                static int Main(string[] args) {
                    string flag = @"{{pgRunningFlag}}";
                    if (!File.Exists(flag)) {
                        Console.Error.WriteLine("database not running");
                        return 1;
                    }
                    string cmd = "";
                    for (int i = 0; i < args.Length - 1; i++) {
                        if (args[i] == "-c") cmd = args[i + 1];
                    }
                    if (cmd.IndexOf("SHOW max_connections", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("300");
                    } else if (cmd.IndexOf("SELECT 1 FROM pg_database", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("1");
                    }
                    return 0;
                }
            }
            """);

        CompileStubExe(
            serverDir,
            "HNMO.Startup.exe",
            """
            using System;
            using System.Diagnostics;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;
            using System.Threading;
            class Program {
                static void AppendEvent(string path, string line) {
                    for (int attempt = 0; attempt < 100; attempt++) {
                        try {
                            // Only FileShare.None keeps a second writer out on Linux too; two servers stopping at once lost a line.
                            using (var gate = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                            using (var sw = new StreamWriter(fs, Encoding.UTF8)) {
                                sw.WriteLine(line);
                            }
                            return;
                        } catch (IOException) {
                            Thread.Sleep(5);
                        }
                    }
                }
                static int Main(string[] args) {
                    string[] cfg = File.ReadAllLines("stub-config.txt");
                    string eventsPath = cfg[0].Trim();
                    int baseAdmin = int.Parse(cfg[1].Trim());
                    int baseConnect = int.Parse(cfg[2].Trim());
                    string pgFlag = cfg[3].Trim();
                    string behaviorPath = cfg[4].Trim();

                    string seasonEnv = Environment.GetEnvironmentVariable("HNMO_SEASON");
                    string season = string.IsNullOrEmpty(seasonEnv) ? "s6" : seasonEnv.Trim().ToLowerInvariant();
                    string urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? ("http://127.0.0.1:" + baseAdmin);
                    int adminPort = new Uri(urls.Split(';')[0]).Port;
                    int csPort = season == "s9" ? baseConnect + 100 : (season == "arena" ? baseConnect + 200 : baseConnect);
                    string shutdownToken = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? "";
                    string hostToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") ?? "";
                    int pid = Process.GetCurrentProcess().Id;

                    string behavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                    if (behavior.IndexOf(season + ":crash", StringComparison.OrdinalIgnoreCase) >= 0) {
                        AppendEvent(eventsPath, "CRASH:" + season + ":" + pid);
                        return 1;
                    }
                    if (behavior.IndexOf(season + ":delay:", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string[] parts = behavior.Split(new[] { ':', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < parts.Length - 2; i++) {
                            if (string.Equals(parts[i], season, StringComparison.OrdinalIgnoreCase) && parts[i + 1] == "delay") {
                                int ms;
                                if (int.TryParse(parts[i + 2], out ms)) Thread.Sleep(ms);
                            }
                        }
                    }

                    bool hangShutdown = behavior.IndexOf(season + ":hang-shutdown", StringComparison.OrdinalIgnoreCase) >= 0;

                    TcpListener csListener = new TcpListener(IPAddress.Loopback, csPort);
                    csListener.Start();
                    TcpListener adminListener = new TcpListener(IPAddress.Loopback, adminPort);
                    adminListener.Start();
                    AppendEvent(eventsPath, "STARTED:" + season + ":" + pid);

                    bool running = true;
                    while (running) {
                        TcpClient client = null;
                        try {
                            client = adminListener.AcceptTcpClient();
                        } catch {
                            break;
                        }
                        using (client) {
                            try {
                                NetworkStream ns = client.GetStream();
                                ns.ReadTimeout = 2000;
                                byte[] buf = new byte[8192];
                                int read = ns.Read(buf, 0, buf.Length);
                                if (read <= 0) continue;
                                string reqText = Encoding.UTF8.GetString(buf, 0, read);
                                string firstLine = reqText.Split('\n')[0].Trim();
                                string pgState = File.Exists(pgFlag) ? "PG_UP" : "PG_DOWN";
                                string respBody = "{\"ok\":true}";
                                string status = "200 OK";

                                if (firstLine.StartsWith("POST /api/internal/save-players", StringComparison.OrdinalIgnoreCase)) {
                                    status = "404 Not Found";
                                    respBody = "{}";
                                } else if (firstLine.StartsWith("POST /api/host-setup/update-notice", StringComparison.OrdinalIgnoreCase)) {
                                    string latestBehavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                                    if (latestBehavior.IndexOf(season + ":save-fail", StringComparison.OrdinalIgnoreCase) >= 0) {
                                        AppendEvent(eventsPath, "SAVE_FAIL:" + season + ":" + pid + ":" + pgState);
                                        status = "500 Internal Server Error";
                                        respBody = "{\"ok\":false,\"error\":\"simulated save failure\"}";
                                    } else {
                                        AppendEvent(eventsPath, "SAVED:" + season + ":" + pid + ":" + pgState);
                                        respBody = "{\"players\":1,\"saved\":1}";
                                    }
                                } else if (firstLine.StartsWith("POST /api/internal/shutdown", StringComparison.OrdinalIgnoreCase)) {
                                    bool tokenOk = !string.IsNullOrEmpty(shutdownToken) && reqText.IndexOf(shutdownToken, StringComparison.Ordinal) >= 0;
                                    string latestBehavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                                    bool hangNow = hangShutdown || latestBehavior.IndexOf(season + ":hang-shutdown", StringComparison.OrdinalIgnoreCase) >= 0;
                                    int shutdownDelayMs = 0;
                                    if (!hangNow && latestBehavior.IndexOf(season + ":shutdown-delay:", StringComparison.OrdinalIgnoreCase) >= 0) {
                                        string[] parts = latestBehavior.Split(new[] { ':', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                                        for (int i = 0; i < parts.Length - 2; i++) {
                                            if (string.Equals(parts[i], season, StringComparison.OrdinalIgnoreCase) && parts[i + 1] == "shutdown-delay") {
                                                int ms;
                                                if (int.TryParse(parts[i + 2], out ms)) shutdownDelayMs = ms;
                                            }
                                        }
                                    }
                                    if (!tokenOk) {
                                        status = "403 Forbidden";
                                        respBody = "{\"ok\":false}";
                                    } else if (hangNow) {
                                        AppendEvent(eventsPath, "SHUTDOWN_HANG:" + season + ":" + pid + ":" + pgState);
                                        byte[] b = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 11\r\n\r\n{\"ok\":true}");
                                        ns.Write(b, 0, b.Length);
                                        Thread.Sleep(60000);
                                        continue;
                                    } else {
                                        if (shutdownDelayMs > 0) Thread.Sleep(shutdownDelayMs);
                                        AppendEvent(eventsPath, "SHUTDOWN:" + season + ":" + pid + ":" + pgState);
                                        running = false;
                                    }
                                }

                                byte[] payload = Encoding.UTF8.GetBytes(respBody);
                                byte[] headers = Encoding.UTF8.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                                ns.Write(headers, 0, headers.Length);
                                ns.Write(payload, 0, payload.Length);
                            } catch {
                            }
                        }
                    }

                    try { adminListener.Stop(); } catch { }
                    try { csListener.Stop(); } catch { }
                    return 0;
                }
            }
            """);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = pgBin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = "test",
            HostSetupToken = "test-host-token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            SeasonNineDataAvailable = s9DataAvailable,
        };

        return new StubMultiRealmEnv(work, webDir, saveDir, eventsPath, pgLogPath, pgRunningFlag, pgFailStopFlag, behaviorPath, options, connectPort, dbController);
    }

    private static string CompileStubExe(string folder, string exeName, string csharpSource) =>
        MultiRealmRealPostgresAndConcurrencyTests.CompileStubExe(folder, exeName, csharpSource);

    private sealed class StubMultiRealmEnv(
        string workDir,
        string webDir,
        string saveDir,
        string serverEventsPath,
        string pgLogPath,
        string pgRunningFlagPath,
        string pgFailStopFlagPath,
        string behaviorPath,
        LauncherOptions options,
        int connectPort,
        MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController dbController) : IDisposable
    {
        public string WebDir { get; } = webDir;
        public string SaveDir { get; } = saveDir;
        public string ServerEventsPath { get; } = serverEventsPath;
        public string PgLogPath { get; } = pgLogPath;
        public string PgRunningFlagPath { get; } = pgRunningFlagPath;
        public string PgFailStopFlagPath { get; } = pgFailStopFlagPath;
        public string BehaviorPath { get; } = behaviorPath;
        public LauncherOptions Options { get; } = options;
        public int ConnectPort { get; } = connectPort;
        public int S9ConnectPort => this.ConnectPort + HnmoSeasonInstance.SeasonNinePortOffset;
        public int ArenaConnectPort => this.ConnectPort + HnmoSeasonInstance.ArenaPortOffset;

        private GameLauncher? _launcher;

        public GameLauncher CreateLauncher(RealmReadiness? readiness = null)
        {
            this._launcher = new GameLauncher(this.Options, this.WebDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                WebReadiness = readiness,
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            return this._launcher;
        }

        public void Dispose()
        {
            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                this._launcher?.StopGameAsync(stopCts.Token).GetAwaiter().GetResult();
            }
            catch
            {
            }

            dbController.Dispose();

            // Ensure no stub child process remains alive if a test aborted mid-failure.
            foreach (var pidFile in new[] { "server.pid", "server-s9.pid", "server-arena.pid" })
            {
                var p = Path.Combine(this.SaveDir, pidFile);
                if (File.Exists(p))
                {
                    try
                    {
                        var pid = int.Parse(File.ReadAllText(p).Split(' ')[0]);
                        using var proc = Process.GetProcessById(pid);
                        if (!proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                            proc.WaitForExit(2000);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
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
}
