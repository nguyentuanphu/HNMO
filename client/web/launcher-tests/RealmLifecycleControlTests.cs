// <copyright file="RealmLifecycleControlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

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
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public sealed class RealmLifecycleControlTests
{
    private TimeSpan _savedGracefulSaveTimeout;
    private TimeSpan _savedGracefulStopTimeout;
    private TimeSpan _savedGracefulShutdownTimeout;
    private TimeSpan _savedProcessKillWaitTimeout;
    private TimeSpan _savedControlSyncWaitTimeout;
    private TimeSpan _savedEndpointWaitWindow;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;

    [SetUp]
    public void SetUp()
    {
        this._savedGracefulSaveTimeout = GameLauncher.GracefulSaveTimeout;
        this._savedGracefulStopTimeout = GameLauncher.GracefulStopTimeout;
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedControlSyncWaitTimeout = GameLauncher.ControlSyncWaitTimeout;
        this._savedEndpointWaitWindow = GameLauncher.EndpointWaitWindow;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
    }

    [TearDown]
    public void TearDown()
    {
        GameLauncher.GracefulSaveTimeout = this._savedGracefulSaveTimeout;
        GameLauncher.GracefulStopTimeout = this._savedGracefulStopTimeout;
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.ControlSyncWaitTimeout = this._savedControlSyncWaitTimeout;
        GameLauncher.EndpointWaitWindow = this._savedEndpointWaitWindow;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
    }

    [Test]
    public async Task RepeatedRealmRestarts_PerRealmS6S9Arena_KeepSiblingsSavePlayersAndPreserveDbAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var initialS6 = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var initialS9 = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
        var initialArena = await env.ReadCurrentPidAsync("arena").ConfigureAwait(false);
        Assert.That(new[] { initialS6, initialS9, initialArena }.Distinct().Count(), Is.EqualTo(3), "Each realm runs as its own OS process");

        var currentPids = new Dictionary<string, int>
        {
            ["s6"] = initialS6,
            ["s9"] = initialS9,
            ["arena"] = initialArena,
        };

        foreach (var realm in new[] { "s6", "s9", "arena" })
        {
            for (var round = 1; round <= 2; round++)
            {
                using var resp = await env.Http.PostAsJsonAsync($"/api/control/realms/{realm}/restart", new { }).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{realm} restart round {round}: {body}");
                using var doc = JsonDocument.Parse(body);
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("done"));
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);

                var oldPid = currentPids[realm];
                var newPid = await env.ReadNewPidAsync(realm, oldPid).ConfigureAwait(false);
                Assert.That(newPid, Is.Not.EqualTo(oldPid), $"{realm} restart round {round} must spawn a new PID");
                currentPids[realm] = newPid;

                var events = await env.ReadEventsAsync(realm).ConfigureAwait(false);
                var savedIdx = events.FindLastIndex(line => line == $"SAVED:{oldPid}");
                var exitedIdx = events.FindLastIndex(line => line == $"EXITED:{oldPid}:0");
                var startedIdx = events.FindLastIndex(line => line.StartsWith($"STARTED:{newPid}:", StringComparison.Ordinal));
                Assert.That(savedIdx, Is.GreaterThanOrEqualTo(0), $"{realm} round {round}: missing SAVED:{oldPid}");
                Assert.That(exitedIdx, Is.GreaterThan(savedIdx), $"{realm} round {round}: EXITED must follow SAVED");
                Assert.That(startedIdx, Is.GreaterThan(exitedIdx), $"{realm} round {round}: replacement must start AFTER old exit");

                // Siblings kept identical OS PIDs and stayed listening.
                foreach (var sibling in currentPids.Keys.Where(k => k != realm))
                {
                    Assert.That(await env.QueryLiveAdminPidAsync(sibling).ConfigureAwait(false), Is.EqualTo(currentPids[sibling]), $"{realm} restart round {round} changed sibling {sibling} PID");
                    Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor(sibling), CancellationToken.None).ConfigureAwait(false), Is.True, $"{realm} restart round {round} dropped sibling {sibling}");
                }
            }
        }

        var pgEvents = await env.ReadPgEventsAsync().ConfigureAwait(false);
        Assert.That(pgEvents.Count(line => line == "PG_STARTED"), Is.EqualTo(1), "PostgreSQL stayed running across all realm restarts");
        Assert.That(pgEvents, Does.Not.Contain("PG_STOPPED"), "PostgreSQL was never stopped during realm restarts");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        pgEvents = await env.ReadPgEventsAsync().ConfigureAwait(false);
        Assert.That(pgEvents, Does.Contain("PG_STOPPED"));
    }

    [Test]
    public async Task StopSeasonSixAlone_KeepsPostgresAliveAndSeasonNineSelfHealsOnCrashAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

        using var stopResp = await env.Http.PostAsJsonAsync("/api/control/realms/s6/stop", new { }).ConfigureAwait(false);
        Assert.That(stopResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await env.ReadEventsAsync("s6").ConfigureAwait(false), Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));

        var pgEvents = await env.ReadPgEventsAsync().ConfigureAwait(false);
        Assert.That(pgEvents, Does.Not.Contain("PG_STOPPED"), "Stopping S6 while S9 runs must keep PostgreSQL up");
        Assert.That(await env.QueryLiveAdminPidAsync("s9").ConfigureAwait(false), Is.EqualTo(s9Pid));

        // Simulate unexpected crash of S9 while S6 stays intentionally stopped:
        // _primaryIntentionalStop must NOT suppress S9 self-heal.
        using (var s9Proc = Process.GetProcessById(s9Pid))
        {
            s9Proc.Kill(entireProcessTree: true);
            await s9Proc.WaitForExitAsync().ConfigureAwait(false);
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(25);
        int? healedPid = null;
        while (DateTime.UtcNow < deadline)
        {
            var events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            var startLines = events.Where(e => e.StartsWith("STARTED:", StringComparison.Ordinal)).ToList();
            if (startLines.Count >= 2 && await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false))
            {
                healedPid = int.Parse(startLines[^1].Split(':')[1]);
                break;
            }

            await Task.Delay(150).ConfigureAwait(false);
        }

        Assert.That(healedPid, Is.Not.Null.And.Not.EqualTo(s9Pid), "S9 must self-heal after unexpected exit even when S6 is stopped");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False, "S6 remains stopped");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task EnsureDatabaseRunning_RecoversWhenPostgresDiedWhileFlaggedStartedAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        // Simulate PostgreSQL crashing externally while GameLauncher._databaseStarted is still true.
        File.Delete(Path.Combine(env.SaveDir, "database", "pg.running"));

        var restartOutcome = await env.Launcher.RestartRealmOutcomeAsync("s6").ConfigureAwait(false);
        Assert.That(restartOutcome.State, Is.EqualTo(RealmOperationState.Done), restartOutcome.MessageEn);

        var pgEvents = await env.ReadPgEventsAsync().ConfigureAwait(false);
        Assert.That(pgEvents.Count(line => line == "PG_STARTED"), Is.EqualTo(2), "EnsureDatabaseRunningLockedAsync must detect dead PostgreSQL and restart it");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task SaveRestorePending_BlocksAllStartAndRestartPathsAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);

        await File.WriteAllTextAsync(Path.Combine(env.RootDir, "version.json"), """{"version":"1.0.6"}""").ConfigureAwait(false);
        var updateFolder = Path.Combine(env.SaveDir, "updates", "1.0.7");
        Directory.CreateDirectory(updateFolder);
        var plan = new UpdatePlan(
            env.RootDir,
            "1.0.6",
            "1.0.7",
            Path.Combine(updateFolder, "files"),
            Path.Combine(updateFolder, "backup"),
            [],
            [],
            Path.Combine(updateFolder, "save-backup.zip"),
            8080,
            env.AdminPortFor("s6"));
        await File.WriteAllTextAsync(Path.Combine(updateFolder, "plan.json"), JsonSerializer.Serialize(plan)).ConfigureAwait(false);
        UpdateApplier.WriteVerifyMarker(updateFolder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = false });

        Assert.That(UpdateApplier.IsSaveRestorePending(env.RootDir), Is.Not.Null.And.Not.Empty);

        var startS6 = await env.Launcher.StartRealmOutcomeAsync("s6").ConfigureAwait(false);
        var restartS9 = await env.Launcher.RestartRealmOutcomeAsync("s9").ConfigureAwait(false);
        var startAll = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        var restartAll = await env.Launcher.RestartGameOutcomeAsync().ConfigureAwait(false);

        foreach (var outcome in new[] { startS6, restartS9, startAll, restartAll })
        {
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(outcome.HttpStatusCode, Is.EqualTo(409));
            Assert.That(outcome.MessageKey, Is.EqualTo("saveRestorePending"));
        }

        using var httpResp = await env.Http.PostAsJsonAsync("/api/control/realms/s6/start", new { }).ConfigureAwait(false);
        Assert.That(httpResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var body = await httpResp.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(body, Does.Contain("saveRestorePending"));
        Assert.That(File.Exists(Path.Combine(env.ServerDir, "s6.events.log")), Is.False, "No realm process may spawn while save restore is pending");
    }

    [Test]
    public async Task GracefulStopFailuresAndPreflightRejections_ReturnFailedNeverOkTrueAsync()
    {
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromMilliseconds(450);

        // 1. Timeout on shutdown (hang-on-shutdown): must report Failed (500), never 200 ok:true, and old process must be gone.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var oldS9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
            env.SetDirective("s9", "hang-on-shutdown", string.Empty);

            using var resp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/restart", new { }).ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("gracefulStopFailed"));
            Assert.That(ProcessAlive(oldS9Pid), Is.False, "Old hung process must have exited before returning");

            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // 2. Save error (fail-save-exit -> HTTP 500 & exit code 9): must report Failed (500) and never spawn duplicate server.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var oldS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            env.SetDirective("s6", "fail-save-exit", string.Empty);

            var outcome = await env.Launcher.RestartRealmOutcomeAsync("s6").ConfigureAwait(false);
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(outcome.HttpStatusCode, Is.EqualTo(500));
            Assert.That(outcome.MessageKey, Is.EqualTo("gracefulStopFailed"));
            var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(events, Does.Contain($"SAVE_FAILED:{oldS6Pid}"));
            Assert.That(events.Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)), Is.EqualTo(1), "Must not start a replacement when graceful save failed");

            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // 3. StopDatabase failure (fail-pg-stop -> exit code 1): StopGameOutcomeAsync returns Failed.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            await File.WriteAllTextAsync(Path.Combine(env.SaveDir, "database", "fail-pg-stop"), string.Empty).ConfigureAwait(false);

            using var stopResp = await env.Http.PostAsJsonAsync("/api/control/stop", new { }).ConfigureAwait(false);
            Assert.That(stopResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var stopBody = await stopResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(stopBody, Does.Contain("gracefulStopFailed").And.Contain("PostgreSQL"));
        }

        // 4. Missing Data_S9, Port-in-use, and Early exit crash return Failed (400 / 409 / 500), never ok:true.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, s9DataAvailable: false).ConfigureAwait(false))
        {
            using var missingDataResp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/start", new { }).ConfigureAwait(false);
            Assert.That(missingDataResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await missingDataResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("s9DataMissing"));
        }

        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            using var occupier = new TcpListener(IPAddress.Loopback, env.ConnectPortFor("s9"));
            occupier.Start();

            using var portResp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/start", new { }).ConfigureAwait(false);
            Assert.That(portResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await portResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("portInUse"));
            occupier.Stop();

            env.SetDirective("s9", "fail-early-exit", string.Empty);
            using var earlyResp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/start", new { }).ConfigureAwait(false);
            Assert.That(earlyResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(await earlyResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("processExitedEarly"));
        }
    }

    /// <summary>
    /// When the game server refuses to start, because a newer version already moved the game data, the host reads why,
    /// in both languages, and the launcher doesn't start it again.
    /// </summary>
    /// <param name="season">The season to start.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    public async Task NewerDataRefusal_TellsTheHostWhy_AndIsNotRestartedAsync(string season)
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        env.SetDirective(season, "fail-early-exit", string.Empty);
        env.SetDirective(season, "early-exit-code", HostSettingsStore.NewerDataExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var outcome = await env.Launcher.StartRealmOutcomeAsync(season).ConfigureAwait(false);

        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
        Assert.That(outcome.HttpStatusCode, Is.EqualTo(409));
        Assert.That(outcome.MessageKey, Is.EqualTo("newerData"));
        Assert.That(outcome.MessageEn, Is.EqualTo(NewerDataText.En));
        Assert.That(outcome.MessageVi, Is.EqualTo(NewerDataText.Vi));

        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        var starts = (await File.ReadAllLinesAsync(Path.Combine(env.ServerDir, $"{season}.events.log")).ConfigureAwait(false))
            .Count(line => line.StartsWith("EARLY_EXIT:", StringComparison.Ordinal));
        Assert.That(starts, Is.EqualTo(1));
    }

    /// <summary>
    /// When the game server refuses to start, because it can't read the host's settings file, the host reads why, in both
    /// languages, and the launcher doesn't start it again.
    /// </summary>
    /// <param name="season">The season to start.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    public async Task UnreadableSettingsRefusal_TellsTheHostWhy_AndIsNotRestartedAsync(string season)
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        env.SetDirective(season, "fail-early-exit", string.Empty);
        env.SetDirective(season, "early-exit-code", HostSettingsStore.UnreadableSettingsExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var outcome = await env.Launcher.StartRealmOutcomeAsync(season).ConfigureAwait(false);

        Assert.That(outcome.HttpStatusCode, Is.EqualTo(409));
        Assert.That(outcome.MessageKey, Is.EqualTo("settingsUnreadable"));
        Assert.That(outcome.MessageEn, Is.EqualTo(HostSettingsUnreadableException.En));
        Assert.That(outcome.MessageVi, Is.EqualTo(HostSettingsUnreadableException.Vi));

        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        var starts = (await File.ReadAllLinesAsync(Path.Combine(env.ServerDir, $"{season}.events.log")).ConfigureAwait(false))
            .Count(line => line.StartsWith("EARLY_EXIT:", StringComparison.Ordinal));
        Assert.That(starts, Is.EqualTo(1));
    }

    [Test]
    public async Task SlowBootReturns202Accepted_AndOperationPollingTransitionsToDoneAsync()
    {
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromMilliseconds(250);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromMilliseconds(250);
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        env.SetDirective("s9", "start-delay-ms", "1400");

        using var resp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/start", new { }).ConfigureAwait(false);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        using var initialDoc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
        Assert.That(initialDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo("accepted"));
        Assert.That(initialDoc.RootElement.GetProperty("accepted").GetBoolean(), Is.True);
        var opId = initialDoc.RootElement.GetProperty("operationId").GetString()!;
        Assert.That(opId, Is.Not.Null.And.Not.Empty);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        string? finalStatus = null;
        while (DateTime.UtcNow < deadline)
        {
            using var pollResp = await env.Http.GetAsync($"/api/control/operations/{opId}").ConfigureAwait(false);
            using var pollDoc = JsonDocument.Parse(await pollResp.Content.ReadAsStringAsync().ConfigureAwait(false));
            finalStatus = pollDoc.RootElement.GetProperty("status").GetString();
            if (finalStatus == "done")
            {
                Assert.That(pollResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                break;
            }

            await Task.Delay(80).ConfigureAwait(false);
        }

        Assert.That(finalStatus, Is.EqualTo("done"));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.True);

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task ConcurrencyAndGeneration_DoubleClickStopDuringStartRestartAllDuringRealmRestartAndCancelAsync()
    {
        // 1. Double-click on same realm start: second call immediately receives 409 operationInProgress.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            env.SetDirective("s9", "start-delay-ms", "900");
            var firstTask = env.Launcher.StartRealmOutcomeAsync("s9");
            await Task.Delay(120).ConfigureAwait(false);

            var secondOutcome = await env.Launcher.StartRealmOutcomeAsync("s9").ConfigureAwait(false);
            var duplicateRestartOutcome = await env.Launcher.RestartRealmOutcomeAsync("s9").ConfigureAwait(false);

            Assert.That(secondOutcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(secondOutcome.HttpStatusCode, Is.EqualTo(409));
            Assert.That(secondOutcome.MessageKey, Is.EqualTo("operationInProgress"));
            Assert.That(duplicateRestartOutcome.HttpStatusCode, Is.EqualTo(409));

            var firstOutcome = await firstTask.ConfigureAwait(false);
            Assert.That(firstOutcome.State, Is.EqualTo(RealmOperationState.Done));
            Assert.That((await env.ReadEventsAsync("s9").ConfigureAwait(false)).Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // 2. Stop during start: aborts start cleanly, stops child process, leaves zero orphan S9 processes.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            env.SetDirective("s9", "start-delay-ms", "2000");
            var startTask = env.Launcher.StartRealmOutcomeAsync("s9");
            await Task.Delay(150).ConfigureAwait(false);

            var stopOutcome = await env.Launcher.StopRealmOutcomeAsync("s9").ConfigureAwait(false);
            var startOutcome = await startTask.ConfigureAwait(false);

            Assert.That(stopOutcome.State, Is.EqualTo(RealmOperationState.Done));
            Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(startOutcome.MessageKey, Is.EqualTo("cancelled"));

            await Task.Delay(250).ConfigureAwait(false);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False, "Stopped start must leave no orphan S9 listener");
            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // 3. Restart-all during realm restart: _lifecycleLock coordinates cleanly; both finish without deadlock and final PIDs are fresh.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var initialS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var initialS9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            env.SetDirective("s9", "save-delay-ms", "450");
            env.SetDirective("s9", "start-delay-ms", "200");
            var realmRestartTask = env.Http.PostAsJsonAsync("/api/control/realms/s9/restart", new { });
            await Task.Delay(120).ConfigureAwait(false);
            var hostRestartTask = env.Http.PostAsJsonAsync("/api/control/restart", new { });

            using var realmResp = await realmRestartTask.ConfigureAwait(false);
            using var hostResp = await hostRestartTask.ConfigureAwait(false);

            Assert.That(hostResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await hostResp.Content.ReadAsStringAsync().ConfigureAwait(false));
            Assert.That((int)realmResp.StatusCode, Is.AnyOf(200, 409), "In-flight realm restart either completed before host restart or was cleanly superseded");

            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.Not.EqualTo(initialS6Pid));
            Assert.That(await env.QueryLiveAdminPidAsync("s9").ConfigureAwait(false), Is.Not.EqualTo(initialS9Pid));
            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // 4. Cancelled caller CancellationToken: releases slot & _lifecycleLock so next start succeeds cleanly.
        await using (var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false))
        {
            env.SetDirective("s9", "start-delay-ms", "2000");
            using var cts = new CancellationTokenSource(120);
            Assert.CatchAsync<OperationCanceledException>(async () => await env.Launcher.StartRealmOutcomeAsync("s9", cts.Token).ConfigureAwait(false));

            await Task.Delay(150).ConfigureAwait(false);
            env.ClearDirective("s9", "start-delay-ms");
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var cleanupStop = await env.Launcher.StopRealmOutcomeAsync("s9").ConfigureAwait(false);
            Assert.That(cleanupStop.State, Is.EqualTo(RealmOperationState.Done));
            var retryOutcome = await env.Launcher.StartRealmOutcomeAsync("s9").ConfigureAwait(false);
            Assert.That(retryOutcome.State, Is.EqualTo(RealmOperationState.Done), "Cancelled prior call must never poison slot or lock");

            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }
    }

    [Test]
    public async Task RealPostgres_LauncherRestartsPreserveDataAndStopCleanlyAsync()
    {
        var pgBin = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN");
        if (string.IsNullOrWhiteSpace(pgBin) || !Directory.Exists(pgBin))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES_BIN to a PostgreSQL bin folder (initdb, pg_ctl, psql) to run real-PostgreSQL lifecycle tests.");
            return;
        }

        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(120);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(120);
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, realPostgresBinDir: pgBin).ConfigureAwait(false);
        var startAllOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startAllOutcome.State, Is.EqualTo(RealmOperationState.Done), startAllOutcome.MessageEn);

        var postmasterBefore = await File.ReadAllTextAsync(Path.Combine(env.SaveDir, "database", "postmaster.pid")).ConfigureAwait(false);
        var pgPidBefore = postmasterBefore.Split('\n')[0].Trim();

        // Create and verify real PostgreSQL table & row in hnmo.
        await env.RunRealPsqlAsync("hnmo", "CREATE TABLE IF NOT EXISTS i264_probe (id INT PRIMARY KEY, note TEXT); INSERT INTO i264_probe VALUES (1, 'survives') ON CONFLICT DO NOTHING;").ConfigureAwait(false);

        // Restart S6 then S9 cleanly while real PostgreSQL stays up continuously.
        var restartS6Outcome = await env.Launcher.RestartRealmOutcomeAsync("s6").ConfigureAwait(false);
        Assert.That(restartS6Outcome.State, Is.EqualTo(RealmOperationState.Done), restartS6Outcome.MessageEn);
        var restartS9Outcome = await env.Launcher.RestartRealmOutcomeAsync("s9").ConfigureAwait(false);
        Assert.That(restartS9Outcome.State, Is.EqualTo(RealmOperationState.Done), restartS9Outcome.MessageEn);

        var postmasterAfter = await File.ReadAllTextAsync(Path.Combine(env.SaveDir, "database", "postmaster.pid")).ConfigureAwait(false);
        Assert.That(postmasterAfter.Split('\n')[0].Trim(), Is.EqualTo(pgPidBefore), "Real PostgreSQL postmaster PID must stay unchanged across realm restarts");

        var note = (await env.RunRealPsqlAsync("hnmo", "SELECT note FROM i264_probe WHERE id = 1;").ConfigureAwait(false)).Trim();
        Assert.That(note, Is.EqualTo("survives"));

        // Stopping S6 alone keeps real PostgreSQL alive.
        var stopS6Outcome = await env.Launcher.StopRealmOutcomeAsync("s6").ConfigureAwait(false);
        Assert.That(stopS6Outcome.State, Is.EqualTo(RealmOperationState.Done), stopS6Outcome.MessageEn);
        Assert.That((await env.RunRealPsqlAsync("hnmo", "SELECT note FROM i264_probe WHERE id = 1;").ConfigureAwait(false)).Trim(), Is.EqualTo("survives"));

        // Stopping whole host exits pg_ctl cleanly (code 0).
        var stopAllOutcome = await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(stopAllOutcome.State, Is.EqualTo(RealmOperationState.Done), stopAllOutcome.MessageEn);
        Assert.That(File.Exists(Path.Combine(env.SaveDir, "database", "postmaster.pid")), Is.False, "Real PostgreSQL stopped cleanly on host stop");
    }

    [Test]
    public async Task HttpClientDisconnectDuringRestart_StillCompletesRestartAndLeavesSeasonSixRunningAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var oldS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        using (var warm = await env.Http.GetAsync("/api/control/logs").ConfigureAwait(false))
        {
            Assert.That(warm.IsSuccessStatusCode, Is.True);
        }

        env.SetDirective("s6", "save-delay-ms", "1500");

        // Simulate closing the browser tab right after hitting Restart S6: HTTP request cancels mid-stop!
        using (var httpAbortCts = new CancellationTokenSource(500))
        {
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await env.Http.PostAsJsonAsync("/api/control/realms/s6/restart", new { }, httpAbortCts.Token).ConfigureAwait(false));
        }

        // Wait cleanly until S6 finishes stopping cleanly AND starting a replacement process.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(25);
        var restarted = false;
        while (DateTime.UtcNow < deadline)
        {
            var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            if (events.Contains($"SAVED:{oldS6Pid}")
                && events.Contains($"EXITED:{oldS6Pid}:0")
                && events.Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)) >= 2
                && await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false))
            {
                restarted = true;
                break;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        Assert.That(restarted, Is.True, "Disconnecting HTTP caller mid-restart must NOT leave S6 stopped or half-restarted.");
        var newS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        Assert.That(newS6Pid, Is.Not.EqualTo(oldS6Pid));
        Assert.That(ProcessAlive(newS6Pid), Is.True);
        Assert.That(env.Launcher.DownReason, Is.Null, "Completed restart must clear DownReason.");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task CheckStartRealm_EvaluatesInsideLifecycleLock_RejectsStaleDisabledStartAsync()
    {
        await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        // Stop S6 first while keeping S9 up.
        Assert.That((await env.Launcher.StopRealmOutcomeAsync("s6").ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var eventsBefore = await env.ReadEventsAsync("s6").ConfigureAwait(false);

        // Hold _lifecycleLock via an S9 restart whose graceful shutdown saves for 800ms.
        env.SetDirective("s9", "save-delay-ms", "800");
        var holdLockTask = env.Launcher.RestartRealmOutcomeAsync("s9");
        await Task.Delay(120).ConfigureAwait(false);

        // Launch StartRealm("s6") while S6 is STILL enabled in settings: it must wait on _lifecycleLock.
        var s6StartTask = env.Launcher.StartRealmOutcomeAsync("s6");
        await Task.Delay(100).ConfigureAwait(false);

        // Disable S6 on disk while S9 restart STILL holds _lifecycleLock!
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var current = HostSettingsStore.TryLoad(settingsPath)!;
        current.SeasonSixEnabled = false;
        current.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, current);

        Assert.That((await holdLockTask.ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6StartOutcome = await s6StartTask.ConfigureAwait(false);

        Assert.That(s6StartOutcome.State, Is.EqualTo(RealmOperationState.Failed));
        Assert.That(s6StartOutcome.MessageKey, Is.EqualTo("seasonDisabled"), "CheckStartRealm must evaluate inside _lifecycleLock against latest settings.");
        var eventsAfter = await env.ReadEventsAsync("s6").ConfigureAwait(false);
        Assert.That(eventsAfter.Count, Is.EqualTo(eventsBefore.Count), "Disabled S6 must NOT spawn after concurrent setting change.");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task SlowSaveOverFiveSeconds_UsesProductionDefaultsAndIsNotForceKilledAsync()
    {
        GameLauncher.GracefulSaveTimeout = this._savedGracefulSaveTimeout;
        GameLauncher.GracefulStopTimeout = this._savedGracefulStopTimeout;
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;

        Assert.That(GameLauncher.GracefulSaveTimeout, Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(GameLauncher.GracefulStopTimeout, Is.EqualTo(TimeSpan.FromSeconds(45)));
        Assert.That(GameLauncher.GracefulShutdownTimeout, Is.EqualTo(TimeSpan.FromSeconds(45)));

        var sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-seal-{Guid.NewGuid():N}");
        var prevSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevTriState = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
        try
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            env.SetDirective("s6", "update-notice-delay-ms", "5000");
            env.SetDirective("s6", "save-delay-ms", "6000");

            var shutdownOutcome = await env.Launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(shutdownOutcome.State, Is.EqualTo("done"), shutdownOutcome.Error);
            Assert.That(shutdownOutcome.Ok, Is.True, shutdownOutcome.Error);
            Assert.That(shutdownOutcome.RealmsSaved, Is.True, shutdownOutcome.Error);
            Assert.That(shutdownOutcome.ForceKilledRealms, Is.Empty);
            Assert.That(logger.Warnings, Is.Empty);

            var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));

            var lastShutdown = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(lastShutdown, Is.Not.Null);
            Assert.That(lastShutdown!.Ok, Is.True);
            Assert.That(lastShutdown.RealmsSaved, Is.True);
            Assert.That(lastShutdown.ForceKilledRealms, Is.Empty);
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevSealDir;
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = prevTriState;
            try { if (Directory.Exists(sealDir)) Directory.Delete(sealDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task GracefulStopTimeoutLogs_IdentifyExactTimedOutStepAsync()
    {
        // Step 1: update-notice (save-players) request times out.
        {
            var logger = new CapturingLogger<GameLauncher>();
            GameLauncher.GracefulSaveTimeout = TimeSpan.FromMilliseconds(900);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(5);
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            env.SetDirective("s6", "update-notice-delay-ms", "5000");

            var outcome = await env.Launcher.StopRealmOutcomeAsync("s6").ConfigureAwait(false);
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(outcome.MessageEn, Does.Contain("save-players request timed out"));
            Assert.That(logger.Warnings, Has.Some.Contains("save-players request timed out"));
        }

        // Step 2: /api/internal/shutdown (shutdown-and-save) request times out.
        {
            var logger = new CapturingLogger<GameLauncher>();
            GameLauncher.GracefulSaveTimeout = TimeSpan.FromMilliseconds(900);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(5);
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            env.SetDirective("s6", "save-delay-ms", "5000");

            var outcome = await env.Launcher.StopRealmOutcomeAsync("s6").ConfigureAwait(false);
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(outcome.MessageEn, Does.Contain("shutdown-and-save request timed out"));
            Assert.That(logger.Warnings, Has.Some.Contains("shutdown-and-save request timed out"));
        }

        // Step 3: process exit wait times out after shutdown was accepted.
        {
            var logger = new CapturingLogger<GameLauncher>();
            GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromMilliseconds(900);
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            env.SetDirective("s6", "hang-on-shutdown", string.Empty);

            var outcome = await env.Launcher.StopRealmOutcomeAsync("s6").ConfigureAwait(false);
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(outcome.MessageEn, Does.Contain("did not stop gracefully within").And.Contain("process exit wait timed out"));
            Assert.That(logger.Warnings, Has.Some.Contains("did not stop gracefully within").And.Contains("process exit wait timed out"));
        }
    }

    [Test]
    public async Task RealmExitedBeforeStop_ReturnsGracefulSaveCommittedFalseAndCountsAsNotSavedAsync()
    {
        // Part 1: Direct StopProcessGracefullyAsync check on a non-null handle that already exited (even with exit code 0).
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var directEnv = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("cmd.exe", ["/c", "exit 0"]) { UseShellExecute = false, CreateNoWindow = true }
                : new ProcessStartInfo("/bin/sh", ["-c", "exit 0"]) { UseShellExecute = false, CreateNoWindow = true };
            using var alreadyExited = Process.Start(startInfo)!;
            await alreadyExited.WaitForExitAsync().ConfigureAwait(false);
            Assert.That(alreadyExited.HasExited, Is.True);
            Assert.That(alreadyExited.ExitCode, Is.EqualTo(0));

            var outcome = await InvokeStopProcessGracefullyAsync(
                directEnv.Launcher,
                alreadyExited,
                "Season 9",
                $"http://127.0.0.1:{directEnv.AdminPortFor("s9")}",
                "unused-token").ConfigureAwait(false);

            Assert.That(outcome.ProcessExited, Is.True);
            Assert.That(outcome.AlreadyExited, Is.True);
            Assert.That(outcome.GracefulSaveCommitted, Is.False);
            Assert.That(outcome.WasForceKilled, Is.False);
            Assert.That(outcome.FailureReason, Does.Contain("Season 9").And.Contain("already exited").And.Contain("exit code 0"));
        }

        // Part 2: Full shutdown with S6 running and S9 crashed before stop (non-null handle with HasExited == true).
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = false,
                MaxCrashRestartsPerHour = 1,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            using (var s9Proc = Process.GetProcessById(s9Pid))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            // Let HandleUnexpectedSecondaryExitAsync finish recording the crash while leaving the exited handle attached.
            await Task.Delay(250).ConfigureAwait(false);

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False, body);
            Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("failed"), body);
            Assert.That(doc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.False, body);
            Assert.That(doc.RootElement.GetProperty("allRealmsExited").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("databaseStopped").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("forceKilledRealms").GetArrayLength(), Is.EqualTo(0), body);
            Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(1), body);
            Assert.That(doc.RootElement.GetProperty("realmsExitedCount").GetInt32(), Is.EqualTo(2), body);
            var unconfirmed = doc.RootElement.GetProperty("unconfirmedRealms").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(unconfirmed, Is.EqualTo(new[] { "Season 9" }), body);
            Assert.That(body, Does.Contain("Season 9").And.Contain("already exited"));

            var lastShutdown = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(lastShutdown, Is.Not.Null);
            Assert.That(lastShutdown!.Ok, Is.False);
            Assert.That(lastShutdown.RealmsSaved, Is.False);
            Assert.That(lastShutdown.AllRealmsExited, Is.True);
            Assert.That(lastShutdown.RealmsSavedCount, Is.EqualTo(1));
            Assert.That(lastShutdown.RealmsExitedCount, Is.EqualTo(2));
            Assert.That(lastShutdown.UnconfirmedRealms, Is.EqualTo(new[] { "Season 9" }));
            Assert.That(lastShutdown.ForceKilledRealms, Is.Empty);

            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            Assert.That(s6Events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
            Assert.That(s9Events, Does.Not.Contain($"SAVED:{s9Pid}"));
            Assert.That(logger.Warnings, Has.Some.Contains("Season 9").And.Contains("already exited"));
            Assert.That(logger.Warnings, Has.Some.Contains("saved=1, exited=2, unconfirmed=1 (Season 9)"));
        }
    }

    [Test]
    public async Task RealmWithConfirmedGracefulSave_ReturnsGracefulSaveCommittedTrueAndCountsAsSavedAsync()
    {
        var sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-seal-{Guid.NewGuid():N}");
        var prevSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevTriState = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
        try
        {
            // Part 1: Direct StopProcessGracefullyAsync check on a live running realm with valid shutdown token.
            {
                var logger = new CapturingLogger<GameLauncher>();
                await using var directEnv = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false, logger: logger).ConfigureAwait(false);
                Assert.That((await directEnv.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

                var s6Pid = await directEnv.ReadCurrentPidAsync("s6").ConfigureAwait(false);
                var intentionalStopField = typeof(GameLauncher).GetField("_primaryIntentionalStop", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var procField = typeof(GameLauncher).GetField("_server", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var tokenField = typeof(GameLauncher).GetField("_serverShutdownToken", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                intentionalStopField.SetValue(directEnv.Launcher, true);
                var proc = (Process)procField.GetValue(directEnv.Launcher)!;
                var token = (string)tokenField.GetValue(directEnv.Launcher)!;

                var outcome = await InvokeStopProcessGracefullyAsync(
                    directEnv.Launcher,
                    proc,
                    "Season 6.3",
                    $"http://127.0.0.1:{directEnv.AdminPortFor("s6")}",
                    token).ConfigureAwait(false);

                Assert.That(outcome.ProcessExited, Is.True);
                Assert.That(outcome.AlreadyExited, Is.False);
                Assert.That(outcome.GracefulSaveCommitted, Is.True);
                Assert.That(outcome.WasForceKilled, Is.False);
                Assert.That(outcome.FailureReason, Is.Null);
                var events = await directEnv.ReadEventsAsync("s6").ConfigureAwait(false);
                Assert.That(events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
                Assert.That(logger.Warnings, Is.Empty);
            }

            // Part 2: Full shutdown with S6 + S9 both confirming graceful save counts both in RealmsSavedCount.
            {
                var logger = new CapturingLogger<GameLauncher>();
                await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
                Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

                var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
                var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

                using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

                using var doc = JsonDocument.Parse(body);
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
                Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("done"), body);
                Assert.That(doc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.True, body);
                Assert.That(doc.RootElement.GetProperty("allRealmsExited").GetBoolean(), Is.True, body);
                Assert.That(doc.RootElement.GetProperty("databaseStopped").GetBoolean(), Is.True, body);
                Assert.That(doc.RootElement.GetProperty("forceKilledRealms").GetArrayLength(), Is.EqualTo(0), body);
                Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(2), body);
                Assert.That(doc.RootElement.GetProperty("realmsExitedCount").GetInt32(), Is.EqualTo(2), body);
                Assert.That(doc.RootElement.GetProperty("unconfirmedRealms").GetArrayLength(), Is.EqualTo(0), body);

                var lastShutdown = GameLauncher.TryReadLastShutdown(env.SaveDir);
                Assert.That(lastShutdown, Is.Not.Null);
                Assert.That(lastShutdown!.Ok, Is.True);
                Assert.That(lastShutdown.RealmsSaved, Is.True);
                Assert.That(lastShutdown.AllRealmsExited, Is.True);
                Assert.That(lastShutdown.RealmsSavedCount, Is.EqualTo(2));
                Assert.That(lastShutdown.RealmsExitedCount, Is.EqualTo(2));
                Assert.That(lastShutdown.UnconfirmedRealms, Is.Empty);
                Assert.That(lastShutdown.ForceKilledRealms, Is.Empty);

                var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
                var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
                Assert.That(s6Events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
                Assert.That(s9Events, Does.Contain($"SAVED:{s9Pid}").And.Contain($"EXITED:{s9Pid}:0"));
                Assert.That(logger.Warnings, Is.Empty);
            }
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevSealDir;
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = prevTriState;
            try { if (Directory.Exists(sealDir)) Directory.Delete(sealDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task RestartAlreadyExitedRealm_SingleRealmS6AndS9_ProceedsOnFirstClickAndReportsNotSavedAsync()
    {
        // Part 1: Secondary realm (Season 9) crashed -> one restart click brings it back and reports not saved.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = false,
                MaxCrashRestartsPerHour = 1,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var oldS9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            using (var s9Proc = Process.GetProcessById(oldS9Pid))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await Task.Delay(250).ConfigureAwait(false);

            using var resp = await env.Http.PostAsJsonAsync("/api/control/realms/s9/restart", new { }).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("done"), body);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("restartedWithoutSaveConfirmation"), body);
            Assert.That(doc.RootElement.GetProperty("messageEn").GetString(), Does.Contain("Season 9").And.Contain("without confirming saved"), body);

            var newS9Pid = await env.ReadNewPidAsync("s9", oldS9Pid).ConfigureAwait(false);
            Assert.That(ProcessAlive(newS9Pid), Is.True);
            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Restarting crashed S9 must leave S6 untouched.");

            var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            Assert.That(s9Events, Does.Not.Contain($"SAVED:{oldS9Pid}"));
            Assert.That(logger.Warnings, Has.Some.Contains("Season 9").And.Contains("already exited"));
            Assert.That(logger.Warnings, Has.Some.Contains("Season 9").And.Contains("realmsSaved=false"));

            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }

        // Part 2: Primary realm (Season 6.3) crashed -> one restart click brings it back and reports not saved.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = false,
                MaxCrashRestartsPerHour = 1,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var oldS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            using (var s6Proc = Process.GetProcessById(oldS6Pid))
            {
                s6Proc.Kill(entireProcessTree: true);
                await s6Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await Task.Delay(250).ConfigureAwait(false);

            using var resp = await env.Http.PostAsJsonAsync("/api/control/realms/s6/restart", new { }).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("done"), body);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("restartedWithoutSaveConfirmation"), body);
            Assert.That(doc.RootElement.GetProperty("messageEn").GetString(), Does.Contain("Season 6.3").And.Contain("without confirming saved"), body);

            var newS6Pid = await env.ReadNewPidAsync("s6", oldS6Pid).ConfigureAwait(false);
            Assert.That(ProcessAlive(newS6Pid), Is.True);
            Assert.That(await env.QueryLiveAdminPidAsync("s9").ConfigureAwait(false), Is.EqualTo(s9Pid), "Restarting crashed S6 must leave S9 untouched.");

            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(s6Events, Does.Not.Contain($"SAVED:{oldS6Pid}"));
            Assert.That(logger.Warnings, Has.Some.Contains("Season 6.3").And.Contains("already exited"));
            Assert.That(logger.Warnings, Has.Some.Contains("Season 6.3").And.Contains("realmsSaved=false"));

            Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        }
    }

    [Test]
    public async Task RestartAllWithAlreadyExitedRealm_ProceedsOnFirstClickAndReportsNotSavedAsync()
    {
        // Part 1: S6 live, S9 already crashed -> single restart-all brings both back while reporting S9 not saved.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = false,
                MaxCrashRestartsPerHour = 1,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var oldS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var oldS9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            using (var s9Proc = Process.GetProcessById(oldS9Pid))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await Task.Delay(250).ConfigureAwait(false);

            using var resp = await env.Http.PostAsJsonAsync("/api/control/restart", new { }).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("done"), body);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("restartedWithoutSaveConfirmation"), body);
            Assert.That(doc.RootElement.GetProperty("messageEn").GetString(), Does.Contain("Season 9").And.Contain("without confirming saved"), body);

            var newS6Pid = await env.ReadNewPidAsync("s6", oldS6Pid).ConfigureAwait(false);
            var newS9Pid = await env.ReadNewPidAsync("s9", oldS9Pid).ConfigureAwait(false);
            Assert.That(ProcessAlive(newS6Pid), Is.True);
            Assert.That(ProcessAlive(newS9Pid), Is.True);

            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            Assert.That(s6Events, Does.Contain($"SAVED:{oldS6Pid}").And.Contain($"EXITED:{oldS6Pid}:0"));
            Assert.That(s9Events, Does.Not.Contain($"SAVED:{oldS9Pid}"));
            Assert.That(logger.Warnings, Has.Some.Contains("saved=1, exited=2, unconfirmed=1 (Season 9)"));
            Assert.That(logger.Warnings, Has.Some.Contains("realmsSaved=false"));

            using var shutdownResp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var shutdownBody = await shutdownResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(shutdownResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), shutdownBody);
            using var shutdownDoc = JsonDocument.Parse(shutdownBody);
            Assert.That(shutdownDoc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.True, shutdownBody);
            Assert.That(shutdownDoc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(2), shutdownBody);
            Assert.That(shutdownDoc.RootElement.GetProperty("realmsExitedCount").GetInt32(), Is.EqualTo(2), shutdownBody);
        }

        // Part 2: S6 live save fails while S9 is already crashed -> restart-all must STILL refuse with gracefulStopFailed.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = false,
                MaxCrashRestartsPerHour = 1,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var oldS6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var oldS9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
            env.SetDirective("s6", "fail-save-exit", string.Empty);

            using (var s9Proc = Process.GetProcessById(oldS9Pid))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await Task.Delay(250).ConfigureAwait(false);

            using var resp = await env.Http.PostAsJsonAsync("/api/control/restart", new { }).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False, body);
            Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("gracefulStopFailed"), body);
            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(s6Events, Does.Contain($"SAVE_FAILED:{oldS6Pid}"));
            Assert.That(s6Events.Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)), Is.EqualTo(1), "Must not respawn when a live realm failed graceful save.");
        }
    }

    [Test]
    public async Task AllFourRealms_GracefulStopRetriesTransient429And503_OnFreshInstallWithoutHostSetupTokenAsync()
    {
        GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(15);
        var logger = new CapturingLogger<GameLauncher>();
        await using var env = await TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true,
            hostSetupToken: string.Empty,
            logger: logger).ConfigureAwait(false);

        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(
            startOutcome.State,
            Is.EqualTo(RealmOperationState.Done),
            $"StartGameOutcomeAsync failed: state={startOutcome.State}, http={startOutcome.HttpStatusCode}, key={startOutcome.MessageKey}, en={startOutcome.MessageEn}, warnings=[{string.Join(" | ", logger.Warnings)}]");

        var expectedPlayers = new Dictionary<string, (string Label, int Count)>
        {
            ["s6"] = ("Season 6.3", 3),
            ["s9"] = ("Season 9", 4),
            ["arena"] = ("Arena", 5),
            ["classic"] = ("Classic 0.97d", 6),
        };

        var pids = new Dictionary<string, int>();
        foreach (var (season, meta) in expectedPlayers)
        {
            pids[season] = await env.ReadCurrentPidAsync(season).ConfigureAwait(false);
            env.SetDirective(season, "saved-player-count", meta.Count.ToString());
            env.SetDirective(season, "save-players-fail-sequence", "429:1,503");
            env.SetDirective(season, "shutdown-fail-sequence", "429:1,503");
        }

        // Call RequestShutdownStopAsync directly because /api/control/shutdown fails closed when HostSetupToken is empty.
        // This verifies all 4 realms retry transient 429/503 and save players using only X-HNMO-Shutdown-Token (no host account, no API key, no HostSetupToken).
        var shutdownOutcome = await env.Launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(shutdownOutcome.Ok, Is.True, shutdownOutcome.Error);
        Assert.That(shutdownOutcome.State, Is.EqualTo("done"), shutdownOutcome.Error);
        Assert.That(shutdownOutcome.RealmsSaved, Is.True, shutdownOutcome.Error);
        Assert.That(shutdownOutcome.AllRealmsExited, Is.True, shutdownOutcome.Error);
        Assert.That(shutdownOutcome.DatabaseStopped, Is.True, shutdownOutcome.Error);
        Assert.That(shutdownOutcome.RealmsSavedCount, Is.EqualTo(4), shutdownOutcome.Error);
        Assert.That(shutdownOutcome.RealmsExitedCount, Is.EqualTo(4), shutdownOutcome.Error);
        Assert.That(shutdownOutcome.ForceKilledRealms, Is.Empty);
        Assert.That(shutdownOutcome.UnconfirmedRealms, Is.Empty);

        foreach (var (season, meta) in expectedPlayers)
        {
            var pid = pids[season];
            var events = await env.ReadEventsAsync(season).ConfigureAwait(false);
            Assert.That(events, Does.Contain("RETRY_FAIL:save-players:429"), season);
            Assert.That(events, Does.Contain("RETRY_FAIL:save-players:503"), season);
            Assert.That(events, Does.Contain($"SAVE_PLAYERS:{pid}:{meta.Count}"), season);
            Assert.That(events, Does.Contain("RETRY_FAIL:shutdown:429"), season);
            Assert.That(events, Does.Contain("RETRY_FAIL:shutdown:503"), season);
            Assert.That(events, Does.Contain($"SAVED:{pid}"), season);
            Assert.That(events, Does.Contain($"SAVED_PLAYERS:{pid}:{meta.Count}"), season);
            Assert.That(events, Does.Contain($"EXITED:{pid}:0"), season);

            Assert.That(logger.Warnings, Has.Some.Contains(meta.Label).And.Contains("save-players").And.Contains("HTTP 429"));
            Assert.That(logger.Warnings, Has.Some.Contains(meta.Label).And.Contains("shutdown-and-save").And.Contains("HTTP 503"));
            Assert.That(logger.Infos, Has.Some.Contains($"{meta.Label} stopped gracefully (saved={meta.Count})."));
        }

        var lastShutdown = GameLauncher.TryReadLastShutdown(env.SaveDir);
        Assert.That(lastShutdown, Is.Not.Null);
        Assert.That(lastShutdown!.Ok, Is.True);
        Assert.That(lastShutdown.RealmsSavedCount, Is.EqualTo(4));
        Assert.That(lastShutdown.ForceKilledRealms, Is.Empty);
    }

    [Test]
    public async Task PreNoticeNon2xx_AndLegacy404Fallback_StillSucceedWhenShutdownReturns200AndExitsZeroAsync()
    {
        // Part 1: /api/internal/save-players returns HTTP 403 (non-2xx); /api/internal/shutdown returns 200 OK and exits 0.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            var started = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
            Assert.That(started.State, Is.EqualTo(RealmOperationState.Done), started.ToString());

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            env.SetDirective("s6", "saved-player-count", "7");
            env.SetDirective("s6", "save-players-status", "403");

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(1), body);
            Assert.That(doc.RootElement.GetProperty("forceKilledRealms").GetArrayLength(), Is.EqualTo(0), body);

            var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(events, Does.Contain($"SAVE_PLAYERS_STATUS:{s6Pid}:403").And.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
            Assert.That(logger.Warnings, Has.Some.Contains("save-players request returned HTTP 403"));
            Assert.That(logger.Infos, Has.Some.Contains("Season 6.3 stopped gracefully (saved=7)."));
        }

        // Part 2: older realm returns HTTP 404 on /api/internal/save-players and HTTP 403 on legacy update-notice;
        // shutdown-and-save 200 OK + exit code 0 must still confirm save without force-kill.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: false, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            env.SetDirective("s6", "saved-player-count", "9");
            env.SetDirective("s6", "save-players-status", "404");
            env.SetDirective("s6", "update-notice-status", "403");

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(1), body);
            Assert.That(doc.RootElement.GetProperty("forceKilledRealms").GetArrayLength(), Is.EqualTo(0), body);

            var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            Assert.That(events, Does.Contain($"SAVE_PLAYERS_STATUS:{s6Pid}:404").And.Contain($"UPDATE_NOTICE_STATUS:{s6Pid}:403").And.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
            Assert.That(logger.Infos, Has.Some.Contains("falling back to legacy update-notice"));
            Assert.That(logger.Infos, Has.Some.Contains("Season 6.3 stopped gracefully (saved=9)."));
        }
    }

    [Test]
    public async Task StillStartingRealm_WaitsFullBudget_SavesNormallyIfItOpens_AndFailsHonestlyIfCutOffAsync()
    {
        // Part 1: Season returns HTTP 503 + X-HNMO-Starting: 1 briefly, then finishes starting during the wait -> saved normally (2/2).
        {
            var logger = new CapturingLogger<GameLauncher>();
            GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(20);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(5);
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
            env.SetDirective("s9", "save-players-starting-count", "2");

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("done"), body);
            Assert.That(doc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(2), body);
            Assert.That(doc.RootElement.GetProperty("realmsExitedCount").GetInt32(), Is.EqualTo(2), body);
            Assert.That(doc.RootElement.GetProperty("unconfirmedRealms").GetArrayLength(), Is.EqualTo(0), body);
            Assert.That(doc.RootElement.GetProperty("stillStartingRealms").GetArrayLength(), Is.EqualTo(0), body);

            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            Assert.That(s6Events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
            Assert.That(s9Events, Does.Contain($"SAVE_PLAYERS_STARTING:{s9Pid}").And.Contain($"SAVED:{s9Pid}").And.Contain($"EXITED:{s9Pid}:0"));
        }

        // Part 2: Season stays on HTTP 503 + X-HNMO-Starting: 1 past the wait budget -> must wait the full budget,
        // NOT say "stopped cleanly", and state plainly in EN and VI that data preparation may have been cut off.
        {
            var logger = new CapturingLogger<GameLauncher>();
            GameLauncher.GracefulSaveTimeout = TimeSpan.FromMilliseconds(900);
            GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(5);
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
            env.SetDirective("s9", "save-players-starting", "1");

            var sw = Stopwatch.StartNew();
            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            sw.Stop();
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), body);
            Assert.That(sw.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(800)), "Must wait the full budget so startup data preparation can finish.");

            using var doc = JsonDocument.Parse(body);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False, body);
            Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("failed"), body);
            Assert.That(doc.RootElement.GetProperty("realmsSaved").GetBoolean(), Is.False, body);
            Assert.That(doc.RootElement.GetProperty("allRealmsExited").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("databaseStopped").GetBoolean(), Is.True, body);
            Assert.That(doc.RootElement.GetProperty("realmsSavedCount").GetInt32(), Is.EqualTo(1), body);
            Assert.That(doc.RootElement.GetProperty("realmsExitedCount").GetInt32(), Is.EqualTo(2), body);
            var unconfirmed = doc.RootElement.GetProperty("unconfirmedRealms").EnumerateArray().Select(e => e.GetString()).ToArray();
            var stillStarting = doc.RootElement.GetProperty("stillStartingRealms").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(unconfirmed, Is.EqualTo(new[] { "Season 9" }), body);
            Assert.That(stillStarting, Is.EqualTo(new[] { "Season 9" }), body);
            Assert.That(doc.RootElement.GetProperty("summaryEn").GetString(), Does.Contain("Season 9").And.Contain("was still starting, no players").And.Contain("database preparation").And.Not.Contain("stopped cleanly"));
            Assert.That(doc.RootElement.GetProperty("summaryVi").GetString(), Does.Contain("Season 9").And.Contain("đang khởi động, chưa có người chơi").And.Contain("chuẩn bị dữ liệu").And.Not.Contain("tắt an toàn"));

            var lastShutdown = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(lastShutdown, Is.Not.Null);
            Assert.That(lastShutdown!.Ok, Is.False);
            Assert.That(lastShutdown.State, Is.EqualTo("failed"));
            Assert.That(lastShutdown.RealmsSaved, Is.False);
            Assert.That(lastShutdown.RealmsSavedCount, Is.EqualTo(1));
            Assert.That(lastShutdown.RealmsExitedCount, Is.EqualTo(2));
            Assert.That(lastShutdown.UnconfirmedRealms, Is.EqualTo(new[] { "Season 9" }));
            Assert.That(lastShutdown.StillStartingRealms, Is.EqualTo(new[] { "Season 9" }));
            Assert.That(lastShutdown.SummaryEn, Does.Contain("Season 9").And.Contain("was still starting, no players").And.Contain("database preparation").And.Not.Contain("stopped cleanly"));
            Assert.That(lastShutdown.SummaryVi, Does.Contain("Season 9").And.Contain("đang khởi động, chưa có người chơi").And.Contain("chuẩn bị dữ liệu").And.Not.Contain("tắt an toàn"));

            var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
            var s9Events = await env.ReadEventsAsync("s9").ConfigureAwait(false);
            Assert.That(s6Events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
            Assert.That(s9Events, Does.Contain($"SAVE_PLAYERS_STARTING:{s9Pid}"));
            Assert.That(s9Events, Does.Not.Contain($"SAVED:{s9Pid}"));
        }
    }

    [Test]
    public async Task SecondStopAfterFirst_PreservesFirstReportForCleanAndUnconfirmedAsync()
    {
        // Part 1: Two clean seasons (2/2) followed by an empty StopNowSync() with postmaster.pid still present.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            var first = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(first, Is.Not.Null);
            Assert.That(first!.Ok, Is.True);
            Assert.That(first.RealmsSavedCount, Is.EqualTo(2));
            Assert.That(first.RealmsExitedCount, Is.EqualTo(2));

            // Simulate a follow-up StopNowSync() seeing a lingering postmaster.pid with no pg_ctl left.
            var dbDir = Path.Combine(env.SaveDir, "database");
            Directory.CreateDirectory(dbDir);
            File.WriteAllText(Path.Combine(dbDir, "postmaster.pid"), "999999\n");
            var pgCtlPath = Path.Combine(env.PostgresDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl");
            if (File.Exists(pgCtlPath))
            {
                File.Delete(pgCtlPath);
            }

            env.Launcher.RequestShutdownStop();

            var afterSecond = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(afterSecond, Is.Not.Null);
            Assert.That(afterSecond!.Ok, Is.True);
            Assert.That(afterSecond.RealmsSaved, Is.True);
            Assert.That(afterSecond.RealmsSavedCount, Is.EqualTo(2));
            Assert.That(afterSecond.RealmsExitedCount, Is.EqualTo(2));
            Assert.That(afterSecond.CompletedUtc, Is.EqualTo(first.CompletedUtc));
        }

        // Part 2: First stop has 1 saved + 1 unconfirmed (Season 9); second empty StopNowSync() must NOT turn it into Ok:true 0/0.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
            using (var s9Proc = Process.GetProcessById(s9Pid))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync().ConfigureAwait(false);
            }

            using var resp = await env.Http.PostAsync("/api/control/shutdown", null).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), body);

            var first = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(first, Is.Not.Null);
            Assert.That(first!.Ok, Is.False);
            Assert.That(first.RealmsSaved, Is.False);
            Assert.That(first.RealmsSavedCount, Is.EqualTo(1));
            Assert.That(first.RealmsExitedCount, Is.EqualTo(2));
            Assert.That(first.UnconfirmedRealms, Is.EqualTo(new[] { "Season 9" }));
            Assert.That(first.SummaryEn, Does.Contain("Season 9"));
            Assert.That(first.SummaryVi, Does.Contain("Season 9"));

            var dbDir = Path.Combine(env.SaveDir, "database");
            Directory.CreateDirectory(dbDir);
            File.WriteAllText(Path.Combine(dbDir, "postmaster.pid"), "999999\n");
            var pgCtlPath = Path.Combine(env.PostgresDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl");
            if (File.Exists(pgCtlPath))
            {
                File.Delete(pgCtlPath);
            }

            env.Launcher.RequestShutdownStop();

            var afterSecond = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(afterSecond, Is.Not.Null);
            Assert.That(afterSecond!.Ok, Is.False);
            Assert.That(afterSecond.RealmsSaved, Is.False);
            Assert.That(afterSecond.RealmsSavedCount, Is.EqualTo(1));
            Assert.That(afterSecond.RealmsExitedCount, Is.EqualTo(2));
            Assert.That(afterSecond.UnconfirmedRealms, Is.EqualTo(new[] { "Season 9" }));
            Assert.That(afterSecond.SummaryEn, Does.Contain("Season 9"));
            Assert.That(afterSecond.SummaryVi, Does.Contain("Season 9"));
            Assert.That(afterSecond.CompletedUtc, Is.EqualTo(first.CompletedUtc));
        }

        // Part 3: Launch-cancellation path (StopNowUnlockedAsync while _intentionalStop=true) followed by RequestShutdownStopAsync()
        // must preserve the first real 2/2 report instead of overwriting it with an empty 0/0 report.
        {
            var logger = new CapturingLogger<GameLauncher>();
            await using var env = await TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: false, logger: logger).ConfigureAwait(false);
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

            var intentionalStopField = typeof(GameLauncher).GetField("_intentionalStop", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            intentionalStopField.SetValue(env.Launcher, true);
            var stopUnlocked = typeof(GameLauncher).GetMethod("StopNowUnlockedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var (ok, err) = await ((Task<(bool Ok, string? Error)>)stopUnlocked.Invoke(env.Launcher, [true, false, CancellationToken.None])!).ConfigureAwait(false);
            Assert.That(ok, Is.True, err);

            var second = await env.Launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(second.Ok, Is.True, second.Error);
            Assert.That(second.RealmsSavedCount, Is.EqualTo(2));
            Assert.That(second.RealmsExitedCount, Is.EqualTo(2));

            var persisted = GameLauncher.TryReadLastShutdown(env.SaveDir);
            Assert.That(persisted, Is.Not.Null);
            Assert.That(persisted!.Ok, Is.True);
            Assert.That(persisted.RealmsSavedCount, Is.EqualTo(2));
            Assert.That(persisted.RealmsExitedCount, Is.EqualTo(2));
        }
    }

    [Test]
    public void BuildShutdownOutcome_RejectsOkTrueWithUnconfirmedRealms_AndNamesSeasonsInEnAndVi()
    {
        var unconfirmed = GameLauncher.BuildShutdownOutcome(new StopAllReport(
            Ok: true,
            AllRealmsExited: true,
            DatabaseStoppedOk: true,
            ForceKilledRealms: [],
            Error: null,
            RealmsSaved: true,
            RealmsSavedCount: 1,
            RealmsExitedCount: 2,
            UnconfirmedRealms: ["Season 9"]));
        Assert.That(unconfirmed.Ok, Is.False);
        Assert.That(unconfirmed.State, Is.EqualTo("failed"));
        Assert.That(unconfirmed.RealmsSaved, Is.False);
        Assert.That(unconfirmed.SummaryEn, Does.Contain("Season 9").And.Not.Contain("stopped cleanly"));
        Assert.That(unconfirmed.SummaryVi, Does.Contain("Season 9").And.Not.Contain("tắt an toàn"));

        var stillRunning = GameLauncher.BuildShutdownOutcome(new StopAllReport(
            Ok: false,
            AllRealmsExited: false,
            DatabaseStoppedOk: false,
            ForceKilledRealms: [],
            Error: "Classic 0.97d remained running.",
            RealmsSaved: false,
            RealmsSavedCount: 0,
            RealmsExitedCount: 0,
            UnconfirmedRealms: ["Classic 0.97d"]));
        Assert.That(stillRunning.Ok, Is.False);
        Assert.That(stillRunning.SummaryEn, Does.Contain("Classic 0.97d"));
        Assert.That(stillRunning.SummaryVi, Does.Contain("Classic 0.97d"));

        var mixed = GameLauncher.BuildShutdownOutcome(new StopAllReport(
            Ok: false,
            AllRealmsExited: true,
            DatabaseStoppedOk: true,
            ForceKilledRealms: ["Season 6.3"],
            Error: "mixed failure",
            RealmsSaved: false,
            RealmsSavedCount: 0,
            RealmsExitedCount: 2,
            UnconfirmedRealms: ["Season 6.3", "Season 9"]));
        Assert.That(mixed.Ok, Is.False);
        Assert.That(mixed.SummaryEn, Does.Contain("Season 6.3").And.Contain("Season 9"));
        Assert.That(mixed.SummaryVi, Does.Contain("Season 6.3").And.Contain("Season 9"));

        var startingOnly = GameLauncher.BuildShutdownOutcome(new StopAllReport(
            Ok: true,
            AllRealmsExited: true,
            DatabaseStoppedOk: true,
            ForceKilledRealms: [],
            Error: null,
            RealmsSaved: true,
            RealmsSavedCount: 1,
            RealmsExitedCount: 2,
            UnconfirmedRealms: [],
            StillStartingRealms: ["Classic 0.97d"]));
        Assert.That(startingOnly.Ok, Is.False);
        Assert.That(startingOnly.State, Is.EqualTo("failed"));
        Assert.That(startingOnly.RealmsSaved, Is.False);
        Assert.That(startingOnly.SummaryEn, Does.Contain("Classic 0.97d was still starting, no players").And.Contain("database preparation").And.Not.Contain("stopped cleanly"));
        Assert.That(startingOnly.SummaryVi, Does.Contain("Classic 0.97d đang khởi động, chưa có người chơi").And.Contain("chuẩn bị dữ liệu").And.Not.Contain("tắt an toàn"));
    }

    private static Task<StopOutcome> InvokeStopProcessGracefullyAsync(
        GameLauncher launcher,
        Process? process,
        string name,
        string adminUrl,
        string? shutdownToken)
    {
        var method = typeof(GameLauncher).GetMethod(
            "StopProcessGracefullyAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (Task<StopOutcome>)method.Invoke(
            launcher,
            [process, name, adminUrl, shutdownToken, false, (Action)(() => { }), CancellationToken.None, true, null, true])!;
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        private readonly object _gate = new();
        private readonly List<string> _warnings = [];
        private readonly List<string> _infos = [];

        public IReadOnlyList<string> Warnings
        {
            get
            {
                lock (this._gate)
                {
                    return this._warnings.ToArray();
                }
            }
        }

        public IReadOnlyList<string> Infos
        {
            get
            {
                lock (this._gate)
                {
                    return this._infos.ToArray();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            lock (this._gate)
            {
                if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning)
                {
                    this._warnings.Add(message);
                }
                else if (logLevel == Microsoft.Extensions.Logging.LogLevel.Information)
                {
                    this._infos.Add(message);
                }
            }
        }
    }

    private static bool ProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    internal sealed class TestHostEnv : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _upstream;
        private readonly LauncherOptions _options;
        private readonly int _baseConnectPort;
        private readonly int _baseAdminPort;
        private readonly bool _usesRealPostgres;
        private readonly MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController? _dbController;
        private readonly bool _restoreSealOverrides;
        private readonly string? _prevSealStoreDir;
        private readonly Func<string, HNMO.Interfaces.Pre108ProbeResult>? _prevTriStateProbe;

        private TestHostEnv(
            string rootDir,
            string saveDir,
            string serverDir,
            string postgresDir,
            int baseConnectPort,
            int baseAdminPort,
            bool usesRealPostgres,
            MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController? dbController,
            bool restoreSealOverrides,
            string? prevSealStoreDir,
            Func<string, HNMO.Interfaces.Pre108ProbeResult>? prevTriStateProbe,
            LauncherOptions options,
            GameLauncher launcher,
            WebApplication app,
            HttpClient upstream,
            HttpClient http)
        {
            this.RootDir = rootDir;
            this.SaveDir = saveDir;
            this.ServerDir = serverDir;
            this.PostgresDir = postgresDir;
            this._baseConnectPort = baseConnectPort;
            this._baseAdminPort = baseAdminPort;
            this._usesRealPostgres = usesRealPostgres;
            this._dbController = dbController;
            this._restoreSealOverrides = restoreSealOverrides;
            this._prevSealStoreDir = prevSealStoreDir;
            this._prevTriStateProbe = prevTriStateProbe;
            this._options = options;
            this.Launcher = launcher;
            this._app = app;
            this._upstream = upstream;
            this.Http = http;
        }

        public string RootDir { get; }
        public string SaveDir { get; }
        public string ServerDir { get; }
        public string PostgresDir { get; }
        public GameLauncher Launcher { get; }
        public HttpClient Http { get; }
        public LauncherOptions Options => this._options;

        public int ConnectPortFor(string season) => season switch
        {
            "s9" => this._baseConnectPort + 100,
            "arena" => this._baseConnectPort + 200,
            "classic" => this._baseConnectPort + 300,
            _ => this._baseConnectPort,
        };

        public int AdminPortFor(string season) => season switch
        {
            "s9" => this._baseAdminPort + 1,
            "arena" => this._baseAdminPort + 2,
            "classic" => this._baseAdminPort + 3,
            "s6" when this._options.StandaloneSharedHostMode => this._baseAdminPort + HnmoSeasonInstance.SplitSeasonSixAdminPortOffset,
            _ => this._baseAdminPort,
        };

        public void SetDirective(string season, string key, string value)
            => File.WriteAllText(Path.Combine(this.ServerDir, $"{season}.{key}"), value);

        public void ClearDirective(string season, string key)
        {
            var path = Path.Combine(this.ServerDir, $"{season}.{key}");
            if (File.Exists(path))
            {
                File.Delete(path);
            }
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

        private static async Task<List<string>> ReadAllLinesSharedAsync(string path)
        {
            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (!File.Exists(path))
                {
                    return [];
                }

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
                catch (IOException) when (attempt < 19)
                {
                    await Task.Delay(25).ConfigureAwait(false);
                }
            }

            return [];
        }

        public async Task<int> ReadNewPidAsync(string season, int previousPid)
        {
            var pidFile = Path.Combine(this.ServerDir, $"{season}.pid");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(pidFile))
                {
                    var text = await TryReadAllTextSharedAsync(pidFile).ConfigureAwait(false);
                    if (text is not null && int.TryParse(text.Trim(), out var pid) && pid > 0 && pid != previousPid)
                    {
                        return pid;
                    }
                }

                await Task.Delay(30).ConfigureAwait(false);
            }

            throw new AssertionException($"Timed out waiting for {pidFile} to move off {previousPid}");
        }

        public async Task<int> ReadCurrentPidAsync(string season)
        {
            var pidFile = Path.Combine(this.ServerDir, $"{season}.pid");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(pidFile))
                {
                    var text = await TryReadAllTextSharedAsync(pidFile).ConfigureAwait(false);
                    if (text is not null && int.TryParse(text.Trim(), out var pid) && pid > 0)
                    {
                        return pid;
                    }
                }

                await Task.Delay(30).ConfigureAwait(false);
            }

            throw new AssertionException($"Missing {pidFile}");
        }

        public Task<List<string>> ReadEventsAsync(string season)
            => ReadLogLinesSharedAsync(Path.Combine(this.ServerDir, $"{season}.events.log"));

        public Task<List<string>> ReadPgEventsAsync()
            => ReadLogLinesSharedAsync(Path.Combine(this.SaveDir, "database", "pg.events.log"));

        private static async Task<List<string>> ReadLogLinesSharedAsync(string path)
        {
            if (!File.Exists(path))
            {
                return [];
            }

            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    var lines = new List<string>();
                    while (await sr.ReadLineAsync().ConfigureAwait(false) is { } line)
                    {
                        lines.Add(line);
                    }

                    return lines;
                }
                catch (IOException) when (attempt < 9)
                {
                    await Task.Delay(25).ConfigureAwait(false);
                }
            }

            return [];
        }

        public async Task<int?> QueryLiveAdminPidAsync(string season)
        {
            try
            {
                using var resp = await this.Http.GetAsync($"http://127.0.0.1:{this.AdminPortFor(season)}/api/internal/endpoints").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return null;
                }

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                return doc.RootElement.GetProperty("processId").GetInt32();
            }
            catch
            {
                return null;
            }
        }

        public async Task<string> RunRealPsqlAsync(string database, string sql)
        {
            var psi = new ProcessStartInfo(Path.Combine(this.PostgresDir, OperatingSystem.IsWindows() ? "psql.exe" : "psql"))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-h");
            psi.ArgumentList.Add("127.0.0.1");
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(this._options.DatabasePort.ToString());
            psi.ArgumentList.Add("-U");
            psi.ArgumentList.Add("postgres");
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(database);
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add("-A");
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("ON_ERROR_STOP=1");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(sql);
            psi.Environment["PGPASSWORD"] = this._options.DatabasePassword;
            using var proc = Process.Start(psi)!;
            var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
            await proc.WaitForExitAsync().ConfigureAwait(false);
            Assert.That(proc.ExitCode, Is.EqualTo(0), $"psql failed: {stderr} {stdout}");
            return stdout;
        }

        public static async Task<TestHostEnv> CreateAsync(
            bool s6Enabled,
            bool s9Enabled,
            bool arenaEnabled,
            bool s9DataAvailable = true,
            string? realPostgresBinDir = null,
            bool hubLinked = true,
            bool classicEnabled = false,
            string hostSetupToken = "test-host-token",
            bool sharedHost = false,
            Microsoft.Extensions.Logging.ILogger<GameLauncher>? logger = null,
            IHostApplicationLifetime? lifetime = null)
        {
            var rootDir = Path.Combine(Path.GetTempPath(), $"hnmo-i264-{Guid.NewGuid():N}");
            var saveDir = Path.Combine(rootDir, "save");
            var serverDir = Path.Combine(rootDir, "server");
            var publicDir = Path.Combine(rootDir, "public");
            var fakePgDir = Path.Combine(rootDir, "postgres", "bin");
            Directory.CreateDirectory(saveDir);
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(publicDir);

            var fakeBuildDir = LocateFakeRealmHostBuildDir();
            CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");
            var postgresDir = realPostgresBinDir ?? fakePgDir;
            var (baseConnectPort, baseAdminPort, dbPort) = TestPorts.FindForAllSeasons();
            MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController? dbController = null;
            var restoreSealOverrides = false;
            string? prevSealStoreDir = null;
            Func<string, HNMO.Interfaces.Pre108ProbeResult>? prevTriStateProbe = null;
            if (realPostgresBinDir is null)
            {
                Directory.CreateDirectory(fakePgDir);
                CopyFakeRuntime(fakeBuildDir, fakePgDir, "pg_ctl");
                CopyFakeRuntime(fakeBuildDir, fakePgDir, "initdb");
                CopyFakeRuntime(fakeBuildDir, fakePgDir, "psql");
                dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
                await File.WriteAllTextAsync(Path.Combine(fakePgDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
                if (GrandfatherSealStore.StoreDirectoryOverrideForTests is null
                    && GrandfatherSealStore.Pre108TriStateProbeOverrideForTests is null
                    && GrandfatherSealStore.Pre108RealmsProbeOverrideForTests is null)
                {
                    restoreSealOverrides = true;
                    prevSealStoreDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
                    prevTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
                    GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(rootDir, "grandfather-seal");
                    GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new Pre108ProbeResult([], []);
                }
            }

            var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = baseConnectPort,
                AdminPort = baseAdminPort,
                DatabasePort = dbPort,
                StandaloneSharedHostMode = sharedHost,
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
                PostgresPath = postgresDir,
                DatabasePort = dbPort,
                DatabasePassword = "test-db-password",
                SettingsFilePath = settingsPath,
                HostSetupToken = hostSetupToken,
                AdminUrl = $"http://127.0.0.1:{baseAdminPort}",
                ConnectServerPort = baseConnectPort,
                StandaloneSharedHostMode = sharedHost,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
                SeasonNineDataAvailable = s9DataAvailable,
            };

            var launcher = new GameLauncher(options, rootDir, lifetime ?? new StubLifetime(), logger ?? NullLogger<GameLauncher>.Instance);
            if (hubLinked)
            {
                launcher.OverrideHubLinkReaderForTest = static () => new HNMO.Interfaces.HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok");
            }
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
            if (hostSetupToken.Length > 0)
            {
                http.DefaultRequestHeaders.Add("X-HNMO-Host-Token", hostSetupToken);
            }

            return new TestHostEnv(rootDir, saveDir, serverDir, postgresDir, baseConnectPort, baseAdminPort, realPostgresBinDir is not null, dbController, restoreSealOverrides, prevSealStoreDir, prevTriStateProbe, options, launcher, app, upstream, http);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var season in new[] { "s6", "s9", "arena", "classic" })
            {
                var eventsFile = Path.Combine(this.ServerDir, $"{season}.events.log");
                if (!File.Exists(eventsFile))
                {
                    continue;
                }

                try
                {
                    foreach (var line in await ReadAllLinesSharedAsync(eventsFile).ConfigureAwait(false))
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

            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await this.Launcher.StopGameOutcomeAsync(stopCts.Token).ConfigureAwait(false);
            }
            catch
            {
            }

            if (this._usesRealPostgres && File.Exists(Path.Combine(this.SaveDir, "database", "postmaster.pid")))
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(
                        Path.Combine(this.PostgresDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl"),
                        ["stop", "-D", Path.Combine(this.SaveDir, "database"), "-m", "immediate", "-w", "-t", "5"])
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    });
                    p?.WaitForExit(10_000);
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

            this._dbController?.Dispose();
            if (this._restoreSealOverrides)
            {
                GrandfatherSealStore.StoreDirectoryOverrideForTests = this._prevSealStoreDir;
                GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._prevTriStateProbe;
            }
            try
            {
                var listenerPidFile = Path.Combine(this.SaveDir, "database", "pg.listener.pid");
                if (File.Exists(listenerPidFile)
                    && int.TryParse(File.ReadAllText(listenerPidFile).Trim(), out var listenerPid)
                    && listenerPid > 0)
                {
                    using var listenerProc = Process.GetProcessById(listenerPid);
                    if (!listenerProc.HasExited)
                    {
                        listenerProc.Kill(entireProcessTree: true);
                        listenerProc.WaitForExit(2000);
                    }
                }
            }
            catch
            {
            }

            try
            {
                if (Directory.Exists(this.RootDir))
                {
                    Directory.Delete(this.RootDir, recursive: true);
                }
            }
            catch
            {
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
