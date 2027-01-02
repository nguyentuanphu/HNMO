// <copyright file="TrayStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>
/// Unit tests for C6 (i118) <see cref="TrayState"/> (ports, host-token control URL, single-instance key, EN/VI status).
/// </summary>
[TestFixture]
public class TrayStateTests
{
    [Test]
    public void TheReadyNoticeNamesSeasonsWithAClosedPort()
    {
        Assert.That(TrayState.ReadyNotice([], "en"), Is.EqualTo("HNMO is ready."));
        Assert.That(TrayState.ReadyNotice([], "vi"), Is.EqualTo("HNMO đã sẵn sàng."));
        Assert.That(TrayState.ReadyNotice(["Season 9", "Arena"], "en"), Does.Contain("Season 9, Arena").And.Not.Contain("ready"));
        Assert.That(TrayState.ReadyNotice(["Arena"], "vi"), Does.Contain("Arena").And.Not.Contain("sẵn sàng"));
        Assert.That(TrayState.StatusText(TrayStatus.Ready, 1, "en"), Does.Not.Contain("ready").And.Length.LessThan(64));
        Assert.That(TrayState.StatusText(TrayStatus.Ready, 1, "vi"), Does.Not.Contain("sẵn sàng").And.Length.LessThan(64));
        Assert.That(TrayState.StatusText(TrayStatus.Ready, 0, "vi"), Is.EqualTo("HNMO đã sẵn sàng"));
    }

