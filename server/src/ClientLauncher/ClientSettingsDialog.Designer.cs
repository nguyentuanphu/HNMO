#nullable enable
namespace HNMO.ClientLauncher
{
    partial class ClientSettingsDialog
    {
        private System.ComponentModel.IContainer? components = null;

        private System.Windows.Forms.CheckBox windowModeCheckBox = null!;
        private System.Windows.Forms.CheckBox musicActiveCheckBox = null!;
        private System.Windows.Forms.CheckBox soundActiveCheckBox = null!;
        private System.Windows.Forms.GroupBox groupBox3 = null!;
        private System.Windows.Forms.TrackBar soundVolumeTrackBar = null!;
        private System.Windows.Forms.Label volumeValueLabel = null!;
        private System.Windows.Forms.TrackBar musicVolumeTrackBar = null!;
        private System.Windows.Forms.Label musicVolumeValueLabel = null!;
        private System.Windows.Forms.GroupBox groupBox4 = null!;
        private System.Windows.Forms.ComboBox clientLanguageComboBox = null!;
        private System.Windows.Forms.Button saveButton = null!;
        private System.Windows.Forms.Button closeButton = null!;
        private System.Windows.Forms.GroupBox groupBox5 = null!;
        private System.Windows.Forms.ComboBox clientResolutionComboBox = null!;
        private System.Windows.Forms.GroupBox groupBox1 = null!;
        private System.Windows.Forms.ComboBox colorDepthComboBox = null!;
        private System.Windows.Forms.GroupBox groupBoxGraphics = null!;
        private System.Windows.Forms.ComboBox graphicsPresetComboBox = null!;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            this.ReleaseIconResources(disposing);
            if (disposing && (this.components != null))
            {
                this.components.Dispose();
            }

            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            var bgDark = System.Drawing.Color.FromArgb(18, 22, 31);
            var bgCard = System.Drawing.Color.FromArgb(25, 31, 44);
            var bgInput = System.Drawing.Color.FromArgb(31, 39, 55);
            var gold = System.Drawing.Color.FromArgb(224, 175, 76);
            var textLight = System.Drawing.Color.FromArgb(229, 231, 235);
            var textMuted = System.Drawing.Color.FromArgb(148, 163, 184);

            this.windowModeCheckBox = new System.Windows.Forms.CheckBox();
            this.musicActiveCheckBox = new System.Windows.Forms.CheckBox();
            this.soundActiveCheckBox = new System.Windows.Forms.CheckBox();
            this.groupBox3 = new System.Windows.Forms.GroupBox();
            this.soundVolumeTrackBar = new System.Windows.Forms.TrackBar();
            this.volumeValueLabel = new System.Windows.Forms.Label();
            this.musicVolumeTrackBar = new System.Windows.Forms.TrackBar();
            this.musicVolumeValueLabel = new System.Windows.Forms.Label();
            this.groupBox4 = new System.Windows.Forms.GroupBox();
            this.clientLanguageComboBox = new System.Windows.Forms.ComboBox();
            this.saveButton = new System.Windows.Forms.Button();
            this.closeButton = new System.Windows.Forms.Button();
            this.groupBox5 = new System.Windows.Forms.GroupBox();
            this.clientResolutionComboBox = new System.Windows.Forms.ComboBox();
            this.groupBox1 = new System.Windows.Forms.GroupBox();
            this.colorDepthComboBox = new System.Windows.Forms.ComboBox();
            this.groupBoxGraphics = new System.Windows.Forms.GroupBox();
            this.graphicsPresetComboBox = new System.Windows.Forms.ComboBox();

