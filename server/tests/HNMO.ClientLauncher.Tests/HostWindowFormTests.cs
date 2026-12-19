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
/// Layout, Mock-up V2 header/banners/realms/backups, mnemonic, and EN/VI localization tests for <see cref="HostWindowForm"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public class HostWindowFormTests
{
    /// <summary>
    /// Mock-up V2 header controls (status pill, Invite friends, Operations, and overflow menu) fit on a single row
    /// without wrapping, clipping, or colliding in EN and VI.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void TopBarButtonsAndStatusBadge_FitWithoutWrappingOrClipping(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.PerformLayout();

            var inviteBtn = GetPrivateField<Button>(form, "_inviteBtn");
            var opsBtn = GetPrivateField<Button>(form, "_operationsBtn");
            var overflowBtn = GetPrivateField<Button>(form, "_overflowBtn");
            var badge = GetPrivateField<Label>(form, "_statusBadgeLabel");
            var topActions = inviteBtn.Parent!;
            var headerPanel = topActions.Parent!;

            Assert.That(inviteBtn.Top, Is.EqualTo(opsBtn.Top), "Header action buttons must stay aligned on one row");
            Assert.That(opsBtn.Top, Is.EqualTo(overflowBtn.Top), "Overflow button must stay on the header action row");
            Assert.That(inviteBtn.Right, Is.LessThan(opsBtn.Left), "Invite and Operations buttons must not overlap");
            Assert.That(opsBtn.Right, Is.LessThan(overflowBtn.Left), "Operations and overflow buttons must not overlap");
            Assert.That(overflowBtn.Right, Is.LessThanOrEqualTo(topActions.ClientSize.Width));
            Assert.That(topActions.Bottom, Is.LessThanOrEqualTo(headerPanel.ClientSize.Height));

            foreach (var btn in new[] { inviteBtn, opsBtn, overflowBtn })
            {
                var pref = btn.GetPreferredSize(Size.Empty);
                Assert.That(btn.Width, Is.GreaterThanOrEqualTo(pref.Width), $"Header button too narrow for '{btn.Text}'");
                Assert.That(btn.GetPreferredSize(new Size(btn.Width, 0)).Height, Is.LessThanOrEqualTo(btn.Height), $"Header button wrapped text: '{btn.Text}'");
            }

            var badgeTextWidth = TextRenderer.MeasureText(badge.Text, badge.Font).Width;
            Assert.That(badge.Width, Is.GreaterThanOrEqualTo(badgeTextWidth), $"Status badge too narrow for '{badge.Text}'");
            Assert.That(badge.Text, Does.Contain(language == "vi" ? "Host đang hoạt động" : "Host running"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Mock-up V2 KPI cards render title, value, and subtitle cleanly without clipping descenders,
    /// and any label containing '&amp;' disables WinForms mnemonics.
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

            var ampersandLabels = DescendantsOf<Label>(form).Where(l => l.Text.Contains('&', StringComparison.Ordinal)).ToList();
            foreach (var lbl in ampersandLabels)
            {
                Assert.That(lbl.UseMnemonic, Is.False, $"Label '{lbl.Text}' must disable UseMnemonic so '&' is preserved");
            }

            var kpiTable = GetPrivateField<TableLayoutPanel>(form, "_kpiTable");
            Assert.That(kpiTable.Controls.Count, Is.EqualTo(3));

            var pairs = new[]
            {
                (GetPrivateField<Label>(form, "_kpiOnlineTitle"), GetPrivateField<Label>(form, "_kpiOnline"), GetPrivateField<Label>(form, "_kpiOnlineSub")),
                (GetPrivateField<Label>(form, "_kpiRealmsTitle"), GetPrivateField<Label>(form, "_kpiRealms"), GetPrivateField<Label>(form, "_kpiRealmsSub")),
                (GetPrivateField<Label>(form, "_kpiBackupTitle"), GetPrivateField<Label>(form, "_kpiBackup"), GetPrivateField<Label>(form, "_kpiBackupSub")),
            };

            foreach (var (titleLbl, valueLbl, subLbl) in pairs)
            {
                var card = titleLbl.Parent!;
                var titleMeasured = TextRenderer.MeasureText(titleLbl.Text, titleLbl.Font).Height;
                var valueMeasured = TextRenderer.MeasureText(valueLbl.Text, valueLbl.Font).Height;
                var subMeasured = TextRenderer.MeasureText(subLbl.Text, subLbl.Font).Height;

                Assert.That(titleLbl.Height, Is.GreaterThanOrEqualTo(titleMeasured), $"KPI title clipped: '{titleLbl.Text}'");
                Assert.That(valueLbl.Height, Is.GreaterThanOrEqualTo(valueMeasured), $"KPI value clipped: '{valueLbl.Text}'");
                Assert.That(subLbl.Bottom, Is.LessThanOrEqualTo(card.ClientSize.Height), $"KPI subtitle clipped: '{subLbl.Text}'");
                Assert.That(subLbl.Height, Is.GreaterThanOrEqualTo(subMeasured));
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
    /// All three realm rows (Season 6.3, Season 9, Arena) render per-realm online counts, localized status text,
    /// and non-overlapping action buttons in both EN and VI.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void RealmsRows_ThreeRealmsRenderOnlineCountsWithoutClippingOrCollision(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.PerformLayout();

            Assert.That(form.RealmItems, Has.Count.EqualTo(3));
            Assert.That(form.RealmItems[0].OnlineCount, Is.EqualTo(4));
            Assert.That(form.RealmItems[1].OnlineCount, Is.EqualTo(1));

            var rowsPanel = GetPrivateField<FlowLayoutPanel>(form, "_realmsRowsPanel");
            Assert.That(rowsPanel.Controls.Count, Is.EqualTo(3));

            var rows = rowsPanel.Controls.Cast<Panel>().ToList();
            Assert.That(rows[0].Top, Is.LessThan(rows[1].Top));
            Assert.That(rows[1].Top, Is.LessThan(rows[2].Top));
            foreach (var row in rows)
            {
                var actionBtn = row.Controls.OfType<Button>().Single();
                Assert.That(actionBtn.Right, Is.LessThanOrEqualTo(row.ClientSize.Width));
                Assert.That(actionBtn.Width, Is.GreaterThanOrEqualTo(actionBtn.GetPreferredSize(Size.Empty).Width));
            }

            var allRowText = string.Join(" | ", DescendantsOf<Label>(rowsPanel).Select(l => l.Text));
            Assert.That(allRowText, Does.Contain(language == "vi" ? "Đang chạy" : "Running"));
            Assert.That(allRowText, Does.Contain("4"));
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

            var backupsPanel = GetPrivateField<FlowLayoutPanel>(form, "_backupsRowsPanel");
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
    /// Verifies DPI AutoScaleMode and responsive WorkingArea clamping across 800x600, 1024x768 @ 125% DPI,
    /// and 1280x720 @ 150% DPI without horizontal column overlap or header/VI button clipping.
    /// </summary>
    [Test]
    public void HostWindow_Fits800x600_1024x768_And_1280x720DpiScalesWithoutClippingOrOverlap()
    {
        var viewports = new (int Width, int Height, float Scale)[]
        {
            (800, 560, 1.00F),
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
                form.PerformLayout();

                Assert.That(form.Width, Is.LessThanOrEqualTo(waW), $"HostWindowForm exceeded width {waW} at {scale:P0} DPI");
                Assert.That(form.Height, Is.LessThanOrEqualTo(waH), $"HostWindowForm exceeded height {waH} at {scale:P0} DPI");
                Assert.That(form.MinimumSize.Width, Is.LessThanOrEqualTo(waW));
                Assert.That(form.MinimumSize.Height, Is.LessThanOrEqualTo(waH));

                var inviteBtn = GetPrivateField<Button>(form, "_inviteBtn");
                var opsBtn = GetPrivateField<Button>(form, "_operationsBtn");
                var overflowBtn = GetPrivateField<Button>(form, "_overflowBtn");
                Assert.That(inviteBtn.Top, Is.EqualTo(opsBtn.Top));
                Assert.That(opsBtn.Top, Is.EqualTo(overflowBtn.Top));
                Assert.That(inviteBtn.Right, Is.LessThan(opsBtn.Left));
                Assert.That(opsBtn.Right, Is.LessThan(overflowBtn.Left));

                var grid = GetPrivateField<TableLayoutPanel>(form, "_contentGrid");
                var leftCol = grid.GetControlFromPosition(0, 0)!;
                var rightCol = grid.GetControlFromPosition(1, 0)!;
                Assert.That(leftCol.Right, Is.LessThanOrEqualTo(rightCol.Left), $"Two columns overlapped at {waW}x{waH} ({scale:P0})");

                var opsSchedBtn = GetPrivateField<Button>(form, "_opsScheduleBtn");
                Assert.That(opsSchedBtn.Right, Is.LessThanOrEqualTo(opsSchedBtn.Parent!.ClientSize.Width));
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
        var creditLabel = DescendantsOf<Label>(form).FirstOrDefault(l => l.Text == expectedInitial);
        Assert.That(creditLabel, Is.Not.Null, $"HostWindowForm footer must show '{expectedInitial}'");
        Assert.That(creditLabel!.UseMnemonic, Is.False);
        Assert.That(creditLabel.Visible, Is.True);

        var measured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
        Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(measured.Width));
        Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(measured.Height));

        var bodyScrollPanel = GetPrivateField<Panel>(form, "_bodyScrollPanel");
        var headerPanel = GetPrivateField<Panel>(form, "_headerPanel");
        var footerBar = creditLabel.Parent!;
        Assert.That(footerBar.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height));
        Assert.That(footerBar.Bounds.IntersectsWith(bodyScrollPanel.Bounds), Is.False, "Footer must not overlap body scroll panel");
        Assert.That(footerBar.Bounds.IntersectsWith(headerPanel.Bounds), Is.False, "Footer must not overlap header panel");

        form.SetLanguage(language == "vi" ? "en" : "vi");
        form.PerformLayout();

        var expectedSwitched = language == "vi" ? expectedEn : expectedVi;
        Assert.That(creditLabel.Text, Is.EqualTo(expectedSwitched));
        var switchedMeasured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
        Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(switchedMeasured.Width));
        Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(switchedMeasured.Height));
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
        int? countdownMinutes = null)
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
          "scheduledRestart": {{countdownJson}}
        }
        """;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
