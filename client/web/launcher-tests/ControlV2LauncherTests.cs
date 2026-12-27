// <copyright file="ControlV2LauncherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Web;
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

/// <summary>
/// The control API v2 over HTTP with a real launcher and stand-in game servers: the emergency lock and everything that
/// may not start while it holds, the realm lifecycle, a restore, and the access rules that need the settings file.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ControlV2LauncherTests
{
    private const string HostToken = "test-host-token";

    private string _saveDir = string.Empty;
    private TimeSpan _waitTimeout;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;
    private string? _savedSealDir;
    private Func<string, HNMO.Interfaces.Pre108ProbeResult>? _savedTriStateProbe;
    private readonly List<IDisposable> _dbControllers = [];

    private string LockFile => Path.Combine(this._saveDir, ControlOperations.HostLockFileName);

    private string SettingsFile => Path.Combine(this._saveDir, HostSettingsStore.FileName);

    [SetUp]
    public void SetUp()
    {
        // A busy computer needs longer than the 15 seconds after which a start only answers "accepted".
        this._waitTimeout = GameLauncher.ControlSyncWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-v2-launcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
        this._savedSealDir = HNMO.Interfaces.GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = HNMO.Interfaces.GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        HNMO.Interfaces.GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._saveDir, "grandfather-seal");
        HNMO.Interfaces.GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new HNMO.Interfaces.Pre108ProbeResult([], []);
        HostRestartCountdown.Cancel();
        HostRecentEvents.ClearForTests();
    }

    [TearDown]
    public void TearDown()
    {
        HNMO.Interfaces.GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealDir;
        HNMO.Interfaces.GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
        GameLauncher.ControlSyncWaitTimeout = this._waitTimeout;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
        HostRestartCountdown.Cancel();
        HostRecentEvents.ClearForTests();
        foreach (var controller in this._dbControllers)
        {
            try { controller.Dispose(); } catch { }
        }

        this._dbControllers.Clear();
        try
        {
            Directory.Delete(this._saveDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Test]
    public async Task EmergencyLock_StopsAllRealmsAndHoldsUntilAnAdministratorStartsAsync([Values] bool shared)
    {
        var (launcher, options) = this.CreateFakeLauncher(s6: true, s9: true, shared);
        await using var api = await this.StartApiAsync(launcher, options);
        try
        {
            Assert.That((await launcher.StartGameOutcomeAsync()).State, Is.EqualTo(RealmOperationState.Done), launcher.LastError);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
            HostRestartCountdown.Start(5, (_, _) => Task.CompletedTask, _ => Task.CompletedTask);

            // The stand-ins don't know the maintenance call: a realm that is confirmed down is no error all the same.
            await this.LockAsync(api);
            Assert.That(HostRestartCountdown.StatusSnapshot().Active, Is.False);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);
            Assert.That(File.Exists(this.LockFile), Is.True);

            // Again, with every realm down already.
            await this.LockAsync(api);

            using (var status = await api.ReadAsync(HttpMethod.Get, "/api/control/v2/status", api.Operator))
            {
                Assert.That(status.RootElement.GetProperty("locked").GetBoolean(), Is.True);
            }

            // Neither an Operator nor any restart lifts it.
            await api.AssertErrorAsync("/api/control/v2/realms/s6/start", api.Operator, null, HttpStatusCode.Conflict, "host_locked");
            await api.AssertErrorAsync("/api/control/v2/realms/s6/restart", api.Administrator, null, HttpStatusCode.Conflict, "host_locked");
            await api.AssertErrorAsync("/api/control/v2/update", api.Administrator, "{\"confirm\":true}", HttpStatusCode.Conflict, "host_locked");
            using (var restart = await api.SendAsync(HttpMethod.Post, "/api/control/v2/restart", api.Administrator, "{\"confirm\":true}"))
            {
                Assert.That(restart.IsSuccessStatusCode, Is.False, await restart.Content.ReadAsStringAsync());
            }

            // What the countdown, the start after a crash and the start of the computer use.
            await launcher.StartGameOutcomeAsync();
            await launcher.SyncSecondaryProgramsDetailedAsync();
            await launcher.TryAutoRestartSecondaryForTestAsync(HnmoSeasonInstance.SeasonNine);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);

            using (var start = await api.SendAsync(HttpMethod.Post, "/api/control/v2/realms/s6/start", api.Administrator))
            {
                Assert.That(start.IsSuccessStatusCode, Is.True, await start.Content.ReadAsStringAsync());
            }

            await WaitForAsync(() => launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix));
            Assert.That(File.Exists(this.LockFile), Is.False);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task EmergencyLock_SurvivesARestartOfHnmoAndTheHostAlwaysUnlocksItAsync([Values] bool shared)
    {
        // A damaged file still locks, and Start on this computer still takes it away.
        await File.WriteAllTextAsync(this.LockFile, "\0{not json");
        var (launcher, options) = this.CreateFakeLauncher(s6: true, s9: false, shared);
        await using var api = await this.StartApiAsync(launcher, options);
        try
        {
            await launcher.StartAsync(CancellationToken.None);
            await WaitForAsync(() => launcher.LastError is not null);
            Assert.That(launcher.LastError, Does.Contain("emergency lock"));
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);

            // The updater starts HNMO again without lifting the lock.
            using (var kept = await api.SendAsync(HttpMethod.Post, "/api/control/start?keepLock=1", hostToken: true))
            {
                Assert.That(kept.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(await kept.Content.ReadAsStringAsync(), Does.Contain("\"hostLocked\""));
            }

            Assert.That(File.Exists(this.LockFile), Is.True);
            using (var start = await api.SendAsync(HttpMethod.Post, "/api/control/start", hostToken: true))
            {
                Assert.That(start.IsSuccessStatusCode, Is.True, await start.Content.ReadAsStringAsync());
            }

            await WaitForAsync(() => launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix));
            Assert.That(File.Exists(this.LockFile), Is.False);
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task EmergencyLock_WinsOverAStartThatIsUnderWayAsync()
    {
        var (launcher, _) = this.CreateFakeLauncher(s6: true, s9: true);
        try
        {
            var start = launcher.StartGameOutcomeAsync();
            launcher.SetHostLock();
            var (saved, stopped, _) = await launcher.StopAllForLockAsync();
            await start;

            Assert.That(saved, Is.True);
            Assert.That(stopped, Is.EqualTo(HnmoSeasonInstance.AllSeasons.Select(s => s.Key)));
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task Realms_StartStopAndRestartOverHttpAsync()
    {
        var (launcher, options) = this.CreateFakeLauncher(s6: true, s9: true);
        await using var api = await this.StartApiAsync(launcher, options);
        try
        {
            foreach (var (action, running) in new[] { ("start", true), ("restart", true), ("stop", false) })
            {
                using var response = await api.SendAsync(HttpMethod.Post, $"/api/control/v2/realms/s9/{action}", api.Operator);
                var body = await response.Content.ReadAsStringAsync();
                Assert.That(response.IsSuccessStatusCode, Is.True, $"{action}: {body}");
                using var json = JsonDocument.Parse(body);
                Assert.That(json.RootElement.GetProperty("apiVersion").GetString(), Is.EqualTo("v2"));
                var operation = json.RootElement.GetProperty("operationId").GetString();
                var deadline = DateTime.UtcNow.AddSeconds(30);
                string? state;
                do
                {
                    Assert.That(DateTime.UtcNow, Is.LessThan(deadline), action);
                    await Task.Delay(50);
                    using var current = await api.ReadAsync(HttpMethod.Get, $"/api/control/v2/operations/{operation}", api.Operator);
                    state = current.RootElement.GetProperty("state").GetString();
                }
                while (state is not ("done" or "failed" or "canceled"));

                Assert.That(state, Is.EqualTo("done"), action);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.EqualTo(running), action);
            }
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task Restore_BringsTheFilesBackAndKeepsTheLockAsync()
    {
        var stateFile = Path.Combine(this._saveDir, "hnmo-state.json");
        await File.WriteAllTextAsync(stateFile, "{\"value\":\"before\"}");
        var (launcher, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await using var api = await this.StartApiAsync(launcher, options);
        try
        {
            var backup = ControlOperations.CreateBackupZip(this._saveDir);
            await File.WriteAllTextAsync(stateFile, "{\"value\":\"after\"}");
            launcher.SetHostLock();

            using var restore = await api.SendAsync(
                HttpMethod.Post,
                "/api/control/v2/restore",
                api.Administrator,
                JsonSerializer.Serialize(new { fileName = backup.FileName, confirmText = Environment.MachineName }));
            var body = await restore.Content.ReadAsStringAsync();
            Assert.That(await File.ReadAllTextAsync(stateFile), Does.Contain("before"), body);
            Assert.That(File.Exists(this.LockFile), Is.True);
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(ControlOperations.IsRestoreInProgress, Is.False);
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task Backup_ReleasesItsLeaseWhenTheCallerBreaksOffAndTellsAFailedDumpAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._saveDir, "hnmo-state.json"), "{}");
        var (launcher, options) = this.CreateFakeLauncher(s6: true, s9: false);
        options.PostgresPath = Path.Combine(this._saveDir, "no-postgres");
        await using var api = await this.StartApiAsync(launcher, options);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, api.Port);
            var head = $"POST /api/control/v2/backups HTTP/1.1\r\nHost: 127.0.0.1:{api.Port}\r\nAuthorization: Bearer {api.Operator}\r\n"
                + "Content-Type: application/json\r\nContent-Length: 500\r\n\r\n{\"manual\":";
            await tcp.GetStream().WriteAsync(Encoding.ASCII.GetBytes(head));
            await WaitForAsync(() => ControlOperations.IsBackupInProgress);
            tcp.Client.LingerState = new LingerOption(true, 0);
        }

        await WaitForAsync(() => !ControlOperations.IsBackupInProgress);

        using var json = await api.ReadAsync(HttpMethod.Post, "/api/control/v2/backups", api.Operator);
        Assert.That(json.RootElement.GetProperty("databaseDump").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("backup").GetProperty("fileName").GetString(), Is.Not.Empty);
    }

    [Test]
    public async Task ScheduledBackupAndSnapshotRollback_WaitForTheRunningBackupAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._saveDir, "hnmo-state.json"), "{}");
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await using var api = await this.StartApiAsync(launcher: null, options);
        var maintenance = new ControlMaintenanceService(null, options, this._saveDir, NullLogger<ControlMaintenanceService>.Instance);

        Assert.That(ControlOperations.TryBeginBackup(out var running), Is.True);
        using (running)
        {
            await maintenance.RunMaintenanceCycleAsync(forceBackup: true, forceVacuum: false, CancellationToken.None);
            Assert.That(ControlOperations.ListBackups(this._saveDir), Is.Empty);
            Assert.That(maintenance.LastAutoBackupSydney, Is.Null);

            using var rollback = await api.SendAsync(HttpMethod.Post, "/api/control/restore-snapshots/rollback", hostToken: true, body: "{\"confirm\":true}");
            Assert.That(rollback.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await rollback.Content.ReadAsStringAsync(), Does.Contain("\"backupInProgress\""));
        }

        await maintenance.RunMaintenanceCycleAsync(forceBackup: true, forceVacuum: false, CancellationToken.None);
        Assert.That(ControlOperations.ListBackups(this._saveDir), Has.Count.EqualTo(1));
        Assert.That(ControlOperations.IsBackupInProgress, Is.False);
    }

    [Test]
    public async Task UnreadableSettings_NeverOpenTheApiWiderAsync()
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        var settings = HostSettingsStore.TryLoad(this.SettingsFile)!;
        await using var api = await this.StartApiAsync(launcher: null, options);
        await ExpectAsync(HttpStatusCode.OK);

        settings.ManagementControlPort = TestPorts.FindForAllSeasonsAndWeb().Web;
        HostSettingsStore.Save(this.SettingsFile, settings);
        await ExpectAsync(HttpStatusCode.Forbidden);

        // Keeps the last good settings, with their management port.
        await File.WriteAllTextAsync(this.SettingsFile, "{ broken");
        await ExpectAsync(HttpStatusCode.Forbidden);

        // The host itself still gets in.
        using (var host = await api.SendAsync(HttpMethod.Get, "/api/control/v2/status", hostToken: true))
        {
            Assert.That(host.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Without a file, the defaults count.
        File.Delete(this.SettingsFile);
        await ExpectAsync(HttpStatusCode.OK);

        async Task ExpectAsync(HttpStatusCode expected)
        {
            using var response = await api.SendAsync(HttpMethod.Get, "/api/control/v2/status", api.Viewer);
            Assert.That(response.StatusCode, Is.EqualTo(expected), await response.Content.ReadAsStringAsync());
        }
    }

    [Test]
    public void LiveSettings_AreReadAgainOnlyAfterAChange()
    {
        HostSettingsStore.Save(this.SettingsFile, new HostSettings { ManagementControlPort = 9090 });
        var first = LiveHostSettings.Read(this.SettingsFile).Settings;
        Assert.That(LiveHostSettings.Read(this.SettingsFile).Settings, Is.SameAs(first));

        HostSettingsStore.Save(this.SettingsFile, new HostSettings { ManagementControlPort = 19090 });
        Assert.That(LiveHostSettings.Read(this.SettingsFile).Settings!.ManagementControlPort, Is.EqualTo(19090));
    }

    [Test]
    public async Task SettingsUnreadableSinceTheStart_RefuseAndStayOnDiskAsync()
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await File.WriteAllTextAsync(this.SettingsFile, "{ broken");

        // The start of HNMO refuses the file and leaves it as it is.
        Assert.That(() => HostSettingsStore.LoadOrMigrate(this.SettingsFile, null, null), Throws.TypeOf<HostSettingsUnreadableException>());
        Assert.That(await File.ReadAllTextAsync(this.SettingsFile), Is.EqualTo("{ broken"));

        await using var api = await this.StartApiAsync(launcher: null, options);
        using var response = await api.SendAsync(HttpMethod.Get, "/api/control/v2/status", api.Administrator);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Logs_OfSeasonSixFollowTheSharedHostModeAsync([Values] bool shared)
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        var settings = HostSettingsStore.TryLoad(this.SettingsFile)!;
        settings.StandaloneSharedHostMode = shared;
        HostSettingsStore.Save(this.SettingsFile, settings);
        var logs = Path.Combine(this._saveDir, "logs");
        Directory.CreateDirectory(logs);
        await File.WriteAllTextAsync(Path.Combine(logs, "server.log"), "line of server.log\n");
        await File.WriteAllTextAsync(Path.Combine(logs, "server-s6.log"), "line of server-s6.log\n");

        await using var api = await this.StartApiAsync(launcher: null, options);
        var expected = shared ? "server-s6.log" : "server.log";
        using (var response = await api.SendAsync(HttpMethod.Get, "/api/control/v2/logs?realm=s6", api.Operator))
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            Assert.That(body, Does.Contain("line of " + expected));
            Assert.That(body, Does.Not.Contain("line of " + (shared ? "server.log" : "server-s6.log")));
        }

        using var named = await api.SendAsync(HttpMethod.Get, "/api/control/v2/logs?realm=s6&file=" + expected, api.Operator);
        Assert.That(named.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Viewer_GetsNoLogsAndNoAdminPathAsync()
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await using var api = await this.StartApiAsync(launcher: null, options, adminPath: "/secret-admin");

        using (var logs = await api.SendAsync(HttpMethod.Get, "/api/control/v2/logs", api.Viewer))
        {
            Assert.That(logs.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }

        using (var status = await api.ReadAsync(HttpMethod.Get, "/api/control/v2/status", api.Viewer))
        {
            Assert.That(status.RootElement.GetProperty("websiteAdminPath").GetString(), Is.Empty);
            Assert.That(status.RootElement.GetProperty("adminUrl").GetString(), Does.Not.Contain("secret-admin"));
        }

        using (var status = await api.ReadAsync(HttpMethod.Get, "/api/control/v2/status", api.Operator))
        {
            Assert.That(status.RootElement.GetProperty("websiteAdminPath").GetString(), Is.EqualTo("secret-admin"));
        }
    }

    [Test]
    public async Task Maintenance_IsNotOkAndNotRecordedWhenNoRealmTookItAsync()
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await using var api = await this.StartApiAsync(launcher: null, options);

        using var json = await api.ReadAsync(HttpMethod.Post, "/api/control/v2/host-window/maintenance", api.Operator, "{\"enabled\":true}");
        Assert.That(json.RootElement.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(JsonSerializer.Serialize(HostRecentEvents.Snapshot(this._saveDir, 8)), Does.Not.Contain("Maintenance mode enabled"));
    }

    [Test]
    public async Task PairingCodes_OfARevokedAdministratorStopWorkingAsync()
    {
        var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
        await using var api = await this.StartApiAsync(launcher: null, options);

        string first, second;
        using (var pairing = await api.ReadAsync(HttpMethod.Post, "/api/control/pairing/start", api.Administrator, "{\"role\":\"Administrator\"}"))
        {
            first = pairing.RootElement.GetProperty("code").GetString()!;
        }

        using (var pairing = await api.ReadAsync(HttpMethod.Post, "/api/control/pairing/start", api.Administrator, "{\"role\":\"Administrator\"}"))
        {
            second = pairing.RootElement.GetProperty("code").GetString()!;
        }

        using (var redeemed = await api.SendAsync(HttpMethod.Post, "/api/control/pairing/redeem", body: JsonSerializer.Serialize(new { code = first, name = "Second phone" })))
        {
            Assert.That(redeemed.IsSuccessStatusCode, Is.True, await redeemed.Content.ReadAsStringAsync());
        }

        string adminId;
        using (var list = JsonDocument.Parse(await (await api.SendAsync(HttpMethod.Get, "/api/control/devices", hostToken: true)).Content.ReadAsStringAsync()))
        {
            var devices = list.RootElement.GetProperty("devices").EnumerateArray().ToList();
            Assert.That(devices.Single(d => d.GetProperty("name").GetString() == "Second phone").GetProperty("pairedBy").GetString(), Is.EqualTo("AdminDev"));
            var admin = devices.Single(d => d.GetProperty("name").GetString() == "AdminDev");
            Assert.That(admin.GetProperty("pairedBy").GetString(), Is.Empty);
            adminId = admin.GetProperty("deviceId").GetString()!;
        }

        using (var revoke = await api.SendAsync(HttpMethod.Post, $"/api/control/devices/{adminId}/revoke", hostToken: true))
        {
            Assert.That(revoke.IsSuccessStatusCode, Is.True);
        }

        using var late = await api.SendAsync(HttpMethod.Post, "/api/control/pairing/redeem", body: JsonSerializer.Serialize(new { code = second, name = "Late" }));
        Assert.That(late.IsSuccessStatusCode, Is.False);
    }

    /// <summary>
    /// A host without a linked account can't be managed from other devices when the notice is over: no code, no pairing and no
    /// command of a device which was paired before. The host's own programs go on, and the devices work again after linking.
    /// </summary>
    [Test]
    public async Task DevicesWaitUntilTheHostLinksAnAccountAsync()
    {
        var isLinked = true;
        File.WriteAllText(
            Path.Combine(this._saveDir, HubFolderLimits.StateFileName),
            $$"""{"{{HostRulesNotice.StatePropertyName}}":"{{DateTime.UtcNow.AddDays(-400):yyyy-MM-ddTHH:mm:ssZ}}"}""");
        SavedHostRules.LinkStatusForTests = _ => new HostHubLinkStatus(isLinked, null, null, [], null, isLinked ? "Linked" : "Not linked");
        try
        {
            var (_, options) = this.CreateFakeLauncher(s6: true, s9: false);
            await using var api = await this.StartApiAsync(launcher: null, options);
            string code;
            using (var pairing = await api.ReadAsync(HttpMethod.Post, "/api/control/pairing/start", api.Administrator, "{\"role\":\"Viewer\"}"))
            {
                code = pairing.RootElement.GetProperty("code").GetString()!;
            }

            isLinked = false;
            foreach (var (path, bearer, hostToken, body) in new (string, string?, bool, string)[]
            {
                ("/api/control/pairing/start", null, true, "{\"role\":\"Viewer\"}"),
                ("/api/control/pairing/start", api.Administrator, false, "{\"role\":\"Viewer\"}"),
                ("/api/control/pairing/redeem", null, false, JsonSerializer.Serialize(new { code, name = "Phone" })),
                ("/api/control/v2/host-window/maintenance", api.Operator, false, "{\"enabled\":true}"),
            })
            {
                using var refused = await api.SendAsync(HttpMethod.Post, path, bearer, body: body, hostToken: hostToken);
                Assert.That((int)refused.StatusCode, Is.EqualTo(409), path);
                Assert.That(await refused.Content.ReadAsStringAsync(), Does.Contain("needs_google"), path);
            }

            using (var devices = await api.SendAsync(HttpMethod.Get, "/api/control/devices", hostToken: true))
            {
                Assert.That(devices.IsSuccessStatusCode, Is.True);
            }

            isLinked = true;
            using var status = await api.SendAsync(HttpMethod.Get, "/api/control/v2/status", api.Viewer);
            Assert.That(status.IsSuccessStatusCode, Is.True);
        }
        finally
        {
            SavedHostRules.LinkStatusForTests = null;
            SavedHostRules.Forget();
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "Timed out.");
            await Task.Delay(50);
        }
    }

    private async Task LockAsync(Api api)
    {
        using var response = await api.SendAsync(
            HttpMethod.Post,
            "/api/control/v2/emergency-lock",
            api.Administrator,
            JsonSerializer.Serialize(new { confirmText = Environment.MachineName }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var json = JsonDocument.Parse(body);
        Assert.That(json.RootElement.GetProperty("locked").GetBoolean(), Is.True, body);
        Assert.That(json.RootElement.GetProperty("errors").GetArrayLength(), Is.EqualTo(0), body);
        Assert.That(
            json.RootElement.GetProperty("stoppedRealms").EnumerateArray().Select(r => r.GetString()),
            Is.EqualTo(HnmoSeasonInstance.AllSeasons.Select(s => s.Key)));
    }

    private (GameLauncher Launcher, LauncherOptions Options) CreateFakeLauncher(bool s6, bool s9, bool shared = false)
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        var postgresDir = Path.Combine(this._saveDir, "pg", "bin");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(postgresDir);
        var build = I304AdmissionAndSyncTests.LocateFakeRealmHostBuildDir();
        I304AdmissionAndSyncTests.CopyFakeRuntime(build, serverDir, "FakeRealmHost");
        foreach (var program in new[] { "pg_ctl", "initdb", "psql" })
        {
            I304AdmissionAndSyncTests.CopyFakeRuntime(build, postgresDir, program);
        }

        var (connectPort, adminPort, databasePort) = TestPorts.FindForAllSeasons();
        var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(databasePort);
        this._dbControllers.Add(dbController);
        File.WriteAllText(Path.Combine(postgresDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        HostSettingsStore.Save(this.SettingsFile, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = databasePort,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            StandaloneSharedHostMode = shared,
        });
        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = this._saveDir,
            SettingsFilePath = this.SettingsFile,
            ServerPath = serverDir,
            ServerProgram = "FakeRealmHost",
            PostgresPath = postgresDir,
            DatabasePort = databasePort,
            DatabasePassword = "test-db-password",
            HostSetupToken = HostToken,
            ConnectServerPort = connectPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            SeasonNineDataAvailable = true,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            StandaloneSharedHostMode = shared,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
        {
            OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok"),
            OpenBrowserForTest = static (_, _) => true,
        };
        return (launcher, options);
    }

    private async Task<Api> StartApiAsync(GameLauncher? launcher, LauncherOptions options, string? adminPath = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        var devices = new PairedDeviceStore(Path.Combine(this._saveDir, ControlOperations.PairedDevicesFileName));
        string Pair(string role, string name) => devices.RedeemPairing(devices.StartPairing(role).Code, name, "100.64.0.2").Device!.Token;
        var (viewer, op, admin) = (Pair("Viewer", "ViewerDev"), Pair("Operator", "OperatorDev"), Pair("Administrator", "AdminDev"));
        var http = new HttpClient();
        if (adminPath is null)
        {
            ControlEndpoints.Map(app, launcher, null, options, this._saveDir, this._saveDir, http, NullLogger.Instance);
        }
        else
        {
            var updater = new HnmoUpdater(this._saveDir, this._saveDir, 8080, 18095, app.Services.GetRequiredService<IHttpClientFactory>(), NullLogger.Instance);
            ControlV2Endpoints.Map(app, launcher, options, this._saveDir, this._saveDir, http, updater, null, devices, () => null, NullLogger.Instance, getWebsiteAdminPath: _ => Task.FromResult<string?>(adminPath));
        }

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new Api(app, http, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromMinutes(3) }, viewer, op, admin);
    }

    private sealed class Api(WebApplication app, HttpClient http, HttpClient client, string viewer, string op, string admin) : IAsyncDisposable
    {
        public string Viewer => viewer;

        public string Operator => op;

        public string Administrator => admin;

        public int Port => client.BaseAddress!.Port;

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? bearer = null, string? body = null, bool hostToken = false)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            }

            if (hostToken)
            {
                request.Headers.Add(HostSetupSecret.HeaderName, HostToken);
            }

            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            return client.SendAsync(request);
        }

        public async Task<JsonDocument> ReadAsync(HttpMethod method, string path, string bearer, string? body = null)
        {
            using var response = await this.SendAsync(method, path, bearer, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
            return JsonDocument.Parse(text);
        }

        public async Task AssertErrorAsync(string path, string bearer, string? body, HttpStatusCode status, string error)
        {
            using var response = await this.SendAsync(HttpMethod.Post, path, bearer, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.That(response.StatusCode, Is.EqualTo(status), text);
            using var json = JsonDocument.Parse(text);
            Assert.That(json.RootElement.GetProperty("error").GetString(), Is.EqualTo(error));
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            http.Dispose();
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
