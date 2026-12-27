// <copyright file="RemoteSeasonSwitchLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public sealed class RemoteSeasonSwitchLifecycleTests
{
    private const string MachineId = "HOST1234567890AB";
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
    private Ed25519PrivateKeyParameters _privKey = null!;
    private byte[] _pubKeyPem = null!;

    [SetUp]
    public void SetUp()
    {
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
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        this._privKey = (Ed25519PrivateKeyParameters)kp.Private;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo((Ed25519PublicKeyParameters)kp.Public);
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(spki);
        this._pubKeyPem = Encoding.UTF8.GetBytes(sw.ToString());
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
    }

    [TearDown]
    public void TearDown()
    {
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
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
    }

    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task TurnOff_KeepsRunningInstanceAlive_BlocksStartRestartCrashAndUpdate_ThenTurnsBackOnWithoutAutoStartAsync(string targetSeason)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var clock = now;
        this.WireSignedPolicy(env, () => clock);

        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var initialPid = await env.ReadCurrentPidAsync(targetSeason).ConfigureAwait(false);

        // Apply "turn-off" switch for the target realm with expiry 1 hour ahead.
        var until = now.AddHours(1);
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch(targetSeason, "turn-off", false, "global", [], $"Hold {targetSeason} EN", $"Tạm dừng {targetSeason} VI", until, now)]));

        // Applying active switches MUST NOT notice, save, kick, or stop the running realm.
        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.Empty);
        Assert.That(await env.QueryLiveAdminPidAsync(targetSeason).ConfigureAwait(false), Is.EqualTo(initialPid));
        var eventsBeforeStop = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        Assert.That(eventsBeforeStop.Where(e => e.StartsWith("NOTICE:", StringComparison.Ordinal)), Is.Empty);
        Assert.That(eventsBeforeStop.Where(e => e.StartsWith("SAVE_REQ:", StringComparison.Ordinal)), Is.Empty);
        Assert.That(eventsBeforeStop.Where(e => e.StartsWith("SAVE_PLAYERS:", StringComparison.Ordinal)), Is.Empty);
        Assert.That(eventsBeforeStop.Where(e => e.StartsWith("SAVED:", StringComparison.Ordinal)), Is.Empty);

        // Control status and host-window summary expose structured EN/VI banners with stillRunning=true.
        using (var statusResp = await env.Http.GetAsync("/api/control/status").ConfigureAwait(false))
        {
            Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync().ConfigureAwait(false));
            var banner = doc.RootElement.GetProperty("seasonSwitches").EnumerateArray().Single();
            Assert.That(banner.GetProperty("season").GetString(), Is.EqualTo(targetSeason));
            Assert.That(banner.GetProperty("stillRunning").GetBoolean(), Is.True);
            Assert.That(banner.GetProperty("messageEn").GetString(), Does.Contain("keeps running until the next stop/restart"));
            Assert.That(banner.GetProperty("messageVi").GetString(), Does.Contain("vẫn tiếp tục chạy"));
            Assert.That(banner.GetProperty("source").GetString(), Is.EqualTo("hub"));
        }

        using (var summaryResp = await env.Http.GetAsync("/api/control/host-window/summary").ConfigureAwait(false))
        {
            Assert.That(summaryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await summaryResp.Content.ReadAsStringAsync().ConfigureAwait(false));
            Assert.That(doc.RootElement.GetProperty("hubSeasonSwitchActive").GetBoolean(), Is.True);
            var banner = doc.RootElement.GetProperty("seasonSwitches").EnumerateArray().Single();
            Assert.That(banner.GetProperty("season").GetString(), Is.EqualTo(targetSeason));
            Assert.That(banner.GetProperty("stillRunning").GetBoolean(), Is.True);
        }

        // Host Restart while running is refused (409) so the running realm isn't accidentally taken down.
        var restartRunning = await env.Launcher.RestartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(restartRunning.Ok, Is.False);
        Assert.That(restartRunning.HttpStatusCode, Is.EqualTo(409));
        Assert.That(restartRunning.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey));
        Assert.That(await env.QueryLiveAdminPidAsync(targetSeason).ConfigureAwait(false), Is.EqualTo(initialPid));

        // After host stops the realm, it cannot start again while the switch is active.
        Assert.That((await env.Launcher.StopRealmCoreAsync(targetSeason, enforceStopRules: false).ConfigureAwait(false)).Ok, Is.True);
        var blockedStart = await env.Launcher.StartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(blockedStart.Ok, Is.False);
        Assert.That(blockedStart.HttpStatusCode, Is.EqualTo(409));
        Assert.That(blockedStart.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey));
        Assert.That(blockedStart.MessageEn, Does.Contain($"Hold {targetSeason} EN"));
        Assert.That(blockedStart.MessageVi, Does.Contain($"Tạm dừng {targetSeason} VI"));

        // Simulating update restart via RestartGameCoreAsync skips/blocks the switched-off realm without starting it.
        var afterUpdateRestart = await env.Launcher.RestartGameCoreAsync().ConfigureAwait(false);
        Assert.That(afterUpdateRestart.Ok, Is.True);
        Assert.That(await env.QueryLiveAdminPidAsync(targetSeason).ConfigureAwait(false), Is.Null);

        // Turn back on (omit season from signed policy): allowed to start manually, does NOT auto-start.
        this.WritePersistedPolicy(env.SaveDir, this.BuildSignedEnvelope(now.AddMinutes(1), revision: 2, []));
        await Task.Delay(200).ConfigureAwait(false);
        Assert.That(await env.QueryLiveAdminPidAsync(targetSeason).ConfigureAwait(false), Is.Null, "Turning back on must NOT auto-start.");

        var restarted = await env.Launcher.StartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(restarted.Ok, Is.True, restarted.Error);
        var resumedPid = await env.ReadCurrentPidAsync(targetSeason).ConfigureAwait(false);

        // Not by comparing process ids: Windows may give the new process the id of the ended one.
        var resumedEvents = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        Assert.That(resumedEvents.Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)), Is.EqualTo(2));

        // Re-apply "turn-off" switch, then kill process to simulate crash -> zero crash loop!
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now.AddMinutes(2), revision: 3, [BuildSwitch(targetSeason, "turn-off", false, "global", [], "Crash block EN", "Chặn tự bật VI", now.AddHours(2), now.AddMinutes(2))]));
        using (var proc = Process.GetProcessById(resumedPid))
        {
            proc.Kill(entireProcessTree: true);
            await proc.WaitForExitAsync().ConfigureAwait(false);
        }

        // Wait longer than crash-watch restart window to ensure zero respawn loop.
        await Task.Delay(3500).ConfigureAwait(false);
        var crashEvents = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        Assert.That(crashEvents.Count(e => e.StartsWith("STARTED:", StringComparison.Ordinal)), Is.EqualTo(2), "Must not auto-restart crashed switched-off realm.");
        var incidents = CrashWatchStore.ListIncidents(env.SaveDir);
        Assert.That(incidents, Is.Not.Empty);
        Assert.That(incidents.Any(i => !i.AutoRestarted), Is.True);

        // Advance local clock past until -> allowed to start again without changing policy file!
        clock = now.AddHours(3);
        var afterExpiry = await env.Launcher.StartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(afterExpiry.Ok, Is.True, afterExpiry.Error);

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EmergencyStop_SendsEnViNotice_SavesPlayers_StopsGracefullyWithoutForceKill_AndDeduplicatesAsync(string targetSeason)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var targetPid = await env.ReadCurrentPidAsync(targetSeason).ConfigureAwait(false);
        var siblingSeason = targetSeason == "s6" ? "classic" : "s6";
        var siblingPid = await env.ReadCurrentPidAsync(siblingSeason).ConfigureAwait(false);

        var killCalled = false;
        env.Launcher.KillProcessForTests = _ =>
        {
            killCalled = true;
            return false;
        };

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(
                now,
                revision: 1,
                [BuildSwitch(targetSeason, "emergency-stop", true, "global", [], $"Critical issue in {targetSeason}", $"Sự cố nghiêm trọng ở {targetSeason}", null, now)]));

        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.EqualTo(new[] { targetSeason }));
        Assert.That(killCalled, Is.False, "Emergency stop must never force-kill.");

        var events = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        var noticeLines = events.Where(e => e.StartsWith($"NOTICE:{targetPid}:", StringComparison.Ordinal)).ToList();
        Assert.That(noticeLines, Has.Count.EqualTo(2), "Expected EN and VI notices before save/stop.");
        var noticeEnJson = noticeLines[0][$"NOTICE:{targetPid}:".Length..];
        var noticeViJson = noticeLines[1][$"NOTICE:{targetPid}:".Length..];
        using (var enDoc = JsonDocument.Parse(noticeEnJson))
        using (var viDoc = JsonDocument.Parse(noticeViJson))
        {
            var msgEn = enDoc.RootElement.GetProperty("message").GetString() ?? string.Empty;
            var msgVi = viDoc.RootElement.GetProperty("message").GetString() ?? string.Empty;
            Assert.That(msgEn.Contains($"Critical issue in {targetSeason}", StringComparison.Ordinal), Is.True, $"Unexpected EN notice: {msgEn}");
            Assert.That(msgVi.Contains($"Sự cố nghiêm trọng ở {targetSeason}", StringComparison.Ordinal), Is.True, $"Unexpected VI notice: {msgVi}");
        }

        // Main's save-first graceful path: /api/internal/save-players (SAVE_PLAYERS) first, legacy update-notice (SAVE_REQ) only as fallback.
        var lastNoticeIdx = events.FindLastIndex(e => e.StartsWith($"NOTICE:{targetPid}:", StringComparison.Ordinal));
        var saveReqIdx = events.FindIndex(e => e.StartsWith($"SAVE_PLAYERS:{targetPid}:", StringComparison.Ordinal)
            || e.StartsWith($"SAVE_REQ:{targetPid}:", StringComparison.Ordinal));
        var savedIdx = events.FindIndex(e => e == $"SAVED:{targetPid}");
        var exitedIdx = events.FindIndex(e => e == $"EXITED:{targetPid}:0");
        Assert.That(saveReqIdx, Is.GreaterThan(lastNoticeIdx), "Expected the EN+VI notices before the save-players request.");
        if (events[saveReqIdx].StartsWith("SAVE_REQ:", StringComparison.Ordinal))
        {
            Assert.That(events[saveReqIdx], Does.Contain("\"savePlayers\":true"));
            Assert.That(events[saveReqIdx], Does.Contain("\"minutesLeft\":null"));
        }

        Assert.That(savedIdx, Is.GreaterThan(saveReqIdx));
        Assert.That(exitedIdx, Is.GreaterThan(savedIdx));

        // Sibling realm (and Arena when another realm stops) stays alive!
        Assert.That(await env.QueryLiveAdminPidAsync(siblingSeason).ConfigureAwait(false), Is.EqualTo(siblingPid));
        if (targetSeason != "arena")
        {
            Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.Not.Null, "Running Arena must stay alive when another season receives emergency-stop.");
        }

        // Calling again with identical updatedAt is deduplicated.
        var secondRun = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(secondRun, Is.Empty);
        var eventsAfterSecond = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        Assert.That(eventsAfterSecond.Count(e => e.StartsWith($"NOTICE:{targetPid}:", StringComparison.Ordinal)), Is.EqualTo(2));

        // Blocked from starting again.
        var blocked = await env.Launcher.StartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(blocked.Ok, Is.False);
        Assert.That(blocked.HttpStatusCode, Is.EqualTo(409));

        env.Launcher.KillProcessForTests = null;
        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task EmergencyStop_WhenRealmHangsOnSave_NeverForceKillsAndDeduplicatesAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: false).ConfigureAwait(false);

        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(1);
        var now = DateTimeOffset.UtcNow;
        var clock = now;
        this.WireSignedPolicy(env, () => clock);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        File.WriteAllText(Path.Combine(env.ServerDir, "s6.hang-on-shutdown"), "1");

        var killCalled = false;
        env.Launcher.KillProcessForTests = _ =>
        {
            killCalled = true;
            return false;
        };

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "emergency-stop", true, "global", [], "Hang test", "Thử treo", null, now)]));

        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.Empty);
        Assert.That(killCalled, Is.False, "Emergency stop must never force-kill even on graceful timeout.");
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Hanging realm must remain intact instead of force-killed.");

        // Second immediate poll with same updatedAt is throttled and must not spam notices.
        _ = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        var events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
        Assert.That(events.Count(e => e.StartsWith($"NOTICE:{s6Pid}:", StringComparison.Ordinal)), Is.EqualTo(2));

        // Once the hang clears and retry backoff elapses, the SAME updatedAt retries and completes gracefully without notice spam.
        File.Delete(Path.Combine(env.ServerDir, "s6.hang-on-shutdown"));
        clock = now.Add(GameLauncher.EmergencyStopRetryBackoff).AddSeconds(1);
        var retriedStop = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(retriedStop, Is.EqualTo(new[] { "s6" }));
        Assert.That(killCalled, Is.False);
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.Null);
        var eventsAfterRetry = await env.ReadEventsAsync("s6").ConfigureAwait(false);
        Assert.That(eventsAfterRetry.Count(e => e.StartsWith($"NOTICE:{s6Pid}:", StringComparison.Ordinal)), Is.EqualTo(2), "Retry must throttle repeated notices.");
        Assert.That(eventsAfterRetry, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));

        // Subsequent poll after successful stop is deduplicated.
        Assert.That(await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false), Is.Empty);

        env.Launcher.KillProcessForTests = null;
        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [TestCase("s6", true, false, true, false, new[] { "s6", "arena" })]
    [TestCase("s9", false, true, true, false, new[] { "s9", "arena" })]
    [TestCase("classic", false, false, true, true, new[] { "classic", "arena" })]
    [TestCase("s6", true, true, true, false, new[] { "s6" })]
    [TestCase("s9", true, true, true, false, new[] { "s9" })]
    [TestCase("arena", true, true, true, true, new[] { "arena" })]
    public async Task EmergencyStop_LastBaseSeason_CascadesGracefulStopToRunningArenaAsync(
        string targetSeason,
        bool s6Enabled,
        bool s9Enabled,
        bool arenaEnabled,
        bool classicEnabled,
        string[] expectedStopped)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: s6Enabled,
            s9Enabled: s9Enabled,
            arenaEnabled: arenaEnabled,
            classicEnabled: classicEnabled).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");

        var arenaPid = await env.ReadCurrentPidAsync("arena").ConfigureAwait(false);
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch(targetSeason, "emergency-stop", true, "global", [], $"Stop {targetSeason}", $"Dừng {targetSeason}", null, now)]));

        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.EquivalentTo(expectedStopped));
        if (expectedStopped.Contains("arena", StringComparer.OrdinalIgnoreCase))
        {
            Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.Null, "Arena must stop gracefully when its last base season is emergency-stopped.");
            var arenaEvents = await env.ReadEventsAsync("arena").ConfigureAwait(false);
            Assert.That(arenaEvents, Does.Contain($"SAVED:{arenaPid}").And.Contain($"EXITED:{arenaPid}:0"));
        }
        else
        {
            Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.EqualTo(arenaPid), "Arena must stay running when another base season remains running.");
        }

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task EmergencyStop_BaseSeasonSaveFailsThenRetries_CascadesGracefulStopToArenaOnRetryAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: true,
            classicEnabled: false).ConfigureAwait(false);

        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(1);
        var now = DateTimeOffset.UtcNow;
        var clock = now;
        this.WireSignedPolicy(env, () => clock);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");

        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var arenaPid = await env.ReadCurrentPidAsync("arena").ConfigureAwait(false);
        File.WriteAllText(Path.Combine(env.ServerDir, "s6.hang-on-shutdown"), "1");

        var killCalled = false;
        env.Launcher.KillProcessForTests = _ =>
        {
            killCalled = true;
            return false;
        };

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "emergency-stop", true, "global", [], "Stop s6", "Dừng s6", null, now)]));

        // First attempt: s6 save fails so s6 stays running, and Arena stays running too.
        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.Empty);
        Assert.That(killCalled, Is.False);
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));
        Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.EqualTo(arenaPid));

        // Retry after hang clears: s6 stops gracefully, and Arena cascade must NOT have been marked handled, so Arena stops too.
        File.Delete(Path.Combine(env.ServerDir, "s6.hang-on-shutdown"));
        clock = now.Add(GameLauncher.EmergencyStopRetryBackoff).AddSeconds(1);
        var retriedStop = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(retriedStop, Is.EquivalentTo(new[] { "s6", "arena" }));
        Assert.That(killCalled, Is.False);
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.Null);
        Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.Null);

        var s6Events = await env.ReadEventsAsync("s6").ConfigureAwait(false);
        Assert.That(s6Events, Does.Contain($"SAVED:{s6Pid}").And.Contain($"EXITED:{s6Pid}:0"));
        var arenaEvents = await env.ReadEventsAsync("arena").ConfigureAwait(false);
        Assert.That(arenaEvents, Does.Contain($"SAVED:{arenaPid}").And.Contain($"EXITED:{arenaPid}:0"));

        // Subsequent poll after both stopped is deduplicated.
        Assert.That(await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false), Is.Empty);

        env.Launcher.KillProcessForTests = null;
        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task ArenaDependency_BlocksArenaStartWhenNoOtherSeasonStartable_WhileRunningArenaKeepsRunningAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: false,
            s9Enabled: false,
            arenaEnabled: true,
            classicEnabled: true).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var arenaPid = await env.ReadCurrentPidAsync("arena").ConfigureAwait(false);

        // Turn off Classic (the only other enabled season): running Arena MUST stay running!
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("classic", "turn-off", false, "global", [], "Classic hold", "Tạm giữ Classic", null, now)]));
        Assert.That(await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await env.QueryLiveAdminPidAsync("arena").ConfigureAwait(false), Is.EqualTo(arenaPid));

        // Once Arena stops, it cannot start while no other season is startable.
        Assert.That((await env.Launcher.StopRealmCoreAsync("arena", enforceStopRules: false).ConfigureAwait(false)).Ok, Is.True);
        var arenaStartBlocked = await env.Launcher.StartRealmCoreAsync("arena").ConfigureAwait(false);
        Assert.That(arenaStartBlocked.Ok, Is.False);
        Assert.That(arenaStartBlocked.HttpStatusCode, Is.EqualTo(409));
        Assert.That(arenaStartBlocked.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.ArenaDependencyReasonKey));

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task ScopeHostsAndTamperedPolicy_AreEnforcedSafelyAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: false).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);

        // Per-host switch targeting THIS host blocks start.
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "turn-off", false, "hosts", [MachineId], "Targeted", "Nhắm máy này", null, now)]));
        Assert.That(env.Launcher.CheckSeasonSwitchStartBlocked("s6").Blocked, Is.True);

        // Tampered outer envelope with mismatched reasonEn is ignored (policy invalid, never crashes, never stops).
        var tampered = this.BuildSignedEnvelope(now.AddMinutes(1), revision: 2, [BuildSwitch("s6", "emergency-stop", true, "global", [], "Bad", "Xấu", null, now.AddMinutes(1))]);
        tampered["seasonSwitches"]!.AsArray()[0]!["reasonEn"] = "Tampered!";
        this.WritePersistedPolicy(env.SaveDir, tampered);
        // Prior verified policy still retained in BridgeRuntimeFeaturePolicy cache; starting remains safely blocked without crashing.
        Assert.That(env.Launcher.CheckSeasonSwitchStartBlocked("s6").Blocked, Is.True);

        // Policy signed for a different machine must not apply to this machine.
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        var otherMachineEnvelope = this.BuildSignedEnvelope(now.AddMinutes(2), revision: 3, [BuildSwitch("s6", "turn-off", false, "hosts", ["OTHERHOST0000000"], "Other", "Máy khác", null, now.AddMinutes(2))], machine: "OTHERHOST0000000");
        this.WritePersistedPolicy(env.SaveDir, otherMachineEnvelope);
        Assert.That(env.Launcher.CheckSeasonSwitchStartBlocked("s6").Blocked, Is.False);
    }

    [Test]
    public async Task EmergencyStop_WhenAlreadyStopped_DoesNotErrorOrSpam_AndReTriggersAfterTurnOnWithNewUpdatedAtAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: false).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);

        // Realm is already stopped: emergency stop completes cleanly with zero notices and deduplicates.
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "emergency-stop", true, "global", [], "Pre-stopped", "Đã dừng sẵn", null, now)]));
        Assert.That(await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await env.ReadEventsAsync("s6").ConfigureAwait(false), Is.Empty);

        // Turn back on, start normally, then issue a NEW emergency-stop with a newer updatedAt -> must stop gracefully!
        this.WritePersistedPolicy(env.SaveDir, this.BuildSignedEnvelope(now.AddMinutes(1), revision: 2, []));
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now.AddMinutes(2), revision: 3, [BuildSwitch("s6", "emergency-stop", true, "global", [], "Second stop", "Dừng lần hai", null, now.AddMinutes(2))]));
        var stopped = await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false);
        Assert.That(stopped, Is.EqualTo(new[] { "s6" }));
        Assert.That(await env.ReadEventsAsync("s6").ConfigureAwait(false), Does.Contain($"SAVED:{pid}").And.Contain($"EXITED:{pid}:0"));
    }

    [Test]
    public async Task ArenaDependency_AllowedWhenS6AndS9SwitchedOffWhileClassicStaysEnabledAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(
                now,
                revision: 1,
                [
                    BuildSwitch("s6", "turn-off", false, "global", [], "S6 hold", "Tạm giữ S6", null, now),
                    BuildSwitch("s9", "turn-off", false, "global", [], "S9 hold", "Tạm giữ S9", null, now),
                ]));

        Assert.That(env.Launcher.CheckSeasonSwitchStartBlocked("arena").Blocked, Is.False);
        Assert.That((await env.Launcher.StartRealmCoreAsync("classic").ConfigureAwait(false)).Ok, Is.True);
        var arenaStart = await env.Launcher.StartRealmCoreAsync("arena").ConfigureAwait(false);
        Assert.That(arenaStart.Ok, Is.True, arenaStart.Error);

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task RestartGameCoreAsync_WhenAllEnabledRealmsRunningUnderTurnOff_RefusesWithoutStoppingAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: false).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        var startOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(startOutcome.State, Is.EqualTo(RealmOperationState.Done), $"{startOutcome.MessageKey}: {startOutcome.MessageEn}");
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "turn-off", false, "global", [], "Keep alive", "Giữ chạy", null, now)]));

        var restartOutcome = await env.Launcher.RestartGameCoreAsync().ConfigureAwait(false);
        Assert.That(restartOutcome.Ok, Is.False);
        Assert.That(restartOutcome.HttpStatusCode, Is.EqualTo(409));
        Assert.That(restartOutcome.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey));
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Restart-all must not stop running realm when all permitted realms are blocked.");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task FirstUpgradeGrandfatherProbe_WithS6SwitchedOff_DoesNotReEnableS6IntoPortInUseAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "turn-off", false, "global", [], "S6 upgrade hold", "Tạm giữ S6", null, now)]));

        var live = HostSettingsStore.TryLoad(Path.Combine(env.SaveDir, HostSettingsStore.FileName))!;
        using var dbProbeListener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, live.DatabasePort);
        dbProbeListener.Start();
        using var s6PortBlocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, live.ConnectServerPort);
        s6PortBlocker.Start();

        var launchOutcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(launchOutcome.State, Is.EqualTo(RealmOperationState.Failed));
        Assert.That(launchOutcome.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey), $"Expected seasonSwitchedOffByHub (not portInUse), got {launchOutcome.MessageKey}: {launchOutcome.MessageEn}");
    }

    [Test]
    public async Task UpdaterRememberFeaturePolicy_OnCorruptStateFile_DoesNotOverwriteWhenPolicyRejectedAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: false).ConfigureAwait(false);

        var statePath = Path.Combine(env.SaveDir, HubFolderLimits.StateFileName);
        const string corruptPayload = "{corrupt-do-not-wipe";
        File.WriteAllText(statePath, corruptPayload);

        using var httpClient = new HttpClient();
        var updater = new HnmoUpdater(
            env.SaveDir,
            env.SaveDir,
            8080,
            8095,
            new SimpleHttpClientFactory(httpClient),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            machineIdProvider: () => MachineId,
            legacyMachineIdProvider: () => string.Empty);

        var invalidAnswer = JsonSerializer.Serialize(new
        {
            featurePolicy = new { version = 1, machine = MachineId, payload = "bad", signature = "bad" },
        });
        updater.RememberFeaturePolicy(HttpStatusCode.OK, invalidAnswer);

        Assert.That(File.ReadAllText(statePath), Is.EqualTo(corruptPayload), "Rejected policy must not overwrite state file.");
    }

    /// <summary>Next to a Shared Host, an emergency stop of a season stops that season's program only: the Shared Host carries the others.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EmergencyStopNextToASharedHostStopsOnlyThatSeasonAsync(string targetSeason)
    {
        await using var env = await CreateSharedHostEnvAsync().ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        var start = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(start.State, Is.EqualTo(RealmOperationState.Done), $"{start.MessageKey}: {start.MessageEn}");
        var pids = new Dictionary<string, int?>();
        foreach (var program in SharedHostPrograms)
        {
            pids[program] = await env.QueryLiveAdminPidAsync(program).ConfigureAwait(false);
            Assert.That(pids[program], Is.Not.Null, program);
        }

        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch(targetSeason, "emergency-stop", true, "global", [], "Critical issue", "Sự cố nghiêm trọng", null, now)]));

        Assert.That(await env.Launcher.ApplyActiveSeasonSwitchesAsync().ConfigureAwait(false), Is.EqualTo(new[] { targetSeason }));
        foreach (var program in SharedHostPrograms)
        {
            Assert.That(
                await env.QueryLiveAdminPidAsync(program).ConfigureAwait(false),
                program == targetSeason ? Is.Null : Is.EqualTo(pids[program]),
                program);
        }

        var events = await env.ReadEventsAsync(targetSeason).ConfigureAwait(false);
        Assert.That(events, Has.Some.EqualTo($"SAVED:{pids[targetSeason]}"));
        var blocked = await env.Launcher.StartRealmCoreAsync(targetSeason).ConfigureAwait(false);
        Assert.That(blocked.MessageKey, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey));
        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    /// <summary>A switched-off Season 6.3 keeps neither the start of the Shared Host nor its restart after a crash from working.</summary>
    [Test]
    public async Task SwitchedOffSeasonSixDoesNotHoldBackTheSharedHostAsync()
    {
        await using var env = await CreateSharedHostEnvAsync().ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        this.WireSignedPolicy(env, () => now);
        this.WritePersistedPolicy(
            env.SaveDir,
            this.BuildSignedEnvelope(now, revision: 1, [BuildSwitch("s6", "turn-off", false, "global", [], "Hold", "Tạm dừng", null, now)]));

        var start = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(start.State, Is.EqualTo(RealmOperationState.Done), $"{start.MessageKey}: {start.MessageEn}");
        foreach (var program in SharedHostPrograms)
        {
            Assert.That(await env.QueryLiveAdminPidAsync(program).ConfigureAwait(false), program == "s6" ? Is.Null : Is.Not.Null, program);
        }

        Assert.That(env.Launcher.FindSecondary("s6")!.DownReason, Is.EqualTo(SeasonSwitchEvaluator.SwitchedOffReasonKey));

        var sharedHostPid = await env.ReadCurrentPidAsync("shared").ConfigureAwait(false);
        using (var sharedHost = Process.GetProcessById(sharedHostPid))
        {
            sharedHost.Kill(entireProcessTree: true);
            await sharedHost.WaitForExitAsync().ConfigureAwait(false);
        }

        Assert.That(await env.ReadNewPidAsync("shared", sharedHostPid).ConfigureAwait(false), Is.Not.EqualTo(sharedHostPid));
        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    private static readonly string[] SharedHostPrograms = ["shared", "s6", "s9", "arena", "classic"];

    private static Task<RealmLifecycleControlTests.TestHostEnv> CreateSharedHostEnvAsync()
        => RealmLifecycleControlTests.TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: true, sharedHost: true);

    private sealed class SimpleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private void WireSignedPolicy(RealmLifecycleControlTests.TestHostEnv env, Func<DateTimeOffset> clock)
    {
        env.Launcher.UtcNowForTest = clock;
        env.Launcher.MachineIdForTest = () => MachineId;
        env.Launcher.LegacyMachineIdForTest = () => string.Empty;
        env.Launcher.OverridePolicyPublicKeyPemForTest = () => this._pubKeyPem;
    }

    private void WritePersistedPolicy(string saveDir, JsonObject envelope)
    {
        var path = Path.Combine(saveDir, HubFolderLimits.StateFileName);
        var state = new JsonObject
        {
            ["FeaturePolicy"] = envelope,
            ["FeaturePolicyRevision"] = envelope["revision"]!.GetValue<long>(),
            ["FeaturePolicyIssuedAtUtc"] = envelope["issuedAt"]!.GetValue<string>(),
            ["FeaturePolicyClockHighWaterUtc"] = envelope["issuedAt"]!.GetValue<string>(),
        };
        File.WriteAllText(path, state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string FormatUtcIsoMillis(DateTimeOffset value)
        => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonObject BuildSwitch(
        string season,
        string mode,
        bool emergencyStop,
        string scope,
        string[] machineIds,
        string reasonEn,
        string reasonVi,
        DateTimeOffset? until,
        DateTimeOffset updatedAt)
    {
        var ids = new JsonArray();
        foreach (var id in machineIds)
        {
            ids.Add(id);
        }

        return new JsonObject
        {
            ["season"] = season,
            ["mode"] = mode,
            ["emergencyStop"] = emergencyStop,
            ["scope"] = scope,
            ["machineIds"] = ids,
            ["reasonEn"] = reasonEn,
            ["reasonVi"] = reasonVi,
            ["until"] = until is { } u ? FormatUtcIsoMillis(u) : null,
            ["updatedAt"] = FormatUtcIsoMillis(updatedAt),
            ["updatedBy"] = "owner",
        };
    }

    private JsonObject BuildSignedEnvelope(
        DateTimeOffset now,
        long revision,
        JsonObject[] switches,
        string machine = MachineId)
    {
        var arr = new JsonArray();
        foreach (var sw in switches)
        {
            arr.Add(sw);
        }

        var payloadObj = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = machine,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = revision,
            ["issuedAt"] = now.ToUniversalTime().ToString("O"),
            ["expiresAt"] = now.AddDays(7).ToUniversalTime().ToString("O"),
            ["seasonSwitches"] = arr,
        };
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payloadObj);
        var prefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix.ToArray();
        var message = new byte[prefix.Length + payloadBytes.Length];
        Buffer.BlockCopy(prefix, 0, message, 0, prefix.Length);
        Buffer.BlockCopy(payloadBytes, 0, message, prefix.Length, payloadBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, this._privKey);
        signer.BlockUpdate(message, 0, message.Length);
        var sig = signer.GenerateSignature();

        var envelope = (JsonObject)payloadObj.DeepClone();
        envelope["payload"] = Convert.ToBase64String(payloadBytes);
        envelope["signature"] = Convert.ToBase64String(sig);
        return envelope;
    }
}
