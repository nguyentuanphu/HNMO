// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        var rootDir = ResolveRootDir();
        var instanceKey = TrayState.SingleInstanceKey(rootDir);
        using var mutex = new Mutex(initiallyOwned: true, instanceKey, out var createdNew);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, instanceKey + ".Show");

        if (!createdNew)
        {
            showEvent.Set();
            return;
        }

        using var context = new TrayAppContext(rootDir, showEvent);
        Application.Run(context);
    }

    private static string ResolveRootDir()
    {
        var exeDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(exeDir);
        if (string.Equals(name, "launcher", StringComparison.OrdinalIgnoreCase))
        {
            return Directory.GetParent(exeDir)?.FullName ?? exeDir;
        }

        return exeDir;
    }
}

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly string _rootDir;
    private readonly EventWaitHandle _showEvent;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly ControlForm _controlForm;
    private Process? _process;
    private TrayStatus _status = TrayStatus.Starting;
    private bool _stopping;
    private bool _readyNotified;
    private DateTime _hostUpdateCheckedUtc = DateTime.MinValue;
    private Icon? _currentIcon;

    public TrayAppContext(string rootDir, EventWaitHandle showEvent)
    {
        this._rootDir = rootDir;
        this._showEvent = showEvent;

        var menu = new ContextMenuStrip();
        menu.Items.Add(TrayState.L("Control window", "Cửa sổ điều khiển"), null, (_, _) => this.ShowControlWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TrayState.L("Open the game", "Mở game"), null, (_, _) => this.OpenGame());
        menu.Items.Add(TrayState.L("Open the control page", "Mở trang điều khiển"), null, (_, _) => this.OpenControlPage());
        menu.Items.Add(TrayState.L("Open the admin panel", "Mở admin panel"), null, (_, _) => this.OpenAdminPanel());
        menu.Items.Add(TrayState.L("Show the log", "Xem nhật ký"), null, (_, _) => this.OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TrayState.L("Restart HNMO", "Khởi động lại HNMO"), null, async (_, _) => await this.RestartAsync().ConfigureAwait(true));
        menu.Items.Add(TrayState.L("Stop HNMO", "Tắt HNMO"), null, async (_, _) => await this.ConfirmStopAsync().ConfigureAwait(true));

        this._currentIcon = CreateStatusIcon(TrayStatus.Starting);
        this._notifyIcon = new NotifyIcon
        {
            Icon = this._currentIcon,
            Text = TrayState.StatusText(TrayStatus.Starting),
            ContextMenuStrip = menu,
            Visible = true,
        };
        this._notifyIcon.DoubleClick += (_, _) => this.ShowControlWindow();

        this._controlForm = new ControlForm(this);

        this._pollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        this._pollTimer.Tick += async (_, _) => await this.PollAsync().ConfigureAwait(true);

        ThreadPool.RegisterWaitForSingleObject(
            this._showEvent,
            (_, _) =>
            {
                try
                {
                    this._controlForm.BeginInvoke(this.ShowControlWindow);
                }
                catch
                {
                    // Form already disposed.
                }
            },
            null,
            -1,
            executeOnlyOnce: false);

        this.StartProcess();
        this._pollTimer.Start();
    }

    public TrayStatus CurrentStatus => this._status;

    public void ShowControlWindow()
    {
        if (!this._controlForm.Visible)
        {
            this._controlForm.Show();
        }

        if (this._controlForm.WindowState == FormWindowState.Minimized)
        {
            this._controlForm.WindowState = FormWindowState.Normal;
        }

        this._controlForm.Activate();
    }

    public void OpenGame() => OpenUrl(TrayState.GameUrl(TrayState.ReadPorts(this._rootDir).WebPort));

    public void OpenControlPage()
    {
        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        OpenUrl(TrayState.ControlUrl(webPort, TrayState.ReadHostToken(this._rootDir)));
    }

    public void OpenAdminPanel() => OpenUrl(TrayState.AdminUrl(TrayState.ReadPorts(this._rootDir).AdminPort));

    public void OpenLog()
    {
        var logFile = Path.Combine(this._rootDir, "save", "logs", "launcher.log");
        if (File.Exists(logFile))
        {
            Process.Start(new ProcessStartInfo("notepad.exe", logFile) { UseShellExecute = true });
            return;
        }

        OpenUrl(TrayState.LogUrl(TrayState.ReadPorts(this._rootDir).AdminPort));
    }

    public void CreateShortcuts()
    {
        var target = Environment.ProcessPath ?? Path.Combine(this._rootDir, "launcher", "Start HNMO.exe");
        var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Start HNMO.lnk");
        var startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HNMO");
        Directory.CreateDirectory(startMenuDir);
        var startMenu = Path.Combine(startMenuDir, "Start HNMO.lnk");

        CreateShortcut(desktop, target, this._rootDir);
        CreateShortcut(startMenu, target, this._rootDir);

        MessageBox.Show(
            TrayState.L("Created Desktop and Start Menu shortcuts for Start HNMO.", "Đã tạo lối tắt trên Desktop và Start Menu cho Start HNMO."),
            "HNMO",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    public async Task RestartAsync()
    {
        this._stopping = true;
        this.SetStatus(TrayStatus.Stopping);
        await this.StopTreeAsync().ConfigureAwait(true);
        this._stopping = false;
        this._readyNotified = false;
        this.SetStatus(TrayStatus.Starting);
        this.StartProcess();
    }

    public async Task ConfirmStopAsync()
    {
        var answer = MessageBox.Show(
            TrayState.L("Stop the game for everyone?", "Tắt game cho mọi người?"),
            "HNMO",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        this._stopping = true;
        this.SetStatus(TrayStatus.Stopping);
        await this.StopTreeAsync().ConfigureAwait(true);
        this.SetStatus(TrayStatus.Stopped);
        this.ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._pollTimer.Stop();
            this._pollTimer.Dispose();
            this._notifyIcon.Visible = false;
            this._notifyIcon.Dispose();
            this._currentIcon?.Dispose();
            this._controlForm.Dispose();
            this._http.Dispose();
        }

        base.Dispose(disposing);
    }

    private void StartProcess()
    {
        var webDir = Path.Combine(this._rootDir, "web");
        var exe = Path.Combine(webDir, "HNMO.exe");
        var dotnet = Path.Combine(this._rootDir, "runtime", "win-x64", "dotnet.exe");

        ProcessStartInfo psi;
        if (File.Exists(exe))
        {
            psi = new ProcessStartInfo(exe, "--no-browser")
            {
                WorkingDirectory = webDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
        }
        else if (File.Exists(dotnet))
        {
            psi = new ProcessStartInfo(dotnet, "HNMO.dll --no-browser")
            {
                WorkingDirectory = webDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
        }
        else
        {
            this.SetStatus(TrayStatus.Error);
            MessageBox.Show(
                TrayState.L("HNMO can't find its program (web\\HNMO.exe or runtime\\win-x64). Extract HNMO.zip again.", "HNMO không tìm thấy chương trình (web\\HNMO.exe hoặc runtime\\win-x64). Hãy giải nén lại HNMO.zip."),
                "HNMO",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        this._process = Process.Start(psi);
    }

    private async Task PollAsync()
    {
        if (this._process is { HasExited: true } proc)
        {
            if (!this._stopping)
            {
                var failed = proc.ExitCode != 0;
                this.SetStatus(failed ? TrayStatus.Error : TrayStatus.Stopped);
                this._pollTimer.Stop();
                if (failed)
                {
                    var logFile = Path.Combine(this._rootDir, "save", "logs", "launcher.log");
                    var answer = MessageBox.Show(
                        TrayState.L($"HNMO stopped by itself (code {proc.ExitCode}). Open the log to see why?", $"HNMO tự dừng (mã {proc.ExitCode}). Mở nhật ký để xem lý do?"),
                        "HNMO",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);
                    if (answer == DialogResult.Yes && File.Exists(logFile))
                    {
                        Process.Start(new ProcessStartInfo("notepad.exe", logFile) { UseShellExecute = true });
                    }
                }

                this.ExitThread();
            }

            return;
        }

        if (this._stopping)
        {
            return;
        }

        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        try
        {
            using var res = await this._http.GetAsync($"http://127.0.0.1:{webPort}/health").ConfigureAwait(true);
            if (res.IsSuccessStatusCode)
            {
                this.SetStatus(TrayStatus.Ready);
                this.ShowHostUpdateBalloon();
                if (!this._readyNotified)
                {
                    this._readyNotified = true;
                    this._notifyIcon.ShowBalloonTip(
                        5000,
                        "HNMO",
                        TrayState.L("HNMO is ready. Double-click the tray icon for the control window.", "HNMO đã sẵn sàng. Bấm đúp biểu tượng khay hệ thống để mở cửa sổ điều khiển."),
                        ToolTipIcon.Info);
                }
            }
        }
        catch
        {
            // Still starting up.
        }
    }

    // The host update flow's tray balloon, once per version (read about once a minute from the launcher's state file).
    private void ShowHostUpdateBalloon()
    {
        if (DateTime.UtcNow - this._hostUpdateCheckedUtc < TimeSpan.FromMinutes(1))
        {
            return;
        }

        this._hostUpdateCheckedUtc = DateTime.UtcNow;
        try
        {
            var updates = Path.Combine(this._rootDir, "save", "updates");
            var stateFile = Path.Combine(updates, "host-update.json");
            if (!File.Exists(stateFile))
            {
                return;
            }

            var notifiedFile = Path.Combine(updates, "tray-notified.txt");
            var notified = File.Exists(notifiedFile) ? File.ReadAllText(notifiedFile) : null;
            if (TrayState.HostUpdateBalloon(File.ReadAllText(stateFile), notified) is { } balloon)
            {
                File.WriteAllText(notifiedFile, balloon.Version);
                this._notifyIcon.ShowBalloonTip(10000, "HNMO", balloon.Text, ToolTipIcon.Info);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again in a minute
        }
    }

    private void SetStatus(TrayStatus status)
    {
        if (this._status == status)
        {
            return;
        }

        this._status = status;
        var oldIcon = this._currentIcon;
        this._currentIcon = CreateStatusIcon(status);
        this._notifyIcon.Icon = this._currentIcon;
        this._notifyIcon.Text = TrayState.StatusText(status);
        oldIcon?.Dispose();
        this._controlForm.UpdateStatus(status);
    }

    private async Task StopTreeAsync()
    {
        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        var token = TrayState.ReadHostToken(this._rootDir);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{webPort}/api/control/shutdown");
            if (!string.IsNullOrWhiteSpace(token))
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            await this._http.SendAsync(req).ConfigureAwait(true);
            if (this._process is not null)
            {
                await Task.Run(() => this._process.WaitForExit(8000)).ConfigureAwait(true);
            }
        }
        catch
        {
            // Fallback to tree kill below.
        }

        if (this._process is { HasExited: false } proc)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best effort.
            }
        }

        foreach (var pidRel in new[] { "server.pid", "server-s9.pid", "server-arena.pid" })
        {
            var pidPath = Path.Combine(this._rootDir, "save", pidRel);
            if (!File.Exists(pidPath))
            {
                continue;
            }

            try
            {
                var first = File.ReadAllText(pidPath).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (int.TryParse(first, out var pid))
                {
                    using var p = Process.GetProcessById(pid);
                    p.Kill(entireProcessTree: true);
                }

                File.Delete(pidPath);
            }
            catch
            {
                // Ignore stale PID files.
            }
        }
    }

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static Icon CreateStatusIcon(TrayStatus status)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(24, 28, 38));
            using var gold = new SolidBrush(Color.FromArgb(212, 175, 55));
            using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString("H", font, gold, 1, 2);

            var dotColor = status switch
            {
                TrayStatus.Ready => Color.FromArgb(46, 204, 113),
                TrayStatus.Starting or TrayStatus.Stopping => Color.FromArgb(241, 196, 15),
                TrayStatus.Error => Color.FromArgb(231, 76, 60),
                _ => Color.Gray,
            };
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, 9, 9, 6, 6);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            return;
        }

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null)
        {
            return;
        }

        try
        {
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDir;
            shortcut.Description = "Start HNMO";
            shortcut.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);
}

