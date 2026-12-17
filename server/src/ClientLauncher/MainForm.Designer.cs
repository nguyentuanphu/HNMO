#nullable enable
namespace HNMO.ClientLauncher
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer? components = null;

        private System.Windows.Forms.Panel _sidebarPanel = null!;
        private System.Windows.Forms.Panel _brandBarPanel = null!;
        private System.Windows.Forms.Label _brandBadgeLabel = null!;
        private System.Windows.Forms.Label _brandTitleLabel = null!;
        private System.Windows.Forms.Label _serversHeaderLabel = null!;
        private System.Windows.Forms.ListBox _serversListBox = null!;
        private System.Windows.Forms.Label _lanHeaderLabel = null!;
        private System.Windows.Forms.ListBox _lanListBox = null!;
        private System.Windows.Forms.Button _addServerButton = null!;
        private System.Windows.Forms.Button _settingsButton = null!;
        private System.Windows.Forms.Button _langToggleButton = null!;

        private System.Windows.Forms.Panel _mainPanel = null!;
        private System.Windows.Forms.PictureBox _serverLogoBox = null!;
        private System.Windows.Forms.Label _serverNameLabel = null!;
        private System.Windows.Forms.Label _serverStatusLabel = null!;
        private System.Windows.Forms.Label _serverStatsLabel = null!;
        private System.Windows.Forms.Label _serverDescriptionLabel = null!;
        private System.Windows.Forms.Label _newsHeaderLabel = null!;
        private System.Windows.Forms.Panel _newsCardPanel = null!;
        private System.Windows.Forms.TextBox _newsTextBox = null!;
        private System.Windows.Forms.Label _seasonLabel = null!;
        private System.Windows.Forms.FlowLayoutPanel _realmChipsPanel = null!;
        private System.Windows.Forms.Button _usePasswordToggleButton = null!;
        private System.Windows.Forms.Panel _passwordRowPanel = null!;
        private System.Windows.Forms.CheckBox _rememberMeCheckBox = null!;
        private System.Windows.Forms.Label _usernameLabel = null!;
        private System.Windows.Forms.TextBox _usernameTextBox = null!;
        private System.Windows.Forms.Label _passwordLabel = null!;
        private System.Windows.Forms.TextBox _passwordTextBox = null!;
        private System.Windows.Forms.ProgressBar _updateProgressBar = null!;
        private System.Windows.Forms.Label _progressLabel = null!;
        private System.Windows.Forms.Button _playButton = null!;
        private System.Windows.Forms.Button _signInWebsiteButton = null!;
        private System.Windows.Forms.Button _repairButton = null!;
        private System.Windows.Forms.Button _reportProblemButton = null!;
        private System.Windows.Forms.LinkLabel _playInBrowserLink = null!;
        private System.Windows.Forms.Panel _creditFooterPanel = null!;
        private System.Windows.Forms.Label _developerCreditLabel = null!;
        private System.Windows.Forms.Label _creditFooterLabel = null!;

        /// <summary>Clean up any resources being used.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (this.components != null))
            {
                this.components.Dispose();
            }

            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this._sidebarPanel = new System.Windows.Forms.Panel();
            this._brandBarPanel = new System.Windows.Forms.Panel();
            this._brandBadgeLabel = new System.Windows.Forms.Label();
            this._brandTitleLabel = new System.Windows.Forms.Label();
            this._serversHeaderLabel = new System.Windows.Forms.Label();
            this._serversListBox = new System.Windows.Forms.ListBox();
            this._lanHeaderLabel = new System.Windows.Forms.Label();
            this._lanListBox = new System.Windows.Forms.ListBox();
            this._addServerButton = new System.Windows.Forms.Button();
            this._settingsButton = new System.Windows.Forms.Button();
            this._langToggleButton = new System.Windows.Forms.Button();

            this._mainPanel = new System.Windows.Forms.Panel();
            this._serverLogoBox = new System.Windows.Forms.PictureBox();
            this._serverNameLabel = new System.Windows.Forms.Label();
            this._serverStatusLabel = new System.Windows.Forms.Label();
            this._serverStatsLabel = new System.Windows.Forms.Label();
            this._serverDescriptionLabel = new System.Windows.Forms.Label();
            this._newsHeaderLabel = new System.Windows.Forms.Label();
            this._newsCardPanel = new System.Windows.Forms.Panel();
            this._newsTextBox = new System.Windows.Forms.TextBox();
            this._seasonLabel = new System.Windows.Forms.Label();
            this._realmChipsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this._usePasswordToggleButton = new System.Windows.Forms.Button();
            this._passwordRowPanel = new System.Windows.Forms.Panel();
            this._rememberMeCheckBox = new System.Windows.Forms.CheckBox();
            this._usernameLabel = new System.Windows.Forms.Label();
            this._usernameTextBox = new System.Windows.Forms.TextBox();
            this._passwordLabel = new System.Windows.Forms.Label();
            this._passwordTextBox = new System.Windows.Forms.TextBox();
            this._updateProgressBar = new System.Windows.Forms.ProgressBar();
            this._progressLabel = new System.Windows.Forms.Label();
            this._playButton = new System.Windows.Forms.Button();
            this._signInWebsiteButton = new System.Windows.Forms.Button();
            this._repairButton = new System.Windows.Forms.Button();
            this._reportProblemButton = new System.Windows.Forms.Button();
            this._playInBrowserLink = new System.Windows.Forms.LinkLabel();
            this._creditFooterPanel = new System.Windows.Forms.Panel();
            this._developerCreditLabel = new System.Windows.Forms.Label();
            this._creditFooterLabel = new System.Windows.Forms.Label();

            this._sidebarPanel.SuspendLayout();
            this._brandBarPanel.SuspendLayout();
            this._mainPanel.SuspendLayout();
            this._newsCardPanel.SuspendLayout();
            this._passwordRowPanel.SuspendLayout();
            this._creditFooterPanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)this._serverLogoBox).BeginInit();
            this.SuspendLayout();

            var bgDark = System.Drawing.Color.FromArgb(18, 22, 31);
            var bgSide = System.Drawing.Color.FromArgb(25, 31, 44);
            var bgCard = System.Drawing.Color.FromArgb(31, 39, 55);
            var borderColor = System.Drawing.Color.FromArgb(46, 56, 77);
            var gold = System.Drawing.Color.FromArgb(224, 175, 76);
            var textLight = System.Drawing.Color.FromArgb(229, 231, 235);
            var textMuted = System.Drawing.Color.FromArgb(148, 163, 184);

            // Sidebar
            this._sidebarPanel.BackColor = bgSide;
            this._sidebarPanel.Dock = System.Windows.Forms.DockStyle.Left;
            this._sidebarPanel.Width = 264;

            this._brandBarPanel.Location = new System.Drawing.Point(14, 14);
            this._brandBarPanel.Size = new System.Drawing.Size(236, 28);

            this._brandBadgeLabel.BackColor = gold;
            this._brandBadgeLabel.ForeColor = bgDark;
            this._brandBadgeLabel.Font = new System.Drawing.Font("Segoe UI", 10F, System.Drawing.FontStyle.Bold);
            this._brandBadgeLabel.Location = new System.Drawing.Point(0, 2);
            this._brandBadgeLabel.Size = new System.Drawing.Size(24, 24);
            this._brandBadgeLabel.Text = "H";
            this._brandBadgeLabel.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;

            this._brandTitleLabel.ForeColor = gold;
            this._brandTitleLabel.Font = new System.Drawing.Font("Segoe UI", 11F, System.Drawing.FontStyle.Bold);
            this._brandTitleLabel.Location = new System.Drawing.Point(32, 2);
            this._brandTitleLabel.Size = new System.Drawing.Size(200, 24);
            this._brandTitleLabel.Text = "HenryN Mu Online";
            this._brandTitleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this._brandTitleLabel.UseMnemonic = false;

            this._brandBarPanel.Controls.Add(this._brandBadgeLabel);
            this._brandBarPanel.Controls.Add(this._brandTitleLabel);

            this._serversHeaderLabel.ForeColor = gold;
            this._serversHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this._serversHeaderLabel.Location = new System.Drawing.Point(14, 52);
            this._serversHeaderLabel.Size = new System.Drawing.Size(236, 20);
            this._serversHeaderLabel.Text = "Servers";

            this._serversListBox.BackColor = bgCard;
            this._serversListBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this._serversListBox.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this._serversListBox.ItemHeight = 44;
            this._serversListBox.ForeColor = textLight;
            this._serversListBox.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._serversListBox.Location = new System.Drawing.Point(14, 76);
            this._serversListBox.Size = new System.Drawing.Size(236, 210);
            this._serversListBox.DrawItem += this.ServersListBoxDrawItem;
            this._serversListBox.SelectedIndexChanged += this.ServersListBoxSelectedIndexChanged;

            this._lanHeaderLabel.ForeColor = textMuted;
            this._lanHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this._lanHeaderLabel.Location = new System.Drawing.Point(14, 296);
            this._lanHeaderLabel.Size = new System.Drawing.Size(236, 20);
            this._lanHeaderLabel.Text = "Found on your network";

            this._lanListBox.BackColor = bgCard;
            this._lanListBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this._lanListBox.ForeColor = textMuted;
            this._lanListBox.Font = new System.Drawing.Font("Segoe UI", 9F);
            this._lanListBox.Location = new System.Drawing.Point(14, 320);
            this._lanListBox.Size = new System.Drawing.Size(236, 92);
            this._lanListBox.DoubleClick += this.LanListBoxDoubleClick;

            this._addServerButton.BackColor = bgSide;
            this._addServerButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._addServerButton.FlatAppearance.BorderColor = gold;
            this._addServerButton.ForeColor = gold;
            this._addServerButton.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this._addServerButton.Location = new System.Drawing.Point(14, 424);
            this._addServerButton.Size = new System.Drawing.Size(236, 34);
            this._addServerButton.Text = "+ Add server by URL";
            this._addServerButton.Click += this.AddServerButtonClick;

            this._settingsButton.BackColor = bgCard;
            this._settingsButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._settingsButton.FlatAppearance.BorderColor = borderColor;
            this._settingsButton.ForeColor = textLight;
            this._settingsButton.Location = new System.Drawing.Point(14, 466);
            this._settingsButton.Size = new System.Drawing.Size(156, 34);
            this._settingsButton.Text = "Settings";
            this._settingsButton.Click += this.SettingsButtonClick;

            this._langToggleButton.BackColor = bgSide;
            this._langToggleButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._langToggleButton.FlatAppearance.BorderColor = gold;
            this._langToggleButton.ForeColor = gold;
            this._langToggleButton.Location = new System.Drawing.Point(178, 466);
            this._langToggleButton.Size = new System.Drawing.Size(72, 34);
            this._langToggleButton.Text = "EN / VI";
            this._langToggleButton.Click += this.LangToggleButtonClick;

            this._sidebarPanel.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                this._brandBarPanel,
                this._serversHeaderLabel,
                this._serversListBox,
                this._lanHeaderLabel,
                this._lanListBox,
                this._addServerButton,
                this._settingsButton,
                this._langToggleButton,
            });

            // Main panel
            this._mainPanel.BackColor = bgDark;
            this._mainPanel.Dock = System.Windows.Forms.DockStyle.Fill;

            this._serverLogoBox.BackColor = bgCard;
            this._serverLogoBox.Location = new System.Drawing.Point(24, 18);
            this._serverLogoBox.Size = new System.Drawing.Size(56, 56);
            this._serverLogoBox.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;

            this._serverNameLabel.ForeColor = textLight;
            this._serverNameLabel.Font = new System.Drawing.Font("Segoe UI", 17F, System.Drawing.FontStyle.Bold);
            this._serverNameLabel.Location = new System.Drawing.Point(92, 16);
            this._serverNameLabel.Size = new System.Drawing.Size(480, 32);
            this._serverNameLabel.Text = "HNMO Launcher";
            this._serverNameLabel.UseMnemonic = false;

            this._serverStatusLabel.ForeColor = System.Drawing.Color.FromArgb(74, 222, 128);
            this._serverStatusLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this._serverStatusLabel.Location = new System.Drawing.Point(94, 50);
            this._serverStatusLabel.Size = new System.Drawing.Size(478, 20);
            this._serverStatusLabel.Text = "Online";

            this._serverStatsLabel.ForeColor = textMuted;
            this._serverStatsLabel.Font = new System.Drawing.Font("Segoe UI", 9F);
            this._serverStatsLabel.Location = new System.Drawing.Point(24, 84);
            this._serverStatsLabel.Size = new System.Drawing.Size(548, 20);
            this._serverStatsLabel.Text = "Players online: 0 | Ping: -- | Last played: Never";

            this._serverDescriptionLabel.ForeColor = textLight;
            this._serverDescriptionLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._serverDescriptionLabel.Location = new System.Drawing.Point(24, 108);
            this._serverDescriptionLabel.Size = new System.Drawing.Size(548, 24);
            this._serverDescriptionLabel.UseMnemonic = false;
            this._serverDescriptionLabel.Text = string.Empty;

            this._newsHeaderLabel.ForeColor = gold;
            this._newsHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this._newsHeaderLabel.Location = new System.Drawing.Point(24, 138);
            this._newsHeaderLabel.Size = new System.Drawing.Size(548, 20);
            this._newsHeaderLabel.Text = "News";

            this._newsCardPanel.BackColor = bgCard;
            this._newsCardPanel.Location = new System.Drawing.Point(24, 162);
            this._newsCardPanel.Size = new System.Drawing.Size(548, 104);
            this._newsCardPanel.Padding = new System.Windows.Forms.Padding(10, 8, 10, 8);

            this._newsTextBox.BackColor = bgCard;
            this._newsTextBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this._newsTextBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this._newsTextBox.ForeColor = textLight;
            this._newsTextBox.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._newsTextBox.Multiline = true;
            this._newsTextBox.ReadOnly = true;
            this._newsTextBox.TabStop = false;
            this._newsCardPanel.Controls.Add(this._newsTextBox);

            this._seasonLabel.ForeColor = textMuted;
            this._seasonLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._seasonLabel.Location = new System.Drawing.Point(24, 280);
            this._seasonLabel.Size = new System.Drawing.Size(78, 28);
            this._seasonLabel.Text = "Season:";
            this._seasonLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;

            this._realmChipsPanel.BackColor = bgDark;
            this._realmChipsPanel.Location = new System.Drawing.Point(104, 276);
            this._realmChipsPanel.Size = new System.Drawing.Size(468, 34);
            this._realmChipsPanel.WrapContents = false;

            this._usePasswordToggleButton.BackColor = bgDark;
            this._usePasswordToggleButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._usePasswordToggleButton.FlatAppearance.BorderSize = 0;
            this._usePasswordToggleButton.ForeColor = textMuted;
            this._usePasswordToggleButton.Font = new System.Drawing.Font("Segoe UI", 8.5F);
            this._usePasswordToggleButton.Location = new System.Drawing.Point(24, 314);
            this._usePasswordToggleButton.Size = new System.Drawing.Size(220, 24);
            this._usePasswordToggleButton.Text = "Use a password instead ▸";
            this._usePasswordToggleButton.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this._usePasswordToggleButton.Click += this.UsePasswordToggleClick;

            this._passwordRowPanel.BackColor = bgSide;
            this._passwordRowPanel.Location = new System.Drawing.Point(24, 340);
            this._passwordRowPanel.Size = new System.Drawing.Size(548, 36);
            this._passwordRowPanel.Visible = false;

            this._usernameLabel.ForeColor = textMuted;
            this._usernameLabel.Location = new System.Drawing.Point(8, 7);
            this._usernameLabel.Size = new System.Drawing.Size(64, 22);
            this._usernameLabel.Text = "Account:";

            this._usernameTextBox.BackColor = bgCard;
            this._usernameTextBox.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this._usernameTextBox.ForeColor = textLight;
            this._usernameTextBox.Location = new System.Drawing.Point(74, 6);
            this._usernameTextBox.Size = new System.Drawing.Size(130, 23);

            this._passwordLabel.ForeColor = textMuted;
            this._passwordLabel.Location = new System.Drawing.Point(212, 7);
            this._passwordLabel.Size = new System.Drawing.Size(68, 22);
            this._passwordLabel.Text = "Password:";

            this._passwordTextBox.BackColor = bgCard;
            this._passwordTextBox.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this._passwordTextBox.ForeColor = textLight;
            this._passwordTextBox.UseSystemPasswordChar = true;
            this._passwordTextBox.Location = new System.Drawing.Point(282, 6);
            this._passwordTextBox.Size = new System.Drawing.Size(130, 23);

            this._rememberMeCheckBox.ForeColor = textLight;
            this._rememberMeCheckBox.Location = new System.Drawing.Point(420, 7);
            this._rememberMeCheckBox.Size = new System.Drawing.Size(124, 22);
            this._rememberMeCheckBox.Text = "Remember me";
            this._rememberMeCheckBox.CheckedChanged += this.RememberMeCheckedChanged;

            this._passwordRowPanel.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                this._usernameLabel,
                this._usernameTextBox,
                this._passwordLabel,
                this._passwordTextBox,
                this._rememberMeCheckBox,
            });

            this._updateProgressBar.Location = new System.Drawing.Point(24, 382);
            this._updateProgressBar.Size = new System.Drawing.Size(548, 10);
            this._updateProgressBar.Visible = false;

            this._progressLabel.ForeColor = textMuted;
            this._progressLabel.Location = new System.Drawing.Point(24, 394);
            this._progressLabel.Size = new System.Drawing.Size(548, 18);
            this._progressLabel.Text = string.Empty;

            this._playButton.BackColor = gold;
            this._playButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._playButton.FlatAppearance.BorderSize = 0;
            this._playButton.ForeColor = bgDark;
            this._playButton.Font = new System.Drawing.Font("Segoe UI", 10.5F, System.Drawing.FontStyle.Bold);
            this._playButton.Location = new System.Drawing.Point(24, 416);
            this._playButton.Size = new System.Drawing.Size(192, 52);
            this._playButton.Text = "Play";
            this._playButton.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this._playButton.Paint += this.PlayButtonPaint;
            this._playButton.Click += this.PlayButtonClick;

            this._signInWebsiteButton.BackColor = bgSide;
            this._signInWebsiteButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._signInWebsiteButton.FlatAppearance.BorderColor = gold;
            this._signInWebsiteButton.ForeColor = gold;
            this._signInWebsiteButton.Font = new System.Drawing.Font("Segoe UI", 8.5F, System.Drawing.FontStyle.Bold);
            this._signInWebsiteButton.Location = new System.Drawing.Point(224, 416);
            this._signInWebsiteButton.Padding = new System.Windows.Forms.Padding(4, 2, 4, 2);
            this._signInWebsiteButton.Size = new System.Drawing.Size(186, 52);
            this._signInWebsiteButton.Text = "Sign in on the website";
            this._signInWebsiteButton.Click += this.SignInWebsiteButtonClick;

            this._repairButton.BackColor = bgCard;
            this._repairButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._repairButton.FlatAppearance.BorderColor = borderColor;
            this._repairButton.ForeColor = textLight;
            this._repairButton.Font = new System.Drawing.Font("Segoe UI", 8.5F);
            this._repairButton.Location = new System.Drawing.Point(418, 414);
            this._repairButton.Padding = new System.Windows.Forms.Padding(0);
            this._repairButton.Size = new System.Drawing.Size(154, 27);
            this._repairButton.Text = "Repair files";
            this._repairButton.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this._repairButton.Click += this.RepairButtonClick;

            this._reportProblemButton.BackColor = bgCard;
            this._reportProblemButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._reportProblemButton.FlatAppearance.BorderColor = borderColor;
            this._reportProblemButton.ForeColor = textLight;
            this._reportProblemButton.Font = new System.Drawing.Font("Segoe UI", 8.5F);
            this._reportProblemButton.Location = new System.Drawing.Point(418, 445);
            this._reportProblemButton.Padding = new System.Windows.Forms.Padding(0);
            this._reportProblemButton.Size = new System.Drawing.Size(154, 27);
            this._reportProblemButton.Text = "Report a problem";
            this._reportProblemButton.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this._reportProblemButton.Click += this.ReportProblemButtonClick;

            this._playInBrowserLink.LinkColor = gold;
            this._playInBrowserLink.ActiveLinkColor = textLight;
            this._playInBrowserLink.Location = new System.Drawing.Point(24, 478);
            this._playInBrowserLink.Size = new System.Drawing.Size(320, 22);
            this._playInBrowserLink.Text = "Play in the browser instead";
            this._playInBrowserLink.LinkClicked += this.PlayInBrowserLinkClicked;

            this._mainPanel.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                this._serverLogoBox,
                this._serverNameLabel,
                this._serverStatusLabel,
                this._serverStatsLabel,
                this._serverDescriptionLabel,
                this._newsHeaderLabel,
                this._newsCardPanel,
                this._seasonLabel,
                this._realmChipsPanel,
                this._usePasswordToggleButton,
                this._passwordRowPanel,
                this._updateProgressBar,
                this._progressLabel,
                this._playButton,
                this._signInWebsiteButton,
                this._repairButton,
                this._reportProblemButton,
                this._playInBrowserLink,
            });

            this._creditFooterPanel.BackColor = bgSide;
            this._creditFooterPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            this._creditFooterPanel.Height = 32;
            this._creditFooterPanel.Padding = new System.Windows.Forms.Padding(12, 0, 12, 0);
            this._creditFooterPanel.Visible = true;

            this._developerCreditLabel.Dock = System.Windows.Forms.DockStyle.Left;
            this._developerCreditLabel.AutoSize = true;
            this._developerCreditLabel.Padding = new System.Windows.Forms.Padding(0, 0, 16, 0);
            this._developerCreditLabel.ForeColor = textMuted;
            this._developerCreditLabel.Font = new System.Drawing.Font("Segoe UI", 8F);
            this._developerCreditLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this._developerCreditLabel.UseMnemonic = false;
            this._developerCreditLabel.Text = "Powered by HNMO, developed by HenryN";
            this._developerCreditLabel.Visible = true;

            this._creditFooterLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._creditFooterLabel.ForeColor = textMuted;
            this._creditFooterLabel.Font = new System.Drawing.Font("Segoe UI", 8F);
            this._creditFooterLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this._creditFooterLabel.UseMnemonic = false;
            this._creditFooterLabel.Text = " · HNMO Developments only develops the software; this server is run by its host.";
            this._creditFooterLabel.Visible = true;
            this._creditFooterPanel.Controls.Add(this._creditFooterLabel);
            this._creditFooterPanel.Controls.Add(this._developerCreditLabel);

            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(860, 546);
            this.Controls.Add(this._mainPanel);
            this.Controls.Add(this._sidebarPanel);
            this.Controls.Add(this._creditFooterPanel);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.Name = "MainForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "HenryN Mu Online";
            this._sidebarPanel.ResumeLayout(false);
            this._brandBarPanel.ResumeLayout(false);
            this._mainPanel.ResumeLayout(false);
            this._newsCardPanel.ResumeLayout(false);
            this._newsCardPanel.PerformLayout();
            this._passwordRowPanel.ResumeLayout(false);
            this._passwordRowPanel.PerformLayout();
            this._creditFooterPanel.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)this._serverLogoBox).EndInit();
            this.ResumeLayout(false);
        }
    }
}
