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

    [SetUp]
    public void SetUp()
    {
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedControlSyncWaitTimeout = GameLauncher.ControlSyncWaitTimeout;
        this._savedEndpointWaitWindow = GameLauncher.EndpointWaitWindow;
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(30);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(30);
    }

    [TearDown]
    public void TearDown()
    {
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.ControlSyncWaitTimeout = this._savedControlSyncWaitTimeout;
        GameLauncher.EndpointWaitWindow = this._savedEndpointWaitWindow;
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
        Assert.That(syncResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var syncBody = await syncResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        var s9Snap = syncBody.GetProperty("realmStatuses").EnumerateArray()
            .Single(el => el.GetProperty("season").GetString() == HnmoSeasonInstance.SeasonNine);
        Assert.Multiple(() =>
        {
            Assert.That(syncBody.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(syncBody.GetProperty("started").GetInt32(), Is.EqualTo(0));
            Assert.That(syncBody.GetProperty("stopped").GetInt32(), Is.EqualTo(0));
            Assert.That(syncBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo("missing-data"));
        });
        Assert.That(await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false), Is.EqualTo(s6Pid));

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
            Assert.That(multiDecision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        });

        // Boot fallback with S6+S9 unlinked and Data_S9 missing still runs S6 and marks S9 missing-data (never hub-link-required).
        var bootMulti = env.Launcher.EvaluateBootAdmission(updated);
        Assert.That(bootMulti.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));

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
            Assert.That(bootPlan.Decision.Allowed, Is.False);
            Assert.That(bootPlan.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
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

        using var arenaStartResp = await env.Http.PostAsync("/api/control/realms/arena/start", null).ConfigureAwait(false);
        Assert.That(arenaStartResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var arenaStartBody = await arenaStartResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.That(arenaStartBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classicPid));

        using var classicRestartResp = await env.Http.PostAsync("/api/control/realms/classic/restart", null).ConfigureAwait(false);
        Assert.That(classicRestartResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var classicRestartBody = await classicRestartResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        Assert.That(classicRestartBody.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        Assert.That(await env.QueryLiveAdminPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classicPid), "Refused classic restart must never stop running Classic");
    }

    [Test]
    public async Task SeasonSixCrashAutoRestart_RefusesWhenDisabledOrHubLinkRevokedAndNeverSpawnsOtherRealmsAsync()
    {
        // Case 1: Hub link revoked while S6+S9 enabled and S9 stopped -> S6 crash auto-restart refuses and NEVER spawns S9.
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

            Assert.Multiple(() =>
            {
                Assert.That(env.Launcher.DownReason, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            });
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False);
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

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var updated = HostSettingsStore.TryLoad(settingsPath)!;
        updated.SeasonSixEnabled = false;
        updated.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, updated);

        var (restartPrimary, _) = await env.Launcher.RestartMismatchedPoolProfileRealmsLockedAsync(
            targetProgramCount: DatabaseConnectionLimits.ProgramsPerServer,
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
