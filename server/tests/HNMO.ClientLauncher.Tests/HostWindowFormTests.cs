// <copyright file="HostWindowFormTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using HNMO.Tray;

/// <summary>
/// Layout, mock-up v3 (six sections, every action a visible button), status-error, realm switch, mnemonic and EN/VI tests for <see cref="HostWindowForm"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public class HostWindowFormTests
{
    /// <summary>Every action the owner listed (21 Dec) is a visible button key; nothing sits in a menu.</summary>
    private static readonly string[] RequiredActions =
    [
        "admin-panel", "web-game", "backup-history", "backup-now", "online-players", "weekend-boost",
        "settings-language", "open-save-folder", "schedule-restart", "maintenance", "view-logs",
        "start-hnmo", "restart-hnmo", "stop-hnmo",
    ];

    /// <summary>
    /// Owner rule 21 Dec ("Không giấu gì hết"): every action is a real button in the window, there is no "⋯" overflow
    /// menu, no context menu and no Operations popup, and per-realm Start / Restart / Stop are buttons on each row.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void EveryAction_IsAVisibleButton_AndThereIsNoOverflowMenu(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.PerformLayout();

            foreach (var key in RequiredActions)
            {
                Assert.That(form.ActionButtons.ContainsKey(key), Is.True, $"Missing button for '{key}'");
                Assert.That(form.ActionButtons[key].All(b => !string.IsNullOrWhiteSpace(b.Text)), Is.True, key);
            }

            foreach (var realm in new[] { "s6", "s9", "arena" })
            {
                foreach (var verb in new[] { "realm-start", "realm-restart", "realm-stop" })
                {
                    Assert.That(form.ActionButtons.ContainsKey($"{verb}:{realm}"), Is.True, $"Missing {verb} for {realm}");
                }
            }

            Assert.That(typeof(HostWindowForm).GetField("_overflowBtn", BindingFlags.Instance | BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(HostWindowForm).GetField("_overflowMenu", BindingFlags.Instance | BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(HostWindowForm).GetMethod("RebuildOverflowMenu", BindingFlags.Instance | BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(HostWindowForm).GetMethod("ShowOperationsDialog", BindingFlags.Instance | BindingFlags.NonPublic), Is.Null);
            Assert.That(DescendantsOf<Control>(form).Any(c => c.ContextMenuStrip is not null), Is.False, "No hidden context menus");
            Assert.That(DescendantsOf<Button>(form).Any(b => b.Text.Trim() is "⋯" or "..." or "…"), Is.False, "No ⋯ buttons");

            // The six sections of mock-up v3 exist and each can be shown.
            var nav = GetPrivateField<Button[]>(form, "_navButtons");
            Assert.That(nav, Has.Length.EqualTo(6));
            var expected = language == "vi"
                ? new[] { "Tổng quan", "Người chơi", "Season", "Kết nối", "Sự kiện", "Cài đặt" }
                : new[] { "Overview", "Players", "Seasons", "Connection", "Events", "Settings" };
            Assert.That(nav.Select(b => b.Text), Is.EqualTo(expected));
            for (var i = 0; i < 6; i++)
            {
                form.SelectSection(i);
                Assert.That(form.SelectedSection, Is.EqualTo(i));
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>H1/H3/H5: header shows Admin panel, Web game and Start/Restart/Stop HNMO, sized from the real text.</summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void Header_ShowsAdminPanelAndHnmoControls_WithoutClipping(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.PerformLayout();

            var header = GetPrivateField<TableLayoutPanel>(form, "_headerPanel");
            foreach (var key in new[] { "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo" })
            {
                var btn = form.ActionButtons[key].First(b => IsInside(b, header));
                Assert.That(btn.Visible, Is.True, key);
                Assert.That(btn.Width, Is.GreaterThanOrEqualTo(btn.GetPreferredSize(Size.Empty).Width), $"Button clipped: {btn.Text}");
                Assert.That(btn.Parent!.Right, Is.LessThanOrEqualTo(header.ClientSize.Width), key);
            }

            Assert.That(form.ActionButtons["admin-panel"][0].Text, Is.EqualTo(language == "vi" ? "Trang quản trị" : "Admin panel"));
            Assert.That(form.ActionButtons["start-hnmo"][0].Enabled, Is.False, "Start is disabled while HNMO runs");
            Assert.That(form.ActionButtons["stop-hnmo"][0].Enabled, Is.True);

            // H3: the meta subtitle has room for its full text (no fixed-height header).
            var meta = GetPrivateField<Label>(form, "_metaLabel");
            Assert.That(meta.Bottom, Is.LessThanOrEqualTo(header.ClientSize.Height));
            Assert.That(meta.Height, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText("Ag", meta.Font).Height));
            var title = GetPrivateField<Label>(form, "_serverTitleLabel");
            Assert.That(title.Height, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText(title.Text, title.Font).Height));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>H2: a failed status read shows the reason in the window instead of waiting forever.</summary>
    [Test]
    public void SummaryError_IsShownWithReason_AndClearsWhenStatusArrives()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummaryError("no answer within 10 s");
            Assert.That(form.StatusLineText, Is.EqualTo("Could not read status: no answer within 10 s — retrying"));
            Assert.That(GetPrivateField<Label>(form, "_kpiRealmsSub").Text, Does.Contain("no answer within 10 s"));

            form.ApplySummary(CreateSampleSummary());
            Assert.That(form.StatusLineText, Is.Empty);
            Assert.That(form.RealmItems, Has.Count.EqualTo(3));

            form.SetLanguage("vi");
            form.ApplySummaryError("HNMO không phản hồi");
            Assert.That(form.StatusLineText, Does.StartWith("Không đọc được trạng thái"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>H2: the disk object in the summary no longer throws and drops the rest of the status.</summary>
    [Test]
    public void Summary_WithDiskObject_RendersRealmsAndFreeDisk()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            using var doc = JsonDocument.Parse("""
            {
              "gameName": "HenryN Mu Online", "version": "1.0.8", "database": true, "webGame": true,
              "disk": { "freeDriveBytes": 107374182400, "isLowDisk": false },
              "realmStatuses": [ { "season": "classic", "name": "Classic 0.97d", "state": "ready", "onlineCount": 2 } ],
              "snapshots": []
            }
            """);
            Assert.DoesNotThrow(() => form.ApplySummary(doc.RootElement.Clone()));
            Assert.That(form.RealmItems, Has.Count.EqualTo(1));
            Assert.That(GetPrivateField<Label>(form, "_healthDetailsLabel").Text, Does.Contain("100.0 GB"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// H5: when the host stopped HNMO the window still works: Start HNMO is enabled, Restart/Stop and realm buttons are
    /// disabled, and the header says how to start again.
    /// </summary>
    [Test]
    public void StoppedByHost_ShowsStartAndDisablesOtherControls()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            var tray = GetPrivateField<TrayAppContext>(form, "_tray");
            typeof(TrayAppContext).GetField("_hostStopped", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, true);
            form.UpdateStatus(TrayStatus.Stopped);

            Assert.That(form.ActionButtons["start-hnmo"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["restart-hnmo"].All(b => !b.Enabled), Is.True);
            Assert.That(form.ActionButtons["stop-hnmo"].All(b => !b.Enabled), Is.True);
            Assert.That(form.ActionButtons["realm-stop:s6"].All(b => !b.Enabled), Is.True);
            Assert.That(form.ActionButtons["view-logs"].All(b => b.Enabled), Is.True, "Logs stay readable while stopped");
            Assert.That(form.StatusLineText, Does.Contain("Press Start HNMO"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// H6/H7: realm rows offer Start/Restart/Stop by state, and the Seasons "Starts with HNMO" switch shows the
    /// bridge's reason when the shared admin-panel rules do not allow the change.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void RealmRowsAndSwitches_FollowStateAndShowReasons(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.SelectSection(HostWindowForm.SectionSeasons);
            form.PerformLayout();

            Assert.That(form.ActionButtons["realm-start:s6"].All(b => !b.Enabled), Is.True, "Running realm: Start disabled");
            Assert.That(form.ActionButtons["realm-stop:s6"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["realm-start:arena"].All(b => b.Enabled), Is.True, "Off realm: Start enabled");
            Assert.That(form.ActionButtons["realm-stop:arena"].All(b => !b.Enabled), Is.True);

            Assert.That(form.RealmSwitchItems, Has.Count.EqualTo(3));
            Assert.That(form.RealmSwitchBoxes["s6"].Checked, Is.True);
            Assert.That(form.RealmSwitchBoxes["s6"].Enabled, Is.True);
            Assert.That(form.RealmSwitchBoxes["arena"].Checked, Is.False);
            Assert.That(form.RealmSwitchBoxes["arena"].Enabled, Is.False, "Not-allowed switch is disabled");

            var seasonRows = GetPrivateField<Control>(form, "_seasonRowsPanel");
            var texts = string.Join(" | ", DescendantsOf<Label>(seasonRows).Select(l => l.Text));
            Assert.That(texts, Does.Contain(language == "vi" ? "Arena cần Classic" : "Arena needs Classic"));

            AssertNoClippedLabels(seasonRows, $"{language} 100%");
            form.Scale(new SizeF(1.5F, 1.5F));
            form.Size = new Size(1080, 760);
            form.SelectSection(HostWindowForm.SectionSeasons);
            form.PerformLayout();
            AssertNoClippedLabels(seasonRows, $"{language} 150%");

            foreach (var row in seasonRows.Controls.Cast<Control>())
            {
                Assert.That(row.Right, Is.LessThanOrEqualTo(seasonRows.ClientSize.Width), "Realm row wider than the section");
                foreach (var btn in DescendantsOf<Button>(row))
                {
                    Assert.That(btn.Width, Is.GreaterThanOrEqualTo(btn.GetPreferredSize(Size.Empty).Width), btn.Text);
                }
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Owner 21 Dec: with no host account yet the window shows "Create the host account first", locks realm buttons,
    /// switches and the Players/Connection/Events/Settings sections, keeps Start/Restart/Stop HNMO and Web game, and
    /// goes back to normal as soon as the summary says the account exists. Unknown state never locks.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void NoHostAccount_ShowsCreateCard_LocksSections_AndUnlocksWhenReady(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var vi = language == "vi";
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            Assert.That(form.NoHostAccount, Is.False, "Missing hostAccountReady (unknown) must not lock the window");
            var card = GetPrivateField<Control>(form, "_noAccountCard");
            Assert.That(card.Visible, Is.False);

            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            form.PerformLayout();
            Assert.That(form.NoHostAccount, Is.True);
            Assert.That(card.Visible, Is.True);
            Assert.That(GetPrivateField<Label>(form, "_noAccountTitle").Text, Is.EqualTo(vi ? "Tạo tài khoản host trước" : "Create the host account first"));
            Assert.That(form.ActionButtons["create-account"].Single().Text, Is.EqualTo(vi ? "Tạo tài khoản host" : "Create host account"));
            Assert.That(form.ActionButtons["create-account"].Single().Enabled, Is.True);
            Assert.That(form.ActionButtons["admin-panel"].Single().Text, Is.EqualTo(vi ? "Tạo tài khoản host" : "Create host account"));
            foreach (var key in new[] { "start-hnmo", "restart-hnmo", "stop-hnmo", "web-game" })
            {
                Assert.That(form.ActionButtons.ContainsKey(key), Is.True, key);
            }

            Assert.That(form.ActionButtons["restart-hnmo"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["stop-hnmo"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["web-game"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons.Where(kv => kv.Key.StartsWith("realm-", StringComparison.Ordinal)).SelectMany(kv => kv.Value).All(b => !b.Enabled), Is.True, "Realm buttons locked");
            Assert.That(form.RealmSwitchBoxes.Values.All(b => !b.Enabled), Is.True, "Realm switches locked");
            Assert.That(form.ActionButtons["copy-lan"].All(b => !b.Enabled), Is.True, "Connection locked");
            Assert.That(GetPrivateField<Button>(form, "_langViBtn").Enabled, Is.False, "Settings locked");
            Assert.That(GetPrivateField<Button>(form, "_hubLinkBtn").Enabled, Is.False, "Settings locked");
            Assert.That(GetPrivateField<TextBox>(form, "_playersSearchBox").Enabled, Is.False, "Players locked");
            Assert.That(form.LockHintTexts, Has.Count.EqualTo(4));
            Assert.That(form.LockHintTexts, Is.All.EqualTo(vi ? "Tạo tài khoản host trước" : "Create the host account first"));

            // Card text is not clipped at 100 % and 150 %.
            AssertNoClippedLabels(card, $"{language} 100%");
            form.Scale(new SizeF(1.5F, 1.5F));
            form.Size = new Size(1080, 760);
            form.PerformLayout();
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            AssertNoClippedLabels(card, $"{language} 150%");
            Assert.That(card.Height, Is.GreaterThanOrEqualTo(card.GetPreferredSize(new Size(card.Width, 0)).Height));

            // The account now exists: back to normal without a restart.
            form.ApplySummary(CreateSampleSummary(hostAccountReady: true));
            Assert.That(form.NoHostAccount, Is.False);
            Assert.That(card.Visible, Is.False);
            Assert.That(form.LockHintTexts, Is.Empty);
            Assert.That(form.ActionButtons["admin-panel"].Single().Text, Is.EqualTo(vi ? "Trang quản trị" : "Admin panel"));
            Assert.That(form.ActionButtons["create-account"].Single().Enabled, Is.False);
            Assert.That(form.ActionButtons["realm-stop:s6"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["copy-lan"].All(b => b.Enabled), Is.True);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Overview KPI cards render title, value, and subtitle without clipping, and any label containing '&amp;' disables
    /// WinForms mnemonics.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void OverviewKpiCardsAndMnemonics_RenderWithoutClippingOrSwallowedAmpersand(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.PerformLayout();

            foreach (var lbl in DescendantsOf<Label>(form).Where(l => l.Text.Contains('&', StringComparison.Ordinal)))
            {
                Assert.That(lbl.UseMnemonic, Is.False, $"Label '{lbl.Text}' must disable UseMnemonic so '&' is preserved");
            }

            foreach (var btn in DescendantsOf<Button>(form).Where(b => b.Text.Contains('&', StringComparison.Ordinal)))
            {
                Assert.That(btn.UseMnemonic, Is.False, $"Button '{btn.Text}' must disable UseMnemonic");
            }

            var kpiTable = GetPrivateField<Control>(form, "_kpiTable");
            Assert.That(kpiTable.Controls.Count, Is.EqualTo(3));
            foreach (var prefix in new[] { "_kpiOnline", "_kpiRealms", "_kpiBackup" })
            {
                var sub = GetPrivateField<Label>(form, prefix + "Sub");
                var card = sub.Parent!;
                Assert.That(sub.Bottom, Is.LessThanOrEqualTo(card.ClientSize.Height), $"KPI subtitle clipped: '{sub.Text}'");
                Assert.That(card.Height, Is.LessThan(400), "KPI cards size to their text, not to the page");
            }

            Assert.That(GetPrivateField<Label>(form, "_kpiOnline").Text, Is.EqualTo("5"));
            Assert.That(GetPrivateField<Label>(form, "_kpiRealms").Text, Is.EqualTo("2/3"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Mock-up V2 relay warning banner, 5/10/30m scheduled restart countdown banner, and backup history
    /// DB dump indicators reflect live summary payloads accurately in EN and VI.
    /// </summary>
    [Test]
    public void BannersAndBackups_DisplayRelayWarningCountdownCancelAndDatabaseDumpBadges()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(desktopReady: true, webGame: false, webGameReason: "relay_timeout", countdownSeconds: 295, countdownMinutes: 5));
            form.PerformLayout();

            Assert.That(form.IsRelayBannerVisible, Is.True);
            Assert.That(GetPrivateField<Label>(form, "_statusBadgeLabel").Text, Does.Contain("Check connection"));
            Assert.That(form.IsCountdownBannerVisible, Is.True);
            Assert.That(form.CountdownBannerText, Does.Contain("4:55"));
            Assert.That(form.BackupItems, Has.Count.EqualTo(2));
            Assert.That(form.BackupItems[0].HasDatabaseDump, Is.True);
            Assert.That(form.BackupItems[1].HasDatabaseDump, Is.False);

            var backupsPanel = GetPrivateField<Control>(form, "_backupsRowsPanel");
            var backupLabels = DescendantsOf<Label>(backupsPanel).Select(l => l.Text).ToList();
            Assert.That(backupLabels, Has.Some.Contain("DB dump included"));
            Assert.That(backupLabels, Has.Some.Contain("Config only (no DB)"));

            // Restore target confirmation strings clearly distinguish DB-included vs config-only restores.
            var fullRestoreMsg = TrayState.BuildRestoreConfirmationMessage("backup-1.zip", "2026-12-16 09:00", 2048, true, "en");
            var cfgRestoreMsg = TrayState.BuildRestoreConfirmationMessage("backup-2.zip", "2026-12-15 09:00", 1024, false, "en");
            Assert.That(fullRestoreMsg, Does.Contain("database.sql"));
            Assert.That(cfgRestoreMsg, Does.Contain("ONLY"));

            // Switch to VI and clear both relay issue & countdown.
            form.SetLanguage("vi");
            form.ApplySummary(CreateSampleSummary(desktopReady: true, webGame: true, webGameReason: null, countdownSeconds: null, countdownMinutes: null));
            Assert.That(form.IsRelayBannerVisible, Is.False);
            Assert.That(form.IsCountdownBannerVisible, Is.False);
            Assert.That(GetPrivateField<Label>(form, "_statusBadgeLabel").Text, Does.Contain("Host đang hoạt động"));
            var viBackupLabels = DescendantsOf<Label>(backupsPanel).Select(l => l.Text).ToList();
            Assert.That(viBackupLabels, Has.Some.Contain("Có sao lưu CSDL"));
            Assert.That(viBackupLabels, Has.Some.Contain("Chỉ cấu hình (không CSDL)"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Offline status entries pushed into Recent activity must match the configured tray language (<c>vi</c> vs <c>en</c>).
    /// </summary>
    [Test]
    public void OfflineRecentActivity_UsesConfiguredVietnameseLanguage()
    {
        using var viForm = CreateForm("vi", out var viDir);
        using var enForm = CreateForm("en", out var enDir);
        try
        {
            viForm.UpdateStatus(TrayStatus.Starting);
            var viRecent = GetPrivateField<Label>(viForm, "_overviewEventsLabel");
            Assert.That(viRecent.Text, Does.Contain("HNMO đang khởi động..."));
            Assert.That(viRecent.Text, Does.Not.Contain("HNMO is starting..."));

            enForm.UpdateStatus(TrayStatus.Starting);
            var enRecent = GetPrivateField<Label>(enForm, "_overviewEventsLabel");
            Assert.That(enRecent.Text, Does.Contain("HNMO is starting..."));
        }
        finally
        {
            TryDeleteDir(viDir);
            TryDeleteDir(enDir);
        }
    }

    /// <summary>
    /// Verifies DPI AutoScaleMode and responsive WorkingArea clamping across 800x600, 1024x768 @ 125% DPI and
    /// 1280x720 @ 150% DPI: header buttons stay inside the header and the section page never scrolls sideways.
    /// </summary>
    [Test]
    public void HostWindow_FitsSmallScreensAndDpiScalesWithoutClippingOrHorizontalScroll()
    {
        var viewports = new (int Width, int Height, float Scale)[]
        {
            (800, 600, 1.00F),
            (1024, 728, 1.00F),
            (1024, 728, 1.25F),
            (1280, 680, 1.00F),
            (1280, 680, 1.25F),
            (1280, 680, 1.50F),
        };

        foreach (var (waW, waH, scale) in viewports)
        {
            using var form = CreateForm("vi", out var tempDir);
            try
            {
                Assert.That(form.AutoScaleMode, Is.EqualTo(AutoScaleMode.Dpi));
                form.UpdateStatus(TrayStatus.Ready);
                form.ApplySummary(CreateSampleSummary());

                if (scale > 1.01F)
                {
                    form.Scale(new SizeF(scale, scale));
                }

                var wa = new Rectangle(0, 0, waW, waH);
                form.ApplyResponsiveBounds(wa);
                form.Size = new Size(Math.Min(waW, form.Width), Math.Min(waH, form.Height));
                form.PerformLayout();

                Assert.That(form.Width, Is.LessThanOrEqualTo(waW), $"HostWindowForm exceeded width {waW} at {scale:P0} DPI");
                Assert.That(form.Height, Is.LessThanOrEqualTo(waH), $"HostWindowForm exceeded height {waH} at {scale:P0} DPI");
                Assert.That(form.MinimumSize.Width, Is.LessThanOrEqualTo(waW));
                Assert.That(form.MinimumSize.Height, Is.LessThanOrEqualTo(waH));

                var header = GetPrivateField<TableLayoutPanel>(form, "_headerPanel");
                foreach (var key in new[] { "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo" })
                {
                    var btn = form.ActionButtons[key].First(b => IsInside(b, header));
                    var right = header.PointToClient(btn.Parent!.PointToScreen(new Point(btn.Right, 0))).X;
                    Assert.That(right, Is.LessThanOrEqualTo(header.ClientSize.Width), $"{key} clipped at {waW}x{waH} ({scale:P0})");
                }

                for (var i = 0; i < 6; i++)
                {
                    form.SelectSection(i);
                    var page = GetPrivateField<Panel[]>(form, "_sections")[i];
                    Assert.That(page.HorizontalScroll.Visible, Is.False, $"Section {i} scrolls sideways at {waW}x{waH} ({scale:P0})");
                    foreach (Control child in page.Controls)
                    {
                        Assert.That(child.Right, Is.LessThanOrEqualTo(page.ClientSize.Width), $"Section {i} wider than the window at {waW}x{waH}");
                    }
                }
            }
            finally
            {
                TryDeleteDir(tempDir);
            }
        }
    }

    /// <summary>
    /// Host window footer must permanently show the developer credit in EN and VI without clipping,
    /// and update live when the language setting changes.
    /// </summary>
    /// <param name="language">The initial UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void Footer_DisplaysDeveloperCredit_AndUpdatesOnLanguageSwitch(string language)
    {
        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

        using var form = CreateForm(language, out _);
        form.PerformLayout();

        var expectedInitial = language == "vi" ? expectedVi : expectedEn;
        var footerBar = GetPrivateField<Control>(form, "_creditFooterPanel");
        var footerLabels = DescendantsOf<Label>(footerBar).ToList();
        Assert.That(footerLabels, Has.Count.EqualTo(1), "Credit and disclaimer are one flowing label (no split, no gap)");
        var creditLabel = footerLabels[0];
        Assert.That(creditLabel.Text, Does.StartWith(expectedInitial + " · HNMO Developments"));
        Assert.That(creditLabel.UseMnemonic, Is.False);
        Assert.That(creditLabel.Visible, Is.True);
        AssertFooterNotClipped(footerBar, creditLabel);

        var bodyScrollPanel = GetPrivateField<Control>(form, "_bodyScrollPanel").Parent!;
        var headerPanel = GetPrivateField<Control>(form, "_headerPanel");
        Assert.That(footerBar.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height));
        Assert.That(footerBar.Bounds.IntersectsWith(bodyScrollPanel.Bounds), Is.False, "Footer must not overlap body scroll panel");
        Assert.That(footerBar.Bounds.IntersectsWith(headerPanel.Bounds), Is.False, "Footer must not overlap header panel");

        form.SetLanguage(language == "vi" ? "en" : "vi");
        form.PerformLayout();
        var expectedSwitched = language == "vi" ? expectedEn : expectedVi;
        Assert.That(creditLabel.Text, Does.StartWith(expectedSwitched + " · HNMO Developments"));
        AssertFooterNotClipped(footerBar, creditLabel);

        // Narrow window and 150 %: the paragraph wraps, stays left-aligned and keeps every line inside the footer.
        form.SetLanguage("vi");
        form.MinimumSize = new Size(10, 10);
        form.Size = new Size(820, 600);
        form.PerformLayout();
        AssertFooterNotClipped(footerBar, creditLabel);
        form.Scale(new SizeF(1.5F, 1.5F));
        form.Size = new Size(1080, 760);
        form.PerformLayout();
        AssertFooterNotClipped(footerBar, creditLabel);
    }

    private static void AssertFooterNotClipped(Control footerBar, Label label)
    {
        Assert.That(label.Left, Is.EqualTo(footerBar.Padding.Left), "Footer text is left-aligned at the padding");
        Assert.That(label.Right, Is.LessThanOrEqualTo(footerBar.ClientSize.Width), "Footer text wider than the window");
        var needed = label.GetPreferredSize(new Size(label.Width, 0)).Height;
        Assert.That(label.Height, Is.GreaterThanOrEqualTo(needed), $"Footer text clipped: '{label.Text}'");
        Assert.That(label.Bottom, Is.LessThanOrEqualTo(footerBar.ClientSize.Height), "Footer text below the footer");
    }

    /// <summary>
    /// Settings tab includes the HNMO Hub (Google) link status and action controls in EN and VI without licence wording.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void SettingsTab_ShowsHubLinkStatusAndUpdatesCleanly(string language)
    {
        using var form = CreateForm(language, out _);
        form.SelectSection(5);
        form.PerformLayout();

        var hubStatus = GetPrivateField<Label>(form, "_hubLinkStatusLabel");
        var hubLinkBtn = GetPrivateField<Button>(form, "_hubLinkBtn");
        var hubUnlinkBtn = GetPrivateField<Button>(form, "_hubUnlinkBtn");

        Assert.That(hubStatus.UseMnemonic, Is.False);
        Assert.That(hubStatus.Text, Does.Contain("HNMO Hub (Google)"));
        Assert.That(hubStatus.Text, Does.Not.Contain("licence").IgnoreCase.And.Not.Contain("license").IgnoreCase);
        Assert.That(hubLinkBtn.Text, Does.Contain(language == "vi" ? "Đăng nhập Google (HNMO Hub)" : "Sign in with Google (HNMO Hub)"));
        Assert.That(hubLinkBtn.Visible, Is.True);
        Assert.That(hubUnlinkBtn.Visible, Is.False);

        form.ApplyHubLinkStatus(isLinked: true, maskedEmail: "tr***@gmail.com");
        Assert.That(hubStatus.Text, Does.Contain("tr***@gmail.com"));
        Assert.That(hubLinkBtn.Visible, Is.False);
        Assert.That(hubUnlinkBtn.Visible, Is.True);
    }

    /// <summary>Verifies HTTP 409 / non-2xx control errors are surfaced instead of swallowed.</summary>
    [Test]
    public async Task PostJsonAsync_AndDetailed_SurfaceHttp409AdmissionErrorWithoutSwallowingAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var tray = GetPrivateField<TrayAppContext>(form, "_tray");
            typeof(TrayAppContext).GetField("_controlForm", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, form);

            var responses = new Queue<(HttpStatusCode Status, string Body)>([
                (HttpStatusCode.Conflict, """{"error":"offlineSingleSeasonLimit","message":"Offline mode allows one season at a time."}"""),
                (HttpStatusCode.Conflict, """{"messageKey":"restoreInProgress"}"""),
            ]);
            using var http = new HttpClient(new StubHttpHandler(() => responses.Dequeue()));
            typeof(TrayAppContext).GetField("_http", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, http);

            await tray.PostJsonAsync("/api/control/realms/s9/start", new { });
            Assert.That(tray.LastActionError, Is.EqualTo("Offline mode allows one season at a time."));
            Assert.That(form.RecentLogEntries.Any(e => e.Contains("Offline mode allows one season at a time.")), Is.True);
            var errBanner = GetPrivateField<Panel>(form, "_actionErrorBannerPanel");
            var errLabel = GetPrivateField<Label>(form, "_actionErrorBannerLabel");
            Assert.That(errBanner.Visible, Is.True);
            Assert.That(errLabel.Text, Is.EqualTo("Offline mode allows one season at a time."));

            var detailed = await tray.PostJsonDetailedAsync("/api/control/restore", new { fileName = "b.zip" });
            Assert.That(detailed.IsSuccess, Is.False);
            Assert.That(detailed.StatusCode, Is.EqualTo(409));
            Assert.That(detailed.Body, Is.Not.Null);
            Assert.That(detailed.ErrorMessage, Does.Contain("restore operation is already in progress").IgnoreCase);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Verifies initial and summary realm displays remain realm-agnostic (supports Classic 0.97d).</summary>
    [Test]
    public void RealmsAndKpiSubtitle_AreRealmAgnostic_AndSupportClassic097d()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var kpiRealms = GetPrivateField<Label>(form, "_kpiRealms");
            var kpiRealmsSub = GetPrivateField<Label>(form, "_kpiRealmsSub");
            Assert.That(kpiRealms.Text, Is.EqualTo("0/0"));
            Assert.That(kpiRealmsSub.Text, Does.Not.Contain("Season 6.3"));
            Assert.That(form.RealmItems, Is.Empty);

            var classicSummaryJson = """
            {
              "gameName": "HenryN Mu Online",
              "version": "1.0.8",
              "database": true,
              "webGame": false,
              "maintenanceMode": false,
              "weekendBoost": false,
              "realmStatuses": [
                { "season": "097d", "name": "Classic 0.97d", "state": "ready", "onlineCount": 2 }
              ],
              "snapshots": [
                { "onlineCount": 2, "peakToday": 5, "newToday": 1, "uptimeSeconds": 120, "serverTime": "12:00", "timeZone": "Sydney" }
              ],
              "backups": [],
              "scheduledRestart": { "active": false }
            }
            """;
            using var doc = JsonDocument.Parse(classicSummaryJson);
            form.ApplySummary(doc.RootElement.Clone());

            Assert.That(kpiRealms.Text, Is.EqualTo("1/1"));
            Assert.That(kpiRealmsSub.Text, Is.EqualTo("Classic 0.97d"));
            Assert.That(form.IsRelayBannerVisible, Is.True);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    private sealed class StubHttpHandler(Func<(HttpStatusCode Status, string Body)> nextResponse) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = nextResponse();
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static HostWindowForm CreateForm(string language, out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), "hnmo-host-form-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var tray = (TrayAppContext)RuntimeHelpers.GetUninitializedObject(typeof(TrayAppContext));
        typeof(TrayAppContext).GetField("_rootDir", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, tempDir);
        typeof(TrayAppContext).GetField("<Settings>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(tray, new TraySettings { Language = language });

        var form = new HostWindowForm(tray);
        form.CreateControl();
        form.ShowInTaskbar = false;
        form.Location = new Point(-2000, -2000);
        form.Show();
        return form;
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Missing field '{fieldName}'");
        return (T)field!.GetValue(target)!;
    }

    private static IEnumerable<T> DescendantsOf<T>(Control root)
        where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (var nested in DescendantsOf<T>(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>Every label under <paramref name="root"/> is tall enough for its wrapped text and inside its parent.</summary>
    private static void AssertNoClippedLabels(Control root, string context)
    {
        foreach (var label in DescendantsOf<Label>(root))
        {
            var needed = label.GetPreferredSize(new Size(label.Width, 0)).Height;
            Assert.That(label.Height, Is.GreaterThanOrEqualTo(needed), $"Label clipped ({context}): '{label.Text}'");
            Assert.That(label.Bottom, Is.LessThanOrEqualTo(label.Parent!.ClientSize.Height), $"Label below its card ({context}): '{label.Text}'");
            Assert.That(label.Right, Is.LessThanOrEqualTo(label.Parent!.ClientSize.Width), $"Label wider than its card ({context}): '{label.Text}'");
        }

        foreach (var card in DescendantsOf<Control>(root).Where(c => c.Parent is not null && c.Parent != root.Parent))
        {
            Assert.That(card.Bottom, Is.LessThanOrEqualTo(card.Parent!.ClientSize.Height + 1), $"'{card.GetType().Name}' cut off at the bottom ({context})");
        }
    }

    private static bool IsInside(Control control, Control ancestor)
    {
        for (var c = control.Parent; c is not null; c = c.Parent)
        {
            if (ReferenceEquals(c, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            Directory.Delete(path, true);
        }
        catch (IOException)
        {
        }
    }

    private static JsonElement CreateSampleSummary(
        bool desktopReady = true,
        bool webGame = true,
        string? webGameReason = null,
        int? countdownSeconds = null,
        int? countdownMinutes = null,
        bool? hostAccountReady = null)
    {
        var countdownJson = countdownSeconds.HasValue
            ? $$"""{ "active": true, "remainingSeconds": {{countdownSeconds.Value}}, "minutes": {{countdownMinutes ?? 5}} }"""
            : """{ "active": false, "remainingSeconds": null, "minutes": 5 }""";

        var json = $$"""
        {
          "gameName": "HenryN Mu Online",
          "version": "1.0.8",
          "database": true,
          "webGame": {{(webGame ? "true" : "false")}},
          "desktopReady": {{(desktopReady ? "true" : "false")}},
          "webGameReason": {{(webGameReason is null ? "null" : $"\"{webGameReason}\"")}},
          "maintenanceMode": false,
          "weekendBoost": false,
          "realmStatuses": [
            { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 4 },
            { "season": "s9", "name": "Season 9", "state": "starting", "elapsedSeconds": 42, "onlineCount": 1 },
            { "season": "arena", "name": "Arena", "state": "off", "onlineCount": 0 }
          ],
          "snapshots": [
            { "onlineCount": 4, "peakToday": 12, "newToday": 3, "uptimeSeconds": 11520, "serverTime": "21:14", "timeZone": "Sydney" },
            { "onlineCount": 1, "peakToday": 3, "newToday": 1, "uptimeSeconds": 11520, "serverTime": "21:14", "timeZone": "Sydney" }
          ],
          "backups": [
            { "fileName": "backup-2026-12-16-090000.zip", "sizeBytes": 2097152, "createdSydney": "2026-12-16 09:00", "hasDatabaseDump": true },
            { "fileName": "backup-2026-12-15-090000.zip", "sizeBytes": 524288, "createdSydney": "2026-12-15 09:00", "hasDatabaseDump": false }
          ],
          "backupTotalBytes": 2621440,
          "hostAccountReady": {{(hostAccountReady is null ? "null" : hostAccountReady.Value ? "true" : "false")}},
          "realmSwitches": [
            { "season": "s6", "enabled": true, "canToggle": true },
            { "season": "s9", "enabled": true, "canToggle": true },
            { "season": "arena", "enabled": false, "canToggle": false, "reasonEn": "Arena needs Classic to be on. Turn on Classic 0.97d first, or turn on both Season 6.3 and Season 9, then turn on Arena again.", "reasonVi": "Arena cần Classic được bật. Hãy bật Classic 0.97d trước, hoặc bật cả Season 6.3 và Season 9, rồi bật lại Arena." }
          ],
          "scheduledRestart": {{countdownJson}}
        }
        """;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
