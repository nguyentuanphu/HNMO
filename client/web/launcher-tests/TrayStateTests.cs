// <copyright file="TrayStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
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
}
