// <copyright file="SeasonAdmissionUniformityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for i304: uniform realm admission across boot, per-realm start/restart,
/// crash auto-restart, pool-profile sibling restarts, missing Data_S9 handling, and atomic seasons/sync.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonAdmissionUniformityTests
{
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
    public async Task RefusedSeasonsSync_LeavesRunningRealmsReadinessOptionsAndFlagsUntouchedAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        var readiness = CreateReadiness();
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        env.Launcher.WebReadiness = readiness;
        MarkRealmReady(readiness, HnmoSeasonInstance.SeasonSix, env.ConnectPortFor("s6"));

        var options = GetLauncherOptions(env.Launcher);
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        updated.ClassicEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        using var resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(body.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(body.GetProperty("started").GetInt32(), Is.EqualTo(0));
            Assert.That(body.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            Assert.That(options.SeasonSixEnabled, Is.True, "options.SeasonSixEnabled must not mutate on refused sync");
            Assert.That(options.SeasonNineEnabled, Is.False, "options.SeasonNineEnabled must not mutate on refused sync");
            Assert.That(options.ClassicEnabled, Is.False, "options.ClassicEnabled must not mutate on refused sync");
            Assert.That(GetBoolField(env.Launcher, "_wasSeasonSixEnabled"), Is.True, "_wasSeasonSixEnabled must not mutate on refused sync");
            Assert.That(GetBoolField(env.Launcher, "_primaryIntentionalStop"), Is.False, "_primaryIntentionalStop must stay false on refused sync");
            Assert.That(readiness.Get(HnmoSeasonInstance.SeasonSix).State, Is.EqualTo(ReadinessStates.Ready), "WebReadiness must not reset on refused sync");
            Assert.That(readiness.Get(HnmoSeasonInstance.SeasonSix).WebReady, Is.True);
        });

        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Running S6 must remain untouched");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True);
        var statuses = body.GetProperty("realmStatuses").EnumerateArray()
            .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
        Assert.Multiple(() =>
        {
            Assert.That(statuses["s6"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(statuses["s9"].GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            Assert.That(statuses["classic"].GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
        });
    }

    [Test]
    public async Task RefusedSeasonsSync_GrandfatheredS6S9ExpandingToClassic_Returns409AndKeepsS6AndS9RunningAsync()
    {
        var sealDir = Path.Combine(Path.GetTempPath(), $"hnmo-i304-seal-{Guid.NewGuid():N}");
        var prevStore = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevProbe = GrandfatherSealStore.Pre108RealmsProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = static _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
        try
        {
            await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
                s6Enabled: true,
                s9Enabled: true,
                arenaEnabled: false,
                hubLinked: false).ConfigureAwait(false);

            var sealedSeasons = GrandfatherSealStore.EvaluateOrRecordFirstStart(env.SaveDir);
            Assert.That(sealedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;

            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);

            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var expanded = HostSettingsStore.TryLoad(settingsPath)!;
            expanded.ClassicEnabled = true;
            HostSettingsStore.Save(settingsPath, expanded);

            using var resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(body.GetProperty("started").GetInt32(), Is.EqualTo(0));
                Assert.That(body.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
                Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            });

            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));
            Assert.That(await env.QueryLiveAdminPidAsync("s9").ConfigureAwait(false), Is.EqualTo(s9Pid));
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("classic"), CancellationToken.None).ConfigureAwait(false), Is.False);

            var statuses = body.GetProperty("realmStatuses").EnumerateArray()
                .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
            Assert.Multiple(() =>
            {
                Assert.That(statuses["s6"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(statuses["s9"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(statuses["classic"].GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            });
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevStore;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = prevProbe;
            if (Directory.Exists(sealDir))
            {
                try
                {
                    Directory.Delete(sealDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    [Test]
    public async Task DirectSyncSecondaryProgramsDetailedAsync_AllOff_Returns400WithoutStoppingRunningRealmAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var options = GetLauncherOptions(env.Launcher);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var allOff = HostSettingsStore.TryLoad(settingsPath)!;
        allOff.SeasonSixEnabled = false;
        allOff.SeasonNineEnabled = false;
        allOff.ArenaEnabled = false;
        allOff.ClassicEnabled = false;
        HostSettingsStore.Save(settingsPath, allOff);

        var result = await env.Launcher.SyncSecondaryProgramsDetailedAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(400));
            Assert.That(result.MessageKey, Is.EqualTo("atLeastOneSeasonRequired"));
            Assert.That(result.Started, Is.EqualTo(0));
            Assert.That(result.Stopped, Is.EqualTo(0));
            Assert.That(options.SeasonSixEnabled, Is.True);
        });
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));
    }

    [Test]
    public async Task SeasonsSync_WithMissingS9DataAndUnlinkedS6PlusS9_DoesNotSkipAdmissionOrMislabelS9Async()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            s9DataAvailable: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        var statuses = syncBody.GetProperty("realmStatuses").EnumerateArray()
            .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
        Assert.Multiple(() =>
        {
            Assert.That(syncBody.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(syncBody.GetProperty("accepted").GetBoolean(), Is.False);
            Assert.That(syncBody.GetProperty("started").GetInt32(), Is.EqualTo(0));
            Assert.That(syncBody.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));
            Assert.That(statuses["s9"].GetProperty("downReason").GetString(), Is.EqualTo("missing-data"));
            Assert.That(statuses["s6"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));

        HostSettingsStore.Save(settingsPath, updated);
        using var s9StartResp = await env.Http.PostAsync("/api/control/realms/s9/start", null).ConfigureAwait(false);
        Assert.That(s9StartResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var s9StartBody = await s9StartResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.That(s9StartBody.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));

        var directS9Decision = await env.Launcher.CheckAdmissionForStartAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(directS9Decision.Allowed, Is.False);
            Assert.That(directS9Decision.ReasonKey, Is.EqualTo("s9DataMissing"));
        });

        var multiDecision = await env.Launcher.CheckAdmissionForStartAsync(null).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(multiDecision.Allowed, Is.False);
            Assert.That(multiDecision.ReasonKey, Is.EqualTo("s9DataMissing"));
        });

        // Boot evaluates against effective S9=false when Data_S9 is missing, so S6+S9 unlinked allows S6 without hub-link-required.
        var bootMulti = env.Launcher.EvaluateBootAdmission(updated);
        Assert.Multiple(() =>
        {
            Assert.That(bootMulti.Decision.Allowed, Is.True);
            Assert.That(bootMulti.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
        });

        // Boot with S9-only and Data_S9 missing fails explicitly with s9DataMissing.
        var s9Only = HostSettingsStore.TryLoad(settingsPath)!;
        s9Only.SeasonSixEnabled = false;
        s9Only.SeasonNineEnabled = true;
        var bootS9Only = env.Launcher.EvaluateBootAdmission(s9Only);
        Assert.Multiple(() =>
        {
            Assert.That(bootS9Only.PermittedSeasons, Is.Empty);
            Assert.That(bootS9Only.Decision.ReasonKey, Is.EqualTo("s9DataMissing"));
        });
    }

    [Test]
    public async Task UnlinkedS9PlusClassic_WithMissingS9DataOnBoot_FallsBackToClassicAndMarksS9MissingDataAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: false,
            s9Enabled: true,
            arenaEnabled: false,
            s9DataAvailable: false,
            hubLinked: false,
            classicEnabled: true).ConfigureAwait(false);

        var settings = HostSettingsStore.TryLoad(Path.Combine(env.SaveDir, HostSettingsStore.FileName))!;
        var bootPlan = env.Launcher.EvaluateBootAdmission(settings);
        Assert.Multiple(() =>
        {
            Assert.That(bootPlan.Decision.Allowed, Is.True);
            Assert.That(bootPlan.Decision.ReasonKey, Is.EqualTo("allowed"));
            Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.Classic }));
        });

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("classic"), CancellationToken.None).ConfigureAwait(false), Is.True, "Classic must boot when S9 data pack is missing");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False, "S9 must stay stopped when Data_S9 is missing");

        var status = await env.Http.GetFromJsonAsync<JsonElement>("/api/control/status").ConfigureAwait(false);
        var s9Snap = status.GetProperty("realmStatuses").EnumerateArray()
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.SeasonNine);
        Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo("missing-data"));
    }

    [Test]
    public async Task I301_ArenaPlusClassic_ActiveProgramCountAndUnlinkedAdmissionParityAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                GameLauncher.ActiveProgramCount(new LauncherOptions
                {
                    SeasonSixEnabled = false,
                    SeasonNineEnabled = false,
                    ArenaEnabled = true,
                    ClassicEnabled = true,
                }),
                Is.EqualTo(2));
            Assert.That(
                GameLauncher.ActiveProgramCount(new LauncherOptions
                {
                    SeasonSixEnabled = false,
                    SeasonNineEnabled = false,
                    ArenaEnabled = true,
                    ClassicEnabled = false,
                }),
                Is.EqualTo(0));
        });

        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: false,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var classicPid = await env.ReadCurrentPidAsync("classic").ConfigureAwait(false);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.ArenaEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        var arenaSnap = syncBody.GetProperty("realmStatuses").EnumerateArray()
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.Arena);
        Assert.Multiple(() =>
        {
            Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            Assert.That(syncBody.GetProperty("started").GetInt32(), Is.EqualTo(0));
            Assert.That(syncBody.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            Assert.That(arenaSnap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
        });
        Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classicPid));

        HostSettingsStore.Save(settingsPath, updated);
        using var arenaStartResp = await env.Http.PostAsync("/api/control/realms/arena/start", null).ConfigureAwait(false);
        Assert.That(arenaStartResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var arenaStartBody = await arenaStartResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.That(arenaStartBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classicPid));

        using var classicRestartResp = await env.Http.PostAsync("/api/control/realms/classic/restart", null).ConfigureAwait(false);
        Assert.That(classicRestartResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.Not.EqualTo(classicPid), "Single running primary realm restart on unlinked multi-season host falls back to boot policy and restarts Classic");
    }

    [Test]
    public async Task SeasonSixCrashAutoRestart_RefusesWhenDisabledOrHubLinkRevokedAndNeverSpawnsOtherRealmsAsync()
    {
        // Case 1: Hub link revoked while S6+S9 enabled and S9 stopped -> S6 crash auto-restart falls back to boot policy so S6 comes back up and NEVER spawns S9.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false))
        {
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = true,
                MaxCrashRestartsPerHour = 10,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false), Is.True);

            env.Launcher.OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(false, null, null, [], null, "unlinked");
            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            using (var proc = Process.GetProcessById(s6Pid))
            {
                proc.Kill(entireProcessTree: true);
                await proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await WaitForIncidentAsync(env.SaveDir).ConfigureAwait(false);
            await env.Launcher.TryAutoRestartPrimaryForTestAsync().ConfigureAwait(false);

            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Primary boot realm S6 must come back up when no other realm is running");
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False, "S6 crash auto-restart must never spawn S9");
        }

        // Case 2: S6 disabled in host settings -> S6 crash auto-restart refuses and NEVER spawns Classic/S9.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false))
        {
            MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
            {
                AutoRestartOnCrash = true,
                MaxCrashRestartsPerHour = 10,
                CrashRestartDelaySeconds = 60,
            });
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false), Is.True);

            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var updated = HostSettingsStore.TryLoad(settingsPath)!;
            updated.SeasonSixEnabled = false;
            HostSettingsStore.Save(settingsPath, updated);

            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            using (var proc = Process.GetProcessById(s6Pid))
            {
                proc.Kill(entireProcessTree: true);
                await proc.WaitForExitAsync().ConfigureAwait(false);
            }

            await WaitForIncidentAsync(env.SaveDir).ConfigureAwait(false);
            await env.Launcher.TryAutoRestartPrimaryForTestAsync().ConfigureAwait(false);

            Assert.That(env.Launcher.DownReason, Is.EqualTo("stopped"));
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);
        }
    }

    [Test]
    public async Task RunningRealmsSnapshot_IncludesRunningSeasonSixWhenDisabledInSettingsAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        var running = env.Launcher.RunningRealmsSnapshot();
        Assert.That(running, Does.Contain(HnmoSeasonInstance.SeasonSix));
    }

    [Test]
    public async Task PoolProfileSiblingRestartGuard_DoesNotRestartDisabledSeasonSixAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        SetIntField(env.Launcher, "_primaryLaunchedProgramCount", 1);
        ForgetDatabaseLimit(env.Launcher);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        var (restartPrimary, _) = await env.Launcher.RestartMismatchedPoolProfileRealmsLockedAsync(
            [HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic],
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(restartPrimary, Is.False);
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Disabled running S6 must never be stopped/restarted for pool resize");
    }

    [Test]
    public async Task SaveRestorePendingOnSeasonsSync_Returns409WithoutStoppingRunningRealmsAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var options = GetLauncherOptions(env.Launcher);

        await File.WriteAllTextAsync(Path.Combine(env.RootDir, "version.json"), """{"version":"1.0.8"}""").ConfigureAwait(false);
        var updateDir = Path.Combine(env.SaveDir, "updates", "1.0.9");
        Directory.CreateDirectory(updateDir);
        var plan = new UpdatePlan(env.RootDir, "1.0.8", "1.0.9", Path.Combine(updateDir, "files"), Path.Combine(updateDir, "backup"), [], [], Path.Combine(updateDir, "save.zip"), 8080, env.AdminPortFor("s6"));
        await File.WriteAllTextAsync(Path.Combine(updateDir, "plan.json"), JsonSerializer.Serialize(plan)).ConfigureAwait(false);
        UpdateApplier.WriteVerifyMarker(updateDir, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = false });

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        using var resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(body.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(body.GetProperty("started").GetInt32(), Is.EqualTo(0));
            Assert.That(body.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo("saveRestorePending"));
            Assert.That(options.SeasonSixEnabled, Is.True);
            Assert.That(GetBoolField(env.Launcher, "_wasSeasonSixEnabled"), Is.True);
        });
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "saveRestorePending must not stop running S6 before returning 409");
    }

    [Test]
    public async Task MissingS9Data_RefusesS6AndClassicSwitchArenaAndUnlinkedStoppedS6PlusS9Async()
    {
        // (a) s6 -> s9 without Data_S9 refuses 400 s9DataMissing without stopping running s6.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            s9DataAvailable: false,
            hubLinked: false).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
            var options = GetLauncherOptions(env.Launcher);

            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var toS9 = HostSettingsStore.TryLoad(settingsPath)!;
            toS9.SeasonSixEnabled = false;
            toS9.SeasonNineEnabled = true;
            HostSettingsStore.Save(settingsPath, toS9);

            using var resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            var statuses = body.GetProperty("realmStatuses").EnumerateArray()
                .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));
                Assert.That(body.GetProperty("started").GetInt32(), Is.EqualTo(0));
                Assert.That(body.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
                Assert.That(statuses["s9"].GetProperty("downReason").GetString(), Is.EqualTo("missing-data"));
                Assert.That(statuses["s6"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));
        }

        // (a) classic -> s9 without Data_S9 refuses 400 s9DataMissing without stopping running classic.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: false,
            s9Enabled: false,
            arenaEnabled: false,
            s9DataAvailable: false,
            hubLinked: false,
            classicEnabled: true).ConfigureAwait(false))
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            var classicPid = await env.ReadCurrentPidAsync("classic").ConfigureAwait(false);

            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var toS9 = HostSettingsStore.TryLoad(settingsPath)!;
            toS9.ClassicEnabled = false;
            toS9.SeasonNineEnabled = true;
            HostSettingsStore.Save(settingsPath, toS9);

            using var resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));
                Assert.That(body.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            });
            Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classicPid));
        }

        // (b) s6 + s9 + arena without Data_S9 refuses sync with 400 s9DataMissing, evaluates Arena against effective s9=false, and still permits Arena on boot because s6 is enabled.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            s9DataAvailable: false,
            hubLinked: true).ConfigureAwait(false))
        {
            var settings = HostSettingsStore.TryLoad(Path.Combine(env.SaveDir, HostSettingsStore.FileName))!;
            var bootPlan = env.Launcher.EvaluateBootAdmission(settings);
            Assert.Multiple(() =>
            {
                Assert.That(bootPlan.Decision.Allowed, Is.True);
                Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Arena }));
            });

            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));

            using var arenaResp = await env.Http.PostAsync("/api/control/realms/arena/start", null).ConfigureAwait(false);
            Assert.That(arenaResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var arenaBody = await arenaResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.That(arenaBody.GetProperty("messageKey").GetString(), Is.EqualTo("arenaRequiresRunningRealms"));

            var arenaDecision = await env.Launcher.CheckAdmissionForStartAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
            Assert.That(arenaDecision.Allowed, Is.True);
        }

        // (c) unlinked stopped s6 + s9 without Data_S9 refuses 400 s9DataMissing and never marks s6 as hub-link-required.
        await using (var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            s9DataAvailable: false,
            hubLinked: false).ConfigureAwait(false))
        {
            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            var statuses = syncBody.GetProperty("realmStatuses").EnumerateArray()
                .ToDictionary(el => el.GetProperty("season").GetString()!, StringComparer.OrdinalIgnoreCase);
            Assert.Multiple(() =>
            {
                Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo("s9DataMissing"));
                Assert.That(statuses["s9"].GetProperty("downReason").GetString(), Is.EqualTo("missing-data"));
                Assert.That(statuses["s6"].GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
            });
        }
    }

    [Test]
    public async Task StartS9_WhileDisabledSeasonSixStillRunning_UnlinkedReturns409AndKeepsS6RunningAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        using var resp = await env.Http.PostAsync("/api/control/realms/s9/start", null).ConfigureAwait(false);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(body.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        });
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);

        // RealmStatusSnapshots keeps live S6 reported as running even though live.SeasonSixEnabled == false.
        var s6Snap = env.Launcher.RealmStatusSnapshots()
            .Select(item => JsonSerializer.SerializeToElement(item))
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.SeasonSix);
        Assert.Multiple(() =>
        {
            Assert.That(s6Snap.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(s6Snap.GetProperty("running").GetBoolean(), Is.True);
            Assert.That(s6Snap.GetProperty("state").GetString(), Is.Not.EqualTo("off"));
        });
    }

    [Test]
    public async Task SeasonsSync_PortInUseUpfrontAndPostStopFailureRollbackAndUnified400SchemaAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        var options = GetLauncherOptions(env.Launcher);
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);

        // 1. Unified 400 schema from /api/control/seasons/sync when settings are invalid all-off.
        var allOff = HostSettingsStore.TryLoad(settingsPath)!;
        allOff.SeasonSixEnabled = false;
        allOff.SeasonNineEnabled = false;
        allOff.ArenaEnabled = false;
        allOff.ClassicEnabled = false;
        HostSettingsStore.Save(settingsPath, allOff);

        using (var allOffResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false))
        {
            Assert.That(allOffResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var allOffBody = await allOffResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(allOffBody.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(allOffBody.GetProperty("accepted").GetBoolean(), Is.False);
                Assert.That(allOffBody.GetProperty("started").GetInt32(), Is.EqualTo(0));
                Assert.That(allOffBody.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
                Assert.That(allOffBody.GetProperty("messageKey").GetString(), Is.EqualTo("atLeastOneSeasonRequired"));
                Assert.That(allOffBody.TryGetProperty("realms", out var realmsEl) && realmsEl.ValueKind == JsonValueKind.Array, Is.True);
                Assert.That(allOffBody.TryGetProperty("realmStatuses", out var rsEl) && rsEl.ValueKind == JsonValueKind.Array, Is.True);
            });
        }

        // 2. Upfront port availability check refuses s6 -> s9 before stopping running s6.
        var toS9 = HostSettingsStore.TryLoad(settingsPath)!;
        toS9.SeasonSixEnabled = false;
        toS9.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, toS9);

        using (var blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, env.ConnectPortFor("s9")))
        {
            blocker.Start();
            using var portResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(portResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var portBody = await portResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(portBody.GetProperty("messageKey").GetString(), Is.EqualTo("portInUse"));
                Assert.That(portBody.GetProperty("started").GetInt32(), Is.EqualTo(0));
                Assert.That(portBody.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "Upfront portInUse must never stop running S6");
            blocker.Stop();
        }

        // 3. Post-stop failure (s9 fails-early-exit after s6 stopped) returns non-200, reverts flags + disk settings, and rolls back s6.
        HostSettingsStore.Save(settingsPath, toS9);
        env.SetDirective("s9", "fail-early-exit", string.Empty);
        using (var failResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false))
        {
            Assert.That(failResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var failBody = await failResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(failBody.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(failBody.GetProperty("accepted").GetBoolean(), Is.False);
                Assert.That(failBody.GetProperty("messageKey").GetString(), Is.EqualTo("processExitedEarly"));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
        }

        var reloadedAfterRollback = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(reloadedAfterRollback.SeasonSixEnabled, Is.True, "Disk settings must revert to S6 on failed sync");
            Assert.That(reloadedAfterRollback.SeasonNineEnabled, Is.False, "Disk settings must revert S9 off on failed sync");
        });
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Rollback must bring S6 back online");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);
    }

    [Test]
    public async Task ProbePre108GrandfatherAndReevaluateBoot_FirstBootWithMissingS9Data_HandlesUnlinkedAndGrandfatheredAsync()
    {
        var prevStore = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevProbe = GrandfatherSealStore.Pre108RealmsProbeOverrideForTests;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        try
        {
            // Case 1: unlinked s9 + classic on first boot with Data_S9 missing -> Allowed=true, Permitted={classic}.
            var sealDir1 = Path.Combine(Path.GetTempPath(), $"hnmo-i304-fb1-{Guid.NewGuid():N}");
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir1;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
            try
            {
                await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
                    s6Enabled: false,
                    s9Enabled: true,
                    arenaEnabled: false,
                    s9DataAvailable: false,
                    hubLinked: false,
                    classicEnabled: true).ConfigureAwait(false);
                Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.False);

                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = static _ => [];
                var (_, bootPlan) = env.Launcher.ProbePre108GrandfatherAndReevaluateBoot();
                Assert.Multiple(() =>
                {
                    Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
                    Assert.That(bootPlan.Decision.Allowed, Is.True);
                    Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.Classic }));
                });
            }
            finally
            {
                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
                if (Directory.Exists(sealDir1))
                {
                    try { Directory.Delete(sealDir1, recursive: true); } catch { }
                }
            }

            // Case 2: grandfathered {s6, s9} on first boot with Data_S9 missing -> Permitted={s6}.
            var sealDir2 = Path.Combine(Path.GetTempPath(), $"hnmo-i304-fb2-{Guid.NewGuid():N}");
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir2;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
            try
            {
                await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
                    s6Enabled: true,
                    s9Enabled: true,
                    arenaEnabled: false,
                    s9DataAvailable: false,
                    hubLinked: false).ConfigureAwait(false);
                Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.False);

                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = static _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine];
                var (_, bootPlan) = env.Launcher.ProbePre108GrandfatherAndReevaluateBoot();
                Assert.Multiple(() =>
                {
                    Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
                    Assert.That(bootPlan.Decision.Allowed, Is.True);
                    Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
                });
            }
            finally
            {
                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
                if (Directory.Exists(sealDir2))
                {
                    try { Directory.Delete(sealDir2, recursive: true); } catch { }
                }
            }

            // Case 3: grandfathered {s6, s9, classic} on first boot with Data_S9 missing -> grandfather fields preserved, Permitted={s6, classic}.
            var sealDir3 = Path.Combine(Path.GetTempPath(), $"hnmo-i304-fb3-{Guid.NewGuid():N}");
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir3;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
            GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
            try
            {
                await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
                    s6Enabled: true,
                    s9Enabled: true,
                    arenaEnabled: false,
                    s9DataAvailable: false,
                    hubLinked: false,
                    classicEnabled: true).ConfigureAwait(false);
                Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.False);

                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = static _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic];
                var (_, bootPlan) = env.Launcher.ProbePre108GrandfatherAndReevaluateBoot();
                Assert.Multiple(() =>
                {
                    Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
                    Assert.That(bootPlan.Decision.Allowed, Is.True);
                    Assert.That(bootPlan.Decision.IsGrandfathered, Is.True);
                    Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic }));
                });
            }
            finally
            {
                GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
                if (Directory.Exists(sealDir3))
                {
                    try { Directory.Delete(sealDir3, recursive: true); } catch { }
                }
            }
        }
        finally
        {
            GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevStore;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = prevProbe;
        }
    }

    [Test]
    public async Task CrashWatch_RecordsAutoRestartedFalseWhenAdmissionRefusedAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);

        MaintenanceSettings.Save(env.SaveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 60,
        });
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        // Revoke Hub link and kill S9 -> incident recorded with AutoRestarted = false and DownReason = hub-link-required.
        env.Launcher.OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(false, null, null, [], null, "unlinked");
        var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
        using (var proc = Process.GetProcessById(s9Pid))
        {
            proc.Kill(entireProcessTree: true);
            await proc.WaitForExitAsync().ConfigureAwait(false);
        }

        await WaitForIncidentAsync(env.SaveDir).ConfigureAwait(false);
        var s9Incident = CrashWatchStore.ListIncidents(env.SaveDir)
            .First(i => i.SummaryEn.StartsWith("[Season 9]", StringComparison.Ordinal));
        var s9Snap = env.Launcher.RealmStatusSnapshots()
            .Select(item => JsonSerializer.SerializeToElement(item))
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.SeasonNine);

        Assert.Multiple(() =>
        {
            Assert.That(s9Incident.AutoRestarted, Is.False);
            Assert.That(s9Incident.SummaryEn, Does.Not.Contain("Auto-restarting"));
            Assert.That(s9Incident.SummaryEn, Does.Contain("auto-restart was skipped"));
            Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
        });
    }

    [Test]
    public async Task StartArena_AfterPoolResizeSiblingDisabled_RechecksDependenciesAndReturns409Async()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var enabledArena = HostSettingsStore.TryLoad(settingsPath)!;
        enabledArena.ArenaEnabled = true;
        HostSettingsStore.Save(settingsPath, enabledArena);

        // Arena is the fourth program. While the database's limit isn't known, all three others restart with smaller pools;
        // none of them comes back, so Arena must be refused.
        ForgetDatabaseLimit(env.Launcher);
        env.SetDirective("s6", "fail-early-exit", string.Empty);
        env.SetDirective("s9", "fail-early-exit", string.Empty);
        env.SetDirective("classic", "fail-early-exit", string.Empty);

        var outcome = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(outcome.Ok, Is.False);
            Assert.That(outcome.HttpStatusCode, Is.EqualTo((int)HttpStatusCode.Conflict));
            Assert.That(outcome.MessageKey, Is.EqualTo("arenaRequiresRunningRealms"));
        });
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.False);
    }

    [Test]
    public async Task StartS6_PoolResizeWithArenaAndClassicSiblings_RestartsClassicBeforeArenaAndSkipsArenaWhenClassicFailsAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.True);

        // The three others as if started with standard pools: Season 6.3 as the fourth restarts Arena and Classic, Season 9 runs on.
        // Classic fails early on restart; because other seasons run, Arena still satisfies its dependency and may restart.
        foreach (var season in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
        {
            var sibling = GetSecondaryField(env.Launcher, season);
            sibling.GetType().GetField("LaunchedProgramCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(sibling, 3);
        }

        var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
        env.SetDirective("classic", "fail-early-exit", string.Empty);

        var outcome = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        Assert.That(outcome.Ok, Is.True, outcome.Error);
        Assert.That(await env.QueryLiveAdminPidAsync("s9").ConfigureAwait(false), Is.EqualTo(s9Pid), "Season 9 fits with its standard pools");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("classic"), CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True, "Arena may restart while S6.3 is running even when Classic fails");

        var arenaSnap = env.Launcher.RealmStatusSnapshots()
            .Select(item => JsonSerializer.SerializeToElement(item))
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.Arena);
        Assert.That(arenaSnap.GetProperty("downReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public async Task SeasonsSync_MissingBinaryWhileRunningAndRollbackWhenSettingsSaveFails_AreAtomicAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var options = GetLauncherOptions(env.Launcher);
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);

        // 1. Missing binary while host is running refuses upfront even when no realm is being stopped, without mutating options.
        var enableS9 = HostSettingsStore.TryLoad(settingsPath)!;
        enableS9.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, enableS9);
        var savedProgram = options.ServerProgram;
        options.ServerProgram = "MissingServerBinary";
        try
        {
            using var missingResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(missingResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var missingBody = await missingResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(missingBody.GetProperty("messageKey").GetString(), Is.EqualTo("serverProgramMissing"));
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
        }
        finally
        {
            options.ServerProgram = savedProgram;
        }

        // 2. Rollback still restarts stopped S6 even if persisting reverted hnmo-settings.json throws an I/O error.
        var switchToS9 = HostSettingsStore.TryLoad(settingsPath)!;
        switchToS9.SeasonSixEnabled = false;
        switchToS9.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, switchToS9);
        env.SetDirective("s9", "fail-early-exit", string.Empty);

        using (var lockStream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using var failResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(failResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var failBody = await failResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(failBody.GetProperty("messageKey").GetString(), Is.EqualTo("processExitedEarly"));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Rollback must restart S6 even when settings save fails");
            Assert.That(lockStream.CanRead, Is.True);
        }
    }

    [Test]
    public async Task SeasonSixZeroExitWhenDisabled_CascadesArenaStopAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            hubLinked: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var disabledS6 = HostSettingsStore.TryLoad(settingsPath)!;
        disabledS6.SeasonSixEnabled = false;
        HostSettingsStore.Save(settingsPath, disabledS6);

        var shutdownToken = (string)typeof(GameLauncher).GetField("_serverShutdownToken", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(env.Launcher)!;
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{env.AdminPortFor("s6")}/api/internal/shutdown");
        req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
        using var resp = await env.Http.SendAsync(req).ConfigureAwait(false);
        Assert.That(resp.IsSuccessStatusCode, Is.True);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && env.Launcher.DownReason != "stopped")
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True, "Arena must NOT cascade stop on S6 zero-exit when S9 is still running");
        Assert.That(env.Launcher.DownReason, Is.EqualTo("stopped"));
    }

    [Test]
    public async Task UnlinkedBoot_S6S9Arena_SetsHubLinkRequiredDownReasonOnBothS9AndArenaAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            s9DataAvailable: true,
            hubLinked: false).ConfigureAwait(false);

        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Done));

        var snapshots = env.Launcher.SecondaryStatusSnapshots()
            .ToDictionary(
                s => s.GetType().GetProperty("season")!.GetValue(s)!.ToString()!,
                s => s.GetType().GetProperty("downReason")?.GetValue(s)?.ToString(),
                StringComparer.OrdinalIgnoreCase);

        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.False);
            Assert.That(snapshots[HnmoSeasonInstance.SeasonNine], Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            Assert.That(snapshots[HnmoSeasonInstance.Arena], Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
        });
    }

    [Test]
    public async Task StartArena_PoolResizeSaveFailsOnClassic_NamesEndedSiblingsAndRestartsThemAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.ArenaEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);
        GetLauncherOptions(env.Launcher).ArenaEnabled = true;

        env.SetDirective("classic", "fail-save-exit", string.Empty);
        ForgetDatabaseLimit(env.Launcher);

        var outcome = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(outcome.Ok, Is.False);
            Assert.That(outcome.MessageKey, Is.EqualTo("gracefulStopFailed"));
            Assert.That(outcome.MessageEn, Does.Contain("Season 6.3").And.Contain("Season 9"));
            Assert.That(outcome.MessageVi, Does.Contain("Season 6.3").And.Contain("Season 9"));
        });

        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True, "Already-stopped S6.3 must be restarted");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.True, "Already-stopped S9 must be restarted");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.False);
        });
    }

    [Test]
    public async Task SyncEnabledRealms_UnlinkedSwitchS6ToS9_WhenS6ExitsWithoutSave_MarksS6StoppedAndRestartsS6Async()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var switchToS9 = HostSettingsStore.TryLoad(settingsPath)!;
        switchToS9.SeasonSixEnabled = false;
        switchToS9.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, switchToS9);

        env.SetDirective("s6", "fail-save-exit", string.Empty);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo("gracefulStopFailed"));

        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Rollback must restart S6 when S6 exited without confirming save");
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.Not.EqualTo(s6Pid));
    }

    [Test]
    public async Task SyncEnabledRealms_RevertsSettingsFileOn400AndPortInUseAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);

        // 1. 400 arenaRequiresBoth reverts settings file back to s6=true, arena=false.
        var invalid = HostSettingsStore.TryLoad(settingsPath)!;
        invalid.SeasonSixEnabled = false;
        invalid.ArenaEnabled = true;
        HostSettingsStore.Save(settingsPath, invalid);

        using (var resp400 = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false))
        {
            Assert.That(resp400.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var diskAfter400 = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(diskAfter400.SeasonSixEnabled, Is.True);
                Assert.That(diskAfter400.ArenaEnabled, Is.False);
            });
        }

        // 2. 409 portInUse reverts settings file back to s6=true, s9=false without stopping S6.
        using var blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, env.ConnectPortFor("s9"));
        blocker.Start();
        try
        {
            var toS9 = HostSettingsStore.TryLoad(settingsPath)!;
            toS9.SeasonSixEnabled = false;
            toS9.SeasonNineEnabled = true;
            HostSettingsStore.Save(settingsPath, toS9);

            using var respPort = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(respPort.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var diskAfterPort = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(diskAfterPort.SeasonSixEnabled, Is.True);
                Assert.That(diskAfterPort.SeasonNineEnabled, Is.False);
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
            });
        }
        finally
        {
            blocker.Stop();
        }
    }

    [Test]
    public async Task SyncEnabledRealms_SwitchingClassicOffWhileAlreadyEnabledS9Fails_SucceedsAndStopsClassicAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false), Is.True);
        env.SetDirective("s9", "fail-early-exit", string.Empty);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var disableClassic = HostSettingsStore.TryLoad(settingsPath)!;
        disableClassic.ClassicEnabled = false;
        HostSettingsStore.Save(settingsPath, disableClassic);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.False, "Classic must be stopped even when already-enabled S9 fails to start");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
        });
    }

    [TestCase("s9", "port")]
    [TestCase("arena", "port")]
    [TestCase("arena", "fail")]
    public async Task SyncEnabledRealms_SwitchingClassicOffWhileAlreadyEnabledDownRealmBlocked_SucceedsAndPersistsClassicOffAsync(string brokenRealm, string failureMode)
    {
        var includeArena = brokenRealm == HnmoSeasonInstance.Arena;
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: includeArena,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(brokenRealm).ConfigureAwait(false), Is.True);

        System.Net.Sockets.TcpListener? blocker = null;
        if (failureMode == "port")
        {
            blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, env.ConnectPortFor(brokenRealm));
            blocker.Start();
        }
        else
        {
            env.SetDirective(brokenRealm, "fail-early-exit", string.Empty);
        }

        try
        {
            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var disableClassic = HostSettingsStore.TryLoad(settingsPath)!;
            disableClassic.ClassicEnabled = false;
            HostSettingsStore.Save(settingsPath, disableClassic);

            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var persisted = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.False, "Classic must be stopped");
                Assert.That(persisted.ClassicEnabled, Is.False, "ClassicEnabled=false must persist");
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
            });
        }
        finally
        {
            blocker?.Stop();
        }
    }

    [TestCase("off")]
    [TestCase("on")]
    public async Task SyncEnabledRealms_S6PortBusyWithClassicChange_SucceedsAndAppliesClassicChangeAsync(string targetClassicState)
    {
        var classicInitiallyOn = targetClassicState == "off";
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: classicInitiallyOn).ConfigureAwait(false);

        if (classicInitiallyOn)
        {
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.True);
        }
        else
        {
            // Keep host active with S9 running? No: S6 is enabled & down, Classic is off -> switch Classic on.
            // Ensure host is active (or S6 port busy before start) by starting S9, or stopping S6 after start.
            // Start S6 first, stop S6 so DB/host is active, then block S6 port and switch Classic on.
            Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
            Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.True);
        }

        using var s6Blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, env.ConnectPortFor("s6"));
        s6Blocker.Start();
        try
        {
            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var updated = HostSettingsStore.TryLoad(settingsPath)!;
            updated.ClassicEnabled = !classicInitiallyOn;
            HostSettingsStore.Save(settingsPath, updated);

            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var persisted = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.EqualTo(!classicInitiallyOn));
                Assert.That(persisted.ClassicEnabled, Is.EqualTo(!classicInitiallyOn));
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
            });
        }
        finally
        {
            s6Blocker.Stop();
        }
    }

    [TestCase("s9")]
    [TestCase("arena")]
    public async Task SyncEnabledRealms_SecondaryPortBusyWhenEnablingClassic_SucceedsAndStartsClassicAsync(string brokenRealm)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: brokenRealm == HnmoSeasonInstance.SeasonNine,
            arenaEnabled: brokenRealm == HnmoSeasonInstance.Arena,
            hubLinked: true,
            classicEnabled: false).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(brokenRealm).ConfigureAwait(false), Is.True);

        using var blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, env.ConnectPortFor(brokenRealm));
        blocker.Start();
        try
        {
            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var enableClassic = HostSettingsStore.TryLoad(settingsPath)!;
            enableClassic.ClassicEnabled = true;
            HostSettingsStore.Save(settingsPath, enableClassic);

            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var persisted = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.Multiple(() =>
            {
                Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.True, "Classic must start even when already-enabled secondary port is busy");
                Assert.That(persisted.ClassicEnabled, Is.True);
                Assert.That(env.Launcher.IsRealmRunningForTest(brokenRealm), Is.False);
            });
        }
        finally
        {
            blocker.Stop();
        }
    }

    [TestCase("off")]
    [TestCase("on")]
    public async Task SyncEnabledRealms_BrokenS6EarlyExitWithClassicChange_SucceedsAndAppliesClassicChangeAsync(string targetClassicState)
    {
        var classicInitiallyOn = targetClassicState == "off";
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: classicInitiallyOn).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.True);

        env.SetDirective("s6", "fail-early-exit", string.Empty);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.ClassicEnabled = !classicInitiallyOn;
        HostSettingsStore.Save(settingsPath, updated);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var persisted = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.EqualTo(!classicInitiallyOn));
            Assert.That(persisted.ClassicEnabled, Is.EqualTo(!classicInitiallyOn));
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
        });
    }

    [TestCase("s6", "classic")]
    [TestCase("s6", "arena")]
    [TestCase("s9", "classic")]
    [TestCase("arena", "classic")]
    [TestCase("classic", "arena")]
    public async Task SyncEnabledRealms_UntouchedRealmPortBusy_WhenTurningOffAlreadyDownSeason_SucceedsAndPersistsAsync(string busyRealm, string turnOffRealm)
    {
        var arenaOn = busyRealm == HnmoSeasonInstance.Arena || turnOffRealm == HnmoSeasonInstance.Arena;
        var s6On = busyRealm == HnmoSeasonInstance.SeasonSix || arenaOn;
        var s9On = busyRealm == HnmoSeasonInstance.SeasonNine;
        var classicOn = busyRealm == HnmoSeasonInstance.Classic || turnOffRealm == HnmoSeasonInstance.Classic;

        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: s6On,
            s9Enabled: s9On,
            arenaEnabled: arenaOn,
            hubLinked: true,
            classicEnabled: classicOn).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(busyRealm).ConfigureAwait(false), Is.True);
        Assert.That(await env.Launcher.StopRealmAsync(turnOffRealm).ConfigureAwait(false), Is.True);

        using var blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, env.ConnectPortFor(busyRealm));
        blocker.Start();
        try
        {
            var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
            var updated = HostSettingsStore.TryLoad(settingsPath)!;
            if (turnOffRealm == HnmoSeasonInstance.Classic)
            {
                updated.ClassicEnabled = false;
            }
            else
            {
                updated.ArenaEnabled = false;
            }

            HostSettingsStore.Save(settingsPath, updated);

            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var persisted = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(
                turnOffRealm == HnmoSeasonInstance.Classic ? persisted.ClassicEnabled : persisted.ArenaEnabled,
                Is.False);
        }
        finally
        {
            blocker.Stop();
        }
    }

    [TestCase("s6", "classic")]
    [TestCase("s6", "arena")]
    [TestCase("s9", "classic")]
    [TestCase("arena", "classic")]
    [TestCase("classic", "arena")]
    public async Task SyncEnabledRealms_BrokenUntouchedRealm_WhenTurningOffAlreadyDownSeason_SucceedsAndPersistsAsync(string brokenRealm, string turnOffRealm)
    {
        var arenaOn = brokenRealm == HnmoSeasonInstance.Arena || turnOffRealm == HnmoSeasonInstance.Arena;
        var s6On = brokenRealm == HnmoSeasonInstance.SeasonSix || arenaOn;
        var s9On = brokenRealm == HnmoSeasonInstance.SeasonNine;
        var classicOn = brokenRealm == HnmoSeasonInstance.Classic || turnOffRealm == HnmoSeasonInstance.Classic;

        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: s6On,
            s9Enabled: s9On,
            arenaEnabled: arenaOn,
            hubLinked: true,
            classicEnabled: classicOn).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await env.Launcher.StopRealmAsync(brokenRealm).ConfigureAwait(false), Is.True);
        Assert.That(await env.Launcher.StopRealmAsync(turnOffRealm).ConfigureAwait(false), Is.True);

        env.SetDirective(brokenRealm, "fail-early-exit", string.Empty);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        if (turnOffRealm == HnmoSeasonInstance.Classic)
        {
            updated.ClassicEnabled = false;
        }
        else
        {
            updated.ArenaEnabled = false;
        }

        HostSettingsStore.Save(settingsPath, updated);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var persisted = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.That(
            turnOffRealm == HnmoSeasonInstance.Classic ? persisted.ClassicEnabled : persisted.ArenaEnabled,
            Is.False);
    }

    /// <summary>
    /// A sync without a changed switch, e.g. after a settings save: a second season which can't start keeps neither the
    /// others nor the Arena down.
    /// </summary>
    /// <param name="brokenRealm">The season which can't start.</param>
    /// <param name="otherRealm">The season which was down too and can start.</param>
    [TestCase("s9", "classic")]
    [TestCase("classic", "s9")]
    [TestCase("arena", "classic")]
    [TestCase("arena", "s9")]
    public async Task SyncEnabledRealms_WithoutChangedSwitch_BrokenSeasonDoesNotKeepTheOthersDownAsync(string brokenRealm, string otherRealm)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        foreach (var realm in new[] { HnmoSeasonInstance.Arena, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic })
        {
            if (realm == HnmoSeasonInstance.Arena || realm == brokenRealm || realm == otherRealm)
            {
                Assert.That(await env.Launcher.StopRealmAsync(realm).ConfigureAwait(false), Is.True);
            }
        }

        env.SetDirective(brokenRealm, "fail-early-exit", string.Empty);

        using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
            Assert.That(env.Launcher.IsRealmRunningForTest(otherRealm), Is.True, "The other season has to start.");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.EqualTo(brokenRealm != HnmoSeasonInstance.Arena), "The Arena needs only one other running season.");
            Assert.That(env.Launcher.IsRealmRunningForTest(brokenRealm), Is.False);
        });
    }

    [Test]
    public async Task BuildPortInUseOutcome_HasDistinctEnAndViTextsAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);

        using var blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, env.ConnectPortFor("s6"));
        blocker.Start();
        try
        {
            var outcome = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(outcome.Ok, Is.False);
                Assert.That(outcome.MessageKey, Is.EqualTo("portInUse"));
                Assert.That(outcome.MessageEn, Does.Contain("Another program uses port"));
                Assert.That(outcome.MessageVi, Does.Contain("Một chương trình khác đang dùng cổng"));
                Assert.That(outcome.MessageEn, Is.Not.EqualTo(outcome.MessageVi));
            });
        }
        finally
        {
            blocker.Stop();
        }
    }

    /// <summary>Arena is the fourth program and a realm which has to make room for it can't save: all three run afterwards.</summary>
    /// <param name="trigger">How Arena is started.</param>
    /// <param name="failingRealm">The realm which can't save.</param>
    /// <param name="limitKnown">Whether the database's limit is known; then Season 6.3 is never stopped.</param>
    /// <returns>The test task.</returns>
    [TestCase("start", "s6", false)]
    [TestCase("start", "s9", false)]
    [TestCase("sync", "s6", false)]
    [TestCase("sync", "s9", false)]
    [TestCase("start", "classic", true)]
    [TestCase("sync", "classic", true)]
    public async Task AddArena_PoolResizeSaveFailsOnRunningRealm_RestartsAllRunningRealmsAsync(string trigger, string failingRealm, bool limitKnown)
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true,
            classicEnabled: true).ConfigureAwait(false);

        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.ArenaEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        env.SetDirective(failingRealm, "fail-save-exit", string.Empty);
        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        if (!limitKnown)
        {
            ForgetDatabaseLimit(env.Launcher);
        }

        if (trigger == "start")
        {
            GetLauncherOptions(env.Launcher).ArenaEnabled = true;
            var outcome = await env.Launcher.StartRealmCoreAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(outcome.Ok, Is.False);
                Assert.That(outcome.MessageKey, Is.EqualTo("gracefulStopFailed"));
                Assert.That(outcome.MessageEn, limitKnown ? Does.Not.Contain("Season 6.3") : Does.Contain("Season 6.3"));
                if (failingRealm != "s6")
                {
                    Assert.That(outcome.MessageEn, Does.Contain("Season 9"));
                }
            });
        }
        else
        {
            using var syncResp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
            Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var body = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(body.GetProperty("messageKey").GetString(), Is.EqualTo("gracefulStopFailed"));
                Assert.That(body.GetProperty("messageEn").GetString(), limitKnown ? Does.Not.Contain("Season 6.3") : Does.Contain("Season 6.3"));
                if (failingRealm != "s6")
                {
                    Assert.That(body.GetProperty("messageEn").GetString(), Does.Contain("Season 9"));
                }
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True, "S6.3 must be running");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.True, "S9 must be running");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.True, "Classic must be running");
            Assert.That(env.Launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.False, "Arena must not be running");
        });
        if (limitKnown)
        {
            Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid), "S6.3 fits with its pools");
        }
    }

    [Test]
    public async Task SharedAdmissionRule_LinkedAndUnlinkedAcrossAllFourRealmsAsync()
    {
        // Linked host: all 4 realms allowed.
        await using (var linkedEnv = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true,
            hubLinked: true).ConfigureAwait(false))
        {
            foreach (var realm in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
            {
                var decision = await linkedEnv.Launcher.CheckAdmissionForStartAsync(realm).ConfigureAwait(false);
                Assert.That(decision.Allowed, Is.True, $"Linked host should allow {realm}");
            }
        }

        // Unlinked multi-season host with nothing running: primary boot realm (s6) allowed via shared boot fallback, others refused.
        await using (var unlinkedEnv = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: true,
            hubLinked: false).ConfigureAwait(false))
        {
            Assert.That((await unlinkedEnv.Launcher.CheckAdmissionForStartAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false)).Allowed, Is.True);
            foreach (var realm in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
            {
                var decision = await unlinkedEnv.Launcher.CheckAdmissionForStartAsync(realm).ConfigureAwait(false);
                Assert.That(decision.Allowed, Is.False, $"Unlinked multi-season host should refuse {realm}");
            }
        }
    }

    private static object GetSecondaryField(GameLauncher launcher, string season)
    {
        var arr = (Array)typeof(GameLauncher).GetField("_secondary", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(launcher)!;
        foreach (var item in arr)
        {
            var s = (string)item!.GetType().GetProperty("Season", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(item)!;
            if (string.Equals(s, season, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        throw new InvalidOperationException($"Secondary '{season}' not found.");
    }

    private static async Task WaitForIncidentAsync(string saveDir)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && CrashWatchStore.ListIncidents(saveDir).Count == 0)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
    }

    private static LauncherOptions GetLauncherOptions(GameLauncher launcher)
    {
        var field = typeof(GameLauncher).GetField("options", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? typeof(GameLauncher).GetField("<options>P", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (LauncherOptions)field.GetValue(launcher)!;
    }

    private static bool GetBoolField(GameLauncher launcher, string name) =>
        (bool)typeof(GameLauncher).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(launcher)!;

    /// <summary>As if the launcher couldn't read the database's limit: then every realm with standard pools makes room for a fourth.</summary>
    private static void ForgetDatabaseLimit(GameLauncher launcher) =>
        typeof(GameLauncher).GetField("_databaseMaxConnections", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(launcher, null);

    private static void SetIntField(GameLauncher launcher, string name, int value) =>
        typeof(GameLauncher).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(launcher, value);

    private static RealmReadiness CreateReadiness() =>
        new(new NoopRelayFactory(), new RealmEndpointCatalog(() => [], new HttpClient(), () => null), NullLogger.Instance, new ProxyHeader.OffsetSetting(0, null));

    private static void MarkRealmReady(RealmReadiness readiness, string season, int connectPort) =>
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
            0,
            null));

    private sealed class NoopRelayFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
