// <copyright file="HostSession.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Globalization;
using System.Text.Json;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>Follows this folder's HNMO: whether it runs, what it reports, and Start, Restart and Stop.</summary>
internal sealed class HostSession : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly Dictionary<string, string> _realmStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _alerted = [];
    private readonly Action _leave;
    private HostWindow? _window;
    private DateTimeOffset _since = DateTimeOffset.UtcNow;
    private DateTimeOffset? _missingSince;
    private DateTime _minuteReads = DateTime.MinValue;
    private string? _lastError;
    private bool _busy;
    private string? _backupTold;
    private bool _polling;
    private bool _reading;

    public HostSession(string root, TraySettings settings, Action leave)
    {
        this.Root = root;
        this.Settings = settings;
        this.Client = new HostClient(root, settings);
        this._leave = leave;
        this._timer.Tick += async (_, _) => await this.PollAsync().ConfigureAwait(true);
    }

    public string Root { get; }

    public TraySettings Settings { get; }

    public HostClient Client { get; }

    public TrayStatus Status { get; private set; } = TrayStatus.Starting;

    /// <summary>Gets a value indicating whether HNMO is stopped and only starts again with the window's Start button.</summary>
    public bool StoppedByHost { get; private set; }

    public bool Leaving { get; private set; }

    public string? LastError { get; private set; }

    public string GameUrl => TrayState.GameUrl(TrayState.ReadPorts(this.Root).WebPort);

    /// <summary>Gets or sets how long HNMO may be away before the window says that it stopped.</summary>
    internal static TimeSpan MissingLimit { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Gets or sets how long HNMO may take to end after it accepted a stop.</summary>
    internal static TimeSpan EndLimit { get; set; } = TimeSpan.FromSeconds(230);

    /// <summary>Gets or sets a value indicating whether HNMO installs an update, for which it stops for some minutes.</summary>
    internal bool Updating { get; set; }

    /// <summary>Gets or sets what happens when HNMO came back after an update.</summary>
    internal Action? CameBack { get; set; }

    /// <summary>Gets or sets how this folder's running HNMO process is looked up.</summary>
    internal Func<string, (int Id, DateTimeOffset Started)?> RunningCheck { get; set; } = HostSystem.Running;

    /// <summary>Gets or sets how an active update installer for this folder is looked up.</summary>
    internal Func<string, bool> InstallingCheck { get; set; } = HostSystem.Installing;

    public string AdminUrl(string page = "") => TrayState.AdminUrl(TrayState.ReadPorts(this.Root).AdminPort) + page;

    public string SignUpUrl(bool offline) =>
        TrayState.CreateHostAccountAdminUrl(TrayState.ReadPorts(this.Root).AdminPort, offline, this.Settings.Language, TrayState.ReadHostToken(this.Root));

    public void Attach(HostWindow window) => this._window = window;

    public void Follow(HostWindow window)
    {
        this.Attach(window);
        this._timer.Start();
        _ = this.PollAsync();
    }

    public void Leave()
    {
        this.Leaving = true;
        this._timer.Stop();
        this._leave();
    }

    /// <summary>Starts HNMO, or follows it when it already runs.</summary>
    /// <returns>Whether HNMO starts or runs.</returns>
    public async Task<bool> StartAsync()
    {
        if (this._busy || this.Status == TrayStatus.Stopping)
        {
            return false;
        }

        this._busy = true;
        try
        {
            return await this.StartCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    /// <summary>Stops HNMO after it saved everybody. When it doesn't end, or ends with a warning, the reason is shown.</summary>
    /// <returns>Whether HNMO is stopped.</returns>
    public async Task<bool> StopAsync()
    {
        if (this._busy)
        {
            return false;
        }

        this._busy = true;
        try
        {
            return await this.StopCoreAsync("Stop HNMO").ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    public async Task<bool> RestartAsync()
    {
        if (this._busy)
        {
            return false;
        }

        this._busy = true;
        try
        {
            return await this.StopCoreAsync("Restart HNMO").ConfigureAwait(true) && await this.StartCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    public async Task RefreshAsync()
    {
        if (this._reading || this._window is not { } window)
        {
            return;
        }

        this._reading = true;
        try
        {
            var (summary, error) = await this.Client.SummaryAsync().ConfigureAwait(true);
            if (summary is not { } data)
            {
                this.ReportUnreadable(error!);
                return;
            }

            try
            {
                window.ApplySummary(data);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
            {
                this.ReportUnreadable(TrayState.L("the status could not be shown: ", "không hiển thị được trạng thái: ", this.Settings.Language) + ex.Message);
                return;
            }

            if (this._lastError is not null)
            {
                TrayLog.Write(this.Root, "Host window status readable again.");
                this._lastError = null;
            }

            this.AlertRealms(data);
            if (await this.Client.GetAsync("/api/control/hub-link/status").ConfigureAwait(true) is { } hub)
            {
                window.ShowHubLink(HostData.Flag(hub, "isLinked") == true, HostData.Text(hub, "maskedEmail"));
            }
        }
        finally
        {
            this._reading = false;
        }
    }

    public void Dispose()
    {
        this._timer.Stop();
        this.Client.Dispose();
    }

    internal async Task PollAsync()
    {
        if (this._polling || this._busy || this.Leaving)
        {
            return;
        }

        this._polling = true;
        try
        {
            if (await this.Client.IsHealthyAsync().ConfigureAwait(true))
            {
                if (this._busy)
                {
                    return;
                }

                await this.FollowRunningAsync().ConfigureAwait(true);
            }
            else if (!this.StoppedByHost && !this._busy)
            {
                await this.FollowMissingAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            this._polling = false;
        }
    }

    private async Task FollowRunningAsync()
    {
        if (this._missingSince is not null || this.StoppedByHost)
        {
            // Started again: by an update, in a terminal or by the launcher itself.
            this._missingSince = null;
            this._since = DateTimeOffset.UtcNow;
            this.SetStatus(TrayStatus.Starting, stopped: false);
            this.Updating = false;
            this.CameBack?.Invoke();
            if (this.Leaving)
            {
                return;
            }
        }

        await this.RefreshAsync().ConfigureAwait(true);
        if (this._busy || this._window is not { } window)
        {
            return;
        }

        if (window.HasStartupReport && window.IsStarting)
        {
            this.SetStatus(TrayStatus.Starting);
            return;
        }

        if (window.StartupFailed)
        {
            // It answers, but no season runs: the window shows the reason, and nothing says "ready".
            this.SetStatus(TrayStatus.Error);
            return;
        }

        var first = this.Status == TrayStatus.Starting;
        this.SetStatus(TrayStatus.Ready);
        if (first && this._alerted.Add("ready"))
        {
            HostSystem.Alert(TrayState.ReadyNotice(window.SeasonsNotOpen, this.Settings.Language));
        }

        if (DateTime.UtcNow - this._minuteReads >= TimeSpan.FromMinutes(1))
        {
            this._minuteReads = DateTime.UtcNow;
            this.AlertUpdate();
            if (TrayState.ParseUpdateStatus(await this.Client.GetAsync("/api/control/update").ConfigureAwait(true)) is { } update)
            {
                window.ApplyUpdateStatus(update);
            }
        }
    }

    private async Task FollowMissingAsync()
    {
        if (await Task.Run(() => this.RunningCheck(this.Root)).ConfigureAwait(true) is { } running)
        {
            if (this._busy || this.Leaving || this.StoppedByHost)
            {
                return;
            }

            this._since = running.Started;
            if (this.Status == TrayStatus.Ready)
            {
                this.ReportUnreadable(TrayState.L("HNMO is not answering on this computer — start HNMO if it is closed", "HNMO không phản hồi trên máy này — hãy mở HNMO nếu đang tắt", this.Settings.Language));
            }

            return;
        }

        if (this._busy || this.Leaving || this.StoppedByHost)
        {
            return;
        }

        var installing = await Task.Run(() => this.InstallingCheck(this.Root)).ConfigureAwait(true);
        if (this._busy || this.Leaving || this.StoppedByHost)
        {
            return;
        }

        this.Updating |= installing;
        this._missingSince ??= DateTimeOffset.UtcNow;
        if (DateTimeOffset.UtcNow - this._missingSince < (this.Updating ? TimeSpan.FromMinutes(15) : MissingLimit))
        {
            return;
        }

        this.Updating = false;
        var last = TrayState.ReadLastShutdown(this.Root, this._since);
        var notice = TrayState.FormatLastShutdownNotice(last, this.Settings.Language);
        this.SetStatus(last is { Ok: true } ? TrayStatus.Stopped : TrayStatus.Error, stopped: true);
        TrayLog.Write(this.Root, "HNMO doesn't run any more. " + (notice ?? (last is null ? "It left no word about a stop." : "It stopped cleanly.")));
        if (this._window is not { } window)
        {
            return;
        }

        if (last is { Ok: true })
        {
            if (!window.IsVisible)
            {
                this.Leave();
            }

            return;
        }

        window.ShowAgain();
        if (notice is not null)
        {
            window.ShowError(notice);
        }
        else if (TrayState.ReadStartError(this.Root, this._since, new CultureInfo(this.Settings.Language)) is { } reason)
        {
            window.ShowError(reason);
        }
        else
        {
            // Not waited for: HNMO may come back while the question is open.
            _ = window.AskForLogAsync(TrayState.L("HNMO stopped by itself. Open the log to see why?", "HNMO tự dừng. Mở nhật ký để xem lý do?", this.Settings.Language), "launcher.log");
        }
    }

    private async Task<bool> StartCoreAsync()
    {
        TrayLog.Write(this.Root, "Start HNMO asked from the host window.");
        this.LastError = null;
        this._missingSince = null;
        this._since = DateTimeOffset.UtcNow;
        this._alerted.Clear();
        if (await Task.Run(() => this.RunningCheck(this.Root)).ConfigureAwait(true) is null && !await this.Client.IsHealthyAsync().ConfigureAwait(true))
        {
            var script = HostSystem.RunStartScript(this.Root);
            if (script is null)
            {
                return false;
            }

            _ = this.WatchStartAsync(script);
        }

        this._window?.ForgetStart();
        this.SetStatus(TrayStatus.Starting, stopped: false);
        return true;
    }

    // The start script stays for some seconds and names the two cases in which HNMO refuses to start with its exit code.
    private async Task WatchStartAsync(System.Diagnostics.Process script)
    {
        using (script)
        {
            await script.WaitForExitAsync().ConfigureAwait(true);
            if (script.ExitCode == 0 || this.Leaving || this._window is not { } window)
            {
                return;
            }

            this.SetStatus(TrayStatus.Error, stopped: true);
            TrayLog.Write(this.Root, $"HNMO did not start (code {script.ExitCode}).");
            var culture = new CultureInfo(this.Settings.Language);
            var reason = TrayState.ReadStartError(this.Root, this._since, culture);
            var (text, log) = TrayState.StoppedMessage(script.ExitCode, reason, culture);
            window.ShowAgain();
            if (!File.Exists(Path.Combine(this.Root, "save", "logs", log)))
            {
                window.ShowError(TrayState.StoppedWithoutLogMessage(script.ExitCode, reason, culture));
                return;
            }

            await window.AskForLogAsync(text, log).ConfigureAwait(true);
        }
    }

    private async Task<bool> StopCoreAsync(string what)
    {
        TrayLog.Write(this.Root, what + " asked from the host window.");
        var language = this.Settings.Language;
        var asked = DateTimeOffset.UtcNow;
        this.LastError = null;
        this.SetStatus(TrayStatus.Stopping);
        var answer = await this.Client.PostAsync("/api/control/shutdown", new { }).ConfigureAwait(true);
        var outcome = answer.Body is { } body ? TrayState.TryParseLastShutdownJson(body.GetRawText()) : null;
        bool stopped;
        if (answer.StatusCode == 0)
        {
            // Nobody answers: HNMO's own script stops what is left and never ends a program which still saves.
            stopped = await HostSystem.RunStopScriptAsync(this.Root).ConfigureAwait(true);
            outcome = TrayState.ReadLastShutdown(this.Root, asked);
        }
        else
        {
            // It answers before it ends, also with a warning (409: for example a season wasn't confirmed as saved). Only once
            // it is really gone may it be called stopped or be started again. Any other answer refuses the stop.
            stopped = (answer.Ok || answer.StatusCode == 409) && TrayState.ShutdownStoppedHnmo(outcome, await this.IsGoneAsync().ConfigureAwait(true));
        }

        var notice = TrayState.FormatLastShutdownNotice(outcome, language);
        if (!stopped)
        {
            this.LastError = notice ?? answer.Error ?? TrayState.ShutdownNotStoppedText(language);
            TrayLog.Write(this.Root, what + ": HNMO did not stop and keeps running. " + this.LastError);
            this.SetStatus(TrayStatus.Error);
            return false;
        }

        this._missingSince = null;
        TrayLog.Write(this.Root, notice is null ? "HNMO stopped." : what + " finished with a problem: " + notice);
        this.SetStatus(notice is null ? TrayStatus.Stopped : TrayStatus.Error, stopped: true);
        if (notice is not null)
        {
            this._window?.ShowError(notice);
        }

        return true;
    }

    // The launcher may take up to 200 seconds to end after its answer.
    private async Task<bool> IsGoneAsync()
    {
        for (var end = DateTime.UtcNow + EndLimit; DateTime.UtcNow < end; await Task.Delay(300).ConfigureAwait(true))
        {
            if (await Task.Run(() => this.RunningCheck(this.Root)).ConfigureAwait(true) is null && !await this.Client.IsHealthyAsync().ConfigureAwait(true))
            {
                return true;
            }
        }

        return false;
    }

    private void SetStatus(TrayStatus status, bool? stopped = null)
    {
        var known = stopped ?? this.StoppedByHost;
        if (this.Status != status || this.StoppedByHost != known)
        {
            this.Status = status;
            this.StoppedByHost = known;
            this._window?.ApplyStatus(status);
        }
    }

    private void ReportUnreadable(string reason)
    {
        if (this._lastError != reason)
        {
            // Once per reason, so that a long outage doesn't fill the log.
            this._lastError = reason;
            TrayLog.Write(this.Root, "Host window could not read status: " + reason);
        }

        this._window?.ApplySummaryError(reason);
    }

    private void AlertRealms(JsonElement data)
    {
        foreach (var realm in HostData.Items(data, "realmStatuses"))
        {
            var season = HostData.Text(realm, "season") ?? string.Empty;
            var state = HostData.Text(realm, "state") ?? string.Empty;
            var name = HostData.Text(realm, "name") ?? season;
            if (this._realmStates.TryGetValue(season, out var before) && before != state && state is "stopped" or "restarting" && this.Settings.AlertRealmStoppedOrRestarted)
            {
                HostSystem.Alert($"{name}: {TrayState.RealmStateLabel(state, null, this.Settings.Language)}");
            }

            this._realmStates[season] = state;
        }

        if (HostData.Part(data, "disk") is { } disk && HostData.Flag(disk, "isLowDisk") == true && this.Settings.AlertDiskLow && this._alerted.Add("disk"))
        {
            HostSystem.Alert(TrayState.L("Disk space is low.", "Dung lượng ổ đĩa sắp hết.", this.Settings.Language));
        }

        if (this.Settings.AlertBackupFailed && TrayState.NewBackupAlert(this.Root, data, ref this._backupTold, this.Settings.Language) is { } backup)
        {
            HostSystem.Alert(backup);
        }
    }

    private void AlertUpdate()
    {
        var updates = Path.Combine(this.Root, "save", "updates");
        try
        {
            var state = Path.Combine(updates, "host-update.json");
            var told = Path.Combine(updates, "tray-notified.txt");
            if (this.Settings.AlertUpdateReady && File.Exists(state)
                && TrayState.HostUpdateBalloon(File.ReadAllText(state), File.Exists(told) ? File.ReadAllText(told) : null, new CultureInfo(this.Settings.Language)) is { } news)
            {
                File.WriteAllText(told, news.Version);
                HostSystem.Alert(news.Text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tried again in a minute.
        }
    }
}