            this.groupBox3.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)this.soundVolumeTrackBar).BeginInit();
            ((System.ComponentModel.ISupportInitialize)this.musicVolumeTrackBar).BeginInit();
            this.groupBox4.SuspendLayout();
            this.groupBox5.SuspendLayout();
            this.groupBox1.SuspendLayout();
            this.groupBoxGraphics.SuspendLayout();
            this.SuspendLayout();

            // Screen Resolution
            this.groupBox5.BackColor = bgCard;
            this.groupBox5.ForeColor = gold;
            this.groupBox5.Location = new System.Drawing.Point(16, 14);
            this.groupBox5.Size = new System.Drawing.Size(340, 56);
            this.groupBox5.TabStop = false;
            this.groupBox5.Text = "Screen Resolution";
            this.groupBox5.Controls.Add(this.clientResolutionComboBox);

            this.clientResolutionComboBox.BackColor = bgInput;
            this.clientResolutionComboBox.ForeColor = textLight;
            this.clientResolutionComboBox.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.clientResolutionComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.clientResolutionComboBox.Location = new System.Drawing.Point(10, 22);
            this.clientResolutionComboBox.Size = new System.Drawing.Size(320, 24);

            // Color Depth
            this.groupBox1.BackColor = bgCard;
            this.groupBox1.ForeColor = gold;
            this.groupBox1.Location = new System.Drawing.Point(16, 78);
            this.groupBox1.Size = new System.Drawing.Size(164, 56);
            this.groupBox1.TabStop = false;
            this.groupBox1.Text = "Color Depth";
            this.groupBox1.Controls.Add(this.colorDepthComboBox);

            this.colorDepthComboBox.BackColor = bgInput;
            this.colorDepthComboBox.ForeColor = textLight;
            this.colorDepthComboBox.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.colorDepthComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.colorDepthComboBox.Location = new System.Drawing.Point(10, 22);
            this.colorDepthComboBox.Size = new System.Drawing.Size(144, 24);

            // Graphics Preset
            this.groupBoxGraphics.BackColor = bgCard;
            this.groupBoxGraphics.ForeColor = gold;
            this.groupBoxGraphics.Location = new System.Drawing.Point(192, 78);
            this.groupBoxGraphics.Size = new System.Drawing.Size(164, 56);
            this.groupBoxGraphics.TabStop = false;
            this.groupBoxGraphics.Text = "Graphics:";
            this.groupBoxGraphics.Controls.Add(this.graphicsPresetComboBox);

            this.graphicsPresetComboBox.BackColor = bgInput;
            this.graphicsPresetComboBox.ForeColor = textLight;
            this.graphicsPresetComboBox.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.graphicsPresetComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.graphicsPresetComboBox.Location = new System.Drawing.Point(10, 22);
            this.graphicsPresetComboBox.Size = new System.Drawing.Size(144, 24);

            // Sound
            this.groupBox3.BackColor = bgCard;
            this.groupBox3.ForeColor = gold;
            this.groupBox3.Location = new System.Drawing.Point(16, 142);
            this.groupBox3.Size = new System.Drawing.Size(340, 168);
            this.groupBox3.TabStop = false;
            this.groupBox3.Text = "Sound";
            this.groupBox3.Controls.Add(this.soundActiveCheckBox);
            this.groupBox3.Controls.Add(this.soundVolumeTrackBar);
            this.groupBox3.Controls.Add(this.volumeValueLabel);
            this.groupBox3.Controls.Add(this.musicActiveCheckBox);
            this.groupBox3.Controls.Add(this.musicVolumeTrackBar);
            this.groupBox3.Controls.Add(this.musicVolumeValueLabel);

            this.soundActiveCheckBox.AutoSize = true;
            this.soundActiveCheckBox.ForeColor = textLight;
            this.soundActiveCheckBox.Location = new System.Drawing.Point(12, 22);
            this.soundActiveCheckBox.Text = "Sound Effects";

            this.soundVolumeTrackBar.BackColor = bgCard;
            this.soundVolumeTrackBar.Location = new System.Drawing.Point(10, 44);
            this.soundVolumeTrackBar.Maximum = 10;
            this.soundVolumeTrackBar.Minimum = 0;
            this.soundVolumeTrackBar.Size = new System.Drawing.Size(276, 45);
            this.soundVolumeTrackBar.TickStyle = System.Windows.Forms.TickStyle.BottomRight;
            this.soundVolumeTrackBar.ValueChanged += this.SoundVolumeTrackBarValueChanged;

            this.volumeValueLabel.ForeColor = textMuted;
            this.volumeValueLabel.Location = new System.Drawing.Point(290, 48);
            this.volumeValueLabel.Size = new System.Drawing.Size(42, 22);
            this.volumeValueLabel.Text = "5 / 10";
            this.volumeValueLabel.TextAlign = System.Drawing.ContentAlignment.MiddleRight;

            this.musicActiveCheckBox.AutoSize = true;
            this.musicActiveCheckBox.ForeColor = textLight;
            this.musicActiveCheckBox.Location = new System.Drawing.Point(12, 92);
            this.musicActiveCheckBox.Text = "Background Music";

            this.musicVolumeTrackBar.BackColor = bgCard;
            this.musicVolumeTrackBar.Location = new System.Drawing.Point(10, 114);
            this.musicVolumeTrackBar.Maximum = 10;
            this.musicVolumeTrackBar.Minimum = 0;
            this.musicVolumeTrackBar.Size = new System.Drawing.Size(276, 45);
            this.musicVolumeTrackBar.TickStyle = System.Windows.Forms.TickStyle.BottomRight;
            this.musicVolumeTrackBar.ValueChanged += this.MusicVolumeTrackBarValueChanged;

            this.musicVolumeValueLabel.ForeColor = textMuted;
            this.musicVolumeValueLabel.Location = new System.Drawing.Point(290, 118);
            this.musicVolumeValueLabel.Size = new System.Drawing.Size(42, 22);
            this.musicVolumeValueLabel.Text = "5 / 10";
            this.musicVolumeValueLabel.TextAlign = System.Drawing.ContentAlignment.MiddleRight;

            // Language
            this.groupBox4.BackColor = bgCard;
            this.groupBox4.ForeColor = gold;
            this.groupBox4.Location = new System.Drawing.Point(16, 318);
            this.groupBox4.Size = new System.Drawing.Size(340, 56);
            this.groupBox4.TabStop = false;
            this.groupBox4.Text = "Language";
            this.groupBox4.Controls.Add(this.clientLanguageComboBox);

            this.clientLanguageComboBox.BackColor = bgInput;
            this.clientLanguageComboBox.ForeColor = textLight;
            this.clientLanguageComboBox.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.clientLanguageComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.clientLanguageComboBox.Items.AddRange(new object[] { "English", "Tiếng Việt" });
            this.clientLanguageComboBox.Location = new System.Drawing.Point(10, 22);
            this.clientLanguageComboBox.Size = new System.Drawing.Size(320, 24);

            // Window Mode
            this.windowModeCheckBox.AutoSize = true;
            this.windowModeCheckBox.ForeColor = textLight;
            this.windowModeCheckBox.Location = new System.Drawing.Point(18, 386);
            this.windowModeCheckBox.Text = "Window Mode";

            // Save & Cancel
            this.saveButton.BackColor = gold;
            this.saveButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.saveButton.FlatAppearance.BorderSize = 0;
            this.saveButton.ForeColor = bgDark;
            this.saveButton.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this.saveButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.saveButton.Location = new System.Drawing.Point(176, 422);
            this.saveButton.Size = new System.Drawing.Size(86, 32);
            this.saveButton.Text = "Save";
            this.saveButton.Click += this.SaveButtonClick;

            this.closeButton.BackColor = bgInput;
            this.closeButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.closeButton.FlatAppearance.BorderColor = System.Drawing.Color.FromArgb(71, 85, 105);
            this.closeButton.ForeColor = textLight;
            this.closeButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.closeButton.Location = new System.Drawing.Point(270, 422);
            this.closeButton.Size = new System.Drawing.Size(86, 32);
            this.closeButton.Text = "Cancel";

            this.AcceptButton = this.saveButton;
            this.CancelButton = this.closeButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            this.AutoScroll = true;
            this.BackColor = bgDark;
            this.ForeColor = textLight;
            this.ClientSize = new System.Drawing.Size(372, 470);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Client Settings";

            this.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                this.groupBox5,
                this.groupBox1,
                this.groupBoxGraphics,
                this.groupBox3,
                this.groupBox4,
                this.windowModeCheckBox,
                this.saveButton,
                this.closeButton,
            });

            this.groupBox3.ResumeLayout(false);
            this.groupBox3.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)this.soundVolumeTrackBar).EndInit();
            ((System.ComponentModel.ISupportInitialize)this.musicVolumeTrackBar).EndInit();
            this.groupBox4.ResumeLayout(false);
            this.groupBox5.ResumeLayout(false);
            this.groupBox1.ResumeLayout(false);
            this.groupBoxGraphics.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }
    }
}