internal sealed class ControlForm : Form
{
    private readonly TrayAppContext _tray;
    private readonly Label _statusLabel;
    private readonly Panel _dotPanel;
    private Color _dotColor = Color.FromArgb(241, 196, 15);

    public ControlForm(TrayAppContext tray)
    {
        this._tray = tray;
        this.Text = "HNMO";
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.ClientSize = new Size(340, 325);
        this.FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
            }
        };

        this._dotPanel = new Panel { Location = new Point(16, 18), Size = new Size(14, 14) };
        this._dotPanel.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(this._dotColor);
            e.Graphics.FillEllipse(b, 1, 1, 12, 12);
        };

        this._statusLabel = new Label
        {
            Location = new Point(38, 15),
            Size = new Size(280, 22),
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Text = TrayState.StatusText(tray.CurrentStatus),
        };

        this.Controls.Add(this._dotPanel);
        this.Controls.Add(this._statusLabel);

        var y = 52;
        this.AddButton(TrayState.L("Open the game", "Mở game"), ref y, (_, _) => this._tray.OpenGame());
        this.AddButton(TrayState.L("Open the control page", "Mở trang điều khiển"), ref y, (_, _) => this._tray.OpenControlPage());
        this.AddButton(TrayState.L("Open the admin panel", "Mở admin panel"), ref y, (_, _) => this._tray.OpenAdminPanel());
        this.AddButton(TrayState.L("Show the log", "Xem nhật ký"), ref y, (_, _) => this._tray.OpenLog());
        this.AddButton(TrayState.L("Create Desktop & Start Menu shortcuts", "Tạo lối tắt Desktop & Start Menu"), ref y, (_, _) => this._tray.CreateShortcuts());
        this.AddButton(TrayState.L("Restart HNMO", "Khởi động lại HNMO"), ref y, async (_, _) => await this._tray.RestartAsync().ConfigureAwait(true));
        this.AddButton(TrayState.L("Stop HNMO", "Tắt HNMO"), ref y, async (_, _) => await this._tray.ConfirmStopAsync().ConfigureAwait(true));
    }

    public void UpdateStatus(TrayStatus status)
    {
        this._statusLabel.Text = TrayState.StatusText(status);
        this._dotColor = status switch
        {
            TrayStatus.Ready => Color.FromArgb(46, 204, 113),
            TrayStatus.Starting or TrayStatus.Stopping => Color.FromArgb(241, 196, 15),
            TrayStatus.Error => Color.FromArgb(231, 76, 60),
            _ => Color.Gray,
        };
        this._dotPanel.Invalidate();
    }

    private void AddButton(string text, ref int y, EventHandler onClick)
    {
        var btn = new Button
        {
            Text = text,
            Location = new Point(16, y),
            Size = new Size(308, 32),
            UseVisualStyleBackColor = true,
        };
        btn.Click += onClick;
        this.Controls.Add(btn);
        y += 38;
    }
}
