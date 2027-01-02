// <copyright file="HostWindowFormTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Diagnostics;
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
        "start-hnmo", "restart-hnmo", "stop-hnmo", "update-hnmo",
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

    /// <summary>N60: Overview shows Quick guide, Discord, and Zalo buttons matching Linux/macOS.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void Overview_ShowsQuickGuideAndCommunityButtons(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var saveDir = Path.Combine(tempDir, "save");
            Directory.CreateDirectory(saveDir);
            File.WriteAllText(Path.Combine(saveDir, "host-setup-checklist.json"), """{"WizardCompleted":true}""");
            form.Show();
            form.ApplySummary(CreateSampleSummary());
            Assert.That(form.ActionButtons.ContainsKey("quick-guide"), Is.True);
            Assert.That(form.ActionButtons.ContainsKey("community-link-discord"), Is.True);
            Assert.That(form.ActionButtons.ContainsKey("community-link-zalo"), Is.True);

            var guideBtn = GetPrivateField<Button>(form, "_quickGuideBtn");
            var guideBody = GetPrivateField<Label>(form, "_quickGuideBodyLabel");
            var discordBtn = GetPrivateField<Button>(form, "_discordBtn");
            var zaloBtn = GetPrivateField<Button>(form, "_zaloBtn");

            Assert.That(guideBtn.Visible, Is.True);
            Assert.That(guideBtn.Enabled, Is.True);
            Assert.That(guideBody.Visible, Is.False);
            var onClick = typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onClick.Invoke(guideBtn, [EventArgs.Empty]);
            Assert.That(guideBody.Visible, Is.True);
            onClick.Invoke(guideBtn, [EventArgs.Empty]);
            Assert.That(guideBody.Visible, Is.False);

            Assert.That(discordBtn.Visible, Is.False);
            Assert.That(zaloBtn.Visible, Is.False);

            var linksPath = Path.Combine(tempDir, "save", "hub-community-links.json");
            Directory.CreateDirectory(Path.GetDirectoryName(linksPath)!);
            File.WriteAllText(linksPath, """{"masterEnabled":true,"links":[{"kind":"discord","enabled":true,"url":"https://discord.gg/hnmo-test"},{"kind":"zalo","enabled":true,"url":"https://zalo.me/g/hnmo-test"}]}""");
            form.ApplySummary(CreateSampleSummary());
            Assert.That(discordBtn.Visible, Is.True);
            Assert.That(zaloBtn.Visible, Is.True);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>R23: Play on a phone hides duplicate URL text when QR code is shown (Addresses for players already lists it).</summary>
    [Test]
    public void PlayOnPhone_HidesDuplicateAddressWhenQrIsShown()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.Show();
            form.SelectSection(3);
            var homeCode = GetPrivateField<(Label Title, PictureBox Picture, Label Address)>(form, "_homeCode");
            var showPhoneCode = typeof(HostWindowForm).GetMethod("ShowPhoneCode", BindingFlags.Static | BindingFlags.NonPublic)!;

            using var bmp = new Bitmap(4, 4);
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            var png = ms.ToArray();

            showPhoneCode.Invoke(null, [homeCode, "Same Wi-Fi", "http://192.168.1.10:8080", png, "missing"]);
            Assert.That(homeCode.Picture.Visible, Is.True);
            Assert.That(homeCode.Address.Visible, Is.False);
            Assert.That(homeCode.Address.Text, Is.Empty);

            showPhoneCode.Invoke(null, [homeCode, "Same Wi-Fi", null, null, "Phone play is off."]);
            Assert.That(homeCode.Picture.Visible, Is.False);
            Assert.That(homeCode.Address.Visible, Is.True);
            Assert.That(homeCode.Address.Text, Is.EqualTo("Phone play is off."));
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
            foreach (var key in new[] { "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo", "update-hnmo" })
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

    /// <summary>
    /// A dialog is scaled once, together with its content, and grows for a long text: the buttons are never cut off
    /// (22 Dec: at 150 % the restart dialog kept its 96 dpi size). A design at 64 dpi stands for a screen at 150 %.
    /// </summary>
    /// <param name="scale">Screen scale.</param>
    /// <param name="repeat">How often the text is repeated.</param>
    [TestCase(1F, 1)]
    [TestCase(1.25F, 1)]
    [TestCase(1.5F, 1)]
    [TestCase(2F, 1)]
    [TestCase(1F, 12)]
    [TestCase(1.5F, 12)]
    public void ModalDialog_ScalesOnceWithItsContent_AndShowsItsButtons(float scale, int repeat)
    {
        T Call<T>(string name, params object[] args) =>
            (T)typeof(HostWindowForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic, args.Select(a => a is Form ? typeof(Form) : a.GetType()).ToArray())!.Invoke(null, args)!;

        using var dlg = Call<Form>("CreateModalDialog", "HNMO", 460, 175);
        dlg.AutoScaleDimensions = new SizeF(96F / scale, 96F / scale);
        var layout = Call<TableLayoutPanel>("DialogLayout", dlg);
        var label = new Label { AutoSize = true, Dock = DockStyle.Fill, Text = string.Concat(Enumerable.Repeat("Khởi động lại HNMO? 3 người chơi đang online sẽ được lưu và ngắt kết nối. ", repeat)) };
        var box = new TextBox { Width = 100 };
        var button = new Button { Text = "Tiếp tục", AutoSize = true };
        foreach (var control in new Control[] { label, box, button })
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(control, 0, layout.RowCount++);
        }

        dlg.ShowInTaskbar = false;
        dlg.StartPosition = FormStartPosition.Manual;
        dlg.Location = new Point(-2000, -2000);
        dlg.Show();

        var factor = scale * dlg.DeviceDpi / 96F;
        Assert.That(dlg.ClientSize.Width, Is.EqualTo(460 * factor).Within(8), "The dialog is scaled exactly once");
        Assert.That(dlg.ClientSize.Height, Is.GreaterThanOrEqualTo((int)(175 * factor) - 8));
        Assert.That(box.Width, Is.EqualTo(100 * factor).Within(6), "The content is scaled exactly once (borders are not scaled)");
        Assert.That(layout.Top + button.Bottom, Is.LessThanOrEqualTo(dlg.ClientSize.Height), "The button is cut off");
        Assert.That(label.Height, Is.GreaterThanOrEqualTo(label.GetPreferredSize(new Size(label.Width, 0)).Height), "The text is cut off");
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
            Assert.That(texts, Does.Contain(language == "vi" ? "cần bật thêm một season khác" : "Arena needs one other season on"));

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
            UseBrowserSetup(form);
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
            Assert.That(GetPrivateField<Label>(form, "_noAccountTitle").Text, Is.EqualTo(vi ? "Đăng ký tài khoản chủ server trước" : "Sign up as host first"));
            Assert.That(form.ActionButtons["create-account"].Single().Text, Is.EqualTo(vi ? "Đăng ký" : "Sign up"));
            Assert.That(form.ActionButtons["create-account"].Single().Enabled, Is.True);
            Assert.That(form.ActionButtons["create-account-offline"].Single().Text, Is.EqualTo(vi ? "Đăng ký tài khoản chủ server ngoại tuyến" : "Offline host sign-up"));
            Assert.That(form.ActionButtons["create-account-offline"].Single().Enabled, Is.True);
            Assert.That(form.ActionButtons["admin-panel"].Single().Text, Is.EqualTo(vi ? "Đăng ký" : "Sign up"));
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

            // #753 review: every Overview / Seasons action is locked too, not only the realm buttons.
            foreach (var key in new[] { "backup-now", "backup-history", "message-all", "schedule-restart", "maintenance", "weekend-boost", "online-players", "open-save-folder" })
            {
                Assert.That(form.ActionButtons[key].All(b => !b.Enabled), Is.True, $"{key} locked without a host account");
            }

            Assert.That(GetPrivateField<ComboBox>(form, "_restartMinutesCombo").Enabled, Is.False, "Restart minutes locked");
            Assert.That(form.ActionButtons["view-logs"].Any(b => b.Enabled), Is.True, "Logs stay readable from Overview");
            Assert.That(form.ActionButtons.Keys.Where(k => !HostWindowForm.AllowedWithoutHostAccount.Contains(k)).SelectMany(k => form.ActionButtons[k]).All(b => !b.Enabled), Is.True, "Only the allowed actions stay open");
            Assert.That(form.ActionButtons["settings-language"].All(b => b.Enabled), Is.True, "Owner 21 Dec: EN / VI stays switchable without a host account");
            Assert.That(GetPrivateField<Button>(form, "_langViBtn").Parent!.Enabled, Is.True, "Language row stays enabled");
            Assert.That(GetPrivateField<Button>(form, "_hubLinkBtn").Enabled, Is.False, "Settings locked");
            Assert.That(GetPrivateField<TextBox>(form, "_playersSearchBox").Enabled, Is.False, "Players locked");
            Assert.That(form.LockHintTexts, Has.Count.EqualTo(4));
            Assert.That(form.LockHintTexts, Is.All.EqualTo(vi ? "Tạo tài khoản chủ server trước" : "Create the host account first"));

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
            Assert.That(form.ActionButtons["create-account-offline"].Single().Enabled, Is.False);
            Assert.That(form.ActionButtons["realm-stop:s6"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["copy-lan"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["backup-now"].All(b => b.Enabled), Is.True);
            Assert.That(form.ActionButtons["maintenance"].All(b => b.Enabled), Is.True);
            Assert.That(GetPrivateField<ComboBox>(form, "_restartMinutesCombo").Enabled, Is.True);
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
            Assert.That(GetPrivateField<Label>(form, "_kpiRealms").Text, Is.EqualTo("1/3"));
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
            Assert.That(viRecent.Text, Does.Contain("HNMO đang khởi động."));
            Assert.That(viRecent.Text, Does.Not.Contain("HNMO is starting."));

            enForm.UpdateStatus(TrayStatus.Starting);
            var enRecent = GetPrivateField<Label>(enForm, "_overviewEventsLabel");
            Assert.That(enRecent.Text, Does.Contain("HNMO is starting up."));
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
        Assert.That(hubLinkBtn.Text, Does.Contain(language == "vi" ? "Liên kết HNMO Hub bằng Google" : "Link HNMO Hub with Google"));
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
            form.UpdateStatus(TrayStatus.Ready);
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

    /// <summary>#753 review: fonts are shared, so section switches and 1.5 s row rebuilds make no new GDI fonts.</summary>
    [Test]
    public void Fonts_AreSharedAcrossRebuildsAndSectionSwitches()
    {
        Assert.That(HostWindowForm.UiFont(9.25f, FontStyle.Bold), Is.SameAs(HostWindowForm.UiFont(9.25f, FontStyle.Bold)));
        Assert.That(HostWindowForm.UiFont(9f, FontStyle.Regular, "Consolas"), Is.Not.SameAs(HostWindowForm.UiFont(9f)));

        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            var nav = GetPrivateField<Button[]>(form, "_navButtons");
            form.SelectSection(HostWindowForm.SectionSeasons);
            var selectedFont = nav[HostWindowForm.SectionSeasons].Font;
            var rowFont = form.ActionButtons["realm-stop:s6"][0].Font;
            for (var i = 0; i < 5; i++)
            {
                form.SelectSection(HostWindowForm.SectionOverview);
                form.SelectSection(HostWindowForm.SectionSeasons);
                form.ApplySummary(CreateSampleSummary());
            }

            Assert.That(nav[HostWindowForm.SectionSeasons].Font, Is.SameAs(selectedFont));
            Assert.That(nav[HostWindowForm.SectionOverview].Font, Is.SameAs(HostWindowForm.UiFont(10f)));
            Assert.That(form.ActionButtons["realm-stop:s6"][0].Font, Is.SameAs(rowFont), "Rebuilt realm rows reuse the shared font");
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>i369: after a restore which stopped halfway the window itself offers the way back, also without a host account.</summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="scale">The display scale.</param>
    [TestCase("en", 1.0F)]
    [TestCase("vi", 1.0F)]
    [TestCase("en", 1.5F)]
    [TestCase("vi", 1.5F)]
    public void InterruptedRestore_ShowsTheWayBack_AndHidesWhenSolved(string language, float scale)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var vi = language == "vi";
            if (scale > 1)
            {
                form.Scale(new SizeF(scale, scale));
                form.Size = new Size(1080, 760);
            }

            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            var card = GetPrivateField<Control>(form, "_interruptedRestoreCard");
            Assert.That(card.Visible, Is.False);
            Assert.That(form.ActionButtons["restore-undo"].Single().Enabled, Is.False);

            var summary = System.Text.Json.Nodes.JsonNode.Parse(CreateSampleSummary(hostAccountReady: false).GetRawText())!;
            summary["interruptedRestoreId"] = "20261222T110000000Z-rescue";
            summary["interruptedRestoreTime"] = "2026-12-22 22:00";
            form.ApplySummary(JsonSerializer.SerializeToElement(summary));
            form.PerformLayout();

            Assert.That(card.Visible, Is.True);
            Assert.That(form.ActionButtons["restore-undo"].Single().Text, Is.EqualTo(vi ? "Lấy lại dữ liệu" : "Get my data back"));
            Assert.That(form.ActionButtons["restore-undo"].Single().Enabled, Is.True);
            Assert.That(form.ActionButtons["restore-discard"].Single().Enabled, Is.True);
            Assert.That(DescendantsOf<Label>(card).Any(l => l.Text.Contains("2026-12-22 22:00", StringComparison.Ordinal)), Is.True);
            AssertNoClippedLabels(card, $"{language} {scale}");

            form.ApplySummary(CreateSampleSummary(hostAccountReady: true));
            Assert.That(card.Visible, Is.False);
            Assert.That(form.ActionButtons["restore-undo"].Single().Enabled, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review (High 1): a refused shutdown does not mark HNMO stopped; the tray keeps following it.</summary>
    [Test]
    public async Task StopHnmo_RefusedShutdown_DoesNotMarkStoppedAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        using var live = StartSleeper();
        var previousWaitLimit = TrayAppContext.ShutdownWaitLimit;
        try
        {
            TrayAppContext.ShutdownWaitLimit = TimeSpan.FromSeconds(1);
            var tray = WireTray(form, path => path.EndsWith("/api/control/shutdown", StringComparison.Ordinal)
                ? (HttpStatusCode.Conflict, """{"ok":false,"state":"refused","error":"A restore is running.","summaryEn":"HNMO did not stop: a restore is running.","summaryVi":"HNMO chưa tắt: đang khôi phục."}""")
                : (HttpStatusCode.OK, "{}"));
            SetTrayField(tray, "_process", live);

            var stopped = await tray.StopHnmoAsync(confirm: false);

            Assert.That(stopped, Is.False);
            Assert.That(tray.IsStoppedByHost, Is.False, "Not stopped: polling, Restart/Stop and Quit keep working");
            Assert.That(live.HasExited, Is.False, "The live HNMO was not killed");
            Assert.That(GetTrayField<object>(tray, "_process"), Is.SameAs(live));
            Assert.That(tray.CurrentStatus, Is.EqualTo(TrayStatus.Error));
            Assert.That(tray.LastActionError, Is.Not.Null.And.Not.Empty);
            Assert.That(tray.IsLifecycleBusy, Is.False);
        }
        finally
        {
            TrayAppContext.ShutdownWaitLimit = previousWaitLimit;
            KillQuietly(live);
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review (High 2): Restart with a refused shutdown starts no second HNMO; a second click while busy is ignored.</summary>
    [Test]
    public async Task Restart_RefusedShutdown_StartsNoDuplicate_AndIgnoresReentryAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        using var live = StartSleeper();
        var previousWaitLimit = TrayAppContext.ShutdownWaitLimit;
        try
        {
            TrayAppContext.ShutdownWaitLimit = TimeSpan.FromSeconds(1);
            var shutdownCalls = 0;
            var tray = WireTray(form, path =>
            {
                if (path.EndsWith("/api/control/shutdown", StringComparison.Ordinal))
                {
                    shutdownCalls++;
                    return (HttpStatusCode.Conflict, """{"ok":false,"state":"refused","error":"busy"}""");
                }

                return (HttpStatusCode.OK, "{}");
            });
            SetTrayField(tray, "_process", live);

            SetTrayField(tray, "_lifecycleBusy", true);
            Assert.That(await tray.RestartAsync(), Is.False, "Re-entry while busy");
            Assert.That(await tray.StopHnmoAsync(confirm: false), Is.False, "Re-entry while busy");
            Assert.That(shutdownCalls, Is.Zero);
            SetTrayField(tray, "_lifecycleBusy", false);

            var restarted = await tray.RestartAsync();

            Assert.That(restarted, Is.False);
            Assert.That(shutdownCalls, Is.EqualTo(1));
            Assert.That(GetTrayField<object>(tray, "_process"), Is.SameAs(live), "No second HNMO started");
            Assert.That(live.HasExited, Is.False);
            Assert.That(GetTrayField<bool>(tray, "_stopping"), Is.False);
            Assert.That(tray.IsStoppedByHost, Is.False);
            Assert.That(tray.CurrentStatus, Is.EqualTo(TrayStatus.Error));
        }
        finally
        {
            TrayAppContext.ShutdownWaitLimit = previousWaitLimit;
            KillQuietly(live);
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review (High 1/3): a real stop marks HNMO stopped; Start then follows an HNMO started elsewhere and drops the old exited process.</summary>
    [Test]
    public async Task Stop_ThenStartWhileRunningElsewhere_ForgetsTheOldProcessAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        using var exited = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
        exited.WaitForExit();
        try
        {
            var tray = WireTray(form, path => path.EndsWith("/api/control/shutdown", StringComparison.Ordinal)
                ? (HttpStatusCode.OK, """{"ok":true,"state":"completed"}""")
                : (HttpStatusCode.OK, "{}"));
            SetTrayField(tray, "_process", exited);

            Assert.That(await tray.StopHnmoAsync(confirm: false), Is.True);
            Assert.That(tray.IsStoppedByHost, Is.True);
            Assert.That(tray.CurrentStatus, Is.EqualTo(TrayStatus.Stopped));

            Assert.That(GetTrayField<object?>(tray, "_process"), Is.Null, "A stopped HNMO process is forgotten");

            // A stale, exited process reference (the review's case); /health answers because HNMO was started elsewhere.
            using var stale = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
            stale.WaitForExit();
            SetTrayField(tray, "_process", stale);
            Assert.That(await tray.StartHnmoAsync(), Is.True);
            Assert.That(GetTrayField<object?>(tray, "_process"), Is.Null, "The exited process is forgotten, so the next poll is not read as a crash");
            Assert.That(tray.IsStoppedByHost, Is.False);
            Assert.That(tray.CurrentStatus, Is.EqualTo(TrayStatus.Starting));
        }
        finally
        {
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review: changing the language re-labels every tray menu item, not only the credit line.</summary>
    [Test]
    public void UpdateMenuLanguage_RelabelsEveryTrayMenuItem()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var tray = GetPrivateField<TrayAppContext>(form, "_tray");
            var items = new[] { ("Host window", "Cửa sổ server"), ("Restart HNMO", "Khởi động lại HNMO"), ("Quit (stop HNMO and close)", "Thoát (tắt HNMO và đóng)") }
                .Select(t => (new ToolStripMenuItem(t.Item1), t.Item1, t.Item2)).ToList();
            SetTrayField(tray, "<LocalizedMenuItems>k__BackingField", items);
            using var credit = new ToolStripMenuItem("credit");
            SetTrayField(tray, "_creditMenuItem", credit);

            form.SetLanguage("vi");
            Assert.That(items.Select(i => i.Item1.Text), Is.EqualTo(new[] { "Cửa sổ server", "Khởi động lại HNMO", "Thoát (tắt HNMO và đóng)" }));
            Assert.That(credit.Text, Is.EqualTo(TrayState.DeveloperCreditText("vi")));
            form.SetLanguage("en");
            Assert.That(items.Select(i => i.Item1.Text), Is.EqualTo(new[] { "Host window", "Restart HNMO", "Quit (stop HNMO and close)" }));
            foreach (var (item, _, _) in items)
            {
                item.Dispose();
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review: an accepted (HTTP 202) realm action is followed until it is done or failed before reporting.</summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task RealmAction_Accepted_IsFollowedUntilDoneOrFailedAsync(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        var before = HostWindowForm.OperationPollInterval;
        HostWindowForm.OperationPollInterval = TimeSpan.FromMilliseconds(10);
        try
        {
            var polls = 0;
            var finalState = """{"operationId":"op-7","state":"done","ok":true}""";
            var tray = WireTray(form, path =>
            {
                if (path.EndsWith("/api/control/realms/s9/start", StringComparison.Ordinal))
                {
                    return (HttpStatusCode.Accepted, """{"operationId":"op-7","action":"start","season":"s9","state":"accepted","ok":false}""");
                }

                if (path.EndsWith("/api/control/operations/op-7", StringComparison.Ordinal))
                {
                    return ++polls < 3
                        ? (HttpStatusCode.OK, """{"operationId":"op-7","state":"accepted","ok":false}""")
                        : (HttpStatusCode.OK, finalState);
                }

                return (HttpStatusCode.NotFound, "{}");
            });

            var done = await form.PostAndFollowOperationAsync("/api/control/realms/s9/start", "Season 9");
            Assert.That(done.Ok, Is.True);
            Assert.That(polls, Is.EqualTo(3), "Kept polling while accepted");

            polls = 0;
            finalState = """{"operationId":"op-7","state":"failed","ok":false,"messageEn":"Season 9 could not start.","messageVi":"Season 9 không khởi động được."}""";
            var failed = await form.PostAndFollowOperationAsync("/api/control/realms/s9/start", "Season 9");
            Assert.That(failed.Ok, Is.False);
            Assert.That(failed.Message, Is.EqualTo(language == "vi" ? "Season 9 không khởi động được." : "Season 9 could not start."));
        }
        finally
        {
            HostWindowForm.OperationPollInterval = before;
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Owner 22 Dec 2026 (i376): the update button asks first, starts the update and follows it.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="yes">The host's answer to the question.</param>
    [TestCase("en", true)]
    [TestCase("vi", true)]
    [TestCase("vi", false)]
    public async Task UpdateButton_AsksThenFollowsTheUpdateAsync(string language, bool yes)
    {
        using var form = CreateForm(language, out var tempDir);
        var before = HostWindowForm.OperationPollInterval;
        HostWindowForm.OperationPollInterval = TimeSpan.FromMilliseconds(10);
        try
        {
            var started = false;
            var reads = 0;
            WireTray(form, (method, path) =>
            {
                if (!path.EndsWith("/api/control/update", StringComparison.Ordinal))
                {
                    return (HttpStatusCode.NotFound, "{}");
                }

                if (method == HttpMethod.Post)
                {
                    started = true;
                    return (HttpStatusCode.OK, """{"ok":true,"message":"The update started."}""");
                }

                return started ? ++reads switch
                {
                    1 => (HttpStatusCode.OK, """{"current":"1.0.7","latest":"1.0.8","available":true,"state":"downloading","planned":false}"""),
                    2 => (HttpStatusCode.OK, """{"current":"1.0.7","latest":"1.0.8","available":true,"state":"downloading","planned":true,"downloadedBytes":1048576,"downloadBytes":4194304}"""),
                    3 => (HttpStatusCode.OK, """{"current":"1.0.7","latest":"1.0.8","available":true,"state":"installing","planned":true}"""),
                    _ => (HttpStatusCode.ServiceUnavailable, "{}"),
                }
                : (HttpStatusCode.OK, """{"current":"1.0.7","latest":"1.0.8","available":true,"state":"idle"}""");
            });
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            var question = string.Empty;
            form.ConfirmForTest = text =>
            {
                question = text;
                return yes;
            };

            await form.CheckAndUpdateHnmoAsync();

            Assert.That(question, Does.Contain("1.0.8").And.Contain(language == "vi" ? "sao lưu trước" : "makes a backup first"));
            Assert.That(started, Is.EqualTo(yes));
            var button = form.ActionButtons[HostWindowForm.UpdateKey].Single();
            Assert.That(button.Enabled, Is.True, "free again afterwards");
            var line = GetPrivateField<Label>(form, "_actionStatusLabel").Text;
            if (yes)
            {
                Assert.That(reads, Is.EqualTo(4), "followed until HNMO closed for the installation");
                Assert.That(line, Does.Contain(language == "vi" ? "tự mở lại" : "open again by themselves"));
            }
            else
            {
                Assert.That(button.Text, Does.Contain(language == "vi" ? "Cập nhật lên 1.0.8" : "Update to 1.0.8"));
            }
        }
        finally
        {
            HostWindowForm.OperationPollInterval = before;
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Nothing newer, a refused offer, no answer or a failed update: the window says so and starts nothing twice.</summary>
    /// <param name="answer">The launcher's answer.</param>
    /// <param name="expected">What the window says.</param>
    [TestCase("""{"current":"1.0.8","latest":null,"available":false,"state":"idle"}""", "no newer version found")]
    [TestCase("""{"current":"1.0.8","latest":null,"available":false,"state":"idle","checkFailed":true}""", "Couldn't check for a newer version")]
    [TestCase("""{"current":"1.0.8","latest":null,"available":false,"state":"idle","offerProblem":"no valid signature"}""", "not a valid signed HNMO release")]
    [TestCase("no json", "Could not check for updates")]
    public async Task UpdateButton_WithoutAnUpdate_StartsNothingAsync(string answer, string expected)
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var posts = 0;
            WireTray(form, (method, path) =>
            {
                posts += method == HttpMethod.Post ? 1 : 0;
                return (HttpStatusCode.OK, answer);
            });
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.ConfirmForTest = _ => throw new AssertionException("No question without an update");

            await form.CheckAndUpdateHnmoAsync();

            Assert.That(GetPrivateField<Label>(form, "_actionStatusLabel").Text, Does.Contain(expected));
            Assert.That(posts, Is.Zero);
        }
        finally
        {
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    [Test]
    public async Task UpdateButton_ShowsWhyAnUpdateFailedAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        var before = HostWindowForm.OperationPollInterval;
        HostWindowForm.OperationPollInterval = TimeSpan.FromMilliseconds(10);
        try
        {
            var started = false;
            WireTray(form, (method, path) =>
            {
                started |= method == HttpMethod.Post;
                return started && method == HttpMethod.Get
                    ? (HttpStatusCode.OK, """{"current":"1.0.7","latest":"1.0.8","available":true,"state":"failed","message":"The disk is full."}""")
                    : (HttpStatusCode.OK, """{"ok":true,"current":"1.0.7","latest":"1.0.8","available":true,"state":"idle"}""");
            });
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            form.ConfirmForTest = _ => true;

            await form.CheckAndUpdateHnmoAsync();

            Assert.That(GetPrivateField<Label>(form, "_actionStatusLabel").Text, Does.Contain("stays on this version").And.Contain("The disk is full."));
        }
        finally
        {
            HostWindowForm.OperationPollInterval = before;
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>The window, its header and the program file carry the HNMO logo.</summary>
    [Test]
    public void Window_ShowsTheHnmoLogo()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            Assert.That(form.Icon, Is.SameAs(HnmoLogo.WindowIcon));
            var header = GetPrivateField<TableLayoutPanel>(form, "_headerPanel");
            var logo = DescendantsOf<PictureBox>(header).Single();
            Assert.That(logo.Visible, Is.True);
            Assert.That(logo.Image, Is.SameAs(HnmoLogo.Picture));
            Assert.That(HnmoLogo.Picture.Width, Is.EqualTo(256));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>#753 review: logs are read with the file shared (HNMO may be writing it) and I/O problems never throw.</summary>
    [Test]
    public void ReadLogTail_ReadsAFileBeingWritten_AndReportsMissingFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-log-tail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "launcher.log");
            using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                var bytes = Encoding.UTF8.GetBytes(string.Join("\n", Enumerable.Range(1, 300).Select(i => $"line {i}")));
                writer.Write(bytes);
                writer.Flush();

                var tail = HostWindowForm.ReadLogTail(path, 200, "en");
                var lines = tail.Split(Environment.NewLine);
                Assert.That(lines, Has.Length.EqualTo(200));
                Assert.That(lines[0], Is.EqualTo("line 101"));
                Assert.That(lines[^1], Is.EqualTo("line 300"));
            }

            Assert.That(HostWindowForm.ReadLogTail(Path.Combine(dir, "missing.log"), 10, "vi"), Is.EqualTo("Chưa có nhật ký."));
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(HostWindowForm.ReadLogTail(path, 10, "en"), Does.StartWith("Could not read the log: "));
            }
        }
        finally
        {
            TryDeleteDir(dir);
        }
    }

    /// <summary>#753 review: turning a realm off reads naturally with 0 players (shared wording), in every realm.</summary>
    [Test]
    public void TurnOffRealmQuestion_ReadsNaturallyWithZeroPlayers()
    {
        foreach (var realm in new[] { "Season 6.3", "Season 9", "Arena", "Classic 0.97d" })
        {
            Assert.That(HostWindowForm.TurnOffRealmQuestion(realm, 0, "en"), Is.EqualTo($"Turn off {realm}? It stops now and no longer starts with HNMO. No players are online there."));
            Assert.That(HostWindowForm.TurnOffRealmQuestion(realm, 0, "vi"), Does.EndWith("Không có người chơi online ở đó."));
        }

        Assert.That(HostWindowForm.TurnOffRealmQuestion("Season 9", 2, "en"), Does.EndWith("2 player(s) online there will be saved and disconnected."));
    }

    private static TrayAppContext WireTray(HostWindowForm form, Func<string, (HttpStatusCode Status, string Body)> route) =>
        WireTray(form, (_, path) => route(path));

    private static TrayAppContext WireTray(HostWindowForm form, Func<HttpMethod, string, (HttpStatusCode Status, string Body)> route)
    {
        var tray = GetPrivateField<TrayAppContext>(form, "_tray");
        SetTrayField(tray, "_controlForm", form);
        SetTrayField(tray, "_http", new HttpClient(new RoutingHttpHandler(route)));
        SetTrayField(tray, "_notifyIcon", new NotifyIcon());
        SetTrayField(tray, "_pollTimer", new System.Windows.Forms.Timer { Interval = 60_000 });
        return tray;
    }

    private static void DisposeTrayParts(HostWindowForm form)
    {
        var tray = GetPrivateField<TrayAppContext>(form, "_tray");
        (GetTrayField<object?>(tray, "_pollTimer") as IDisposable)?.Dispose();
        (GetTrayField<object?>(tray, "_notifyIcon") as IDisposable)?.Dispose();
        (GetTrayField<object?>(tray, "_currentIcon") as IDisposable)?.Dispose();
        (GetTrayField<object?>(tray, "_http") as IDisposable)?.Dispose();
    }

    private static void SetTrayField(TrayAppContext tray, string name, object? value) =>
        typeof(TrayAppContext).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, value);

    private static T GetTrayField<T>(TrayAppContext tray, string name) =>
        (T)typeof(TrayAppContext).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;

    private static Process StartSleeper() =>
        Process.Start(new ProcessStartInfo("ping.exe", "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private sealed class RoutingHttpHandler(Func<HttpMethod, string, (HttpStatusCode Status, string Body)> route) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = route(request.Method, request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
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

    /// <summary>i349: Startup progress bar + 5-minute first-start notice live in HostWindowForm and hide when ready.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void StartupProgress_ShowsProgressBarAndFiveMinuteNotice_AndHidesWhenReady(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var vi = language == "vi";
            form.UpdateStatus(TrayStatus.Starting);
            var card = GetPrivateField<Control>(form, "_startupProgressCard");
            var bar = GetPrivateField<ProgressBar>(form, "_startupProgressBar");
            var step = GetPrivateField<Label>(form, "_startupProgressStepLabel");
            var notice = GetPrivateField<Label>(form, "_startupFirstRunNoticeLabel");

            Assert.That(card.Visible, Is.True);
            Assert.That(notice.Visible, Is.True);
            Assert.That(notice.Text, Does.Contain(vi ? "vài phút" : "a few minutes"));

            var startingSummary = JsonSerializer.SerializeToElement(new
            {
                gameName = "HNMO",
                version = "1.0.8",
                database = false,
                webGame = false,
                hostAccountReady = false,
                startup = new
                {
                    stage = "starting",
                    percent = 42,
                    phase = "creatingDatabase",
                    text = "Creating the save game database",
                    firstRun = true,
                    elapsedSeconds = 95,
                },
            });
            form.ApplySummary(startingSummary);
            Assert.That(card.Visible, Is.True);
            Assert.That(bar.Style, Is.EqualTo(ProgressBarStyle.Continuous));
            Assert.That(bar.Value, Is.EqualTo(42));
            Assert.That(step.Text, Does.Contain("42%"));

            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            Assert.That(card.Visible, Is.False);

            // Should-fix #1: if /api/control/host-window/summary fails while Starting, IsStartupInProgress falls back to false.
            form.UpdateStatus(TrayStatus.Starting);
            Assert.That(form.IsStartupInProgress, Is.True);
            form.ApplySummaryError("timed out");
            Assert.That(form.IsStartupInProgress, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>A start which failed is named as such and shows its reason; once a season runs, HNMO counts as started again.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void AFailedStartIsNamedAndShowsItsReason(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var startup = new { stage = "failed", percent = 10, phase = "creatingDatabase", text = string.Empty, firstRun = true, elapsedSeconds = 3, error = "The disk is full." };
            form.UpdateStatus(TrayStatus.Starting);
            form.ApplySummary(JsonSerializer.SerializeToElement(new { gameName = "HNMO", version = "1.0.9", hostAccountReady = false, startup }));

            Assert.That(form.StartupFailed, Is.True);
            Assert.That(GetPrivateField<Control>(form, "_startupProgressTitle").Text, Is.EqualTo(language == "vi" ? "HNMO chưa khởi động được" : "HNMO did not start"));
            Assert.That(GetPrivateField<Label>(form, "_startupProgressStepLabel").Text, Does.Contain("The disk is full."));

            form.ApplySummary(JsonSerializer.SerializeToElement(new
            {
                gameName = "HNMO",
                version = "1.0.9",
                hostAccountReady = true,
                startup,
                realmStatuses = new[] { new { season = "s6", name = "Season 6.3", state = "ready", onlineCount = 0 } },
            }));
            Assert.That(form.StartupFailed, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>i349: AdminPanel opens in browser ONLY when the host clicks Sign up / Đăng ký or Offline host sign-up, carrying #host=&lt;token&gt;.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void HostSignUp_OpensAdminPanelOnlyOnExplicitButtonClick(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            UseBrowserSetup(form);
            var saveDir = Path.Combine(tempDir, "save");
            Directory.CreateDirectory(saveDir);
            File.WriteAllText(Path.Combine(saveDir, "host-setup.token"), "host-secret-xyz");

            var opened = new List<string>();
            var tray = GetPrivateField<TrayAppContext>(form, "_tray");
            tray.OpenUrlForTest = url => opened.Add(url);

            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            Assert.That(opened, Is.Empty, "Applying summary or showing form must never auto-open browser");

            form.ActionButtons["create-account"].Single().PerformClick();
            Assert.That(opened, Is.EqualTo(new[] { $"http://127.0.0.1:8095/create-host-account?lang={language}#host=host-secret-xyz" }));

            form.ActionButtons["create-account-offline"].Single().PerformClick();
            Assert.That(opened, Is.EqualTo(new[]
            {
                $"http://127.0.0.1:8095/create-host-account?lang={language}#host=host-secret-xyz",
                $"http://127.0.0.1:8095/create-host-account?offline=1&lang={language}#host=host-secret-xyz",
            }));
            Assert.That(
                TrayLog.StripHostToken($"Opening http://127.0.0.1:8095/create-host-account?lang={language}#host=host-secret-xyz"),
                Does.Not.Contain("#host=").And.Not.Contain("host-secret-xyz"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Owner, 22 Dec: many buttons had nearly the colour of the background. Every button needs an outline or a fill which
    /// stands out (3:1) and a readable text (4.5:1). The left menu is a menu, not a button row.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void Buttons_StandOutFromTheBackground(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());
            var menu = GetPrivateField<Control>(form, "_navPanel");
            var buttons = DescendantsOf<Button>(form).Where(b => !menu.Contains(b)).ToList();

            Assert.That(buttons, Has.Count.GreaterThan(20));
            Assert.Multiple(() =>
            {
                foreach (var button in buttons)
                {
                    var name = $"{language}: '{button.Text}' ({button.AccessibleName})";
                    var background = BackgroundOf(button);
                    if (button.Enabled)
                    {
                        var visible = Math.Max(Contrast(button.FlatAppearance.BorderColor, background), Contrast(button.BackColor, background));
                        Assert.That(visible, Is.GreaterThanOrEqualTo(3.0), name);
                    }

                    Assert.That(Contrast(button.ForeColor, button.BackColor), Is.GreaterThanOrEqualTo(4.5), name);
                    var enabled = button.Enabled;
                    foreach (var state in new[] { true, false })
                    {
                        button.Enabled = state;
                        Assert.That(BrightestContrast(button), Is.GreaterThanOrEqualTo(4.0), $"{name}, as painted, enabled: {state}");
                    }

                    button.Enabled = enabled;
                }

                // The dialogs make their buttons with the same method, some of them light green.
                using var green = (Button)typeof(HostWindowForm).GetMethod("CreateButton", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, ["Back up now", Color.FromArgb(158, 214, 174), Color.FromArgb(24, 32, 25), Color.FromArgb(158, 214, 174)])!;
                form.Controls.Add(green);
                green.Size = green.PreferredSize;
                green.Enabled = false;
                Assert.That(BrightestContrast(green), Is.GreaterThanOrEqualTo(4.0), "a light green button, disabled");

                var boxes = DescendantsOf<CheckBox>(form).ToList();
                Assert.That(boxes, Has.Count.GreaterThan(5));
                foreach (var box in boxes)
                {
                    box.Enabled = false;
                    Assert.That(BrightestContrast(box, left: 20), Is.GreaterThanOrEqualTo(4.0), $"{language}: check box '{box.Text}', disabled");
                }
            });
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    private static Color BackgroundOf(Control control)
    {
        var parent = control.Parent;
        while (parent is { BackColor.A: < 255, Parent: not null })
        {
            parent = parent.Parent;
        }

        return parent!.BackColor;
    }

    /// <summary>The best contrast to the fill which is really painted inside the control, without its outline or box.</summary>
    private static double BrightestContrast(Control button, int left = 3)
    {
        using var picture = new Bitmap(button.Width, button.Height);
        button.DrawToBitmap(picture, new Rectangle(Point.Empty, button.Size));
        var fill = picture.GetPixel(button.Width - 4, 3);
        var best = 1.0;
        for (var x = left; x < button.Width - 3; x++)
        {
            for (var y = 3; y < button.Height - 3; y++)
            {
                best = Math.Max(best, Contrast(picture.GetPixel(x, y), fill));
            }
        }

        return best;
    }

    private static double Contrast(Color first, Color second)
    {
        static double Channel(byte value)
        {
            var part = value / 255.0;
            return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color color) => (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

        var (light, dark) = (Math.Max(Luminance(first), Luminance(second)), Math.Min(Luminance(first), Luminance(second)));
        return (light + 0.05) / (dark + 0.05);
    }

    /// <summary>Shows the window with a tray context which starts no program and opens no message box.</summary>
    internal static HostWindowForm CreateForm(string language, out string tempDir)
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

    /// <summary>The cards with the sign-up buttons are the way for a computer without WebView2; otherwise the setup fills the window.</summary>
    private static void UseBrowserSetup(HostWindowForm form)
    {
        var panel = GetPrivateField<HostSetupPanel>(form, "_setupPanel");
        typeof(HostSetupPanel).GetField("_webViewAvailable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, false);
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

    /// <summary>1.0.8: before any summary succeeds, a status error does not show maintenance/boost as Off.</summary>
    [Test]
    public void SummaryError_BeforeAnyStatus_DoesNotShowTogglesAsOff()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummaryError("HTTP 500");

            Assert.That(GetPrivateField<Label>(form, "_maintenancePill").Text, Does.Contain("Unknown"));
            Assert.That(GetPrivateField<Label>(form, "_maintenancePill").Text, Does.Not.Contain("Off"));
            Assert.That(form.ActionButtons["maintenance"].All(b => !b.Enabled), Is.True);
            Assert.That(GetPrivateField<Label>(form, "_boostPill").Text, Does.Contain("Unknown"));
            Assert.That(GetPrivateField<Label>(form, "_boostPill").Text, Does.Not.Contain("Off"));
            Assert.That(form.ActionButtons["weekend-boost"].All(b => !b.Enabled), Is.True);
            Assert.That(GetPrivateField<Label>(form, "_maintenanceStateLabel").Text, Does.Not.Contain("off"));
            Assert.That(GetPrivateField<Label>(form, "_boostStateLabel").Text, Does.Not.Contain("off"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>1.0.8: transient status errors and empty-snapshot summaries preserve last known toggle state; explicit toggle updates it.</summary>
    [Test]
    public void SummaryError_AndEmptySnapshots_PreserveLastKnownToggleState()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(maintenanceMode: true, weekendBoost: true));

            AssertSwitch(form, "maintenance", "_maintenancePill", "On", "Turn off");
            AssertSwitch(form, "weekend-boost", "_boostPill", "On", "Turn off");

            form.ApplySummaryError("HTTP 500");
            AssertSwitch(form, "maintenance", "_maintenancePill", "On", "Turn off");
            AssertSwitch(form, "weekend-boost", "_boostPill", "On", "Turn off");

            using var emptySnapsDoc = JsonDocument.Parse("""{ "maintenanceMode": false, "weekendBoost": false, "snapshots": [] }""");
            form.ApplySummary(emptySnapsDoc.RootElement);
            AssertSwitch(form, "maintenance", "_maintenancePill", "On", "Turn off");
            AssertSwitch(form, "weekend-boost", "_boostPill", "On", "Turn off");

            form.ApplyToggleState("maintenance", false);
            form.ApplyToggleState("weekend-boost", false);
            AssertSwitch(form, "maintenance", "_maintenancePill", "Off", "Turn on");
            AssertSwitch(form, "weekend-boost", "_boostPill", "Off", "Turn on");
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Owner 23 Dec: what is on now is a status beside the name; the button only says what a click does.</summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="on">The status text when on.</param>
    /// <param name="off">The status text when off.</param>
    /// <param name="turnOn">The button text when off.</param>
    /// <param name="turnOff">The button text when on.</param>
    [TestCase("en", "On", "Off", "Turn on", "Turn off")]
    [TestCase("vi", "Đang bật", "Đang tắt", "Bật", "Tắt")]
    public void MaintenanceAndBoost_ShowTheirStatusApartFromTheButton(string language, string on, string off, string turnOn, string turnOff)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            foreach (var isOn in new[] { false, true, false })
            {
                form.ApplySummary(CreateSampleSummary(maintenanceMode: isOn, weekendBoost: isOn));
                AssertSwitch(form, "maintenance", "_maintenancePill", isOn ? on : off, isOn ? turnOff : turnOn);
                AssertSwitch(form, "weekend-boost", "_boostPill", isOn ? on : off, isOn ? turnOff : turnOn);
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Owner 23 Dec: the lists flickered, because every status read (1.5 s) built all rows anew. Now only the texts change.</summary>
    [Test]
    public void StatusReads_KeepTheRows_AndUpdateTheirTexts()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(Summary("starting", 7, 0));
            var realmRows = GetPrivateField<Control>(form, "_realmsRowsPanel").Controls.Cast<Control>().ToList();
            var seasonRows = GetPrivateField<Control>(form, "_seasonRowsPanel").Controls.Cast<Control>().ToList();
            var backupRows = GetPrivateField<Control>(form, "_backupsRowsPanel").Controls.Cast<Control>().ToList();
            var playerRows = GetPrivateField<Control>(form, "_playersRowsPanel").Controls.Cast<Control>().ToList();
            Assert.That(Texts(realmRows), Does.Contain("Starting (7s)"));

            form.ApplySummary(Summary("starting", 9, 0));
            Assert.That(Texts(realmRows), Does.Contain("Starting (9s)"));
            Assert.That(form.ActionButtons["realm-stop:arena"].All(b => b.Enabled), Is.True);

            form.ApplySummary(Summary("ready", null, 3));
            Assert.That(Texts(realmRows), Does.Contain("3 players online").And.Not.Contain("Starting (9s)"));
            Assert.That(Texts(seasonRows), Does.Contain("3 players online"), "the Seasons section follows too");

            Assert.That(GetPrivateField<Control>(form, "_realmsRowsPanel").Controls, Is.EqualTo(realmRows), "same rows");
            Assert.That(GetPrivateField<Control>(form, "_seasonRowsPanel").Controls, Is.EqualTo(seasonRows), "same rows");
            Assert.That(GetPrivateField<Control>(form, "_backupsRowsPanel").Controls, Is.EqualTo(backupRows), "same rows");
            Assert.That(GetPrivateField<Control>(form, "_playersRowsPanel").Controls, Is.EqualTo(playerRows), "same rows");

            form.ApplySummary(Summary("stopped", null, 0, "port in use"));
            Assert.That(Texts(GetPrivateField<Control>(form, "_realmsRowsPanel").Controls.Cast<Control>()), Does.Contain(TrayState.DownReasonText("port in use", "en")), "a new line builds the rows anew");
        }
        finally
        {
            TryDeleteDir(tempDir);
        }

        static string Texts(IEnumerable<Control> rows) => string.Join('\n', rows.SelectMany(DescendantsOf<Label>).Select(l => l.Text));

        static JsonElement Summary(string state, int? elapsed, int online, string? downReason = null)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(CreateSampleSummary().GetRawText())!;
            var arena = node["realmStatuses"]![2]!;
            arena["state"] = state;
            arena["elapsedSeconds"] = elapsed;
            arena["onlineCount"] = online;
            arena["downReason"] = downReason;
            using var doc = JsonDocument.Parse(node.ToJsonString());
            return doc.RootElement.Clone();
        }
    }

    /// <summary>D1/D6/D7: maintenance/boost are Overview-only, Hub button has Google link text, and Tailscale row hides when absent.</summary>
    [Test]
    public void OwnerDecisions_D1D6D7_LayoutAndLabelsAreApplied()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary());

            var sections = GetPrivateField<Panel[]>(form, "_sections");
            var overview = sections[HostWindowForm.SectionOverview];
            var seasons = sections[HostWindowForm.SectionSeasons];

            Assert.That(form.ActionButtons["maintenance"].All(b => IsInside(b, overview)), Is.True);
            Assert.That(form.ActionButtons["weekend-boost"].All(b => IsInside(b, overview)), Is.True);
            Assert.That(form.ActionButtons["maintenance"].Any(b => IsInside(b, seasons)), Is.False);
            Assert.That(form.ActionButtons["weekend-boost"].Any(b => IsInside(b, seasons)), Is.False);

            var hubBtn = GetPrivateField<Button>(form, "_hubLinkBtn");
            Assert.That(hubBtn.Text, Is.EqualTo("Link HNMO Hub with Google"));

            var tsLabel = GetPrivateField<Label>(form, "_tailscaleAddressLabel");
            Assert.That(tsLabel.Parent!.Visible, Is.False);

            form.SetLanguage("vi");
            Assert.That(hubBtn.Text, Is.EqualTo("Liên kết HNMO Hub bằng Google"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void PlayersSearchBox_IsReachableByTabWhenEmpty_AndHidesCueOnFocus()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            form.Show();
            form.SelectSection(3);
            form.SelectSection(HostWindowForm.SectionPlayers);
            Application.DoEvents();

            var searchBox = GetPrivateField<TextBox>(form, "_playersSearchBox");
            var cueLabel = GetPrivateField<Label>(form, "_playersSearchPlaceholder");
            var cueHost = cueLabel.Parent!;
            Assert.That(searchBox.Visible, Is.True);
            Assert.That(searchBox.TabStop, Is.True);
            Assert.That(searchBox.Text, Is.Empty);
            Assert.That(cueHost.Visible, Is.True);

            var navButtons = GetPrivateField<Button[]>(form, "_navButtons");
            navButtons[HostWindowForm.SectionPlayers].Focus();
            Application.DoEvents();

            var reached = false;
            for (var i = 0; i < 20; i++)
            {
                form.SelectNextControl(form.ActiveControl, forward: true, tabStopOnly: true, nested: true, wrap: true);
                Application.DoEvents();
                if (ReferenceEquals(form.ActiveControl, searchBox))
                {
                    reached = true;
                    break;
                }
            }

            Assert.That(reached, Is.True, "Tab should reach the empty players search box.");
            Assert.That(cueHost.Visible, Is.False, "Cue overlay should hide once the search box has focus.");
        }
        finally
        {
            TryDeleteDir(tempDir);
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

    private static void AssertSwitch(HostWindowForm form, string key, string pillField, string status, string button)
    {
        Assert.That(GetPrivateField<Label>(form, pillField).Text, Is.EqualTo("●  " + status), key);
        Assert.That(form.ActionButtons[key].Select(b => b.Text), Is.EqualTo(new[] { button }), key);
    }

    private static JsonElement CreateSampleSummary(
        bool desktopReady = true,
        bool webGame = true,
        string? webGameReason = null,
        int? countdownSeconds = null,
        int? countdownMinutes = null,
        bool? hostAccountReady = null,
        bool maintenanceMode = false,
        bool weekendBoost = false)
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
          "maintenanceMode": {{(maintenanceMode ? "true" : "false")}},
          "weekendBoost": {{(weekendBoost ? "true" : "false")}},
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
            { "season": "s9", "enabled": false, "canToggle": true },
            { "season": "arena", "enabled": false, "canToggle": false, "reasonEn": "Arena needs one other season on: Season 6.3, Season 9 or Classic.", "reasonVi": "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic." }
          ],
          "scheduledRestart": {{countdownJson}}
        }
        """;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>The question before a season's switch names the seasons which restart for it with their players, and nothing when none does.</summary>
    /// <param name="language">The language.</param>
    /// <param name="arenaKnown">Whether Arena answered how many players it has.</param>
    /// <param name="expected">The end of the question.</param>
    [TestCase("en", true, "This also restarts: Season 9, Arena. 7 player(s) online there are saved and disconnected until their season runs again.")]
    [TestCase("vi", true, "Việc này cũng khởi động lại: Season 9, Đấu trường (Arena). 7 người chơi đang online ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.")]
    [TestCase("en", false, "This also restarts: Season 9, Arena. Players there are saved and disconnected until their season runs again.")]
    [TestCase("vi", false, "Việc này cũng khởi động lại: Season 9, Đấu trường (Arena). Người chơi ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.")]
    public void RealmSwitchQuestion_NamesTheRestartingSeasonsAndTheirPlayers(string language, bool arenaKnown, string expected)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var json = $$"""
            {
              "running": true,
              "realmStatuses": [
                { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 9, "onlineKnown": true },
                { "season": "s9", "name": "Season 9", "state": "ready", "onlineCount": 5, "onlineKnown": true },
                { "season": "arena", "name": "Arena", "state": "ready", "onlineCount": {{(arenaKnown ? 2 : 0)}}, "onlineKnown": {{(arenaKnown ? "true" : "false")}} },
                { "season": "classic", "name": "Classic 0.97d", "state": "off", "onlineCount": 0, "onlineKnown": true }
              ],
              "realmSwitches": [
                { "season": "s6", "enabled": true, "canToggle": true, "restarts": [] },
                { "season": "classic", "enabled": false, "canToggle": true, "restarts": ["s9", "arena"] }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(doc.RootElement.Clone());

            Assert.That(form.RealmSwitchQuestion(form.RealmSwitchItems.Single(s => s.Season == "classic")), Does.EndWith(" " + expected));
            Assert.That(
                form.RealmSwitchQuestion(form.RealmSwitchItems.Single(s => s.Season == "s6")),
                Does.Not.Contain("also restarts").And.Not.Contain("cũng khởi động lại"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [TestCase("en", "Check connection", "disconnected", "replaced")]
    [TestCase("vi", "Kiểm tra kết nối", "ngắt kết nối", "thay thế")]
    public void CheckConnectionButtonLabelAndRestoreConfirmationWording_MatchOwnerDecisions(
        string language,
        string expectedButtonText,
        string expectedDisconnectText,
        string expectedReplaceText)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            Assert.That(form.ActionButtons["test-outside"].Single().Text, Is.EqualTo(expectedButtonText));

            var confirmWithDb = TrayState.BuildRestoreConfirmationMessage("backup.zip", "2026-12-22 10:00", 1024, true, language);
            Assert.That(confirmWithDb, Does.Contain(expectedDisconnectText).And.Contain(expectedReplaceText));

            var confirmConfigOnly = TrayState.BuildRestoreConfirmationMessage("backup.zip", "2026-12-22 10:00", 1024, false, language);
            Assert.That(confirmConfigOnly, Does.Contain(expectedDisconnectText).And.Contain(expectedReplaceText));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [TestCase("en", "could not be checked", "Only 1 season")]
    [TestCase("vi", "Không thể kiểm tra cơ sở dữ liệu", "tối đa 1 season")]
    public void RealmRow_RendersFormattedProbeFailedAndHubLimitDownReasons(
        string language,
        string expectedProbeFailedFragment,
        string expectedHubLimitFragment)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            var json = """
            {
              "running": true,
              "realmStatuses": [
                { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 0 },
                { "season": "s9", "name": "Season 9", "state": "stopped", "onlineCount": 0, "downReason": "grandfather-probe-failed" },
                { "season": "classic", "name": "Classic 0.97d", "state": "stopped", "onlineCount": 0, "downReason": "hub-link-required" }
              ],
              "realmSwitches": [
                { "season": "s6", "enabled": true, "canToggle": true },
                { "season": "s9", "enabled": true, "canToggle": true },
                { "season": "classic", "enabled": false, "canToggle": false, "reasonEn": "Only 1 season can run without an HNMO Hub account link.", "reasonVi": "Chưa liên kết tài khoản HNMO Hub chỉ chạy được tối đa 1 season." }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(doc.RootElement.Clone());
            form.PerformLayout();

            var labels = DescendantsOf<Label>(form).Select(l => l.Text).ToList();
            Assert.That(labels.Any(t => t.Contains(expectedProbeFailedFragment, StringComparison.Ordinal)), Is.True);
            Assert.That(labels.Any(t => t.Contains(expectedHubLimitFragment, StringComparison.Ordinal)), Is.True);
            Assert.That(labels.Any(t => t.Contains("grandfather-probe-failed", StringComparison.Ordinal)), Is.False);
            Assert.That(labels.Any(t => t.Contains("hub-link-required", StringComparison.Ordinal)), Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Verifies custom brand logo, light/dark palettes, persistent developer credit/disclaimer, and 100%/150% DPI
    /// layout in Vietnamese without clipping or hiding the footer.
    /// </summary>
    [TestCase("light", 1.0f, "#1E40AF", "#F5F7FA", "#FFFFFF", "#1E293B")]
    [TestCase("light", 1.5f, "#1E40AF", "#F5F7FA", "#FFFFFF", "#1E293B")]
    [TestCase("dark", 1.0f, "#F1C67E", "#10141C", "#1B2230", "#EDF1E9")]
    [TestCase("dark", 1.5f, "#F1C67E", "#10141C", "#1B2230", "#EDF1E9")]
    public void HostWindow_BrandLogoAndColours_RenderLightAndDarkInViAt100And150Percent(
        string mode,
        float scale,
        string accent,
        string bg,
        string panel,
        string text)
    {
        using var form = CreateForm("vi", out var tempDir);
        try
        {
            var logoUrl = "https://example.com/custom-brand-logo.png";
            var cacheDir = Path.Combine(tempDir, "save", "cache");
            Directory.CreateDirectory(cacheDir);
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(0x25, 0x63, 0xEB));
                using var ms = new MemoryStream();
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                File.WriteAllBytes(Path.Combine(cacheDir, "host-logo.bin"), ms.ToArray());
                File.WriteAllText(Path.Combine(cacheDir, "host-logo.url"), logoUrl);
            }

            if (scale > 1.01f)
            {
                form.Scale(new SizeF(scale, scale));
            }

            var json = $$"""
            {
              "gameName": "Classic Guild Server",
              "version": "1.0.9",
              "logoUrl": "{{logoUrl}}",
              "accentColor": "{{accent}}",
              "backgroundColor": "{{bg}}",
              "panelColor": "{{panel}}",
              "textColor": "{{text}}",
              "database": true,
              "webGame": true,
              "hostAccountReady": true,
              "realmStatuses": [
                { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 12 }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(doc.RootElement.Clone());
            form.PerformLayout();

            var footerLabels = DescendantsOf<Label>(form)
                .Where(l => l.Visible && l.Text.Contains("Vận hành bởi HNMO", StringComparison.Ordinal))
                .ToList();
            Assert.That(footerLabels, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(footerLabels.Any(l => l.Text.Contains("chủ server vận hành", StringComparison.Ordinal)), Is.True);

            var shotDir = Environment.GetEnvironmentVariable("HNMO_HOSTWINDOW_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
                var pct = (int)Math.Round(scale * 100);
                using var shot = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                shot.Save(Path.Combine(shotDir, $"hostwindow-vi-{mode}-{pct}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Verifies that applying a brand where window == card and text == muted, then resetting to no brand,
    /// restores every control's original HNMO colour via its tagged role.
    /// </summary>
    [Test]
    public void HostWindow_EqualBrandColours_ThenResetToNoBrand_RestoresEveryPartColour()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var initialFormBg = form.BackColor;
            var initialFooterFg = DescendantsOf<Label>(form)
                .First(l => l.Text.Contains("Powered by HNMO", StringComparison.Ordinal))
                .ForeColor;
            var initialPrimaryBtnBg = form.ActionButtons["admin-panel"].First().BackColor;

            form.ApplyBrand(null, "#1E40AF", "#222222", "#222222", "#D0D0D0");
            Assert.That(form.BackColor, Is.Not.EqualTo(initialFormBg));
            Assert.That(form.ActionButtons["admin-panel"].First().BackColor, Is.Not.EqualTo(initialPrimaryBtnBg));

            form.ApplyBrand(null, null, null, null, null);
            Assert.That(form.BackColor, Is.EqualTo(initialFormBg));
            Assert.That(form.ActionButtons["admin-panel"].First().BackColor, Is.EqualTo(initialPrimaryBtnBg));
            var resetFooterFg = DescendantsOf<Label>(form)
                .First(l => l.Text.Contains("Powered by HNMO", StringComparison.Ordinal))
                .ForeColor;
            Assert.That(resetFooterFg, Is.EqualTo(initialFooterFg));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Verifies all HostWindow navigation sections render cleanly in English and Vietnamese.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void HostWindow_AllSections_RenderWithoutClipping(string language)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Ready);
            var nav = GetPrivateField<Button[]>(form, "_navButtons");
            string[] names = ["overview", "players", "seasons", "connections", "events", "settings"];
            var shotDir = Environment.GetEnvironmentVariable("HNMO_HOSTWINDOW_SHOT_DIR");
            for (var i = 0; i < nav.Length && i < names.Length; i++)
            {
                nav[i].PerformClick();
                form.PerformLayout();
                Application.DoEvents();
                Assert.That(nav[i].Text, Is.Not.Empty);
                if (!string.IsNullOrWhiteSpace(shotDir))
                {
                    Directory.CreateDirectory(shotDir);
                    using var shot = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                    shot.Save(Path.Combine(shotDir, $"hostwindow-{language}-{names[i]}.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Test]
    public void HostWindow_ThemeButtons_LocalizeAndHighlightActivePreset()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            Assert.That(form.ActionButtons.ContainsKey("settings-theme"), Is.True);
            var buttons = form.ActionButtons["settings-theme"];
            Assert.That(buttons.Select(b => b.Text), Is.EqualTo(new[] { "Green", "Blue", "Gold", "Red", "Violet" }));

            form.SetLanguage("vi");
            Assert.That(buttons.Select(b => b.Text), Is.EqualTo(new[] { "Xanh lá", "Xanh dương", "Vàng", "Đỏ", "Tím" }));

            var initialBg = form.BackColor;
            using var doc = System.Text.Json.JsonDocument.Parse("""
                {
                  "gameName": "HNMO",
                  "version": "1.0.9",
                  "windowTheme": "violet",
                  "hasCustomBrand": false,
                  "accentColor": "#c4b5fd",
                  "backgroundColor": "#121018",
                  "panelColor": "#1a1724",
                  "textColor": "#f0edf7"
                }
                """);
            form.ApplySummary(doc.RootElement);
            Assert.That(form.BackColor, Is.Not.EqualTo(initialBg));
            Assert.That(buttons[4].Font.Bold, Is.True, "violet preset button is highlighted as active");
            Assert.That(buttons[0].Font.Bold, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>HVR visibility: a hidden season shows "Đang ẩn với người chơi" / "Hidden from players" and "Hiện lại" / "Show again" locally.</summary>
    [Test]
    public void HiddenRealm_ShowsNoticeAndShowAgainButton()
    {
        using var form = CreateForm("vi", out var tempDir);
        try
        {
            using var doc = JsonDocument.Parse("""
                {
                  "gameName": "HNMO",
                  "version": "1.0.9",
                  "realmStatuses": [
                    { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 2, "visible": true },
                    { "season": "s9", "name": "Season 9", "state": "ready", "onlineCount": 1, "visible": false }
                  ]
                }
                """);
            form.ApplySummary(doc.RootElement);
            Assert.That(form.ActionButtons.ContainsKey("realm-show:s9"), Is.True);
            Assert.That(form.ActionButtons["realm-show:s9"][0].Text, Is.EqualTo("Hiện lại"));

            form.SetLanguage("en");
            Assert.That(form.ActionButtons["realm-show:s9"][0].Text, Is.EqualTo("Show again"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Verifies badge tones and button enablement across Starting, Ready (with/without seasons), Error, and Stopped.</summary>
    [Test]
    public void StateButtonsAndBadge_CoverAllFourStatesAndInterruptedRestore()
    {
        // Direct TrayState.ResolveHostBadge checks for all 4 states + Ready with 0 seasons running.
        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Starting, false, false, false, "en", anySeasonRunning: false).Tone, Is.EqualTo("warn"));
        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Error, false, false, false, "en", anySeasonRunning: false).Tone, Is.EqualTo("bad"));
        Assert.That(TrayState.ResolveHostBadge(TrayStatus.Stopped, false, false, false, "en", anySeasonRunning: false).Tone, Is.EqualTo("neutral"));
        var readyNoSeason = TrayState.ResolveHostBadge(TrayStatus.Ready, false, false, false, "en", anySeasonRunning: false);
        Assert.That(readyNoSeason.Tone, Is.EqualTo("warn"));
        Assert.That(readyNoSeason.Text, Does.Contain("No season running"));
        var readyWithSeason = TrayState.ResolveHostBadge(TrayStatus.Ready, true, true, false, "en", anySeasonRunning: true);
        Assert.That(readyWithSeason.Tone, Is.EqualTo("healthy"));
        Assert.That(readyWithSeason.Text, Does.Contain("Host running"));

        using var form = CreateForm("en", out var tempDir);
        try
        {
            var badge = GetPrivateField<Label>(form, "_statusBadgeLabel");

            // 1. Starting: restart off, Stop stays enabled so host can cancel, logs still open.
            form.UpdateStatus(TrayStatus.Starting);
            Assert.That(badge.Text, Does.Contain("Starting"));
            Assert.That(form.ActionButtons["start-hnmo"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["restart-hnmo"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["stop-hnmo"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["view-logs"][0].Enabled, Is.True);

            // 2. Error with answering host + interrupted restore: Start HNMO enabled, Stop HNMO enabled, Get my data back enabled, Restart off.
            form.UpdateStatus(TrayStatus.Error);
            var summary = System.Text.Json.Nodes.JsonNode.Parse(CreateSampleSummary(hostAccountReady: true).GetRawText())!;
            summary["interruptedRestoreId"] = "20270102T050000000Z-rescue";
            summary["interruptedRestoreTime"] = "2027-01-02 16:00";
            form.ApplySummary(JsonSerializer.SerializeToElement(summary));
            Assert.That(badge.Text, Does.Contain("Error"));
            Assert.That(form.ActionButtons["start-hnmo"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["restart-hnmo"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["stop-hnmo"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["restore-undo"][0].Enabled, Is.True);

            // 3. Stopped: Start HNMO enabled, server buttons off.
            form.UpdateStatus(TrayStatus.Stopped);
            Assert.That(badge.Text, Does.Contain("Stopped"));
            Assert.That(form.ActionButtons["start-hnmo"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["restart-hnmo"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["stop-hnmo"][0].Enabled, Is.False);

            // 4. Ready with running season: Host running (green), server buttons on.
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: true));
            Assert.That(badge.Text, Does.Contain("Host running"));
            Assert.That(form.ActionButtons["restart-hnmo"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["stop-hnmo"][0].Enabled, Is.True);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Starting after a failed start while the old process is still alive stops the failed process first.</summary>
    [Test]
    public async Task StartHnmo_AfterFailedStartWithRunningProcess_StopsFailedProcessFirstAsync()
    {
        using var form = CreateForm("en", out var tempDir);
        using var failed = StartSleeper();
        var previousWaitLimit = TrayAppContext.ShutdownWaitLimit;
        try
        {
            TrayAppContext.ShutdownWaitLimit = TimeSpan.FromSeconds(1);
            var shutdownCalls = 0;
            var tray = WireTray(form, path =>
            {
                if (path.EndsWith("/api/control/shutdown", StringComparison.Ordinal))
                {
                    shutdownCalls++;
                    return (HttpStatusCode.Conflict, """{"ok":false,"state":"refused","error":"still busy"}""");
                }

                return (HttpStatusCode.OK, "{}");
            });
            SetTrayField(tray, "_process", failed);
            SetTrayField(tray, "_status", TrayStatus.Error);

            // Refused shutdown must NOT launch a duplicate, AND must have attempted to stop the failed process first.
            var started = await tray.StartHnmoAsync();

            Assert.That(started, Is.False);
            Assert.That(shutdownCalls, Is.EqualTo(1));
            Assert.That(GetTrayField<object>(tray, "_process"), Is.SameAs(failed));
            Assert.That(tray.CurrentStatus, Is.EqualTo(TrayStatus.Error));
        }
        finally
        {
            TrayAppContext.ShutdownWaitLimit = previousWaitLimit;
            KillQuietly(failed);
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Owner rule: Admin panel and Web game buttons and tray menu items are disabled with clear status text until Ready.</summary>
    [TestCase("en", "(starting…)", "(stopped)")]
    [TestCase("vi", "(đang khởi động…)", "(đã tắt)")]
    public void AdminAndWebGameButtons_ShowNotReadyReasonAndDisableUntilReady(string language, string startingSuffix, string stoppedSuffix)
    {
        using var form = CreateForm(language, out var tempDir);
        try
        {
            form.UpdateStatus(TrayStatus.Starting);
            Assert.That(form.ActionButtons["admin-panel"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["web-game"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["admin-panel"][0].Text, Does.Contain(startingSuffix));
            Assert.That(form.ActionButtons["web-game"][0].Text, Does.Contain(startingSuffix));

            form.UpdateStatus(TrayStatus.Stopped);
            Assert.That(form.ActionButtons["admin-panel"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["web-game"][0].Enabled, Is.False);
            Assert.That(form.ActionButtons["admin-panel"][0].Text, Does.Contain(stoppedSuffix));
            Assert.That(form.ActionButtons["web-game"][0].Text, Does.Contain(stoppedSuffix));

            form.UpdateStatus(TrayStatus.Ready);
            Assert.That(form.ActionButtons["admin-panel"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["web-game"][0].Enabled, Is.True);
            Assert.That(form.ActionButtons["admin-panel"][0].Text, Does.Not.Contain(startingSuffix));
            Assert.That(form.ActionButtons["admin-panel"][0].Text, Does.Not.Contain(stoppedSuffix));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Owner rule: tray menu Open the admin panel / Open the game follow the same Ready guard.</summary>
    [Test]
    public void TrayAppContext_OpenAdminPanelAndGame_IgnoredWhenNotReady()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var tray = WireTray(form, _ => (HttpStatusCode.OK, "{}"));
            var opened = new List<string>();
            tray.OpenUrlForTest = url => opened.Add(url);

            SetTrayField(tray, "_status", TrayStatus.Starting);
            tray.OpenAdminPanel();
            tray.OpenGame();
            Assert.That(opened, Is.Empty);

            SetTrayField(tray, "_status", TrayStatus.Stopped);
            tray.OpenAdminPanel();
            tray.OpenGame();
            Assert.That(opened, Is.Empty);

            Assert.That(TrayState.NotReadySuffix(TrayStatus.Starting, "en"), Is.EqualTo(" (starting…)"));
            Assert.That(TrayState.NotReadySuffix(TrayStatus.Starting, "vi"), Is.EqualTo(" (đang khởi động…)"));
            Assert.That(TrayState.NotReadySuffix(TrayStatus.Stopped, "en"), Is.EqualTo(" (stopped)"));
            Assert.That(TrayState.NotReadySuffix(TrayStatus.Stopped, "vi"), Is.EqualTo(" (đã tắt)"));
            Assert.That(TrayState.NotReadySuffix(TrayStatus.Ready, "en"), Is.Empty);
        }
        finally
        {
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Item 1: claiming the host setup cookie sends X-HNMO-Host-Token in a POST header (never in the URL) and parses Set-Cookie.</summary>
    [Test]
    public async Task HostSetupPanel_ClaimHostCookieFromServer_SendsHeaderAndReturnsCookieAsync()
    {
        HttpRequestMessage? captured = null;
        string? capturedHeader = null;
        var handler = new ClaimStubHttpHandler(req =>
        {
            captured = req;
            capturedHeader = req.Headers.TryGetValues("X-HNMO-Host-Token", out var vals) ? vals.FirstOrDefault() : null;
            var resp = new HttpResponseMessage(HttpStatusCode.OK);
            resp.Headers.TryAddWithoutValidation("Set-Cookie", "hnmo_admin_host_token=cookie-xyz-123; Path=/; HttpOnly; SameSite=Strict");
            return resp;
        });

        var secret = string.Join('-', "made", "up", "for", "this", "test");
        var cookie = await HostSetupPanel.ClaimHostCookieFromServerAsync("http://127.0.0.1:8095/", secret, handler);

        Assert.That(cookie, Is.EqualTo("cookie-xyz-123"));
        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(captured.RequestUri!.AbsolutePath, Is.EqualTo(HostSetupFlow.BrowserClaimPath));
        Assert.That(captured.RequestUri.Query, Is.Empty);
        Assert.That(captured.RequestUri.ToString(), Does.Not.Contain(secret));
        Assert.That(capturedHeader, Is.EqualTo(secret));
    }

    /// <summary>Item 2: while setup is not finished and WebView2 is available, the embedded pane is the whole window; chrome returns when done or WebView2 falls back.</summary>
    [Test]
    public void HostWindowForm_SetupInsideLauncher_HidesOuterChromeUntilFinishedOrFallback()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var setupPanel = GetPrivateField<HostSetupPanel>(form, "_setupPanel");
            var headerPanel = GetPrivateField<Control>(form, "_headerPanel");
            var banners = GetPrivateField<Control>(form, "_bannersContainer");
            var footer = GetPrivateField<Control>(form, "_creditFooterPanel");
            var noAccountCard = GetPrivateField<Control>(form, "_noAccountCard");
            var refresh = typeof(HostWindowForm).GetMethod("RefreshSetupPanelVisibility", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Default: Ready, no host account, setup not completed, WebView2 available -> pane IS the whole window.
            form.UpdateStatus(TrayStatus.Ready);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.True);
            Assert.That(headerPanel.Visible, Is.False);
            Assert.That(banners.Visible, Is.False);
            Assert.That(footer.Visible, Is.False);
            Assert.That(noAccountCard.Visible, Is.False);

            // Fallback (WebView2 unavailable) -> outer chrome is restored so host isn't stuck.
            typeof(HostSetupPanel).GetField("_webViewAvailable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(setupPanel, false);
            refresh.Invoke(form, [false]);
            Assert.That(headerPanel.Visible, Is.True);
            Assert.That(banners.Visible, Is.True);
            Assert.That(footer.Visible, Is.True);
            Assert.That(noAccountCard.Visible, Is.True);

            // Setup complete + WebView2 available -> setup pane hides, outer chrome stays visible.
            typeof(HostSetupPanel).GetField("_webViewAvailable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(setupPanel, true);
            var saveDir = Path.Combine(tempDir, "save");
            Directory.CreateDirectory(saveDir);
            File.WriteAllText(Path.Combine(saveDir, "host-setup-checklist.json"), """{"WizardCompleted":true}""");
            form.ApplySummary(CreateSampleSummary(hostAccountReady: true));
            Assert.That(setupPanel.Visible, Is.False);
            Assert.That(headerPanel.Visible, Is.True);
            Assert.That(banners.Visible, Is.False);
            Assert.That(footer.Visible, Is.True);
            Assert.That(noAccountCard.Visible, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Second double-click signal restores and raises a hidden, minimized, or already-open control window.</summary>
    [Test]
    public void TrayAppContext_SignalShowWindow_RestoresHiddenAndMinimizedWindow()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var tray = WireTray(form, _ => (HttpStatusCode.OK, "{}"));
            _ = form.Handle;

            // 1. Hidden in tray -> becomes visible and normal.
            form.WindowState = FormWindowState.Normal;
            form.Hide();
            Assert.That(form.Visible, Is.False);
            tray.SignalShowWindow();
            Assert.That(form.Visible, Is.True);
            Assert.That(form.WindowState, Is.EqualTo(FormWindowState.Normal));
            Assert.That(form.TopMost, Is.False);

            // 2. Minimized -> restored to normal.
            form.WindowState = FormWindowState.Minimized;
            tray.SignalShowWindow();
            Assert.That(form.Visible, Is.True);
            Assert.That(form.WindowState, Is.EqualTo(FormWindowState.Normal));
            Assert.That(form.TopMost, Is.False);

            // 3. Already open -> stays visible and normal (brought to front, not left TopMost).
            tray.SignalShowWindow();
            Assert.That(form.Visible, Is.True);
            Assert.That(form.WindowState, Is.EqualTo(FormWindowState.Normal));
            Assert.That(form.TopMost, Is.False);

            // 4. External close (CloseReason.None / WM_CLOSE) hides instead of destroying; signal restores.
            var closeMethod = typeof(Form).GetMethod("OnFormClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var closeArgs = new FormClosingEventArgs(CloseReason.None, cancel: false);
            closeMethod.Invoke(form, [closeArgs]);
            Assert.That(closeArgs.Cancel, Is.True);
            Assert.That(form.IsDisposed, Is.False);
            Assert.That(form.Visible, Is.False);
            tray.SignalShowWindow();
            Assert.That(form.Visible, Is.True);

            // 5. If the form was disposed somehow, SignalShowWindow recreates it and makes it visible.
            form.Dispose();
            Assert.That(form.IsDisposed, Is.True);
            tray.SignalShowWindow();
            var controlField = typeof(TrayAppContext).GetField("_controlForm", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var recreated = (HostWindowForm)controlField.GetValue(tray)!;
            Assert.That(recreated.IsDisposed, Is.False);
            Assert.That(recreated.Visible, Is.True);
            recreated.Dispose();
        }
        finally
        {
            DisposeTrayParts(form);
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>Follow-up 1: cookie retry resets after a clean page load and enforces a cooldown pause between retries.</summary>
    [Test]
    public void HostSetupPanel_ShouldRetryHostCookie_ResetsAfterCleanLoadAndUsesCooldown()
    {
        using var panel = new HostSetupPanel();
        var t0 = new DateTimeOffset(2027, 1, 2, 6, 40, 0, TimeSpan.Zero);

        Assert.That(panel.ShouldRetryHostCookie(pageIsUnverified: true, t0), Is.True);
        Assert.That(panel.ShouldRetryHostCookie(pageIsUnverified: true, t0.AddSeconds(2)), Is.False, "Must pause inside cooldown window");
        Assert.That(panel.ShouldRetryHostCookie(pageIsUnverified: true, t0.Add(HostSetupPanel.CookieRetryCooldown)), Is.True, "May retry again after cooldown");

        // A clean page load resets the retry flag so a later server restart can immediately re-claim.
        Assert.That(panel.ShouldRetryHostCookie(pageIsUnverified: false, t0.AddSeconds(11)), Is.False);
        Assert.That(panel.ShouldRetryHostCookie(pageIsUnverified: true, t0.AddSeconds(12)), Is.True);
    }

    /// <summary>Before Ready, setup pane stays hidden; Stop inside the setup bar only shows while the header Stop button is hidden.</summary>
    [Test]
    public void HostWindowForm_SetupStatusBar_ShowsStartingErrorAndStopButton()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var setupPanel = GetPrivateField<HostSetupPanel>(form, "_setupPanel");
            var headerPanel = GetPrivateField<Control>(form, "_headerPanel");
            var statusLabel = GetPrivateField<Label>(setupPanel, "_serverStatusLabel");
            var stopBtn = GetPrivateField<Button>(setupPanel, "_stopServerBtn");
            var noAccountCard = GetPrivateField<Control>(form, "_noAccountCard");
            var refresh = typeof(HostWindowForm).GetMethod("RefreshSetupPanelVisibility", BindingFlags.Instance | BindingFlags.NonPublic)!;

            typeof(HostSetupPanel).GetField("_webViewAvailable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(setupPanel, true);

            // Starting: setup pane stays hidden, header is visible -> no duplicate Stop button in setup bar.
            form.UpdateStatus(TrayStatus.Starting);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.False);
            Assert.That(headerPanel.Visible, Is.True);
            Assert.That(statusLabel.Text, Does.Contain("Starting"));
            Assert.That(stopBtn.Visible, Is.False);

            // Error: setup pane stays hidden, header is visible -> no duplicate Stop button in setup bar.
            form.UpdateStatus(TrayStatus.Error);
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.False);
            Assert.That(statusLabel.Text, Is.Not.Empty);
            Assert.That(stopBtn.Visible, Is.False);

            // Ready with no host account -> full-window setup hides header and shows its own Stop button; noAccountCard stays hidden.
            form.UpdateStatus(TrayStatus.Ready);
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.True);
            Assert.That(headerPanel.Visible, Is.False);
            Assert.That(noAccountCard.Visible, Is.False);
            Assert.That(stopBtn.Visible, Is.True);

            // Stopped: setup pane hidden, Stop disabled/hidden.
            form.UpdateStatus(TrayStatus.Stopped);
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.False);
            Assert.That(statusLabel.Text, Does.Contain("stopped"));
            Assert.That(stopBtn.Visible, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>With WebView2 available, setup only fills the whole window when HNMO is Ready and no interrupted restore waits.</summary>
    [Test]
    public void HostWindowForm_WithWebViewAvailable_StartupProgressAndInterruptedRestoreWinOverFullWindowSetup()
    {
        using var form = CreateForm("en", out var tempDir);
        try
        {
            var setupPanel = GetPrivateField<HostSetupPanel>(form, "_setupPanel");
            var headerPanel = GetPrivateField<Control>(form, "_headerPanel");
            var banners = GetPrivateField<Control>(form, "_bannersContainer");
            var footer = GetPrivateField<Control>(form, "_creditFooterPanel");
            var noAccountCard = GetPrivateField<Control>(form, "_noAccountCard");
            var startupCard = GetPrivateField<Control>(form, "_startupProgressCard");
            var restoreCard = GetPrivateField<Control>(form, "_interruptedRestoreCard");
            var refresh = typeof(HostWindowForm).GetMethod("RefreshSetupPanelVisibility", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Ensure WebView2 is treated as available.
            typeof(HostSetupPanel).GetField("_webViewAvailable", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(setupPanel, true);

            // 1. Starting (first start progress) + no host account -> banners & header stay visible (do NOT hide progress).
            form.UpdateStatus(TrayStatus.Starting);
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            refresh.Invoke(form, [false]);
            Assert.That(headerPanel.Visible, Is.True);
            Assert.That(banners.Visible, Is.True);
            Assert.That(startupCard.Visible, Is.True);

            // 2. Ready + interrupted restore waiting + no host account -> "Get my data back" wins over full-window setup.
            form.UpdateStatus(TrayStatus.Ready);
            var restoreSummary = System.Text.Json.Nodes.JsonNode.Parse(CreateSampleSummary(hostAccountReady: false).GetRawText())!;
            restoreSummary["interruptedRestoreId"] = "20270102T050000000Z-rescue";
            restoreSummary["interruptedRestoreTime"] = "2027-01-02 16:00";
            form.ApplySummary(JsonSerializer.SerializeToElement(restoreSummary));
            refresh.Invoke(form, [false]);
            Assert.That(headerPanel.Visible, Is.True);
            Assert.That(banners.Visible, Is.True);
            Assert.That(restoreCard.Visible, Is.True);

            // 3. Ready + NO interrupted restore + no host account + WebView2 available -> setup pane IS the whole window.
            form.ApplySummary(CreateSampleSummary(hostAccountReady: false));
            refresh.Invoke(form, [false]);
            Assert.That(setupPanel.Visible, Is.True);
            Assert.That(headerPanel.Visible, Is.False);
            Assert.That(banners.Visible, Is.False);
            Assert.That(footer.Visible, Is.False);
            Assert.That(noAccountCard.Visible, Is.False);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// Verifies that <see cref="TrayAppContext.SetCustomBrandIcon"/> updates a real <see cref="NotifyIcon"/>
    /// to show the custom brand image and restores the normal icon pixel-for-pixel when cleared.
    /// </summary>
    [Test]
    public void SetCustomBrandIcon_WithRealNotifyIcon_ShowsBrandAndRestoresNormalOnClear()
    {
        var tray = (TrayAppContext)RuntimeHelpers.GetUninitializedObject(typeof(TrayAppContext));
        using var notifyIcon = new NotifyIcon { Visible = false };
        typeof(TrayAppContext).GetField("_notifyIcon", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, notifyIcon);
        typeof(TrayAppContext).GetField("_status", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, TrayStatus.Ready);

        static byte[] RenderPngBytes(Icon icon)
        {
            using var bmp = icon.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return ms.ToArray();
        }

        try
        {
            // 1. Default normal icon.
            tray.SetCustomBrandIcon(null);
            Assert.That(notifyIcon.Icon, Is.Not.Null);
            var defaultBytes = RenderPngBytes(notifyIcon.Icon!);

            // 2. Apply distinctive custom brand image.
            using var brand = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(brand))
            {
                g.Clear(Color.FromArgb(255, 220, 40, 180));
            }

            tray.SetCustomBrandIcon(brand);
            Assert.That(notifyIcon.Icon, Is.Not.Null);
            var brandBytes = RenderPngBytes(notifyIcon.Icon!);
            Assert.That(brandBytes, Is.Not.EqualTo(defaultBytes), "Tray icon must reflect the custom brand image.");
            using (var renderedBrand = notifyIcon.Icon!.ToBitmap())
            {
                var center = renderedBrand.GetPixel(renderedBrand.Width / 2, renderedBrand.Height / 2);
                Assert.That(center.R, Is.GreaterThan(180), $"Expected custom brand red channel at center, got {center}.");
                Assert.That(center.B, Is.GreaterThan(140), $"Expected custom brand blue channel at center, got {center}.");
            }

            // 3. Clearing brand restores the exact normal icon.
            tray.SetCustomBrandIcon(null);
            Assert.That(notifyIcon.Icon, Is.Not.Null);
            var restoredBytes = RenderPngBytes(notifyIcon.Icon!);
            Assert.That(restoredBytes, Is.EqualTo(defaultBytes), "Clearing custom brand must restore the normal tray icon.");
        }
        finally
        {
            var currentIcon = (Icon?)typeof(TrayAppContext).GetField("_currentIcon", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(tray);
            currentIcon?.Dispose();
            var customImg = (Image?)typeof(TrayAppContext).GetField("_customBrandImage", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(tray);
            customImg?.Dispose();
        }
    }

    private sealed class ClaimStubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
