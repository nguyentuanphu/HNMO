// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private const uint AsfwAny = 0xFFFFFFFF;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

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
            AllowSetForegroundWindow(AsfwAny);
            if (EventWaitHandle.TryOpenExisting(instanceKey + ".Show", out var existing))
            {
                using (existing)
                {
                    existing.Set();
                }
            }
            else
            {
                showEvent.Set();
            }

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
            var parent = Directory.GetParent(exeDir)?.FullName ?? exeDir;
            if (string.Equals(Path.GetFileName(parent), "app", StringComparison.OrdinalIgnoreCase)
                && Directory.GetParent(parent) is { } grandParent)
            {
                return grandParent.FullName;
            }

            return parent;
        }

        return exeDir;
    }

    internal static string ResolveAppDir(string rootDir)
    {
        var appDir = Path.Combine(rootDir, "app");
        if (Directory.Exists(appDir)
            && (File.Exists(Path.Combine(rootDir, "HNMO Server.exe"))
                || File.Exists(Path.Combine(appDir, "manifest.json"))
                || File.Exists(Path.Combine(appDir, "version.json"))
                || Directory.Exists(Path.Combine(appDir, "web"))))
        {
            return appDir;
        }

        return rootDir;
    }

    internal static string ResolveShortcutTarget(string rootDir, string? processPath)
    {
        var tidyExe = Path.Combine(rootDir, "HNMO Server.exe");
        if (File.Exists(tidyExe))
        {
            return tidyExe;
        }

        return processPath ?? Path.Combine(ResolveAppDir(rootDir), "launcher", "Start HNMO.exe");
    }
}