    [Test]
    public void ReadsConfiguredPortsAndFallsBackOnMissingOrInvalidSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8095)));

            File.WriteAllText(Path.Combine(dir, "save", "hnmo-settings.json"), "{\"WebPort\":18081,\"AdminPort\":18095}");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18081, 18095)));

            File.WriteAllText(Path.Combine(dir, "save", "hnmo-settings.json"), "{\"WebUrls\":\"http://0.0.0.0:18082;http://127.0.0.1:18083\",\"AdminPort\":18095}");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18082, 18095)));

            File.WriteAllText(Path.Combine(dir, "save", "hnmo-settings.json"), "{bad json");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8095)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void BuildsUrlsWithHostTokenAndSingleInstanceKey()
    {
        Assert.That(TrayState.GameUrl(8080), Is.EqualTo("http://localhost:8080/"));
        Assert.That(TrayState.AdminUrl(8095), Is.EqualTo("http://127.0.0.1:8095/"));
        Assert.That(TrayState.LogUrl(8095), Is.EqualTo("http://127.0.0.1:8095/server-log"));

        var key1 = TrayState.SingleInstanceKey(@"C:\Games\HNMO\");
        var key2 = TrayState.SingleInstanceKey(@"c:\games\hnmo");
        Assert.That(key1, Does.StartWith("Local\\HNMO.Tray."));
        Assert.That(key1, Is.EqualTo(key2));
    }

    [Test]
    public void LocalizesStatusTextInEnglishAndVietnamese()
    {
        var en = CultureInfo.InvariantCulture;
        var vi = CultureInfo.GetCultureInfo("vi");

        Assert.That(TrayState.StatusText(TrayStatus.Ready, en), Is.EqualTo("HNMO is ready"));
        Assert.That(TrayState.StatusText(TrayStatus.Ready, vi), Is.EqualTo("HNMO đã sẵn sàng"));
        Assert.That(TrayState.StatusText(TrayStatus.Starting, vi), Is.EqualTo("HNMO đang khởi động..."));
        Assert.That(TrayState.StatusText(TrayStatus.Starting, "en"), Is.EqualTo("HNMO is starting..."));
        Assert.That(TrayState.StatusText(TrayStatus.Starting, "vi"), Is.EqualTo("HNMO đang khởi động..."));
        Assert.That(TrayState.StatusText(TrayStatus.Ready, "vi"), Is.EqualTo("HNMO đã sẵn sàng"));
        Assert.That(TrayState.StatusText(TrayStatus.Stopping, "vi"), Is.EqualTo("HNMO đang tắt..."));
        Assert.That(TrayState.StatusText(TrayStatus.Stopped, "vi"), Is.EqualTo("HNMO đã dừng"));
        Assert.That(TrayState.StatusText(TrayStatus.Error, "vi"), Is.EqualTo("HNMO dừng bất thường"));
        Assert.That(TrayState.StatusBadgeText(TrayStatus.Starting, "vi"), Is.EqualTo("Đang khởi động"));
        Assert.That(TrayState.RealmStateLabel("starting", 42, "vi"), Is.EqualTo("Đang khởi động (42s)"));
        Assert.That(TrayState.DeveloperCreditText("en"), Is.EqualTo("Powered by HNMO, developed by HenryN"));
        Assert.That(TrayState.DeveloperCreditText("vi"), Is.EqualTo("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(TrayState.DeveloperCreditText(en), Is.EqualTo("Powered by HNMO, developed by HenryN"));
        Assert.That(TrayState.DeveloperCreditText(vi), Is.EqualTo("Vận hành bởi HNMO, phát triển bởi HenryN"));
    }

    [Test]
    public void HostWindowFormattingAndCountdownScheduleWork()
    {
        Assert.That(TrayState.FormatOrDash(null), Is.EqualTo("—"));
        Assert.That(TrayState.FormatOrDash("  "), Is.EqualTo("—"));
        Assert.That(TrayState.TimeZoneText("Australia/Sydney"), Is.EqualTo("(Australia/Sydney)"));
        Assert.That(TrayState.TimeZoneText("(UTC+10:00) Sydney"), Is.EqualTo("(UTC+10:00) Sydney"));
        Assert.That(TrayState.DownReasonText("stopped", "vi"), Is.Null);
        Assert.That(TrayState.DownReasonText("restarting", "vi"), Is.Null);
        Assert.That(TrayState.DownReasonText("port-in-use", "vi"), Does.Contain("cổng"));
        Assert.That(TrayState.DownReasonText("missing-data", "en"), Does.Contain("game files"));
        Assert.That(TrayState.DownReasonText("several-seasons-disabled", "en"), Does.Contain("several seasons"));
        Assert.That(TrayState.DownReasonText("several-seasons-disabled", "vi"), Does.Contain("nhiều season"));
        Assert.That(TrayState.DownReasonText("severalSeasonsDisabled", "en"), Does.Contain("several seasons"));
        Assert.That(TrayState.DownReasonText("some-new-reason", "en"), Is.EqualTo("The season doesn't run. The log says why."), "never a raw code");
        Assert.That(TrayState.DownReasonText("some-new-reason", "vi"), Is.EqualTo("Season này không chạy. Xem lý do trong nhật ký."));
        Assert.That(TrayState.BackupResult("a.zip", true, "en"), Is.EqualTo((true, "Backup created (a.zip) with the players' data.")));
        Assert.That(TrayState.BackupResult("a.zip", false, "en").Ok, Is.False, "settings only is no success");
        Assert.That(TrayState.BackupResult("a.zip", false, "vi").Text, Does.StartWith("Dữ liệu người chơi chưa được lưu"));
        Assert.That(TrayState.FormatOrDash(42), Is.EqualTo("42"));
        Assert.That(TrayState.FormatDuration(null), Is.EqualTo("—"));
        Assert.That(TrayState.FormatDuration(65), Is.EqualTo("1m 05s"));
        Assert.That(TrayState.TruncateNotice(new string('a', 200)).Length, Is.EqualTo(160));

        Assert.That(HostRestartCountdown.NoticeMinutesFor(30), Is.EqualTo(new[] { 30, 15, 10, 5, 1, 0 }));
        Assert.That(HostRestartCountdown.NoticeMinutesFor(10), Is.EqualTo(new[] { 10, 5, 1, 0 }));
        Assert.That(HostRestartCountdown.NoticeMinutesFor(5), Is.EqualTo(new[] { 5, 1, 0 }));
    }

    [Test]
    public void TrayMenuHasNoControlPageItemAndKeepsCoreItems()
    {
        var en = CultureInfo.InvariantCulture;
        var vi = CultureInfo.GetCultureInfo("vi");

        var menuLabelsEn = TrayState.ContextMenuActions.Select(a => TrayState.ActionLabel(a, en)).ToList();
        var menuLabelsVi = TrayState.ContextMenuActions.Select(a => TrayState.ActionLabel(a, vi)).ToList();
        var formLabelsEn = TrayState.ControlWindowActions.Select(a => TrayState.ActionLabel(a, en)).ToList();
        var formLabelsVi = TrayState.ControlWindowActions.Select(a => TrayState.ActionLabel(a, vi)).ToList();

        Assert.That(menuLabelsEn, Does.Not.Contain("Open the control page"));
        Assert.That(menuLabelsVi, Does.Not.Contain("Mở trang điều khiển"));
        Assert.That(formLabelsEn, Does.Not.Contain("Open the control page"));
        Assert.That(formLabelsVi, Does.Not.Contain("Mở trang điều khiển"));

        Assert.That(menuLabelsEn, Does.Contain("Open the game"));
        Assert.That(menuLabelsEn, Does.Contain("Open the admin panel"));
        Assert.That(menuLabelsEn, Does.Contain("Show the log"));
        Assert.That(menuLabelsEn, Does.Contain("Restart HNMO"));
        Assert.That(menuLabelsEn, Does.Contain("Stop HNMO"));
    }

    [Test]
    public void TrayState_ReadPorts_Resolves8098WhenClassicOnlyEnabled()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-classic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":18081,"AdminPort":8095,"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false,"ClassicEnabled":true}""");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18081, 8098)));

            // The launcher's word on the season which runs comes first; a broken file counts as none.
            HNMO.Interfaces.PrimarySeasonFile.Write(Path.Combine(dir, "save"), "s9", 8096);
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18081, 8096)));
            File.WriteAllText(Path.Combine(dir, "save", HNMO.Interfaces.PrimarySeasonFile.FileName), "s9 x");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18081, 8098)));
            Assert.That(HNMO.Interfaces.PrimarySeasonFile.Read(Path.Combine(dir, "save")), Is.Null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void TrayState_ReadPorts_WithoutPortOffset_KeepsBasePorts()
    {
        var previousOffset = Environment.GetEnvironmentVariable("HNMO_PORT_OFFSET");
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-no-offset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            Environment.SetEnvironmentVariable("HNMO_PORT_OFFSET", null);
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"ConnectServerPort":44406,"DatabasePort":55432}""");

            var topology = TrayState.ReadHostTopology(dir);
            Assert.Multiple(() =>
            {
                Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8095)));
                Assert.That(topology.BaseAdminPort, Is.EqualTo(8095));
                Assert.That(topology.BaseConnectServerPort, Is.EqualTo(44406));
                Assert.That(topology.ConnectServerPort, Is.EqualTo(44406));
                Assert.That(topology.DatabasePort, Is.EqualTo(55432));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_PORT_OFFSET", previousOffset);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void TrayState_ReadPorts_WithPortOffset_ShiftsAllPortsAndEnvOverridesSettings()
    {
        var previousOffset = Environment.GetEnvironmentVariable("HNMO_PORT_OFFSET");
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-offset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            Environment.SetEnvironmentVariable("HNMO_PORT_OFFSET", null);
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"ConnectServerPort":44406,"DatabasePort":55432,"PortOffset":4000}""");

            var topology = TrayState.ReadHostTopology(dir);
            Assert.Multiple(() =>
            {
                Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((12080, 12095)));
                Assert.That(topology.BaseAdminPort, Is.EqualTo(12095));
                Assert.That(topology.BaseConnectServerPort, Is.EqualTo(48406));
                Assert.That(topology.ConnectServerPort, Is.EqualTo(48406));
                Assert.That(topology.DatabasePort, Is.EqualTo(59432));
            });

            // Environment variable overrides hnmo-settings.json without double-shifting.
            Environment.SetEnvironmentVariable("HNMO_PORT_OFFSET", "2000");
            var envTopology = TrayState.ReadHostTopology(dir);
            Assert.Multiple(() =>
            {
                Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((10080, 10095)));
                Assert.That(envTopology.ConnectServerPort, Is.EqualTo(46406));
                Assert.That(envTopology.DatabasePort, Is.EqualTo(57432));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_PORT_OFFSET", previousOffset);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void HostWindowV2HelpersFormatCountdownBackupDumpBadgeRestoreAndHostBadgeCorrectly()
    {
        Assert.That(TrayState.FormatCountdownClock(295), Is.EqualTo("4:55"));
        Assert.That(TrayState.FormatCountdownClock(0), Is.EqualTo("0:00"));
        Assert.That(TrayState.FormatCountdownClock(null), Is.EqualTo("0:00"));

        Assert.That(TrayState.FormatBackupSize(1536), Is.EqualTo("2 KB"));
        Assert.That(TrayState.FormatBackupSize(2 * 1024 * 1024), Is.EqualTo("2.0 MB"));
        Assert.That(TrayState.FormatBackupClockTime("2026-12-16 09:42"), Is.EqualTo("09:42"));

        Assert.That(TrayState.FormatBackupDumpBadge(true, "en"), Is.EqualTo("DB dump included"));
        Assert.That(TrayState.FormatBackupDumpBadge(false, "en"), Is.EqualTo("Config only (no DB)"));
        Assert.That(TrayState.FormatBackupDumpBadge(true, "vi"), Is.EqualTo("Có sao lưu CSDL"));
        Assert.That(TrayState.FormatBackupDumpBadge(false, "vi"), Is.EqualTo("Chỉ cấu hình (không CSDL)"));

        Assert.That(TrayState.BuildRestoreConfirmationMessage("b1.zip", "2026-12-16 09:42", 4096, true, "en"), Does.Contain("database.sql"));
        Assert.That(TrayState.BuildRestoreConfirmationMessage("b2.zip", "2026-12-16 09:42", 4096, false, "en"), Does.Contain("ONLY"));

        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Ready, desktopReady: true, webGame: true, maintenanceMode: false, "en"), Is.EqualTo(("Host running", "healthy")));
        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Ready, desktopReady: true, webGame: false, maintenanceMode: false, "en"), Is.EqualTo(("Check connection", "warn")));
        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Ready, desktopReady: true, webGame: false, maintenanceMode: true, "en"), Is.EqualTo(("Maintenance", "warn")));
        Assert.That(TrayState.RealmStateLabel("ready", null, "en"), Is.EqualTo("Running"));
        Assert.That(TrayState.RealmStateLabel("ready", null, "vi"), Is.EqualTo("Đang chạy"));
        Assert.That(TrayState.RealmStateLabel("off", null, "en"), Is.EqualTo("Off"));
    }

    [Test]
    public void PidParsingAndOwnershipCheckRejectUnrelatedOrReusedProcesses()
    {
        Assert.That(TrayState.TryParseServerPidFile("4321 638700000000000000\n", out var pid, out var ticks), Is.True);
        Assert.That(pid, Is.EqualTo(4321));
        Assert.That(ticks, Is.EqualTo(638700000000000000L));

        Assert.That(TrayState.TryParseServerPidFile("9876", out pid, out ticks), Is.True);
        Assert.That(pid, Is.EqualTo(9876));
        Assert.That(ticks, Is.Null);
        Assert.That(TrayState.TryParseServerPidFile("not-a-pid", out _, out _), Is.False);

        var root = Path.Combine(Path.GetTempPath(), "hnmo-pid-root");
        var ownedExe = Path.Combine(root, "server", "HNMO.Startup.exe");
        var otherExe = Path.Combine(Path.GetTempPath(), "Windows", "notepad.exe");
        var dotnetExe = Path.Combine(Path.GetTempPath(), "dotnet", "dotnet.exe");
        var nowTicks = 638700000000000000L;

        Assert.That(TrayState.IsOwnedServerProcess("notepad", otherExe, root, expectedStartUtcTicks: null, actualStartUtcTicks: null), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("dotnet", dotnetExe, root, expectedStartUtcTicks: null, actualStartUtcTicks: null), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("dotnet", dotnetExe, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks + TimeSpan.TicksPerSecond * 20), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("dotnet", dotnetExe, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks + TimeSpan.TicksPerSecond), Is.True);
        Assert.That(TrayState.IsOwnedServerProcess("HNMO.Startup", ownedExe, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks), Is.True);

        using var conflictDoc = JsonDocument.Parse("""{"message":"Choose target install before restore","error":"conflict"}""");
        Assert.That(TrayState.ExtractControlErrorMessage(conflictDoc.RootElement.Clone(), "en"), Is.EqualTo("Choose target install before restore"));

        using var viDoc = JsonDocument.Parse("""{"en":"Failed","vi":"Thất bại"}""");
        Assert.That(TrayState.ExtractControlErrorMessage(viDoc.RootElement.Clone(), "vi"), Is.EqualTo("Thất bại"));
        Assert.That(TrayState.ExtractControlErrorMessage(null, "en"), Is.Null);
    }

    [Test]
    public void OwnershipCheckRejectsForeignOpenMuProcessesAndKeepsHnmoOwnership()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-pid-root");
        var ownedExe = Path.Combine(root, "server", "HNMO.Startup.exe");
        var foreignOpenMuExe = Path.Combine(Path.GetTempPath(), "OtherApp", "OpenMU.Startup.exe");
        var foreignOtherExe = Path.Combine(Path.GetTempPath(), "OtherApp", "app.exe");
        var nowTicks = 638700000000000000L;

        Assert.That(TrayState.IsOwnedServerProcess("OpenMU", foreignOpenMuExe, root, expectedStartUtcTicks: null, actualStartUtcTicks: null), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("OpenMU.Startup", foreignOpenMuExe, root, expectedStartUtcTicks: null, actualStartUtcTicks: null), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("OpenMU.Startup", foreignOpenMuExe, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("OpenMU.Startup", mainModuleFileName: null, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks), Is.False);
        Assert.That(TrayState.IsOwnedServerProcess("HNMO.Startup", foreignOtherExe, root, expectedStartUtcTicks: null, actualStartUtcTicks: null), Is.True);
        Assert.That(TrayState.IsOwnedServerProcess("HNMO.Startup", ownedExe, root, expectedStartUtcTicks: nowTicks, actualStartUtcTicks: nowTicks), Is.True);
    }

    [Test]
    public void ReadsAndFormatsLastShutdownFailureForRealmAndPostgresInEnAndVi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-shutdown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            Assert.That(TrayState.ReadLastShutdown(dir), Is.Null);

            var cleanJson = """
                {
                  "ok": true,
                  "state": "done",
                  "realmsSaved": true,
                  "allRealmsExited": true,
                  "databaseStopped": true,
                  "forceKilledRealms": [],
                  "error": null,
                  "summaryEn": "HNMO stopped cleanly.",
                  "summaryVi": "HNMO đã tắt an toàn.",
                  "completedUtc": "2026-12-17T12:00:00Z"
                }
                """;
            File.WriteAllText(Path.Combine(dir, "save", TrayState.LastShutdownFileName), cleanJson);
            var clean = TrayState.ReadLastShutdown(dir);
            Assert.That(clean, Is.Not.Null);
            Assert.That(clean!.Ok, Is.True);
            Assert.That(TrayState.FormatLastShutdownNotice(clean, "en"), Is.Null);
            Assert.That(TrayState.FormatLastShutdownNotice(clean, CultureInfo.GetCultureInfo("vi")), Is.Null);

            // Stale-run guard ignores older shutdown records when checking a newer run.
            Assert.That(TrayState.ReadLastShutdown(dir, new DateTimeOffset(2026, 12, 17, 12, 5, 0, TimeSpan.Zero)), Is.Null);

            var realmFailJson = """
                {
                  "ok": false,
                  "state": "failed",
                  "realmsSaved": false,
                  "allRealmsExited": true,
                  "databaseStopped": true,
                  "forceKilledRealms": ["Season 9"],
                  "error": "Season 9 did not stop gracefully.",
                  "summaryEn": "Force-killed realm(s) (Season 9) — unsaved player progress may have been lost.",
                  "summaryVi": "Đã buộc dừng cụm (Season 9) — dữ liệu người chơi chưa lưu có thể bị mất.",
                  "completedUtc": "2026-12-17T12:10:00Z"
                }
                """;
            File.WriteAllText(Path.Combine(dir, "save", TrayState.LastShutdownFileName), realmFailJson);
            var realmFail = TrayState.ReadLastShutdown(dir);
            Assert.That(realmFail, Is.Not.Null);
            var realmNoticeEn = TrayState.FormatLastShutdownNotice(realmFail, "en")!;
            var realmNoticeVi = TrayState.FormatLastShutdownNotice(realmFail, "vi")!;
            Assert.That(realmNoticeEn, Does.Contain("Season 9"));
            Assert.That(realmNoticeEn, Does.Contain("unsaved").IgnoreCase);
            Assert.That(realmNoticeVi, Does.Contain("Season 9"));
            Assert.That(realmNoticeVi, Does.Contain("chưa lưu").IgnoreCase);

            var pgFailJson = """
                {
                  "ok": false,
                  "state": "failed",
                  "realmsSaved": true,
                  "allRealmsExited": true,
                  "databaseStopped": false,
                  "forceKilledRealms": [],
                  "error": "pg_ctl stop failed with exit code 1.",
                  "summaryEn": "PostgreSQL did not stop cleanly.",
                  "summaryVi": "PostgreSQL chưa dừng an toàn.",
                  "completedUtc": "2026-12-17T12:15:00Z"
                }
                """;
            var pgFail = TrayState.TryParseLastShutdownJson(pgFailJson);
            var pgNoticeEn = TrayState.FormatLastShutdownNotice(pgFail, "en")!;
            var pgNoticeVi = TrayState.FormatLastShutdownNotice(pgFail, "vi")!;
            Assert.That(pgNoticeEn, Does.Contain("PostgreSQL"));
            Assert.That(pgNoticeEn, Does.Contain("pg_ctl"));
            Assert.That(pgNoticeVi, Does.Contain("PostgreSQL"));
            Assert.That(pgNoticeVi, Does.Contain("pg_ctl"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void ReadStartError_ExtractsPostgresStartupReasonFromLogs_InEnAndVi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-pg-log-" + Guid.NewGuid().ToString("N"));
        var logs = Path.Combine(dir, "save", "logs");
        Directory.CreateDirectory(logs);
        try
        {
            var started = DateTimeOffset.UtcNow.AddSeconds(-5);
            var en = CultureInfo.GetCultureInfo("en");
            var vi = CultureInfo.GetCultureInfo("vi");

            // 1. Admin / SYSTEM refusal in postgres.log
            var pgLog = Path.Combine(logs, "postgres.log");
            File.WriteAllText(pgLog, "Execution of PostgreSQL by a user with administrative permissions is not permitted.\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Does.Contain("Administrator or SYSTEM").And.Not.Contain("16"));
            Assert.That(TrayState.ReadStartError(dir, started, vi), Does.Contain("Administrator hoặc SYSTEM").And.Not.Contain("16"));
            File.Delete(pgLog);

            // 2. Stale postmaster.pid in database.log (must name save/database, no manual deletion)
            var dbLog = Path.Combine(logs, "database.log");
            File.WriteAllText(dbLog, "FATAL:  lock file \"postmaster.pid\" already exists\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Does.Contain("postmaster.pid").And.Contain("save/database").And.Contain("Restart the computer").And.Not.Contain("16").And.Not.Contain("remove"));
            Assert.That(TrayState.ReadStartError(dir, started, vi), Does.Contain("postmaster.pid").And.Contain("save/database").And.Contain("khởi động lại máy tính").And.Not.Contain("16").And.Not.Contain("xóa"));
            File.Delete(dbLog);

            // 3. Port 55432 refused in launcher.log; harmless port mentions or unrelated ports must NOT be misattributed
            var launcherLog = Path.Combine(logs, "launcher.log");
            File.WriteAllText(launcherLog, "INFO: Database configured on 127.0.0.1:55432\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Is.Null);

            File.WriteAllText(launcherLog, "System.Net.Sockets.SocketException (10061): Connection refused 127.0.0.1:8080\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Is.Null);

            File.WriteAllText(launcherLog, "System.Net.Sockets.SocketException (10048): Only one usage of each socket address (protocol/network address/port) is normally permitted. 127.0.0.1:8095\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Is.Null);

            File.WriteAllText(launcherLog, "System.Net.Sockets.SocketException (10061): No connection could be made because the target machine actively refused it 127.0.0.1:55432\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Does.Contain("55432").And.Not.Contain("16"));
            Assert.That(TrayState.ReadStartError(dir, started, vi), Does.Contain("55432").And.Not.Contain("16"));

            // 3b. Real configured DatabasePort in save/hnmo-settings.json is used instead of hardcoded 55432
            var settingsFile = Path.Combine(dir, "save", "hnmo-settings.json");
            File.WriteAllText(settingsFile, "{\"DatabasePort\": 55499}");
            File.WriteAllText(launcherLog, "System.Net.Sockets.SocketException (10061): Connection refused 127.0.0.1:55432\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Is.Null);
            File.WriteAllText(launcherLog, "System.Net.Sockets.SocketException (10061): Connection refused 127.0.0.1:55499\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Does.Contain("55499").And.Not.Contain("55432"));
            Assert.That(TrayState.ReadStartError(dir, started, vi), Does.Contain("55499").And.Not.Contain("55432"));
            File.Delete(settingsFile);

            // 4. Generic FATAL line fallback
            File.WriteAllText(launcherLog, "FATAL: could not open shared memory segment\n");
            Assert.That(TrayState.ReadStartError(dir, started, en), Does.Contain("could not open shared memory segment").And.Not.Contain("16"));
            Assert.That(TrayState.ReadStartError(dir, started, vi), Does.Contain("could not open shared memory segment").And.Not.Contain("16"));

            // 5. Stale log from a much earlier run is ignored
            File.SetLastWriteTimeUtc(launcherLog, DateTime.UtcNow.AddHours(-2));
            Assert.That(TrayState.ReadStartError(dir, DateTimeOffset.UtcNow, en), Is.Null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task PostRestoreWithConfirmationsChainsLegacyAndMissingRealmsAndCancelsCleanlyAsync()
    {
        // Prompt strings localize cleanly in EN and VI.
        Assert.That(TrayState.BuildLegacyUnverifiedRestorePrompt("old.zip", null, "en"), Does.Contain("older backup, not checksum-verified"));
        Assert.That(TrayState.BuildLegacyUnverifiedRestorePrompt("old.zip", null, "vi"), Does.Contain("bản sao lưu cũ"));
        Assert.That(TrayState.BuildMissingRealmsRestorePrompt("old.zip", null, "vi"), Does.Contain("thiếu một cơ sở dữ liệu season"));

        // Chaining legacyBackupUnverified -> restoreMissingRealms -> 200 OK sends both flags and preserves installId.
        var sentBodies = new List<string>();
        var legacyPrompts = 0;
        var missingPrompts = 0;
        using var legacyDoc = JsonDocument.Parse("""{"ok":false,"messageKey":"legacyBackupUnverified","message":"older backup"}""");
        using var missingDoc = JsonDocument.Parse("""{"ok":false,"messageKey":"restoreMissingRealms","message":"missing hnmo_s9"}""");
        using var okDoc = JsonDocument.Parse("""{"ok":true,"dbRestored":true,"message":"restored"}""");
        var chained = await TrayState.PostRestoreWithConfirmationsAsync(
            "hnmo-107.zip",
            "keepThisFolder",
            body =>
            {
                sentBodies.Add(JsonSerializer.Serialize(body));
                return sentBodies.Count switch
                {
                    1 => Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, legacyDoc.RootElement.Clone(), "older backup")),
                    2 => Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, missingDoc.RootElement.Clone(), "missing hnmo_s9")),
                    _ => Task.FromResult(new TrayState.TrayRestoreResponse(true, 200, okDoc.RootElement.Clone(), null)),
                };
            },
            _ =>
            {
                legacyPrompts++;
                return true;
            },
            _ =>
            {
                missingPrompts++;
                return true;
            });

        Assert.That(chained.IsSuccess, Is.True);
        Assert.That(chained.Cancelled, Is.False);
        Assert.That(legacyPrompts, Is.EqualTo(1));
        Assert.That(missingPrompts, Is.EqualTo(1));
        Assert.That(sentBodies, Has.Count.EqualTo(3));
        Assert.That(sentBodies[0], Does.Not.Contain("allowLegacyUnverified").And.Not.Contain("allowMissingRealms").And.Contain("keepThisFolder"));
        Assert.That(sentBodies[1], Does.Contain("\"allowLegacyUnverified\":true").And.Not.Contain("allowMissingRealms"));
        Assert.That(sentBodies[2], Does.Contain("\"allowLegacyUnverified\":true").And.Contain("\"allowMissingRealms\":true").And.Contain("keepThisFolder"));

        // Declining the legacy prompt cancels quietly without retrying.
        var cancelCalls = 0;
        var cancelled = await TrayState.PostRestoreWithConfirmationsAsync(
            "hnmo-107.zip",
            string.Empty,
            _ =>
            {
                cancelCalls++;
                return Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, legacyDoc.RootElement.Clone(), "older backup"));
            },
            _ => false,
            _ => true);
        Assert.That(cancelled.Cancelled, Is.True);
        Assert.That(cancelled.IsSuccess, Is.False);
        Assert.That(cancelCalls, Is.EqualTo(1));

        // Non-confirmable 400 error returns immediately without prompting.
        using var failDoc = JsonDocument.Parse("""{"ok":false,"messageKey":"restoreFailed","message":"tampered"}""");
        var promptedOn400 = false;
        var failed = await TrayState.PostRestoreWithConfirmationsAsync(
            "bad.zip",
            null,
            _ => Task.FromResult(new TrayState.TrayRestoreResponse(false, 400, failDoc.RootElement.Clone(), "tampered")),
            _ =>
            {
                promptedOn400 = true;
                return true;
            },
            _ =>
            {
                promptedOn400 = true;
                return true;
            });
        Assert.That(failed.IsSuccess, Is.False);
        Assert.That(failed.StatusCode, Is.EqualTo(400));
        Assert.That(promptedOn400, Is.False);

        // Reverse chaining order: restoreMissingRealms -> legacyBackupUnverified -> 200 OK.
        var reverseBodies = new List<string>();
        var reverse = await TrayState.PostRestoreWithConfirmationsAsync(
            "hnmo-107.zip",
            "takeBackup",
            body =>
            {
                reverseBodies.Add(JsonSerializer.Serialize(body));
                return reverseBodies.Count switch
                {
                    1 => Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, missingDoc.RootElement.Clone(), "missing hnmo_s9")),
                    2 => Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, legacyDoc.RootElement.Clone(), "older backup")),
                    _ => Task.FromResult(new TrayState.TrayRestoreResponse(true, 200, okDoc.RootElement.Clone(), null)),
                };
            },
            _ => true,
            _ => true,
            "vi");
        Assert.That(reverse.IsSuccess, Is.True);
        Assert.That(reverseBodies[1], Does.Contain("\"allowMissingRealms\":true").And.Not.Contain("allowLegacyUnverified"));
        Assert.That(reverseBodies[2], Does.Contain("\"allowMissingRealms\":true").And.Contain("\"allowLegacyUnverified\":true").And.Contain("takeBackup"));

        // Repeated legacyBackupUnverified after user already confirmed returns the 409 error without looping or re-prompting.
        var repeatedPrompts = 0;
        var repeated = await TrayState.PostRestoreWithConfirmationsAsync(
            "loop.zip",
            null,
            _ => Task.FromResult(new TrayState.TrayRestoreResponse(false, 409, legacyDoc.RootElement.Clone(), "older")),
            _ =>
            {
                repeatedPrompts++;
                return true;
            },
            _ => true,
            "vi");
        Assert.That(repeated.IsSuccess, Is.False);
        Assert.That(repeated.StatusCode, Is.EqualTo(409));
        Assert.That(repeated.ErrorMessage, Is.EqualTo("older"));
        Assert.That(repeatedPrompts, Is.EqualTo(1));
    }

    [Test]
    public void SummaryErrorText_FormatsReasonInEnAndVi()
    {
        Assert.That(TrayState.SummaryErrorText("no answer within 10 s", "en"), Is.EqualTo("Could not read status: no answer within 10 s — retrying"));
        Assert.That(TrayState.SummaryErrorText(null, "vi"), Does.StartWith("Không đọc được trạng thái:").And.EndWith("đang thử lại"));
    }

    [Test]
    public void DescribeRequestFailure_Timeout_IncludesNextStepInEnAndVi()
    {
        var en = TrayState.DescribeRequestFailure(0, new TaskCanceledException(), 10, "en");
        var vi = TrayState.DescribeRequestFailure(0, new TaskCanceledException(), 10, "vi");

        Assert.That(en, Does.Contain("no answer within 10 s").And.Contain("check that HNMO is running"));
        Assert.That(vi, Does.Contain("không phản hồi sau 10 giây").And.Contain("kiểm tra HNMO đang chạy"));
    }

    [Test]
    public void DescribeRequestFailure_HttpRequestException_IncludesNextStepInEnAndVi()
    {
        var en = TrayState.DescribeRequestFailure(0, new HttpRequestException("refused"), 10, "en");
        var vi = TrayState.DescribeRequestFailure(0, new HttpRequestException("refused"), 10, "vi");

        Assert.That(en, Does.Contain("HNMO is not answering on this computer").And.Contain("start HNMO"));
        Assert.That(vi, Does.Contain("HNMO không phản hồi trên máy này").And.Contain("mở HNMO"));
    }

    [Test]
    public void DescribeRequestFailure_JsonException_IncludesNextStepInEnAndVi()
    {
        var en = TrayState.DescribeRequestFailure(0, new JsonException("bad"), 10, "en");
        var vi = TrayState.DescribeRequestFailure(0, new JsonException("bad"), 10, "vi");

        Assert.That(en, Does.Contain("the answer could not be read").And.Contain("restart HNMO"));
        Assert.That(vi, Does.Contain("không đọc được dữ liệu trả về").And.Contain("khởi động lại HNMO"));
    }

    [TestCase(401)]
    [TestCase(403)]
    public void DescribeRequestFailure_HostKeyRefused_TellsUserToCloseAndReopenHnmo(int statusCode)
    {
        var en = TrayState.DescribeRequestFailure(statusCode, null, 10, "en");
        var vi = TrayState.DescribeRequestFailure(statusCode, null, 10, "vi");

        Assert.That(en, Does.Contain($"host key was refused (HTTP {statusCode})").And.Contain("close this window and open HNMO again"));
        Assert.That(vi, Does.Contain($"khóa server bị từ chối (HTTP {statusCode})").And.Contain("đóng cửa sổ này và mở lại HNMO"));
    }

    [Test]
    public void DescribeRequestFailure_NotFound404_TellsUserToUpdateHnmo()
    {
        var en = TrayState.DescribeRequestFailure(404, null, 10, "en");
        var vi = TrayState.DescribeRequestFailure(404, null, 10, "vi");

        Assert.That(en, Does.Contain("HTTP 404").And.Contain("update HNMO"));
        Assert.That(vi, Does.Contain("HTTP 404").And.Contain("cập nhật HNMO"));
    }

    [Test]
    public void DescribeRequestFailure_ServerError5xx_IncludesNextStepInEnAndVi()
    {
        var en = TrayState.DescribeRequestFailure(500, null, 10, "en");
        var vi = TrayState.DescribeRequestFailure(500, null, 10, "vi");

        Assert.That(en, Does.Contain("HTTP 500").And.Contain("tray.log"));
        Assert.That(vi, Does.Contain("HTTP 500").And.Contain("tray.log"));
    }

    [Test]
    public void DescribeRequestFailure_OtherHttpStatus_IncludesNextStepInEnAndVi()
    {
        var en = TrayState.DescribeRequestFailure(418, null, 10, "en");
        var vi = TrayState.DescribeRequestFailure(418, null, 10, "vi");

        Assert.That(en, Does.Contain("HTTP 418").And.Contain("try again"));
        Assert.That(vi, Does.Contain("HTTP 418").And.Contain("thử lại"));
    }

    [TestCase(unchecked((int)0x80070070))]
    [TestCase(unchecked((int)0x80070027))]
    [TestCase(28)]
    [TestCase(122)]
    public void DescribeRequestFailure_DiskFull_ShortScreenTextAndLogsFullException(int hresult)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-tray-diskfull-{Guid.NewGuid():N}");
        try
        {
            var ex = new IOException("There is not enough space on the disk. SecretDetailMarker", hresult);
            var en = TrayState.DescribeRequestFailure(0, ex, 10, "en", root);
            var vi = TrayState.DescribeRequestFailure(0, ex, 10, "vi", root);

            Assert.That(en, Does.Contain("disk is full").And.Contain("free disk space").And.Not.Contain("SecretDetailMarker"));
            Assert.That(vi, Does.Contain("ổ đĩa đã đầy").And.Contain("giải phóng dung lượng").And.Not.Contain("SecretDetailMarker"));
            var logText = File.ReadAllText(Path.Combine(root, "save", "logs", "tray.log"));
            Assert.That(logText, Does.Contain("System.IO.IOException").And.Contain("SecretDetailMarker"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void DescribeRequestFailure_PermissionDenied_ShortScreenTextAndLogsFullException()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-tray-perm-{Guid.NewGuid():N}");
        try
        {
            var ex = new UnauthorizedAccessException("Access to protected/secret.dat is denied.");
            var en = TrayState.DescribeRequestFailure(0, ex, 10, "en", root);
            var vi = TrayState.DescribeRequestFailure(0, ex, 10, "vi", root);

            Assert.That(en, Does.Contain("no permission to write").And.Contain("check folder permissions").And.Not.Contain("secret.dat"));
            Assert.That(vi, Does.Contain("không có quyền ghi").And.Contain("kiểm tra quyền thư mục").And.Not.Contain("secret.dat"));
            var logText = File.ReadAllText(Path.Combine(root, "save", "logs", "tray.log"));
            Assert.That(logText, Does.Contain("System.UnauthorizedAccessException").And.Contain("secret.dat"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestCase(unchecked((int)0x80070005))]
    [TestCase(13)]
    [TestCase(1)]
    public void DescribeRequestFailure_AccessDeniedIOException_ShortScreenTextAndLogsFullException(int hresult)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-tray-perm-io-{Guid.NewGuid():N}");
        try
        {
            var ex = new IOException("Access to protected/secret.dat is denied.", hresult);
            var en = TrayState.DescribeRequestFailure(0, ex, 10, "en", root);
            var vi = TrayState.DescribeRequestFailure(0, ex, 10, "vi", root);

            Assert.That(en, Does.Contain("no permission to write").And.Contain("check folder permissions").And.Not.Contain("secret.dat"));
            Assert.That(vi, Does.Contain("không có quyền ghi").And.Contain("kiểm tra quyền thư mục").And.Not.Contain("secret.dat"));
            var logText = File.ReadAllText(Path.Combine(root, "save", "logs", "tray.log"));
            Assert.That(logText, Does.Contain("System.IO.IOException").And.Contain("secret.dat"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestCase(unchecked((int)0x80070020))]
    [TestCase(unchecked((int)0x80070021))]
    [TestCase(16)]
    [TestCase(26)]
    public void DescribeRequestFailure_FileInUse_ShortScreenTextAndLogsFullException(int hresult)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-tray-inuse-{Guid.NewGuid():N}");
        try
        {
            var ex = new IOException("The process cannot access the file because it is being used by another process. InternalPathMarker", hresult);
            var en = TrayState.DescribeRequestFailure(0, ex, 10, "en", root);
            var vi = TrayState.DescribeRequestFailure(0, ex, 10, "vi", root);

            Assert.That(en, Does.Contain("file is in use").And.Contain("close it and try again").And.Not.Contain("InternalPathMarker"));
            Assert.That(vi, Does.Contain("tệp đang được chương trình khác sử dụng").And.Contain("đóng chương trình đó rồi thử lại").And.Not.Contain("InternalPathMarker"));
            var logText = File.ReadAllText(Path.Combine(root, "save", "logs", "tray.log"));
            Assert.That(logText, Does.Contain("System.IO.IOException").And.Contain("InternalPathMarker"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void DescribeRequestFailure_OtherException_ShortScreenTextAndLogsFullException()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-tray-other-{Guid.NewGuid():N}");
        try
        {
            var ex = new InvalidOperationException("Unhandled inner detail XYZ_999");
            var en = TrayState.DescribeRequestFailure(0, ex, 10, "en", root);
            var vi = TrayState.DescribeRequestFailure(0, ex, 10, "vi", root);

            Assert.That(en, Does.Contain("unexpected error").And.Contain("tray.log").And.Not.Contain("XYZ_999"));
            Assert.That(vi, Does.Contain("lỗi không xác định").And.Contain("tray.log").And.Not.Contain("XYZ_999"));
            var logText = File.ReadAllText(Path.Combine(root, "save", "logs", "tray.log"));
            Assert.That(logText, Does.Contain("System.InvalidOperationException").And.Contain("XYZ_999"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void ConfirmTexts_NamePlayersThatWillBeDisconnected()
    {
        Assert.That(TrayState.RealmActionConfirmText("stop", "Season 9", 3, "en"), Is.EqualTo("Stop Season 9? 3 player(s) online there will be saved and disconnected."));
        Assert.That(TrayState.RealmActionConfirmText("restart", "Classic 0.97d", 0, "en"), Does.StartWith("Restart Classic 0.97d?").And.Contain("No players"));
        Assert.That(TrayState.RealmActionConfirmText("stop", "Arena", 2, "vi"), Does.StartWith("Dừng Arena?").And.Contain("2 người chơi"));
        Assert.That(TrayState.HnmoActionConfirmText("stop", 7, "en"), Is.EqualTo("Stop HNMO for everyone? 7 player(s) online will be saved and disconnected."));
        Assert.That(TrayState.HnmoActionConfirmText("restart", null, "vi"), Does.StartWith("Khởi động lại HNMO?"));
        Assert.That(TrayState.StoppingProgressText(12, "en"), Is.EqualTo("Stopping… saving players (12 s)"));
        Assert.That(TrayState.StoppingProgressText(-1, "vi"), Is.EqualTo("Đang tắt… đang lưu người chơi (0 giây)"));
    }

    [Test]
    public void FormatControlError_PrefersLocalizedMessageFields()
    {
        const string body = """{"ok":false,"message":"EN text / VI text","messageEn":"Arena needs Classic.","messageVi":"Arena cần Classic.","messageKey":"arenaRequiresBase"}""";
        Assert.That(TrayState.FormatControlError(409, body, "en"), Is.EqualTo("Arena needs Classic."));
        Assert.That(TrayState.FormatControlError(409, body, "vi"), Is.EqualTo("Arena cần Classic."));
    }

    [Test]
    public void CreateHostAccountAdminUrl_SupportsGoogleFirstAndOffline_WithHostTokenFragment()
    {
        Assert.That(TrayState.CreateHostAccountAdminUrl(8095), Is.EqualTo("http://127.0.0.1:8095/create-host-account"));
        Assert.That(TrayState.CreateHostAccountAdminUrl(8095, offline: false, language: "vi", hostToken: " tok-1 "), Is.EqualTo("http://127.0.0.1:8095/create-host-account?lang=vi#host=tok-1"));
        Assert.That(TrayState.CreateHostAccountAdminUrl(8095, offline: true, language: "en", hostToken: "tok-2"), Is.EqualTo("http://127.0.0.1:8095/create-host-account?offline=1&lang=en#host=tok-2"));
        Assert.That(TrayState.FirstStartNoticeText("en"), Does.Contain("a few minutes"));
        Assert.That(TrayState.FirstStartNoticeText("vi"), Does.Contain("vài phút"));
    }

    /// <summary>#753 review (High 1-3): only a real stop counts as "stopped".</summary>
    [Test]
    public void ShutdownStoppedHnmo_CountsOnlyARealStop()
    {
        var refused = TrayState.TryParseLastShutdownJson("""{"ok":false,"state":"refused","error":"restore running"}""");
        var ok = TrayState.TryParseLastShutdownJson("""{"ok":true,"state":"completed"}""");
        Assert.That(refused, Is.Not.Null);
        Assert.That(refused!.Ok, Is.False);

        // The tray's own HNMO still runs after a refused shutdown: not stopped (no "stopped" header, no second copy).
        Assert.That(TrayState.ShutdownStoppedHnmo(refused, ownProcessExited: false), Is.False);
        Assert.That(TrayState.ShutdownStoppedHnmo(ok, ownProcessExited: false), Is.False, "Still running whatever it answered");

        // Its own HNMO exited: stopped.
        Assert.That(TrayState.ShutdownStoppedHnmo(refused, ownProcessExited: true), Is.True);
        Assert.That(TrayState.ShutdownStoppedHnmo(null, ownProcessExited: true), Is.True);

        // An HNMO the tray follows but did not start: stopped unless the shutdown refused.
        Assert.That(TrayState.ShutdownStoppedHnmo(refused, ownProcessExited: null), Is.False);
        Assert.That(TrayState.ShutdownStoppedHnmo(ok, ownProcessExited: null), Is.True);
        Assert.That(TrayState.ShutdownStoppedHnmo(null, ownProcessExited: null), Is.True);

        Assert.That(TrayState.ShutdownNotStoppedText("en"), Does.Contain("did not stop"));
        Assert.That(TrayState.ShutdownNotStoppedText("vi"), Does.Contain("chưa tắt"));
    }

    /// <summary>#753 review: realm actions answered with HTTP 202 are followed through /api/control/operations/{id}.</summary>
    [Test]
    public void ParseControlOperation_ReadsAcceptedDoneAndFailed()
    {
        static JsonElement Json(string text)
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }

        var accepted = TrayState.ParseControlOperation(Json("""{"operationId":"op-1","action":"start","season":"s9","state":"accepted","ok":false}"""));
        Assert.That(accepted, Is.Not.Null);
        Assert.That(accepted!.OperationId, Is.EqualTo("op-1"));
        Assert.That(accepted.IsFinished, Is.False);

        var done = TrayState.ParseControlOperation(Json("""{"operationId":"op-1","state":"done","ok":true}"""));
        Assert.That(done!.IsFinished, Is.True);
        Assert.That(done.Ok, Is.True);

        var failed = TrayState.ParseControlOperation(Json("""{"operationId":"op-1","state":"failed","ok":false,"error":"boom","messageEn":"Season 9 could not start.","messageVi":"Season 9 không khởi động được."}"""));
        Assert.That(failed!.IsFinished, Is.True);
        Assert.That(TrayState.ControlOperationMessage(failed, "en"), Is.EqualTo("Season 9 could not start."));
        Assert.That(TrayState.ControlOperationMessage(failed, "vi"), Is.EqualTo("Season 9 không khởi động được."));
        Assert.That(TrayState.ControlOperationMessage(failed with { MessageEn = null, MessageVi = null }, "en"), Is.EqualTo("boom"));

        Assert.That(TrayState.ParseControlOperation(null), Is.Null);
        Assert.That(TrayState.ParseControlOperation(Json("""{"ok":true}""")), Is.Null);
        Assert.That(TrayState.ParseControlOperation(Json("[]")), Is.Null);
    }

    /// <summary>#753 review: the realm question reads naturally with 0 players, in EN and VI, in every realm.</summary>
    [Test]
    public void RealmPlayersImpactText_ReadsNaturallyForZeroAndMore()
    {
        Assert.That(TrayState.RealmPlayersImpactText(0, "en"), Is.EqualTo("No players are online there."));
        Assert.That(TrayState.SwitchRestartsText([], 3, "en"), Is.Empty);
        Assert.That(TrayState.SwitchRestartsText(["Season 9", "Arena"], 3, "en"), Is.EqualTo(" This also restarts: Season 9, Arena. 3 player(s) online there are saved and disconnected until their season runs again."));
        Assert.That(TrayState.SwitchRestartsText(["Season 9"], 3, "vi"), Is.EqualTo(" Việc này cũng khởi động lại: Season 9. 3 người chơi đang online ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại."));
        Assert.That(TrayState.SwitchRestartsText(["Season 9"], 0, "en"), Is.EqualTo(" This also restarts: Season 9. No players are online there."));
        Assert.That(TrayState.SwitchRestartsText(["Season 9"], 0, "vi"), Is.EqualTo(" Việc này cũng khởi động lại: Season 9. Không có người chơi online ở đó."));
        Assert.That(TrayState.SwitchRestartsText(["Season 9"], null, "en"), Is.EqualTo(" This also restarts: Season 9. Players there are saved and disconnected until their season runs again."), "a season didn't answer");
        Assert.That(TrayState.SwitchRestartsText(["Season 9"], null, "vi"), Does.Contain("Người chơi ở đó được lưu"));
        Assert.That(TrayState.RealmPlayersImpactText(0, "vi"), Is.EqualTo("Không có người chơi online ở đó."));
        Assert.That(TrayState.RealmPlayersImpactText(3, "en"), Does.StartWith("3 player(s) online there"));
        foreach (var realm in new[] { "Season 6.3", "Season 9", "Arena", "Classic 0.97d" })
        {
            Assert.That(TrayState.RealmActionConfirmText("stop", realm, 0, "en"), Is.EqualTo($"Stop {realm}? No players are online there."));
        }
    }

    [Test]
    public void UpdateStatusMessage_TranslatesKeysInEnAndVi_AndKeepsHashWord()
    {
        var parsed = TrayState.ParseUpdateStatus(JsonDocument.Parse("""{"current":"1.0.8","state":"failed","message":"A downloaded file doesn't match its hash; nothing was changed. Try again later.","messageKey":"wrongFile"}""").RootElement);
        Assert.That(parsed, Is.Not.Null);
        Assert.That(parsed!.MessageKey, Is.EqualTo("wrongFile"));

        var wrongEn = TrayState.UpdateStatusMessage(parsed, "en");
        var wrongVi = TrayState.UpdateStatusMessage(parsed, "vi");
        Assert.That(wrongEn, Does.Contain("hash"));
        Assert.That(wrongVi, Does.Contain("không khớp").And.Contain("hash"));

        foreach (var key in new[] { "prefetching", "prefetched", "downloadFailed", "checkingFiles", "backingUp", "installing", "installerStillFinishing", "restoreInProgress", "backupFailed", "backupNotCreated", "backupMissingDb", "updateFailed", "rolledBack", "hubRefused", "updated", "updatedMovingWorldData", "updatedMoveFailed" })
        {
            var en = TrayState.UpdateStatusMessage(key, "fallback", "en");
            var vi = TrayState.UpdateStatusMessage(key, "fallback", "vi");
            Assert.That(en, Is.Not.EqualTo("fallback"), key);
            Assert.That(vi, Is.Not.EqualTo("fallback"), key);
            Assert.That(vi, Is.Not.EqualTo(en), key);
        }

        var movingStatus = TrayState.ParseUpdateStatus(JsonDocument.Parse("""{"current":"1.0.9","state":"done","message":"Updated to HNMO 1.0.9. The Season 6.3 data is still being moved into its own database.","messageKey":"updatedMovingWorldData"}""").RootElement)!;
        Assert.That(TrayState.UpdateStatusMessage(movingStatus, "en"), Is.EqualTo("Updated to HNMO 1.0.9. The Season 6.3 data is still being moved into its own database."));
        Assert.That(TrayState.UpdateStatusMessage(movingStatus, "vi"), Is.EqualTo("Đã cập nhật lên HNMO 1.0.9. Dữ liệu Season 6.3 vẫn đang được chuyển sang cơ sở dữ liệu riêng."));

        var doneStatus = TrayState.ParseUpdateStatus(JsonDocument.Parse("""{"current":"1.0.9","state":"done","message":"Updated to HNMO 1.0.9.","messageKey":"updated"}""").RootElement)!;
        Assert.That(TrayState.UpdateStatusMessage(doneStatus, "en"), Is.EqualTo("Updated to HNMO 1.0.9."));
        Assert.That(TrayState.UpdateStatusMessage(doneStatus, "vi"), Is.EqualTo("Đã cập nhật lên HNMO 1.0.9."));

        var failedMoveStatus = TrayState.ParseUpdateStatus(JsonDocument.Parse("""{"current":"1.0.9","state":"done","message":"Updated to HNMO 1.0.9. The Season 6.3 data wasn't moved into its own database; see the Seasons page.","messageKey":"updatedMoveFailed"}""").RootElement)!;
        Assert.That(TrayState.UpdateStatusMessage(failedMoveStatus, "en"), Does.Contain("1.0.9").And.Contain("wasn't moved"));
        Assert.That(TrayState.UpdateStatusMessage(failedMoveStatus, "vi"), Does.Contain("1.0.9").And.Contain("chưa chuyển được"));

        Assert.That(TrayState.UpdateStatusMessage("unknownKey", "raw fallback", "vi"), Is.EqualTo("raw fallback"));
    }

    [Test]
    public void FormatRecentActivityLine_TranslatesKnownLinesInEnAndVi_AndDropsUnknownLines()
    {
        var knownInputs = new[]
        {
            "HNMO is ready",
            "HNMO is starting...",
            "HNMO stopped",
            "HNMO is stopping",
            "2026-12-26 06:46:42 (Sydney) restored hnmo-backup-20261226-062342.zip: backup of this folder; install id unchanged.",
            "ConnectServer port 44406 (bridge 30406), hello/server-list: the relay closed the connection",
            "Starting S6 realm.",
            "Restarting S6 realm.",
            "Stopped S6 realm.",
            "Maintenance mode enabled.",
            "Maintenance mode disabled.",
            "Players see the Tailscale address.",
            "Players no longer see the Tailscale address.",
            "Weekend boost (2x EXP) enabled.",
            "Weekend boost (2x EXP) disabled.",
            "Scheduled restart in 5 min.",
            "Scheduled restart cancelled.",
            "Backup completed (hnmo-backup-1.zip, DB dump included).",
            "Backup without the players' data (hnmo-backup-1.zip): the database could not be saved.",
        };

        foreach (var raw in knownInputs)
        {
            var en = TrayState.FormatRecentActivityLine(raw, "en");
            var vi = TrayState.FormatRecentActivityLine(raw, "vi");
            Assert.That(en, Is.Not.Null.And.Not.Empty, raw);
            Assert.That(vi, Is.Not.Null.And.Not.Empty, raw);
            Assert.That(vi, Is.Not.EqualTo(en), raw);
        }

        Assert.That(TrayState.FormatRecentActivityLine("Some internal debug stack trace line", "en"), Is.Null);
        Assert.That(TrayState.FormatRecentActivityLine("Some internal debug stack trace line", "vi"), Is.Null);
    }

    [Test]
    public void StartupStepLabel_HidesZeroPercentUntilPositiveValue()
    {
        var zeroEn = TrayState.StartupStepLabel(0, "startingDatabase", null, 12, "en");
        Assert.That(zeroEn, Does.Not.Contain("0%"));
        Assert.That(zeroEn, Does.Contain("Starting the save game database..."));

        var zeroVi = TrayState.StartupStepLabel(0, "startingDatabase", null, 12, "vi");
        Assert.That(zeroVi, Does.Not.Contain("0%"));
        Assert.That(zeroVi, Does.Contain("Đang khởi động cơ sở dữ liệu game..."));

        var realEn = TrayState.StartupStepLabel(42, "startingServer", null, 25, "en");
        Assert.That(realEn, Does.StartWith("42%"));
    }
}
