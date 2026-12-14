#nullable enable
namespace HNMO.ClientLauncher
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer? components = null;

        private System.Windows.Forms.Panel _sidebarPanel = null!;
        private System.Windows.Forms.Label _serversHeaderLabel = null!;
        private System.Windows.Forms.ListBox _serversListBox = null!;
        private System.Windows.Forms.Label _lanHeaderLabel = null!;
        private System.Windows.Forms.ListBox _lanListBox = null!;
        private System.Windows.Forms.Button _addServerButton = null!;
        private System.Windows.Forms.Button _settingsButton = null!;
        private System.Windows.Forms.Button _langToggleButton = null!;

        private System.Windows.Forms.Panel _mainPanel = null!;
        private System.Windows.Forms.Label _serverNameLabel = null!;
        private System.Windows.Forms.Label _serverStatusLabel = null!;
        private System.Windows.Forms.Label _serverStatsLabel = null!;
        private System.Windows.Forms.Label _serverDescriptionLabel = null!;
        private System.Windows.Forms.Label _newsHeaderLabel = null!;
        private System.Windows.Forms.TextBox _newsTextBox = null!;
        private System.Windows.Forms.Label _seasonLabel = null!;
        private System.Windows.Forms.ComboBox _seasonComboBox = null!;
        private System.Windows.Forms.CheckBox _rememberMeCheckBox = null!;
        private System.Windows.Forms.Label _usernameLabel = null!;
        private System.Windows.Forms.TextBox _usernameTextBox = null!;
        private System.Windows.Forms.Label _passwordLabel = null!;
        private System.Windows.Forms.TextBox _passwordTextBox = null!;
        private System.Windows.Forms.ProgressBar _updateProgressBar = null!;
        private System.Windows.Forms.Label _progressLabel = null!;
        private System.Windows.Forms.Button _playButton = null!;
        private System.Windows.Forms.LinkLabel _playInBrowserLink = null!;
        private System.Windows.Forms.Button _repairButton = null!;
        private System.Windows.Forms.Button _reportProblemButton = null!;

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
            this._serversHeaderLabel = new System.Windows.Forms.Label();
            this._serversListBox = new System.Windows.Forms.ListBox();
            this._lanHeaderLabel = new System.Windows.Forms.Label();
            this._lanListBox = new System.Windows.Forms.ListBox();
            this._addServerButton = new System.Windows.Forms.Button();
            this._settingsButton = new System.Windows.Forms.Button();
            this._langToggleButton = new System.Windows.Forms.Button();

            this._mainPanel = new System.Windows.Forms.Panel();
            this._serverNameLabel = new System.Windows.Forms.Label();
            this._serverStatusLabel = new System.Windows.Forms.Label();
            this._serverStatsLabel = new System.Windows.Forms.Label();
            this._serverDescriptionLabel = new System.Windows.Forms.Label();
            this._newsHeaderLabel = new System.Windows.Forms.Label();
            this._newsTextBox = new System.Windows.Forms.TextBox();
            this._seasonLabel = new System.Windows.Forms.Label();
            this._seasonComboBox = new System.Windows.Forms.ComboBox();
            this._rememberMeCheckBox = new System.Windows.Forms.CheckBox();
            this._usernameLabel = new System.Windows.Forms.Label();
            this._usernameTextBox = new System.Windows.Forms.TextBox();
            this._passwordLabel = new System.Windows.Forms.Label();
            this._passwordTextBox = new System.Windows.Forms.TextBox();
            this._updateProgressBar = new System.Windows.Forms.ProgressBar();
            this._progressLabel = new System.Windows.Forms.Label();
            this._playButton = new System.Windows.Forms.Button();
            this._playInBrowserLink = new System.Windows.Forms.LinkLabel();
            this._repairButton = new System.Windows.Forms.Button();
            this._reportProblemButton = new System.Windows.Forms.Button();

            this._sidebarPanel.SuspendLayout();
            this._mainPanel.SuspendLayout();
            this.SuspendLayout();

            var bgDark = System.Drawing.Color.FromArgb(20, 22, 28);
            var bgSide = System.Drawing.Color.FromArgb(28, 31, 40);
            var bgCard = System.Drawing.Color.FromArgb(36, 40, 52);
            var gold = System.Drawing.Color.FromArgb(218, 174, 86);
            var textLight = System.Drawing.Color.FromArgb(236, 238, 244);
            var textMuted = System.Drawing.Color.FromArgb(165, 172, 188);

            // Sidebar
            this._sidebarPanel.BackColor = bgSide;
            this._sidebarPanel.Dock = System.Windows.Forms.DockStyle.Left;
            this._sidebarPanel.Width = 270;
            this._sidebarPanel.Padding = new System.Windows.Forms.Padding(12);

            this._serversHeaderLabel.ForeColor = gold;
            this._serversHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 10F, System.Drawing.FontStyle.Bold);
            this._serversHeaderLabel.Location = new System.Drawing.Point(12, 12);
            this._serversHeaderLabel.Size = new System.Drawing.Size(244, 22);
            this._serversHeaderLabel.Text = "Servers";

            this._serversListBox.BackColor = bgCard;
            this._serversListBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this._serversListBox.ForeColor = textLight;
            this._serversListBox.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._serversListBox.Location = new System.Drawing.Point(12, 38);
            this._serversListBox.Size = new System.Drawing.Size(244, 195);
            this._serversListBox.SelectedIndexChanged += this.ServersListBoxSelectedIndexChanged;

            this._lanHeaderLabel.ForeColor = textMuted;
            this._lanHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this._lanHeaderLabel.Location = new System.Drawing.Point(12, 242);
            this._lanHeaderLabel.Size = new System.Drawing.Size(244, 20);
            this._lanHeaderLabel.Text = "Found on your network";

            this._lanListBox.BackColor = bgCard;
            this._lanListBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this._lanListBox.ForeColor = textLight;
            this._lanListBox.Font = new System.Drawing.Font("Segoe UI", 9F);
            this._lanListBox.Location = new System.Drawing.Point(12, 266);
            this._lanListBox.Size = new System.Drawing.Size(244, 90);
            this._lanListBox.DoubleClick += this.LanListBoxDoubleClick;

            this._addServerButton.BackColor = bgCard;
            this._addServerButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._addServerButton.ForeColor = gold;
            this._addServerButton.Location = new System.Drawing.Point(12, 368);
            this._addServerButton.Size = new System.Drawing.Size(244, 34);
            this._addServerButton.Text = "+ Add server by URL";
            this._addServerButton.Click += this.AddServerButtonClick;

            this._settingsButton.BackColor = bgCard;
            this._settingsButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._settingsButton.ForeColor = textLight;
            this._settingsButton.Location = new System.Drawing.Point(12, 412);
            this._settingsButton.Size = new System.Drawing.Size(164, 32);
            this._settingsButton.Text = "Settings";
            this._settingsButton.Click += this.SettingsButtonClick;

            this._langToggleButton.BackColor = bgCard;
            this._langToggleButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._langToggleButton.ForeColor = gold;
            this._langToggleButton.Location = new System.Drawing.Point(184, 412);
            this._langToggleButton.Size = new System.Drawing.Size(72, 32);
            this._langToggleButton.Text = "EN / VI";
            this._langToggleButton.Click += this.LangToggleButtonClick;

            this._sidebarPanel.Controls.AddRange(new System.Windows.Forms.Control[]
            {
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
            this._mainPanel.Padding = new System.Windows.Forms.Padding(20);

            this._serverNameLabel.ForeColor = textLight;
            this._serverNameLabel.Font = new System.Drawing.Font("Segoe UI", 16F, System.Drawing.FontStyle.Bold);
            this._serverNameLabel.Location = new System.Drawing.Point(24, 16);
            this._serverNameLabel.Size = new System.Drawing.Size(490, 32);
            this._serverNameLabel.Text = "HNMO Launcher";

            this._serverStatusLabel.ForeColor = gold;
            this._serverStatusLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this._serverStatusLabel.Location = new System.Drawing.Point(24, 50);
            this._serverStatusLabel.Size = new System.Drawing.Size(490, 20);
            this._serverStatusLabel.Text = "Online";

            this._serverStatsLabel.ForeColor = textMuted;
            this._serverStatsLabel.Font = new System.Drawing.Font("Segoe UI", 9F);
            this._serverStatsLabel.Location = new System.Drawing.Point(24, 72);
            this._serverStatsLabel.Size = new System.Drawing.Size(490, 20);
            this._serverStatsLabel.Text = "Players online: 0 | Ping: -- | Last played: Never";

            this._serverDescriptionLabel.ForeColor = textLight;
            this._serverDescriptionLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F);
            this._serverDescriptionLabel.Location = new System.Drawing.Point(24, 98);
            this._serverDescriptionLabel.Size = new System.Drawing.Size(490, 36);
            this._serverDescriptionLabel.Text = string.Empty;

            this._newsHeaderLabel.ForeColor = gold;
            this._newsHeaderLabel.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this._newsHeaderLabel.Location = new System.Drawing.Point(24, 138);
            this._newsHeaderLabel.Size = new System.Drawing.Size(490, 20);
            this._newsHeaderLabel.Text = "News";

            this._newsTextBox.BackColor = bgCard;
            this._newsTextBox.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this._newsTextBox.ForeColor = textLight;
            this._newsTextBox.Multiline = true;
            this._newsTextBox.ReadOnly = true;
            this._newsTextBox.Location = new System.Drawing.Point(24, 162);
            this._newsTextBox.Size = new System.Drawing.Size(490, 68);

            this._seasonLabel.ForeColor = textMuted;
            this._seasonLabel.Location = new System.Drawing.Point(24, 242);
            this._seasonLabel.Size = new System.Drawing.Size(90, 22);
            this._seasonLabel.Text = "Season:";

            this._seasonComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._seasonComboBox.BackColor = bgCard;
            this._seasonComboBox.ForeColor = textLight;
            this._seasonComboBox.Location = new System.Drawing.Point(120, 239);
            this._seasonComboBox.Size = new System.Drawing.Size(180, 26);

            this._rememberMeCheckBox.ForeColor = textLight;
            this._rememberMeCheckBox.Location = new System.Drawing.Point(318, 241);
            this._rememberMeCheckBox.Size = new System.Drawing.Size(196, 24);
            this._rememberMeCheckBox.Text = "Remember me (DPAPI)";
            this._rememberMeCheckBox.CheckedChanged += this.RememberMeCheckedChanged;

            this._usernameLabel.ForeColor = textMuted;
            this._usernameLabel.Location = new System.Drawing.Point(24, 276);
            this._usernameLabel.Size = new System.Drawing.Size(90, 22);
            this._usernameLabel.Text = "Account:";

            this._usernameTextBox.BackColor = bgCard;
            this._usernameTextBox.ForeColor = textLight;
            this._usernameTextBox.Location = new System.Drawing.Point(120, 273);
            this._usernameTextBox.Size = new System.Drawing.Size(150, 24);

            this._passwordLabel.ForeColor = textMuted;
            this._passwordLabel.Location = new System.Drawing.Point(282, 276);
            this._passwordLabel.Size = new System.Drawing.Size(74, 22);
            this._passwordLabel.Text = "Password:";

            this._passwordTextBox.BackColor = bgCard;
            this._passwordTextBox.ForeColor = textLight;
            this._passwordTextBox.UseSystemPasswordChar = true;
            this._passwordTextBox.Location = new System.Drawing.Point(360, 273);
            this._passwordTextBox.Size = new System.Drawing.Size(154, 24);

            this._updateProgressBar.Location = new System.Drawing.Point(24, 314);
            this._updateProgressBar.Size = new System.Drawing.Size(490, 14);
            this._updateProgressBar.Visible = false;

            this._progressLabel.ForeColor = textMuted;
            this._progressLabel.Location = new System.Drawing.Point(24, 332);
            this._progressLabel.Size = new System.Drawing.Size(490, 18);
            this._progressLabel.Text = string.Empty;

            this._playButton.BackColor = gold;
            this._playButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._playButton.ForeColor = System.Drawing.Color.FromArgb(20, 22, 28);
            this._playButton.Font = new System.Drawing.Font("Segoe UI", 11F, System.Drawing.FontStyle.Bold);
            this._playButton.Location = new System.Drawing.Point(24, 356);
            this._playButton.Size = new System.Drawing.Size(210, 44);
            this._playButton.Text = "Play";
            this._playButton.Click += this.PlayButtonClick;

            this._repairButton.BackColor = bgCard;
            this._repairButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._repairButton.ForeColor = textLight;
            this._repairButton.Location = new System.Drawing.Point(246, 360);
            this._repairButton.Size = new System.Drawing.Size(128, 36);
            this._repairButton.Text = "Repair files";
            this._repairButton.Click += this.RepairButtonClick;

            this._reportProblemButton.BackColor = bgCard;
            this._reportProblemButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._reportProblemButton.ForeColor = textLight;
            this._reportProblemButton.Location = new System.Drawing.Point(384, 360);
            this._reportProblemButton.Size = new System.Drawing.Size(130, 36);
            this._reportProblemButton.Text = "Report a problem";
            this._reportProblemButton.Click += this.ReportProblemButtonClick;

            this._playInBrowserLink.LinkColor = gold;
            this._playInBrowserLink.ActiveLinkColor = textLight;
            this._playInBrowserLink.Location = new System.Drawing.Point(24, 414);
            this._playInBrowserLink.Size = new System.Drawing.Size(300, 22);
            this._playInBrowserLink.Text = "Play in the browser instead";
            this._playInBrowserLink.LinkClicked += this.PlayInBrowserLinkClicked;

            this._mainPanel.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                this._serverNameLabel,
                this._serverStatusLabel,
                this._serverStatsLabel,
                this._serverDescriptionLabel,
                this._newsHeaderLabel,
                this._newsTextBox,
                this._seasonLabel,
                this._seasonComboBox,
                this._rememberMeCheckBox,
                this._usernameLabel,
                this._usernameTextBox,
                this._passwordLabel,
                this._passwordTextBox,
                this._updateProgressBar,
                this._progressLabel,
                this._playButton,
                this._repairButton,
                this._reportProblemButton,
                this._playInBrowserLink,
            });

            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(810, 460);
            this.Controls.Add(this._mainPanel);
            this.Controls.Add(this._sidebarPanel);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.Name = "MainForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "HNMO Launcher";
            this._sidebarPanel.ResumeLayout(false);
            this._mainPanel.ResumeLayout(false);
            this._mainPanel.PerformLayout();
            this.ResumeLayout(false);
        }
    }
}
