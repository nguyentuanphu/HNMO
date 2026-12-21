// <copyright file="TrayStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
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
    public void ReadsConfiguredPortsAndFallsBackOnMissingOrInvalidSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-tray-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "save"));
        try
        {
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8095)));

            File.WriteAllText(Path.Combine(dir, "save", "hnmo-settings.json"), "{\"WebPort\":18081,\"AdminPort\":18095}");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((18081, 18095)));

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
        Assert.That(TrayState.AdminUrl(8095), Is.EqualTo("http://localhost:8095/"));
        Assert.That(TrayState.LogUrl(8095), Is.EqualTo("http://localhost:8095/server-log"));
        Assert.That(TrayState.ControlUrl(8080, null), Is.EqualTo("http://localhost:8080/control"));
        Assert.That(TrayState.ControlUrl(8080, "abc123"), Is.EqualTo("http://localhost:8080/control#host=abc123"));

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
        }
        finally
        {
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
    public async Task PostRestoreWithConfirmationsChainsLegacyAndMissingRealmsAndCancelsCleanlyAsync()
    {
        // Prompt strings localize cleanly in EN and VI.
        Assert.That(TrayState.BuildLegacyUnverifiedRestorePrompt("old.zip", null, "en"), Does.Contain("older backup, not checksum-verified"));
        Assert.That(TrayState.BuildLegacyUnverifiedRestorePrompt("old.zip", null, "vi"), Does.Contain("bản sao lưu cũ"));
        Assert.That(TrayState.BuildMissingRealmsRestorePrompt("old.zip", null, "vi"), Does.Contain("thiếu một cơ sở dữ liệu cụm"));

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
}
