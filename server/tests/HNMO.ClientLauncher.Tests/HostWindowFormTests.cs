// <copyright file="HostWindowFormTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using HNMO.Tray;

/// <summary>
/// Layout, mnemonic, and localization regression tests for <see cref="HostWindowForm"/> (Host Window v3).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public class HostWindowFormTests
{
    /// <summary>
    /// Top bar action buttons and status badge must fit on a single row without wrapping or truncating in EN and VI.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void TopBarButtonsAndStatusBadge_FitWithoutWrappingOrClipping(string language)
    {
        using var form = CreateForm(language, out _);
        form.UpdateStatus(TrayStatus.Starting);
        form.PerformLayout();

        var adminBtn = GetPrivateField<Button>(form, "_adminBtn");
        var webGameBtn = GetPrivateField<Button>(form, "_webGameBtn");
        var badge = GetPrivateField<Label>(form, "_statusBadgeLabel");
        var topActions = adminBtn.Parent!;
        var topBar = topActions.Parent!;

        Assert.That(adminBtn.Top, Is.EqualTo(webGameBtn.Top), "Top bar buttons must stay on one row");
        Assert.That(adminBtn.Bottom, Is.LessThanOrEqualTo(topActions.ClientSize.Height));
        Assert.That(webGameBtn.Bottom, Is.LessThanOrEqualTo(topActions.ClientSize.Height));
        Assert.That(topActions.Bottom, Is.LessThanOrEqualTo(topBar.ClientSize.Height));
        Assert.That(webGameBtn.Right, Is.LessThanOrEqualTo(topActions.ClientSize.Width));
        Assert.That(adminBtn.Right, Is.LessThan(webGameBtn.Left), "Admin panel and Web game buttons must not overlap");

        var adminPref = adminBtn.GetPreferredSize(Size.Empty);
        var webPref = webGameBtn.GetPreferredSize(Size.Empty);
        var badgeTextWidth = TextRenderer.MeasureText(badge.Text, badge.Font).Width;
        Assert.That(adminBtn.Width, Is.GreaterThanOrEqualTo(adminPref.Width), $"Admin button too narrow for '{adminBtn.Text}'");
        Assert.That(webGameBtn.Width, Is.GreaterThanOrEqualTo(webPref.Width), $"Web game button too narrow for '{webGameBtn.Text}'");
        Assert.That(adminBtn.GetPreferredSize(new Size(adminBtn.Width, 0)).Height, Is.LessThanOrEqualTo(adminBtn.Height), $"Admin button wrapped text: '{adminBtn.Text}'");
        Assert.That(webGameBtn.GetPreferredSize(new Size(webGameBtn.Width, 0)).Height, Is.LessThanOrEqualTo(webGameBtn.Height), $"Web game button wrapped text: '{webGameBtn.Text}'");
        Assert.That(badge.Width, Is.GreaterThanOrEqualTo(badgeTextWidth), $"Status badge too narrow for '{badge.Text}'");
    }

    /// <summary>
    /// Overview KPI cards must give title, value, and subtitle enough vertical height without clipping descenders,
    /// and any label containing '&amp;' must disable WinForms mnemonics.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void OverviewKpiCardsAndMnemonics_RenderWithoutClippingOrSwallowedAmpersand(string language)
    {
        using var form = CreateForm(language, out _);
        form.SelectSection(0);
        form.PerformLayout();

        var sections = GetPrivateField<Panel[]>(form, "_sections");
        var overview = sections[0];

        var ampersandLabels = DescendantsOf<Label>(overview).Where(l => l.Text.Contains('&', StringComparison.Ordinal)).ToList();
        Assert.That(ampersandLabels, Is.Not.Empty);
        foreach (var lbl in ampersandLabels)
        {
            Assert.That(lbl.UseMnemonic, Is.False, $"Label '{lbl.Text}' must disable UseMnemonic so '&' is preserved");
        }

        var kpiRow = overview.Controls.OfType<FlowLayoutPanel>().First(f => f.Controls.Count == 3);
        foreach (Panel card in kpiRow.Controls)
        {
            var innerHeight = card.Height - card.Padding.Vertical;
            var children = card.Controls.OfType<Label>().ToList();
            Assert.That(children, Has.Count.EqualTo(3));

            var titleLbl = children[2];
            var valueLbl = children[1];
            var subLbl = children[0];
            var titleMeasured = TextRenderer.MeasureText(titleLbl.Text, titleLbl.Font).Height;
            var subMeasured = TextRenderer.MeasureText(subLbl.Text, subLbl.Font).Height;

            Assert.That(titleLbl.Height, Is.GreaterThanOrEqualTo(titleMeasured), $"KPI title clipped: '{titleLbl.Text}'");
            var remainingForSub = innerHeight - titleLbl.Height - valueLbl.Height;
            Assert.That(remainingForSub, Is.GreaterThanOrEqualTo(subMeasured), $"KPI subtitle clipped: '{subLbl.Text}'");
        }
    }

    /// <summary>
    /// All three season cards (Season 6.3, Season 9, Arena) must sit on one row at default width without clipping,
    /// and card action buttons/badges must not overlap or clip in EN or VI.
    /// </summary>
    /// <param name="language">The UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void SeasonsTab_ThreeCardsFitOnSingleRowWithoutButtonCollisionOrClipping(string language)
    {
        using var form = CreateForm(language, out _);
        form.UpdateStatus(TrayStatus.Ready);
        form.ApplySummary(CreateSampleSummary());
        form.SelectSection(2);
        form.PerformLayout();

        var cardsPanel = GetPrivateField<FlowLayoutPanel>(form, "_seasonsCardsPanel");
        Assert.That(cardsPanel.Controls.Count, Is.EqualTo(3));

        var cards = cardsPanel.Controls.Cast<Panel>().ToList();
        Assert.That(cards[0].Top, Is.EqualTo(cards[1].Top));
        Assert.That(cards[1].Top, Is.EqualTo(cards[2].Top), "Arena card must stay on the first row at default 1060x680 width");
        foreach (var card in cards)
        {
            Assert.That(card.Bottom, Is.LessThanOrEqualTo(cardsPanel.Height), "Season card clipped by panel height");

            var labels = card.Controls.OfType<Label>().ToList();
            var badge = labels.First(l => l.TextAlign == ContentAlignment.MiddleCenter);
            Assert.That(badge.Width, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText(badge.Text, badge.Font).Width), $"Season badge clipped: '{badge.Text}'");

            var buttons = DescendantsOf<Button>(card).OrderBy(b => b.Top == 0 ? b.Parent!.Top : b.Top).ThenBy(b => b.Left).ToList();
            Assert.That(buttons, Has.Count.EqualTo(3));
            var restartBtn = buttons[0];
            var toggleBtn = buttons[1];
            Assert.That(restartBtn.Top, Is.EqualTo(toggleBtn.Top));
            Assert.That(restartBtn.Right, Is.LessThan(toggleBtn.Left), $"Buttons collide in {language}: '{restartBtn.Text}' vs '{toggleBtn.Text}'");
            Assert.That(toggleBtn.Right, Is.LessThanOrEqualTo(toggleBtn.Parent!.ClientSize.Width), $"Toggle button clipped in {language}: '{toggleBtn.Text}'");
            Assert.That(toggleBtn.Parent!.Left + toggleBtn.Right, Is.LessThanOrEqualTo(card.Width - card.Padding.Right), $"Toggle button overflows card in {language}: '{toggleBtn.Text}'");
            Assert.That(restartBtn.Width, Is.GreaterThanOrEqualTo(restartBtn.GetPreferredSize(Size.Empty).Width), $"Button too narrow: '{restartBtn.Text}'");
            Assert.That(toggleBtn.Width, Is.GreaterThanOrEqualTo(toggleBtn.GetPreferredSize(Size.Empty).Width), $"Button too narrow: '{toggleBtn.Text}'");
            Assert.That(restartBtn.GetPreferredSize(new Size(restartBtn.Width, 0)).Height, Is.LessThanOrEqualTo(restartBtn.Height), $"Button wrapped text: '{restartBtn.Text}'");
            Assert.That(toggleBtn.GetPreferredSize(new Size(toggleBtn.Width, 0)).Height, Is.LessThanOrEqualTo(toggleBtn.Height), $"Button wrapped text: '{toggleBtn.Text}'");
        }
    }

    /// <summary>
    /// Offline status entries pushed into Recent activity must match the configured tray language (<c>vi</c> vs <c>en</c>).
    /// </summary>
    [Test]
    public void OfflineRecentActivity_UsesConfiguredVietnameseLanguage()
    {
        using var viForm = CreateForm("vi", out _);
        viForm.UpdateStatus(TrayStatus.Starting);
        var viRecent = GetPrivateField<Label>(viForm, "_overviewEventsLabel");
        Assert.That(viRecent.Text, Does.Contain("HNMO đang khởi động..."));
        Assert.That(viRecent.Text, Does.Not.Contain("HNMO is starting..."));

        using var enForm = CreateForm("en", out _);
        enForm.UpdateStatus(TrayStatus.Starting);
        var enRecent = GetPrivateField<Label>(enForm, "_overviewEventsLabel");
        Assert.That(enRecent.Text, Does.Contain("HNMO is starting..."));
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

        var contentPanel = GetPrivateField<Panel>(form, "_contentPanel");
        var navPanel = GetPrivateField<Panel>(form, "_navPanel");
        var footerBar = creditLabel.Parent!;
        Assert.That(footerBar.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height));
        Assert.That(footerBar.Bounds.IntersectsWith(contentPanel.Bounds), Is.False, "Footer must not overlap content panel");
        Assert.That(footerBar.Bounds.IntersectsWith(navPanel.Bounds), Is.False, "Footer must not overlap nav panel");

        var langCombo = GetPrivateField<ComboBox>(form, "_langCombo");
        langCombo.SelectedIndex = language == "vi" ? 0 : 1;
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

    private static JsonElement CreateSampleSummary()
    {
        const string json = """
        {
          "gameName": "HenryN Mu Online",
          "version": "1.0.7",
          "peakToday": 12,
          "newToday": 3,
          "database": true,
          "webGame": true,
          "realmStatuses": [
            { "season": "s6", "name": "Season 6.3", "state": "ready" },
            { "season": "s9", "name": "Season 9", "state": "starting", "elapsedSeconds": 42 },
            { "season": "arena", "name": "Arena", "state": "off" }
          ],
          "snapshots": [
            { "onlineCount": 3, "uptimeSeconds": 11520, "serverTime": "21:14", "timeZone": "Sydney" }
          ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