internal readonly record struct TrayPostResult(bool IsSuccess, int StatusCode, JsonElement? Body, string? ErrorMessage);

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly string _rootDir;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _showEventRegistration;
    private readonly SynchronizationContext? _uiContext;
    // Each call sets its own time limit (TrayTimeouts): /health stays short, the host window summary gets 10 s (H2).
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _creditMenuItem;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private HostWindowForm _controlForm;
    private readonly Dictionary<string, string> _lastRealmStates = new(StringComparer.OrdinalIgnoreCase);
    private Process? _process;
    private TrayStatus _status = TrayStatus.Starting;
    private bool _stopping;
    private bool _readyNotified;
    private bool _diskAlerted;
    private string? _backupTold;
    private bool _hostStopped;
    private bool _pollInFlight;
    private bool _lifecycleBusy;
    private bool _summaryInFlight;
    private string? _lastSummaryError;
    private DateTime _hostUpdateCheckedUtc = DateTime.MinValue;
    private DateTime _updateButtonReadUtc = DateTime.MinValue;
    private DateTimeOffset _processStartedUtc = DateTimeOffset.MinValue;
    private Icon? _currentIcon;
    private Image? _customBrandImage;

    private readonly ToolStripMenuItem _openGameMenuItem;
    private readonly ToolStripMenuItem _openAdminMenuItem;

    public TrayAppContext(string rootDir, EventWaitHandle showEvent)
    {
        this._rootDir = rootDir;
        this._showEvent = showEvent;
        this.Settings = TraySettings.Load(rootDir);

        var menu = new ContextMenuStrip();
        this.AddMenuItem(menu, "Host window", "Cửa sổ server", (_, _) => this.ShowControlWindow());
        menu.Items.Add(new ToolStripSeparator());
        this._openGameMenuItem = this.AddMenuItem(menu, "Open the game", "Mở game", (_, _) => this.OpenGame());
        this._openAdminMenuItem = this.AddMenuItem(menu, "Open the admin panel", "Mở trang quản trị", (_, _) => this.OpenAdminPanel());
        this.UpdateReadyMenuItems();
        this.AddMenuItem(menu, "Show the log", "Xem nhật ký", (_, _) => this.OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        this.AddMenuItem(menu, "Restart HNMO", "Khởi động lại HNMO", async (_, _) => await this.RestartAsync().ConfigureAwait(true));
        this.AddMenuItem(menu, "Stop HNMO", "Tắt HNMO", async (_, _) => await this.StopHnmoAsync(confirm: true).ConfigureAwait(true));
        this.AddMenuItem(menu, "Quit (stop HNMO and close)", "Thoát (tắt HNMO và đóng)", async (_, _) => await this.QuitAsync().ConfigureAwait(true));
        menu.Items.Add(new ToolStripSeparator());
        this._creditMenuItem = new ToolStripMenuItem(TrayState.DeveloperCreditText(this.Settings.Language)) { Enabled = false };
        menu.Items.Add(this._creditMenuItem);

        this._currentIcon = CreateStatusIcon(TrayStatus.Starting);
        this._notifyIcon = new NotifyIcon
        {
            Icon = this._currentIcon,
            Text = TrayState.StatusText(TrayStatus.Starting, this.Settings.Language),
            ContextMenuStrip = menu,
            Visible = true,
        };
        this._notifyIcon.DoubleClick += (_, _) => this.ShowControlWindow();
        this._notifyIcon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) { this.ShowControlWindow(); } };

        this._uiContext = SynchronizationContext.Current;
        this._controlForm = new HostWindowForm(this);
        _ = this._controlForm.Handle;

        this._pollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        this._pollTimer.Tick += async (_, _) => await this.PollAsync().ConfigureAwait(true);

        this._showEventRegistration = ThreadPool.RegisterWaitForSingleObject(
            this._showEvent,
            (_, _) => this.SignalShowWindow(),
            null,
            -1,
            executeOnlyOnce: false);

        this.StartProcess();
        this.ShowControlWindow();
        if (this._status != TrayStatus.Error)
        {
            this._pollTimer.Start();
        }
    }

    public string RootDir => this._rootDir;

    public TraySettings Settings { get; }

    public string? LastActionError { get; private set; }

    public void SaveSettings() => TraySettings.Save(this._rootDir, this.Settings);

    /// <summary>Gets the tray menu items with their English and Vietnamese text (all re-labelled on a language change).</summary>
    internal List<(ToolStripMenuItem Item, string En, string Vi)> LocalizedMenuItems { get; } = [];

    /// <summary>Re-labels every tray menu item and the tray tooltip in the current language (#753 review).</summary>
    public void UpdateMenuLanguage()
    {
        var language = this.Settings.Language;
        // Test forms run with a bare tray context (no menu yet).
        if (this.LocalizedMenuItems is { } items)
        {
            foreach (var (item, en, vi) in items)
            {
                item.Text = TrayState.L(en, vi, language);
            }
        }

        if (this._creditMenuItem is not null)
        {
            this._creditMenuItem.Text = TrayState.DeveloperCreditText(language);
        }

        if (this._notifyIcon is not null)
        {
            this._notifyIcon.Text = TrayState.StatusText(this._status, this._controlForm?.SeasonsNotOpen.Count ?? 0, language);
        }

        this.UpdateReadyMenuItems();
    }

    private void UpdateReadyMenuItems()
    {
        var ready = this._status == TrayStatus.Ready;
        var suffix = TrayState.NotReadySuffix(this._status, this.Settings?.Language);
        if (this._openGameMenuItem is not null)
        {
            this._openGameMenuItem.Enabled = ready;
            this._openGameMenuItem.Text = TrayState.L("Open the game", "Mở game", this.Settings?.Language) + suffix;
        }

        if (this._openAdminMenuItem is not null)
        {
            this._openAdminMenuItem.Enabled = ready;
            this._openAdminMenuItem.Text = TrayState.L("Open the admin panel", "Mở trang quản trị", this.Settings?.Language) + suffix;
        }
    }

    private ToolStripMenuItem AddMenuItem(ContextMenuStrip menu, string en, string vi, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(TrayState.L(en, vi, this.Settings.Language), null, onClick);
        menu.Items.Add(item);
        this.LocalizedMenuItems.Add((item, en, vi));
        return item;
    }

    public async Task PostJsonAsync(string path, object body)
    {
        var result = await this.PostJsonDetailedAsync(path, body).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            this.SurfaceActionError(result.ErrorMessage);
        }
    }

    internal void SurfaceActionError(string? message)
    {
        var text = string.IsNullOrWhiteSpace(message)
            ? TrayState.FormatControlError(0, null, this.Settings.Language)
            : message;
        this.LastActionError = text;
        if (this._controlForm is { IsDisposed: false } form)
        {
            form.SurfaceActionError(text);
        }
    }

    public async Task<JsonElement?> GetJsonAsync(string path, TimeSpan? timeout = null)
    {
        if (this._http is null)
        {
            return null;
        }

        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{webPort}{path}");
            if (TrayState.ReadHostToken(this._rootDir) is { Length: > 0 } token)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var cts = new CancellationTokenSource(timeout ?? TrayTimeouts.Read);
            using var res = await this._http.SendAsync(req, cts.Token).ConfigureAwait(true);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            var text = await res.Content.ReadAsStringAsync().ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (Exception ex)
        {
            TrayLog.Write(this._rootDir, $"GET {path} failed: {ex.Message}");
            return null;
        }
    }

    public async Task<bool> DownloadFileAsync(string path, string destinationPath)
    {
        if (this._http is null)
        {
            return false;
        }

        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{webPort}{path}");
            if (TrayState.ReadHostToken(this._rootDir) is { Length: > 0 } token)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var cts = new CancellationTokenSource(TrayTimeouts.LongAction);
            using var res = await this._http.SendAsync(req, cts.Token).ConfigureAwait(true);
            if (!res.IsSuccessStatusCode)
            {
                var err = TrayState.FormatControlError((int)res.StatusCode, null, this.Settings.Language);
                this.LastActionError = err;
                TrayLog.Write(this._rootDir, $"Download {path} failed: HTTP {(int)res.StatusCode}");
                return false;
            }

            var bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(true);
            await File.WriteAllBytesAsync(destinationPath, bytes).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            this.LastActionError = TrayState.FormatControlError(0, ex.Message, this.Settings.Language);
            TrayLog.Write(this._rootDir, $"Download {path} failed: {ex.Message}");
            return false;
        }
    }

    public async Task<JsonElement?> PostJsonForResultAsync(string path, object body)
    {
        var result = await this.PostJsonDetailedAsync(path, body).ConfigureAwait(true);
        return result.IsSuccess ? result.Body : null;
    }

    internal async Task<TrayPostResult> PostJsonDetailedAsync(string path, object body, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TrayTimeouts.ForPost(path);
        if (this._http is null)
        {
            var offlineErr = TrayState.FormatControlError(0, null, this.Settings.Language);
            this.LastActionError = offlineErr;
            return new TrayPostResult(false, 0, null, offlineErr);
        }

        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{webPort}{path}")
            {
                Content = JsonContent.Create(body),
            };
            if (TrayState.ReadHostToken(this._rootDir) is { Length: > 0 } token)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var cts = new CancellationTokenSource(limit);
            using var res = await this._http.SendAsync(req, cts.Token).ConfigureAwait(true);
            var text = await res.Content.ReadAsStringAsync().ConfigureAwait(true);
            JsonElement? parsed = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    parsed = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    // Preserve raw body in ErrorMessage if server returned non-JSON text.
                }
            }

            if (!res.IsSuccessStatusCode)
            {
                var errMsg = TrayState.FormatControlError((int)res.StatusCode, text, this.Settings.Language);
                this.LastActionError = errMsg;
                return new TrayPostResult(false, (int)res.StatusCode, parsed, errMsg);
            }

            this.LastActionError = null;
            return new TrayPostResult(true, (int)res.StatusCode, parsed, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            var errMsg = TrayState.DescribeRequestFailure(0, ex, (int)limit.TotalSeconds, this.Settings.Language, this._rootDir);
            this.LastActionError = errMsg;
            return new TrayPostResult(false, 0, null, errMsg);
        }
    }

    public static bool TryOpenSafeWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttps && !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback))
        {
            return false;
        }

        OpenUrl(parsed.ToString());
        return true;
    }

    internal Action<string>? OpenUrlForTest { get; set; }

    public TrayStatus CurrentStatus => this._status;

    /// <summary>Gets a value indicating whether the host stopped HNMO from the window or tray (the window stays, with Start).</summary>
    public bool IsStoppedByHost => this._hostStopped;

    private const int SwShow = 5;
    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    internal void SignalShowWindow()
    {
        try
        {
            if (this._controlForm.IsDisposed)
            {
                if (this._uiContext is not null)
                {
                    this._uiContext.Post(_ => this.ShowControlWindow(), null);
                }
                else
                {
                    this.ShowControlWindow();
                }

                return;
            }

            if (this._controlForm.InvokeRequired)
            {
                if (this._controlForm.IsHandleCreated)
                {
                    this._controlForm.BeginInvoke(this.ShowControlWindow);
                }
                else if (this._uiContext is not null)
                {
                    this._uiContext.Post(_ => this.ShowControlWindow(), null);
                }
                else
                {
                    this.ShowControlWindow();
                }
            }
            else
            {
                this.ShowControlWindow();
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            this.AppendShowWindowLog($"SignalShowWindow failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void AppendShowWindowLog(string message)
    {
        try
        {
            var logDir = Path.Combine(this._rootDir, "save", "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "launcher-crash.log"),
                $"[{DateTimeOffset.UtcNow:O}] {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // Best-effort diagnostic log.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort diagnostic log.
        }
    }

    public void ShowControlWindow()
    {
        if (this._controlForm.IsDisposed)
        {
            this._controlForm = new HostWindowForm(this);
            _ = this._controlForm.Handle;
        }

        var wasMinimized = this._controlForm.WindowState == FormWindowState.Minimized;
        if (!this._controlForm.Visible)
        {
            this._controlForm.Show();
        }

        if (wasMinimized)
        {
            this._controlForm.WindowState = FormWindowState.Normal;
        }

        if (this._controlForm.IsHandleCreated)
        {
            ShowWindow(this._controlForm.Handle, wasMinimized ? SwRestore : SwShow);
            SetForegroundWindow(this._controlForm.Handle);
        }

        var prevTopMost = this._controlForm.TopMost;
        if (!prevTopMost)
        {
            this._controlForm.TopMost = true;
            this._controlForm.TopMost = false;
        }

        this._controlForm.BringToFront();
        this._controlForm.Activate();
    }

    public void OpenGame()
    {
        if (this._status != TrayStatus.Ready)
        {
            return;
        }

        OpenUrl(TrayState.GameUrl(TrayState.ReadPorts(this._rootDir).WebPort));
    }

    public void OpenAdminPanel()
    {
        if (this._status != TrayStatus.Ready)
        {
            return;
        }

        OpenUrl(TrayState.AdminUrl(TrayState.ReadPorts(this._rootDir).AdminPort));
    }

    /// <summary>Opens the first-run host account page in AdminPanel (Google-first, or <c>?offline=1</c> for offline host sign-up).</summary>
    public void OpenCreateHostAccountPage(bool offline = false)
    {
        var url = TrayState.CreateHostAccountAdminUrl(
            TrayState.ReadPorts(this._rootDir).AdminPort,
            offline,
            this.Settings?.Language,
            TrayState.ReadHostToken(this._rootDir));
        if (this.OpenUrlForTest is { } hook)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                && string.IsNullOrEmpty(parsed.UserInfo)
                && (parsed.Scheme == Uri.UriSchemeHttps || (parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
            {
                hook(parsed.ToString());
            }

            return;
        }

        TryOpenSafeWebUrl(url);
    }

    public void OpenAdminLoginPage()
    {
        var baseUrl = TrayState.AdminUrl(TrayState.ReadPorts(this._rootDir).AdminPort).TrimEnd('/');
        TryOpenSafeWebUrl($"{baseUrl}/login");
    }

    /// <summary>Opens the admin Hub link page (admin sign-in runs first automatically if needed).</summary>
    public void OpenAdminHubLinkPage()
    {
        var baseUrl = TrayState.AdminUrl(TrayState.ReadPorts(this._rootDir).AdminPort).TrimEnd('/');
        TryOpenSafeWebUrl($"{baseUrl}/host-profile#host-hub-link");
    }

    /// <summary>Opens the admin event timetable page.</summary>
    public void OpenAdminTimetablePage()
    {
        var baseUrl = TrayState.AdminUrl(TrayState.ReadPorts(this._rootDir).AdminPort).TrimEnd('/');
        TryOpenSafeWebUrl($"{baseUrl}/timetable");
    }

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
        var target = Program.ResolveShortcutTarget(this._rootDir, Environment.ProcessPath);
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

    /// <summary>Gets a value indicating whether a Start / Restart / Stop / Quit of HNMO is running now.</summary>
    internal bool IsLifecycleBusy => this._lifecycleBusy;

    /// <summary>
    /// Restarts HNMO: graceful shutdown, then a new HNMO. When the shutdown is refused and HNMO still runs, nothing new is
    /// started (no second copy), the reason is shown and the tray keeps following the running HNMO (#753 review). A second
    /// click while a Start / Restart / Stop runs does nothing.
    /// </summary>
    /// <returns><c>true</c> when HNMO was stopped and started again.</returns>
    public async Task<bool> RestartAsync()
    {
        if (this._lifecycleBusy || this._stopping || this._status is TrayStatus.Stopping)
        {
            return false;
        }

        this._lifecycleBusy = true;
        try
        {
            TrayLog.Write(this._rootDir, "Restart HNMO asked from the host window/tray.");
            this._stopping = true;
            this.SetStatus(TrayStatus.Stopping);
            var (shutdownOutcome, httpOutcome) = await this.StopTreeAsync().ConfigureAwait(true);
            this._stopping = false;
            var notice = TrayState.FormatLastShutdownNotice(shutdownOutcome, this.Settings.Language);
            if (!await this.ShutdownStoppedAsync(httpOutcome).ConfigureAwait(true))
            {
                this.ReportNotStopped("Restart HNMO", notice);
                return false;
            }

            if (notice is { Length: > 0 })
            {
                this._notifyIcon.ShowBalloonTip(8000, "HNMO", TrayState.TruncateNotice(notice, 200), ToolTipIcon.Warning);
            }

            this._hostStopped = false;
            this._readyNotified = false;
            this.SetStatus(TrayStatus.Starting);
            this.DisposeProcess();
            this.StartProcess();
            this._pollTimer.Start();
            return this._process is not null;
        }
        finally
        {
            this._lifecycleBusy = false;
        }
    }

    /// <summary>
    /// Starts HNMO again after the host stopped it (H5). If HNMO already answers (started some other way), the tray just
    /// follows it instead of starting a second copy, and forgets its own old, exited process so the next poll does not
    /// read it as a crash (#753 review).
    /// </summary>
    internal static HNMO.Startup.HostPreflightResult EvaluateLauncherStartPreflight(string? rootDir) =>
        HNMO.Startup.HostPreflightChecker.Evaluate(new HNMO.Startup.HostPreflightInput(
            OccupiedTcpPorts: new HashSet<int>(),
            FreeDiskBytes: HNMO.Startup.HostPreflightChecker.MinRecommendedFreeDiskBytes,
            PostgresDataDirExists: true,
            PostgresDataDirWritable: true,
            InstallFolder: rootDir));

    private bool TryCheckStartPreflight(bool showDialog)
    {
        var preflight = EvaluateLauncherStartPreflight(this._rootDir);
        if (preflight.CanStart || preflight.BlockersEn.Count == 0 || preflight.BlockersVi.Count == 0)
        {
            return true;
        }

        var err = TrayState.L(preflight.BlockersEn[0], preflight.BlockersVi[0], this.Settings.Language);
        TrayLog.Write(this._rootDir, $"Start HNMO blocked by preflight: {preflight.BlockersEn[0]}");
        this.LastActionError = err;
        this.SetStatus(TrayStatus.Error);
        if (showDialog)
        {
            MessageBox.Show(err, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        return false;
    }

    /// <returns><c>true</c> when HNMO is starting or already runs.</returns>
    public async Task<bool> StartHnmoAsync()
    {
        if (this._lifecycleBusy || this._status is TrayStatus.Stopping)
        {
            return false;
        }

        var restartingFailedProcess = this._status is TrayStatus.Error && this._process is { HasExited: false };
        if (!restartingFailedProcess && this._process is { HasExited: false })
        {
            return false;
        }

        if (!this.TryCheckStartPreflight(showDialog: false))
        {
            return false;
        }

        this._lifecycleBusy = true;
        try
        {
            if (restartingFailedProcess)
            {
                TrayLog.Write(this._rootDir, "Start HNMO after failure: stopping the previous failed HNMO process first.");
                this._stopping = true;
                this.SetStatus(TrayStatus.Stopping);
                var (shutdownOutcome, httpOutcome) = await this.StopTreeAsync().ConfigureAwait(true);
                this._stopping = false;
                if (!await this.ShutdownStoppedAsync(httpOutcome).ConfigureAwait(true))
                {
                    this.ReportNotStopped("Start HNMO", TrayState.FormatLastShutdownNotice(shutdownOutcome, this.Settings.Language));
                    return false;
                }

                this.DisposeProcess();
            }

            TrayLog.Write(this._rootDir, "Start HNMO asked from the host window/tray.");
            this._hostStopped = false;
            this._readyNotified = false;
            this.SetStatus(TrayStatus.Starting);
            var alreadyRunning = !restartingFailedProcess && await this.IsHealthyAsync().ConfigureAwait(true);
            this.DisposeProcess();
            if (alreadyRunning)
            {
                TrayLog.Write(this._rootDir, "HNMO already answers on this computer; the tray follows it.");
            }
            else
            {
                this.StartProcess();
            }

            this._pollTimer.Start();
            return alreadyRunning || this._process is not null;
        }
        finally
        {
            this._lifecycleBusy = false;
        }
    }

    /// <summary>
    /// Stops HNMO gracefully but keeps the tray and host window open with a Start button (owner 21 Dec 2026, H5).
    /// </summary>
    /// <param name="confirm">Whether to ask first.</param>
    /// <param name="playersOnline">Players online in every realm, shown in the question.</param>
    /// <returns><c>true</c> when HNMO was stopped.</returns>
    public async Task<bool> StopHnmoAsync(bool confirm, int? playersOnline = null)
    {
        if (this._lifecycleBusy || this._stopping || this._status is TrayStatus.Stopping)
        {
            return false;
        }

        if (confirm && MessageBox.Show(
                TrayState.HnmoActionConfirmText("stop", playersOnline, this.Settings.Language),
                "HNMO",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return false;
        }

        this._lifecycleBusy = true;
        try
        {
            TrayLog.Write(this._rootDir, "Stop HNMO asked from the host window/tray.");
            this._stopping = true;
            this.SetStatus(TrayStatus.Stopping);
            var (shutdownOutcome, httpOutcome) = await this.StopTreeAsync().ConfigureAwait(true);
            this._stopping = false;
            var notice = TrayState.FormatLastShutdownNotice(shutdownOutcome, this.Settings.Language);

            // Only a real stop counts (#753 review): a refused shutdown leaves HNMO running, so the tray keeps polling it,
            // keeps Restart/Stop and makes Quit stop it, instead of saying "stopped".
            if (!await this.ShutdownStoppedAsync(httpOutcome).ConfigureAwait(true))
            {
                this.ReportNotStopped("Stop HNMO", notice);
                return false;
            }

            this._hostStopped = true;
            this._readyNotified = false;
            this.DisposeProcess();
            if (notice is { Length: > 0 })
            {
                TrayLog.Write(this._rootDir, "Stop HNMO finished with a problem: " + notice);
                this.SetStatus(TrayStatus.Error);
                this.SurfaceActionError(notice);
            }
            else
            {
                TrayLog.Write(this._rootDir, "HNMO stopped.");
                this.SetStatus(TrayStatus.Stopped);
            }

            return true;
        }
        finally
        {
            this._lifecycleBusy = false;
        }
    }

    /// <summary>Whether the last <see cref="StopTreeAsync"/> really stopped HNMO (see <see cref="TrayState.ShutdownStoppedHnmo"/>).</summary>
    private async Task<bool> ShutdownStoppedAsync(TrayState.TrayLastShutdown? httpOutcome)
    {
        bool? ownExited;
        try
        {
            ownExited = this._process is null ? null : this._process.HasExited;
        }
        catch (InvalidOperationException)
        {
            ownExited = true;
        }

        if (ownExited is null && httpOutcome is { Ok: false } && !await this.IsHealthyAsync().ConfigureAwait(true))
        {
            // An HNMO which the tray didn't start, gone after its warning.
            ownExited = true;
        }

        return TrayState.ShutdownStoppedHnmo(httpOutcome, ownExited);
    }

    /// <summary>Gets or sets how long the tray waits after a refused shutdown before surfacing the error.</summary>
    internal static TimeSpan ShutdownWaitLimit { get; set; } = TimeSpan.FromSeconds(210);

    // The launcher may take up to 200 seconds to end after its answer.
    private async Task WaitUntilGoneAsync()
    {
        for (var end = DateTime.UtcNow + ShutdownWaitLimit; DateTime.UtcNow < end; await Task.Delay(300).ConfigureAwait(true))
        {
            if (this._process is { } own ? own.HasExited : !await this.IsHealthyAsync().ConfigureAwait(true))
            {
                return;
            }
        }
    }

    /// <summary>HNMO is still running after a refused shutdown: say why, and keep following it.</summary>
    private void ReportNotStopped(string what, string? notice)
    {
        var text = notice is { Length: > 0 } ? notice : TrayState.ShutdownNotStoppedText(this.Settings.Language);
        TrayLog.Write(this._rootDir, what + ": HNMO did not stop and keeps running. " + text);
        this._hostStopped = false;
        this.SetStatus(TrayStatus.Error);
        this.SurfaceActionError(text);
        this._pollTimer.Start();
    }

    private void DisposeProcess()
    {
        var old = this._process;
        this._process = null;
        old?.Dispose();
    }

    /// <summary>Tray "Quit": stops HNMO when it runs (with a question), then closes the tray.</summary>
    /// <returns>A task.</returns>
    public async Task QuitAsync()
    {
        if (this._hostStopped || this._process is null or { HasExited: true })
        {
            this.ExitThread();
            return;
        }

        await this.ConfirmStopAsync().ConfigureAwait(true);
    }

    /// <summary>Reads the host window summary now (after an action), with the same error reporting as the poll.</summary>
    /// <returns>A task.</returns>
    internal Task RefreshSummaryNowAsync() => this.RefreshHostWindowSummaryAsync(TrayState.ReadPorts(this._rootDir).WebPort);

    public async Task ConfirmStopAsync()
    {
        var answer = MessageBox.Show(
            TrayState.HnmoActionConfirmText("stop", this._controlForm?.TotalOnline, this.Settings.Language),
            "HNMO",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (answer != DialogResult.Yes || this._lifecycleBusy || this._stopping)
        {
            return;
        }

        this._lifecycleBusy = true;
        try
        {
            this._stopping = true;
            this.SetStatus(TrayStatus.Stopping);
            var (shutdownOutcome, httpOutcome) = await this.StopTreeAsync().ConfigureAwait(true);
            this._stopping = false;
            var notice = TrayState.FormatLastShutdownNotice(shutdownOutcome, this.Settings.Language);
            if (!await this.ShutdownStoppedAsync(httpOutcome).ConfigureAwait(true))
            {
                // HNMO still runs: the tray stays so the host can still control it.
                this.ReportNotStopped("Quit", notice);
                MessageBox.Show(notice ?? TrayState.ShutdownNotStoppedText(this.Settings.Language), "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (notice is { Length: > 0 })
            {
                this.SetStatus(TrayStatus.Error);
                MessageBox.Show(notice, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                this.SetStatus(TrayStatus.Stopped);
            }

            this.ExitThread();
        }
        finally
        {
            this._lifecycleBusy = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._pollTimer.Stop();
            this._pollTimer.Dispose();
            this._showEventRegistration.Unregister(null);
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
        if (!this.TryCheckStartPreflight(showDialog: true))
        {
            return;
        }

        var appDir = Program.ResolveAppDir(this._rootDir);
        var webDir = Path.Combine(appDir, "web");
        var exe = Path.Combine(webDir, "HNMO.exe");
        var dll = Path.Combine(webDir, "HNMO.dll");
        var runtimeDir = Path.Combine(appDir, "runtime", "win-x64");
        var dotnet = Path.Combine(runtimeDir, "dotnet.exe");

        ProcessStartInfo psi;
        if (File.Exists(dotnet) && File.Exists(dll))
        {
            psi = new ProcessStartInfo(dotnet, "HNMO.dll --no-browser")
            {
                WorkingDirectory = webDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["DOTNET_ROOT"] = runtimeDir;
        }
        else if (File.Exists(exe))
        {
            psi = new ProcessStartInfo(exe, "--no-browser")
            {
                WorkingDirectory = webDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            if (Directory.Exists(runtimeDir))
            {
                psi.Environment["DOTNET_ROOT"] = runtimeDir;
            }
        }
        else if (File.Exists(dotnet))
        {
            psi = new ProcessStartInfo(dotnet, "HNMO.dll --no-browser")
            {
                WorkingDirectory = webDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["DOTNET_ROOT"] = runtimeDir;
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

        this._processStartedUtc = DateTimeOffset.UtcNow;
        this._process = Process.Start(psi);
    }

    private async Task PollAsync()
    {
        if (this._hostStopped || this._pollInFlight)
        {
            return;
        }

        this._pollInFlight = true;
        try
        {
            await this.PollCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this._pollInFlight = false;
        }
    }

    private async Task<bool> IsHealthyAsync()
    {
        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        try
        {
            using var cts = new CancellationTokenSource(TrayTimeouts.Health);
            using var res = await this._http.GetAsync($"http://127.0.0.1:{webPort}/health", cts.Token).ConfigureAwait(true);
            return res.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return false;
        }
    }

    private async Task PollCoreAsync()
    {
        if (this._process is { HasExited: true } proc)
        {
            if (!this._stopping)
            {
                var lastShutdown = TrayState.ReadLastShutdown(this._rootDir, this._processStartedUtc);
                var shutdownNotice = TrayState.FormatLastShutdownNotice(lastShutdown, this.Settings.Language);
                var failed = proc.ExitCode != 0 || shutdownNotice is not null;
                this.SetStatus(failed ? TrayStatus.Error : TrayStatus.Stopped);
                this._pollTimer.Stop();
                if (shutdownNotice is not null)
                {
                    MessageBox.Show(shutdownNotice, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else if (proc.ExitCode != 0)
                {
                    var culture = new System.Globalization.CultureInfo(this.Settings.Language);
                    var reason = TrayState.ReadStartError(this._rootDir, this._processStartedUtc, culture);
                    var (text, logName) = TrayState.StoppedMessage(proc.ExitCode, reason, culture);
                    var logFile = Path.Combine(this._rootDir, "save", "logs", logName);
                    if (!File.Exists(logFile))
                    {
                        MessageBox.Show(TrayState.StoppedWithoutLogMessage(proc.ExitCode, reason, culture), "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else if (MessageBox.Show(text, "HNMO", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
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
            if (await this.IsHealthyAsync().ConfigureAwait(true))
            {
                await this.RefreshHostWindowSummaryAsync(webPort).ConfigureAwait(true);
                if (this._controlForm.StartupFailed || this._lastSummaryError is not null)
                {
                    // It answers, but either no season runs or status couldn't be read (e.g. HTTP 403):
                    // the window shows the reason, and nothing says "ready" / green "Host running".
                    this.SetStatus(TrayStatus.Error);
                }
                else if (!this._controlForm.IsStartupInProgress)
                {
                    this.SetStatus(TrayStatus.Ready);
                    this.ShowHostUpdateBalloon();
                    await this.RefreshUpdateButtonAsync().ConfigureAwait(true);
                    if (!this._readyNotified)
                    {
                        this._readyNotified = true;
                        this._notifyIcon.ShowBalloonTip(
                            5000,
                            "HNMO",
                            TrayState.ReadyNotice(this._controlForm.SeasonsNotOpen, this.Settings.Language),
                            this._controlForm.SeasonsNotOpen.Count == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            // Still starting up.
        }
        catch (Exception ex)
        {
            TrayLog.Write(this._rootDir, $"Status refresh failed: {ex.Message}");
        }
    }

    private void ReportSummaryError(string reason)
    {
        if (!string.Equals(this._lastSummaryError, reason, StringComparison.Ordinal))
        {
            // Logged once per new reason so a long outage doesn't fill the log every 1.5 s.
            this._lastSummaryError = reason;
            TrayLog.Write(this._rootDir, "Host window could not read status: " + reason);
        }

        this._controlForm.ApplySummaryError(reason);
    }

    private async Task RefreshHostWindowSummaryAsync(int webPort)
    {
        if (this._summaryInFlight)
        {
            return;
        }

        this._summaryInFlight = true;
        try
        {
            await this.RefreshHostWindowSummaryCoreAsync(webPort).ConfigureAwait(true);
        }
        finally
        {
            this._summaryInFlight = false;
        }
    }

    private async Task RefreshHostWindowSummaryCoreAsync(int webPort)
    {
        var limit = TrayTimeouts.Summary;
        JsonDocument doc;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{webPort}/api/control/host-window/summary");
            if (TrayState.ReadHostToken(this._rootDir) is { Length: > 0 } token)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var cts = new CancellationTokenSource(limit);
            using var res = await this._http.SendAsync(req, cts.Token).ConfigureAwait(true);
            if (!res.IsSuccessStatusCode)
            {
                this.ReportSummaryError(TrayState.DescribeRequestFailure((int)res.StatusCode, null, (int)limit.TotalSeconds, this.Settings.Language, this._rootDir));
                return;
            }

            var text = await res.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(true);
            doc = JsonDocument.Parse(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            this.ReportSummaryError(TrayState.DescribeRequestFailure(0, ex, (int)limit.TotalSeconds, this.Settings.Language, this._rootDir));
            return;
        }

        using (doc)
        try
        {
            var root = doc.RootElement;
            try
            {
                this._controlForm.ApplySummary(root);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException)
            {
                this.ReportSummaryError(TrayState.L("the status could not be shown: ", "không hiển thị được trạng thái: ", this.Settings.Language) + ex.Message);
                return;
            }

            if (this._lastSummaryError is not null)
            {
                TrayLog.Write(this._rootDir, "Host window status readable again.");
                this._lastSummaryError = null;
            }

            if (this.Settings.AlertRealmStoppedOrRestarted && root.TryGetProperty("realmStatuses", out var realms) && realms.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in realms.EnumerateArray())
                {
                    var season = r.TryGetProperty("season", out var sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
                    var name = r.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? season : season;
                    var state = r.TryGetProperty("state", out var stEl) ? stEl.GetString() ?? string.Empty : string.Empty;
                    if (this._lastRealmStates.TryGetValue(season, out var prev) && prev != state && state is "stopped" or "restarting")
                    {
                        this._notifyIcon.ShowBalloonTip(
                            6000,
                            "HNMO",
                            TrayState.L($"{name} is {state}.", $"{name}: {state}.", this.Settings.Language),
                            state == "stopped" ? ToolTipIcon.Warning : ToolTipIcon.Info);
                    }

                    this._lastRealmStates[season] = state;
                }
            }

            if (this.Settings.AlertDiskLow && !this._diskAlerted && root.TryGetProperty("disk", out var disk) && disk.TryGetProperty("isLowDisk", out var low) && low.ValueKind == JsonValueKind.True)
            {
                this._diskAlerted = true;
                this._notifyIcon.ShowBalloonTip(8000, "HNMO", TrayState.L("Disk space is low.", "Dung lượng ổ đĩa sắp hết.", this.Settings.Language), ToolTipIcon.Warning);
            }

            if (this.Settings.AlertBackupFailed && TrayState.NewBackupAlert(this._rootDir, root, ref this._backupTold, this.Settings.Language) is { } backupAlert)
            {
                this._notifyIcon.ShowBalloonTip(10000, "HNMO", backupAlert, ToolTipIcon.Warning);
            }

            if (await this.GetJsonAsync("/api/control/hub-link/status").ConfigureAwait(true) is { } hubLink)
            {
                var linked = hubLink.TryGetProperty("isLinked", out var lEl) && lEl.ValueKind == JsonValueKind.True;
                var masked = hubLink.TryGetProperty("maskedEmail", out var mEl) && mEl.ValueKind == JsonValueKind.String ? mEl.GetString() : null;
                this._controlForm.ApplyHubLinkStatus(linked, masked);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            TrayLog.Write(this._rootDir, "Host window status alerts failed: " + ex.Message);
        }
    }

    // The update button names a new version HNMO already knows; only a click on it asks the Hub.
    private async Task RefreshUpdateButtonAsync()
    {
        if (DateTime.UtcNow - this._updateButtonReadUtc < TimeSpan.FromMinutes(1))
        {
            return;
        }

        this._updateButtonReadUtc = DateTime.UtcNow;
        if (TrayState.ParseUpdateStatus(await this.GetJsonAsync("/api/control/update").ConfigureAwait(true)) is { } status)
        {
            this._controlForm.ApplyUpdateStatus(status);
        }
    }

    // The host update flow's tray balloon, once per version (read about once a minute from the launcher's state file).
    private void ShowHostUpdateBalloon()
    {
        if (!this.Settings.AlertUpdateReady)
        {
            return;
        }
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

    internal void SetCustomBrandIcon(Image? custom)
    {
        this._customBrandImage?.Dispose();
        this._customBrandImage = custom is not null ? new Bitmap(custom) : null;
        var oldIcon = this._currentIcon;
        this._currentIcon = CreateStatusIcon(this._status, this._customBrandImage);
        if (this._notifyIcon is not null)
        {
            this._notifyIcon.Icon = this._currentIcon;
        }
        oldIcon?.Dispose();
    }

    private void SetStatus(TrayStatus status)
    {
        if (this._status == status)
        {
            // A season may have opened or closed since then.
            this._notifyIcon.Text = TrayState.StatusText(status, this._controlForm.SeasonsNotOpen.Count, this.Settings.Language);
            return;
        }

        this._status = status;
        var oldIcon = this._currentIcon;
        this._currentIcon = CreateStatusIcon(status, this._customBrandImage);
        this._notifyIcon.Icon = this._currentIcon;
        this._notifyIcon.Text = TrayState.StatusText(status, this._controlForm.SeasonsNotOpen.Count, this.Settings.Language);
        oldIcon?.Dispose();
        this.UpdateReadyMenuItems();
        this._controlForm.UpdateStatus(status);
    }

    /// <summary>
    /// Stops HNMO: graceful <c>/api/control/shutdown</c> first, then (unless it refused) a tree kill of what is left.
    /// </summary>
    /// <returns>The outcome to tell the host about, and what the shutdown call itself answered (<c>null</c> if unreachable).</returns>
    private async Task<(TrayState.TrayLastShutdown? Outcome, TrayState.TrayLastShutdown? Http)> StopTreeAsync()
    {
        var (webPort, _) = TrayState.ReadPorts(this._rootDir);
        var token = TrayState.ReadHostToken(this._rootDir);
        TrayState.TrayLastShutdown? httpOutcome = null;
        var reachedControl = false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{webPort}/api/control/shutdown");
            if (!string.IsNullOrWhiteSpace(token))
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using var res = await this._http.SendAsync(req, cts.Token).ConfigureAwait(true);
            reachedControl = true;
            var body = await res.Content.ReadAsStringAsync().ConfigureAwait(true);
            httpOutcome = TrayState.TryParseLastShutdownJson(body);
            if (httpOutcome is { Ok: false })
            {
                // Preserve live launcher/DB processes when graceful shutdown reported a refusal/failure instead of force-killing.
                // It usually ends all the same after such an answer (e.g. a season wasn't confirmed as saved): wait for it.
                await this.WaitUntilGoneAsync().ConfigureAwait(true);
                return (httpOutcome, httpOutcome);
            }

            if (this._process is not null)
            {
                await Task.Run(() => this._process.WaitForExit(60_000)).ConfigureAwait(true);
            }
        }
        catch
        {
            // Fallback to tree kill below when the launcher control endpoint is unreachable or timed out.
        }

        if (reachedControl && httpOutcome is { Ok: true } && this._process is { HasExited: true })
        {
            return (httpOutcome, httpOutcome);
        }

        if (this._process is { HasExited: false } proc)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
                await Task.Run(() => proc.WaitForExit(10_000)).ConfigureAwait(true);
            }
            catch
            {
                // Best effort.
            }
        }

        // Defensive cleanup of realm PID files (Season 6.3, Season 9, Arena, and Classic 0.97d managed by GameLauncher).
        foreach (var pidRel in new[] { "server.pid", "server-s6.pid", "server-s9.pid", "server-arena.pid", "server-classic.pid" })
        {
            var pidPath = Path.Combine(this._rootDir, "save", pidRel);
            if (!File.Exists(pidPath))
            {
                continue;
            }

            try
            {
                var rawPid = File.ReadAllText(pidPath);
                if (TrayState.TryParseServerPidFile(rawPid, out var pid, out var expectedTicks))
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.HasExited)
                    {
                        string? modulePath = null;
                        long? actualTicks = null;
                        try
                        {
                            modulePath = p.MainModule?.FileName;
                        }
                        catch
                        {
                        }

                        try
                        {
                            actualTicks = p.StartTime.ToUniversalTime().Ticks;
                        }
                        catch
                        {
                        }

                        if (TrayState.IsOwnedServerProcess(p.ProcessName, modulePath, this._rootDir, expectedTicks, actualTicks))
                        {
                            p.Kill(entireProcessTree: true);
                        }
                    }
                }

                File.Delete(pidPath);
            }
            catch
            {
                // Ignore stale PID files.
            }
        }

        return (httpOutcome ?? TrayState.ReadLastShutdown(this._rootDir, this._processStartedUtc), httpOutcome);
    }

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static Icon CreateStatusIcon(TrayStatus status, Image? customImage = null)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(customImage ?? HnmoLogo.Picture, new Rectangle(0, 0, 32, 32));

            var dotColor = status switch
            {
                TrayStatus.Ready => Color.FromArgb(46, 204, 113),
                TrayStatus.Starting or TrayStatus.Stopping => Color.FromArgb(241, 196, 15),
                TrayStatus.Error => Color.FromArgb(231, 76, 60),
                _ => Color.Gray,
            };
            using var dotBrush = new SolidBrush(dotColor);
            using var edge = new SolidBrush(Color.FromArgb(17, 22, 19));
            g.FillEllipse(edge, 17, 17, 15, 15);
            g.FillEllipse(dotBrush, 19, 19, 11, 11);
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

/// <summary>Time limits for the tray's calls to HNMO on this computer.</summary>
internal static class TrayTimeouts
{
    /// <summary>Gets the /health check limit (kept short: it runs every 1.5 s).</summary>
    public static TimeSpan Health { get; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets the host window summary limit (it asks every realm, H2).</summary>
    public static TimeSpan Summary { get; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the limit for other reads (logs, backups list, ports).</summary>
    public static TimeSpan Read { get; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the limit for ordinary actions (realm start/stop, toggles, messages).</summary>
    public static TimeSpan Action { get; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the limit for backups, restores and downloads.</summary>
    public static TimeSpan LongAction { get; } = TimeSpan.FromMinutes(10);

    /// <summary>Picks the limit for a POST path.</summary>
    /// <param name="path">The control path.</param>
    /// <returns>The limit.</returns>
    public static TimeSpan ForPost(string path) =>
        path.StartsWith("/api/control/backup", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/control/restore", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/control/host-window/realm-enabled", StringComparison.OrdinalIgnoreCase)
            ? LongAction
            : Action;
}
