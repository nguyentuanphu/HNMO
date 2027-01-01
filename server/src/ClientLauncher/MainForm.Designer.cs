// <copyright file="MainForm.Designer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable
#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Drawing;
using System.Windows.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer? components;
    private Panel _topBarPanel = null!;
    private Panel _brandTilePanel = null!;
    private Label _brandLogoGlyphLabel = null!;
    private Label _brandTitleLabel = null!;
    private FlowLayoutPanel _topActionsPanel = null!;
    private Button _settingsButton = null!;
    private Button _supportButton = null!;
    private Button _langToggleButton = null!;
    private Panel _bodyScrollHost = null!;
    private TableLayoutPanel _shellTable = null!;
    private Panel _leftColumnPanel = null!;
    private Panel _heroPanel = null!;
    private Label _heroBadgeLabel = null!;
    private Label _heroHeadlineLabel = null!;
    private Label _heroSubtitleLabel = null!;
    private FlowLayoutPanel _heroActionsPanel = null!;
    private Button _viewServerNewsButton = null!;
    private Button _resumeButton = null!;
    private Panel _newsPreviewCard = null!;
    private PictureBox _serverLogoBox = null!;
    private Label _selectedServerEyebrowLabel = null!;
    private Label _serverNameLabel = null!;
    private Label _serverMetaLabel = null!;
    private Label _serverDescriptionLabel = null!;
    private Panel _newsDividerPanel = null!;
    private Label _newsHeaderLabel = null!;
    private Label _cachedNewsBadgeLabel = null!;
    private Button _viewAllNewsButton = null!;
    private Panel _newsPreviewInnerPanel = null!;
    private Label _newsPreviewKindLabel = null!;
    private Label _newsPreviewTimeLabel = null!;
    private Label _newsPreviewTitleLabel = null!;
    private Label _newsPreviewSummaryLabel = null!;
    private Panel _playBoxCard = null!;
    private TableLayoutPanel _playBoxTable = null!;
    private TableLayoutPanel _serversHeaderTable = null!;
    private Label _serversHeaderLabel = null!;
    private Button _serverMenuButton = null!;
    private FlowLayoutPanel _serverCardsPanel = null!;
    private Label _seasonLabel = null!;
    private FlowLayoutPanel _realmChipsPanel = null!;
    private Label _offlineHintLabel = null!;
    private Label _progressLabel = null!;
    private ProgressBar _updateProgressBar = null!;
    private Label _signInHintLabel = null!;
    private Button _playButton = null!;
    private TableLayoutPanel _secondaryWebTable = null!;
    private Button _signInWebsiteButton = null!;
    private Button _playInBrowserButton = null!;
    private Button _playOnPhoneButton = null!;
    private Button _usePasswordButton = null!;

    // Inline collapsible password fallback & hidden support diagnostics triggers.
    private Panel _passwordRowPanel = null!;
    private TableLayoutPanel _passwordTable = null!;
    private TableLayoutPanel _rememberShowRow = null!;
    private Label _passwordUsernameLabel = null!;
    private Label _passwordLabel = null!;
    private CheckBox _rememberMeCheckBox = null!;
    private CheckBox _desktopShortcutCheckBox = null!;
    private TextBox _usernameTextBox = null!;
    private TextBox _passwordTextBox = null!;
    private Button _showPasswordButton = null!;
    private Button _passwordSignInPlayButton = null!;
    private Button _repairButton = null!;
    private Button _reportProblemButton = null!;
    private Panel _creditFooterPanel = null!;
    private Label _developerCreditLabel = null!;
    private Label _creditFooterLabel = null!;

    /// <summary>Releases managed and native resources owned by the form.</summary>
    protected override void Dispose(bool disposing)
    {
        this.CleanupNativeAndAsyncResources(disposing);
        if (disposing && (this.components is not null))
        {
            this.components.Dispose();
        }

        base.Dispose(disposing);
        if (disposing)
        {
            this.DisposeCachedFonts();
        }
    }

    private void InitializeComponent()
    {
        this.components = new System.ComponentModel.Container();
        var windowBg = Color.FromArgb(17, 22, 19);
        var cardBg = Color.FromArgb(25, 31, 27);
        var innerBg = Color.FromArgb(29, 37, 31);
        var btnBg = Color.FromArgb(35, 44, 37);
        var gold = Color.FromArgb(241, 198, 126);
        var darkInk = Color.FromArgb(27, 23, 16);
        var textLight = Color.FromArgb(237, 241, 233);
        var textMuted = Color.FromArgb(163, 177, 166);
        var borderMuted = Color.FromArgb(48, 59, 50);

        this.SuspendLayout();
        this.AutoScaleDimensions = new SizeF(96F, 96F);
        this.AutoScaleMode = AutoScaleMode.Dpi;
        this.ClientSize = new Size(980, 760);
        this.MinimumSize = new Size(760, 420);
        this.BackColor = windowBg;
        this.ForeColor = textLight;
        this.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.Name = "MainForm";
        this.Text = "HNMO Launcher";
        this.DoubleBuffered = true;

        // Top Bar
        this._topBarPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = Color.FromArgb(19, 24, 21),
            Padding = new Padding(22, 8, 22, 8),
        };
        this._topBarPanel.Paint += this.TopBarBottomBorderPaint;

        this._brandTilePanel = new Panel
        {
            Location = new Point(22, 14),
            Size = new Size(28, 28),
            BackColor = gold,
        };
        this._brandLogoGlyphLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "H",
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = darkInk,
            TextAlign = ContentAlignment.MiddleCenter,
            UseMnemonic = false,
        };
        this._brandTilePanel.Controls.Add(this._brandLogoGlyphLabel);

        this._brandTitleLabel = new Label
        {
            Location = new Point(60, 14),
            Size = new Size(360, 28),
            AutoEllipsis = true,
            Text = "HenryN Mu Online",
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = textLight,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };

        this._topActionsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 360,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = Padding.Empty,
            BackColor = Color.Transparent,
        };

        this._langToggleButton = new Button
        {
            Size = new Size(80, 40),
            MinimumSize = new Size(80, 40),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Text = "EN / VI",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._langToggleButton.FlatAppearance.BorderColor = borderMuted;
        this._langToggleButton.FlatAppearance.BorderSize = 1;
        this._langToggleButton.Click += this.LangToggleButtonClick;

        this._supportButton = new Button
        {
            Size = new Size(92, 40),
            MinimumSize = new Size(92, 40),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Text = "Support",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._supportButton.FlatAppearance.BorderColor = borderMuted;
        this._supportButton.FlatAppearance.BorderSize = 1;
        this._supportButton.Click += this.SupportButtonClick;

        this._settingsButton = new Button
        {
            Size = new Size(92, 40),
            MinimumSize = new Size(92, 40),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Text = "Settings",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._settingsButton.FlatAppearance.BorderColor = borderMuted;
        this._settingsButton.FlatAppearance.BorderSize = 1;
        this._settingsButton.Click += this.SettingsButtonClick;

        this._topActionsPanel.Controls.Add(this._langToggleButton);
        this._topActionsPanel.Controls.Add(this._supportButton);
        this._topActionsPanel.Controls.Add(this._settingsButton);
        this._topBarPanel.Controls.Add(this._topActionsPanel);
        this._topBarPanel.Controls.Add(this._brandTitleLabel);
        this._topBarPanel.Controls.Add(this._brandTilePanel);

        // Main two-column shell inside scrollable viewport host
        this._bodyScrollHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = windowBg,
        };
        this._bodyScrollHost.SuspendLayout();

        this._shellTable = new TableLayoutPanel
        {
            Location = new Point(0, 0),
            Size = new Size(980, 628),
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(14, 8, 14, 8),
            BackColor = windowBg,
        };
        this._shellTable.SuspendLayout();
        this._shellTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
        this._shellTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
        this._shellTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Left column (Hero + Server Profile / News Preview)
        this._leftColumnPanel = new Panel
        {
            Size = new Size(510, 590),
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            BackColor = windowBg,
        };
        this._leftColumnPanel.SuspendLayout();

        // Hero Panel
        this._heroPanel = new DoubleBufferedPanel
        {
            Location = new Point(0, 0),
            Size = new Size(510, 292),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = cardBg,
            Padding = new Padding(24, 22, 24, 22),
        };
        this._heroPanel.Paint += this.HeroPanelPaint;

        this._heroBadgeLabel = new Label
        {
            Location = new Point(24, 14),
            AutoSize = true,
            MinimumSize = new Size(120, 26),
            Padding = new Padding(10, 4, 10, 4),
            BackColor = Color.FromArgb(29, 38, 32),
            ForeColor = Color.FromArgb(158, 214, 174),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Text = "● Ready to play",
            UseMnemonic = false,
        };

        this._heroHeadlineLabel = new Label
        {
            Location = new Point(22, 60),
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            BackColor = Color.Transparent,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            Text = "Return to HNMO",
            UseMnemonic = false,
        };

        this._heroSubtitleLabel = new Label
        {
            Location = new Point(24, 114),
            AutoSize = true,
            MaximumSize = new Size(440, 0),
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(204, 216, 207),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            Text = "Choose a server and season to continue your adventure with friends.",
            UseMnemonic = false,
        };

        this._heroActionsPanel = new FlowLayoutPanel
        {
            Location = new Point(24, 242),
            Size = new Size(462, 40),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            WrapContents = true,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };

        this._viewServerNewsButton = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(140, 40),
            Height = 40,
            Padding = new Padding(12, 0, 12, 0),
            Margin = new Padding(0, 0, 10, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Text = "View server news ›",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._viewServerNewsButton.FlatAppearance.BorderColor = borderMuted;
        this._viewServerNewsButton.FlatAppearance.BorderSize = 1;
        this._viewServerNewsButton.Click += this.ViewNewsButtonClick;

        this._resumeButton = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(130, 40),
            Height = 40,
            Padding = new Padding(12, 0, 12, 0),
            Margin = new Padding(0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(40, 36, 24),
            ForeColor = gold,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Text = "↻ Resume Season 6.3",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Visible = false,
        };
        this._resumeButton.FlatAppearance.BorderColor = Color.FromArgb(124, 101, 61);
        this._resumeButton.FlatAppearance.BorderSize = 1;
        this._resumeButton.Click += this.ResumeButtonClick;

        this._heroActionsPanel.Controls.Add(this._viewServerNewsButton);
        this._heroActionsPanel.Controls.Add(this._resumeButton);

        this._heroPanel.Controls.Add(this._heroActionsPanel);
        this._heroPanel.Controls.Add(this._heroSubtitleLabel);
        this._heroPanel.Controls.Add(this._heroHeadlineLabel);
        this._heroPanel.Controls.Add(this._heroBadgeLabel);

        // Selected Server Profile + Top News Preview Card
        this._newsPreviewCard = new Panel
        {
            Location = new Point(0, 306),
            Size = new Size(510, 284),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = cardBg,
            Padding = new Padding(18, 16, 18, 16),
        };
        this._newsPreviewCard.Paint += this.CardBorderPaint;

        this._serverLogoBox = new PictureBox
        {
            Location = new Point(18, 16),
            Size = new Size(46, 46),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = innerBg,
        };

        this._selectedServerEyebrowLabel = new Label
        {
            Location = new Point(74, 15),
            AutoSize = true,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            Text = "Selected server",
            UseMnemonic = false,
        };

        this._serverNameLabel = new Label
        {
            Location = new Point(74, 31),
            Size = new Size(414, 24),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            Text = "HNMO Launcher",
            AutoEllipsis = true,
            UseMnemonic = false,
        };

        this._serverMetaLabel = new Label
        {
            Location = new Point(18, 68),
            Size = new Size(472, 18),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            AutoEllipsis = true,
            UseMnemonic = false,
        };

        this._serverDescriptionLabel = new Label
        {
            Location = new Point(18, 88),
            Size = new Size(472, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            AutoEllipsis = true,
            UseMnemonic = false,
        };

        this._newsDividerPanel = new Panel
        {
            Location = new Point(18, 114),
            Size = new Size(474, 1),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = borderMuted,
        };

        this._newsHeaderLabel = new Label
        {
            Location = new Point(18, 124),
            AutoSize = true,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Server news",
            UseMnemonic = false,
        };

        this._cachedNewsBadgeLabel = new Label
        {
            Location = new Point(164, 124),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2),
            BackColor = Color.FromArgb(42, 36, 22),
            ForeColor = gold,
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            Text = "Saved from last connection",
            UseMnemonic = false,
            Visible = false,
        };

        this._viewAllNewsButton = new Button
        {
            Location = new Point(392, 121),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(86, 40),
            Padding = new Padding(8, 2, 8, 2),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            FlatStyle = FlatStyle.Flat,
            BackColor = cardBg,
            ForeColor = gold,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Text = "View all ›",
            TextAlign = ContentAlignment.MiddleRight,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._viewAllNewsButton.FlatAppearance.BorderSize = 0;
        this._viewAllNewsButton.Click += this.ViewNewsButtonClick;

        this._newsPreviewInnerPanel = new Panel
        {
            Location = new Point(18, 152),
            Size = new Size(474, 94),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = innerBg,
            Padding = new Padding(12, 10, 12, 10),
            Cursor = Cursors.Hand,
        };
        this._newsPreviewInnerPanel.Paint += this.CardBorderPaint;
        this._newsPreviewInnerPanel.Click += this.ViewNewsButtonClick;

        this._newsPreviewKindLabel = new Label
        {
            Location = new Point(12, 10),
            AutoSize = true,
            Padding = new Padding(6, 1, 6, 1),
            BackColor = Color.FromArgb(38, 48, 40),
            ForeColor = gold,
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            Text = "News",
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        this._newsPreviewKindLabel.Click += this.ViewNewsButtonClick;

        this._newsPreviewTimeLabel = new Label
        {
            Location = new Point(120, 11),
            Size = new Size(340, 16),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleRight,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        this._newsPreviewTimeLabel.Click += this.ViewNewsButtonClick;

        this._newsPreviewTitleLabel = new Label
        {
            Location = new Point(12, 32),
            Size = new Size(448, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            AutoEllipsis = true,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        this._newsPreviewTitleLabel.Click += this.ViewNewsButtonClick;

        this._newsPreviewSummaryLabel = new Label
        {
            Location = new Point(12, 54),
            Size = new Size(448, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            AutoEllipsis = true,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        this._newsPreviewSummaryLabel.Click += this.ViewNewsButtonClick;

        this._newsPreviewInnerPanel.Controls.Add(this._newsPreviewSummaryLabel);
        this._newsPreviewInnerPanel.Controls.Add(this._newsPreviewTitleLabel);
        this._newsPreviewInnerPanel.Controls.Add(this._newsPreviewTimeLabel);
        this._newsPreviewInnerPanel.Controls.Add(this._newsPreviewKindLabel);

        this._newsPreviewCard.Controls.Add(this._newsPreviewInnerPanel);
        this._newsPreviewCard.Controls.Add(this._viewAllNewsButton);
        this._newsPreviewCard.Controls.Add(this._cachedNewsBadgeLabel);
        this._newsPreviewCard.Controls.Add(this._newsHeaderLabel);
        this._newsPreviewCard.Controls.Add(this._newsDividerPanel);
        this._newsPreviewCard.Controls.Add(this._serverDescriptionLabel);
        this._newsPreviewCard.Controls.Add(this._serverMetaLabel);
        this._newsPreviewCard.Controls.Add(this._serverNameLabel);
        this._newsPreviewCard.Controls.Add(this._selectedServerEyebrowLabel);
        this._newsPreviewCard.Controls.Add(this._serverLogoBox);

        this._leftColumnPanel.Controls.Add(this._newsPreviewCard);
        this._leftColumnPanel.Controls.Add(this._heroPanel);

        // Right column: Play Box
        this._playBoxCard = new DoubleBufferedPanel
        {
            Size = new Size(440, 590),
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            BackColor = cardBg,
            Padding = new Padding(14, 8, 14, 8),
        };
        this._playBoxCard.SuspendLayout();
        this._playBoxCard.Paint += this.CardBorderPaint;

        this._playBoxTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 13,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = cardBg,
        };
        this._playBoxTable.SuspendLayout();
        this._playBoxTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._playBoxTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        this._serversHeaderTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 4),
            Padding = Padding.Empty,
            BackColor = cardBg,
        };
        this._serversHeaderTable.SuspendLayout();
        this._serversHeaderTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        this._serversHeaderTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        this._serversHeaderTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        this._serversHeaderLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            MinimumSize = new Size(0, 28),
            Margin = Padding.Empty,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            Text = "Servers",
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };

        this._serverMenuButton = new Button
        {
            Size = new Size(40, 40),
            MinimumSize = new Size(40, 40),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "⋯",
            TextAlign = ContentAlignment.MiddleCenter,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._serverMenuButton.FlatAppearance.BorderColor = borderMuted;
        this._serverMenuButton.FlatAppearance.BorderSize = 1;
        this._serverMenuButton.Click += this.ServerMenuButtonClick;

        this._serversHeaderTable.Controls.Add(this._serversHeaderLabel, 0, 0);
        this._serversHeaderTable.Controls.Add(this._serverMenuButton, 1, 0);

        this._serverCardsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            MaximumSize = new Size(0, 148),
            Margin = new Padding(0, 0, 0, 8),
            Padding = Padding.Empty,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = cardBg,
        };

        this._seasonLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 4),
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Text = "Choose season",
            UseMnemonic = false,
        };

        this._realmChipsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 0, 0, 4),
            Padding = Padding.Empty,
            AutoScroll = false,
            WrapContents = true,
            BackColor = cardBg,
        };

        this._offlineHintLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4),
            ForeColor = Color.FromArgb(245, 166, 143),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Text = string.Empty,
            Visible = false,
            UseMnemonic = false,
        };

        this._progressLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4),
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            Text = string.Empty,
            Visible = false,
            UseMnemonic = false,
        };

        this._updateProgressBar = new ProgressBar
        {
            Dock = DockStyle.Fill,
            Height = 10,
            MinimumSize = new Size(0, 8),
            Margin = new Padding(0, 0, 0, 6),
            Visible = false,
        };

        this._signInHintLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2),
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Text = LauncherLocalization.Get("JoinSignInHint", "en"),
            Visible = true,
            UseMnemonic = false,
        };

        this._playButton = new Button
        {
            Dock = DockStyle.Fill,
            Size = new Size(358, 48),
            MinimumSize = new Size(280, 46),
            Margin = new Padding(0, 4, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = gold,
            ForeColor = darkInk,
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            Text = "▷ Play",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._playButton.FlatAppearance.BorderColor = gold;
        this._playButton.FlatAppearance.BorderSize = 1;
        this._playButton.Click += this.PlayButtonClick;
        this._playButton.Paint += this.PlayButtonPaint;

        this._secondaryWebTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 6, 0, 0),
            Padding = Padding.Empty,
            BackColor = cardBg,
        };
        this._secondaryWebTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        this._secondaryWebTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        this._secondaryWebTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._secondaryWebTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        this._signInWebsiteButton = new Button
        {
            Dock = DockStyle.Fill,
            Size = new Size(174, 40),
            MinimumSize = new Size(140, 40),
            Margin = new Padding(0, 0, 4, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Text = "Web sign in",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._signInWebsiteButton.FlatAppearance.BorderColor = borderMuted;
        this._signInWebsiteButton.FlatAppearance.BorderSize = 1;
        this._signInWebsiteButton.Click += this.SignInWebsiteButtonClick;

        this._playInBrowserButton = new Button
        {
            Dock = DockStyle.Fill,
            Size = new Size(174, 40),
            MinimumSize = new Size(140, 40),
            Margin = new Padding(4, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Text = "Play on web ›",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._playInBrowserButton.FlatAppearance.BorderColor = borderMuted;
        this._playInBrowserButton.FlatAppearance.BorderSize = 1;
        this._playInBrowserButton.Click += this.PlayInBrowserButtonClick;

        this._secondaryWebTable.Controls.Add(this._signInWebsiteButton, 0, 0);
        this._secondaryWebTable.Controls.Add(this._playInBrowserButton, 1, 0);

        this._playOnPhoneButton = new Button
        {
            Dock = DockStyle.Fill,
            Size = new Size(174, 40),
            MinimumSize = new Size(140, 40),
            Margin = new Padding(0, 6, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Text = LauncherLocalization.Get("PlayOnPhone", "en"),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Visible = false,
        };
        this._playOnPhoneButton.FlatAppearance.BorderColor = borderMuted;
        this._playOnPhoneButton.FlatAppearance.BorderSize = 1;
        this._playOnPhoneButton.Click += this.PlayOnPhoneButtonClick;
        this._secondaryWebTable.Controls.Add(this._playOnPhoneButton, 0, 1);
        this._secondaryWebTable.SetColumnSpan(this._playOnPhoneButton, 2);

        this._usePasswordButton = new Button
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 40),
            Margin = new Padding(0, 4, 0, 0),
            Padding = new Padding(10, 4, 10, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = innerBg,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = LauncherLocalization.Get("UsePasswordInstead", "en"),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._usePasswordButton.FlatAppearance.BorderColor = borderMuted;
        this._usePasswordButton.FlatAppearance.BorderSize = 1;
        this._usePasswordButton.Click += this.UsePasswordButtonClick;

        this._passwordRowPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = innerBg,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 4, 0, 0),
            Visible = false,
        };
        this._passwordTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = innerBg,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        this._passwordTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        this._passwordTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        this._passwordUsernameLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 4),
            ForeColor = textMuted,
            Text = LauncherLocalization.Get("Username", "en"),
            UseMnemonic = false,
        };
        this._usernameTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 4),
            BackColor = windowBg,
            ForeColor = textLight,
        };
        this._passwordLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 4),
            ForeColor = textMuted,
            Text = LauncherLocalization.Get("Password", "en"),
            UseMnemonic = false,
        };
        this._passwordTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 4),
            BackColor = windowBg,
            ForeColor = textLight,
            UseSystemPasswordChar = true,
        };
        this._passwordTextBox.KeyDown += this.PasswordTextBoxKeyDown;
        this._rememberShowRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = innerBg,
            Margin = new Padding(0, 2, 0, 0),
            Padding = Padding.Empty,
        };
        this._rememberShowRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        this._rememberShowRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        this._rememberMeCheckBox = new CheckBox
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 8, 0),
            ForeColor = textLight,
            Text = LauncherLocalization.Get("RememberMe", "en"),
            Checked = false,
            UseMnemonic = false,
        };
        this._rememberMeCheckBox.CheckedChanged += this.RememberMeCheckedChanged;
        this._showPasswordButton = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            MinimumSize = new Size(52, 24),
            Margin = Padding.Empty,
            Padding = new Padding(8, 2, 8, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = btnBg,
            ForeColor = textLight,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Text = LauncherLocalization.Get("ShowPassword", "en"),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._showPasswordButton.FlatAppearance.BorderColor = borderMuted;
        this._showPasswordButton.FlatAppearance.BorderSize = 1;
        this._showPasswordButton.Click += this.ShowPasswordButtonClick;
        this._rememberShowRow.Controls.Add(this._rememberMeCheckBox, 0, 0);
        this._rememberShowRow.Controls.Add(this._showPasswordButton, 1, 0);
        this._passwordSignInPlayButton = new Button
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 34),
            Margin = new Padding(0, 6, 0, 0),
            Padding = new Padding(10, 4, 10, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = gold,
            ForeColor = Color.FromArgb(14, 16, 15),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Text = LauncherLocalization.Get("SignInAndPlay", "en"),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        this._passwordSignInPlayButton.FlatAppearance.BorderColor = gold;
        this._passwordSignInPlayButton.FlatAppearance.BorderSize = 1;
        this._passwordSignInPlayButton.Click += this.PasswordSignInPlayButtonClick;
        this._passwordTable.Controls.Add(this._passwordUsernameLabel, 0, 0);
        this._passwordTable.Controls.Add(this._usernameTextBox, 1, 0);
        this._passwordTable.Controls.Add(this._passwordLabel, 0, 1);
        this._passwordTable.Controls.Add(this._passwordTextBox, 1, 1);
        this._passwordTable.Controls.Add(this._rememberShowRow, 1, 2);
        this._passwordTable.Controls.Add(this._passwordSignInPlayButton, 0, 3);
        this._passwordTable.SetColumnSpan(this._passwordSignInPlayButton, 2);
        this._passwordRowPanel.Controls.Add(this._passwordTable);

        this._playBoxTable.Controls.Add(this._serversHeaderTable, 0, 0);
        this._playBoxTable.Controls.Add(this._serverCardsPanel, 0, 1);
        this._playBoxTable.Controls.Add(this._seasonLabel, 0, 2);
        this._playBoxTable.Controls.Add(this._realmChipsPanel, 0, 3);
        this._playBoxTable.Controls.Add(this._offlineHintLabel, 0, 4);
        this._playBoxTable.Controls.Add(this._progressLabel, 0, 5);
        this._playBoxTable.Controls.Add(this._updateProgressBar, 0, 6);
        this._desktopShortcutCheckBox = new CheckBox
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 0, 0),
            ForeColor = textLight,
            Text = LauncherLocalization.Get("PutShortcutOnDesktop", "en"),
            Checked = false,
            TabStop = false,
            UseMnemonic = false,
        };
        this._desktopShortcutCheckBox.CheckedChanged += this.DesktopShortcutCheckedChanged;

        this._playBoxTable.Controls.Add(this._signInHintLabel, 0, 7);
        this._playBoxTable.Controls.Add(this._playButton, 0, 8);
        this._playBoxTable.Controls.Add(this._desktopShortcutCheckBox, 0, 9);
        this._playBoxTable.Controls.Add(this._secondaryWebTable, 0, 10);
        this._playBoxTable.Controls.Add(this._usePasswordButton, 0, 11);
        this._playBoxTable.Controls.Add(this._passwordRowPanel, 0, 12);

        this._playBoxCard.Controls.Add(this._playBoxTable);

        this._shellTable.Controls.Add(this._leftColumnPanel, 0, 0);
        this._shellTable.Controls.Add(this._playBoxCard, 1, 0);

        // Hidden auxiliary triggers for support diagnostics
        this._repairButton = new Button { Text = "Repair files" };
        this._repairButton.Click += this.RepairButtonClick;
        this._reportProblemButton = new Button { Text = "Report a problem" };
        this._reportProblemButton.Click += this.ReportProblemButtonClick;

        this._creditFooterPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            BackColor = Color.FromArgb(19, 24, 21),
            Padding = new Padding(12, 0, 12, 0),
            Visible = true,
        };
        this._developerCreditLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 16, 0),
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8F),
            Text = LauncherLocalization.Get("DeveloperCredit", "en"),
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
            Visible = true,
        };
        this._creditFooterLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            ForeColor = textMuted,
            Font = new Font("Segoe UI", 8F),
            Text = LauncherLocalization.Get("HostDisclaimerSuffix", "en"),
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
            Visible = true,
        };
        var creditRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Color.Transparent,
        };
        creditRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        creditRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        creditRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        creditRow.Controls.Add(this._developerCreditLabel, 0, 0);
        creditRow.Controls.Add(this._creditFooterLabel, 1, 0);
        this._creditFooterPanel.Controls.Add(creditRow);

        this.Controls.Add(this._bodyScrollHost);
        this._bodyScrollHost.Controls.Add(this._shellTable);
        this.Controls.Add(this._creditFooterPanel);
        this.Controls.Add(this._topBarPanel);
        this.Text = "HenryN Mu Online";
        this._serversHeaderTable.ResumeLayout(false);
        this._serversHeaderTable.PerformLayout();
        this._playBoxTable.ResumeLayout(false);
        this._playBoxTable.PerformLayout();
        this._playBoxCard.ResumeLayout(false);
        this._leftColumnPanel.ResumeLayout(false);
        this._shellTable.ResumeLayout(false);
        this._bodyScrollHost.ResumeLayout(false);
        this.ResumeLayout(false);
        this.PerformLayout();
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
        }
    }
}
