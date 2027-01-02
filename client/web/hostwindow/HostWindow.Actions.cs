// <copyright file="HostWindow.Actions.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.ComponentModel;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using HNMO.Tray;

/// <content>The buttons: when they are open, what they ask and what they do.</content>
internal sealed partial class HostWindow
{
    internal const string UpdateKey = "update-hnmo";

    /// <summary>What stays open while there is no host account, as in the Windows window.</summary>
    private static readonly HashSet<string> OpenWithoutHostAccount =
    [
        "create-account", "create-account-offline", "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo", "cancel-restart", "view-logs",
        "restore-undo", "restore-discard", "settings-language",
    ];

    private readonly Dictionary<string, List<Button>> _buttons = [];
    private readonly HashSet<string> _busy = [];

    internal static TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    internal static TimeSpan PollLimit { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets the buttons by their action, for the tests.</summary>
    internal IReadOnlyDictionary<string, List<Button>> Buttons => this._buttons;

    internal string ResultText => this._result.Text ?? string.Empty;

    internal void ForgetStart() => this._data = null;

    internal void ShowAgain()
    {
        this.Show();
        if (this.WindowState == WindowState.Minimized)
        {
            this.WindowState = WindowState.Normal;
        }

        this.Activate();
    }

    internal void ApplyUpdateStatus(TrayState.TrayUpdateStatus status)
    {
        this._session.Updating = status.IsRunning;
        if (status.IsRunning)
        {
            this.SetText(UpdateKey, "⇧ Updating…", "⇧ Đang cập nhật…");
        }
        else if (status.Available)
        {
            var trialEn = status.TestVersion ? " (Trial version)" : string.Empty;
            var trialVi = status.TestVersion ? " (Bản thử)" : string.Empty;
            this.SetText(UpdateKey, $"⇧ Update to {status.Latest}{trialEn}", $"⇧ Cập nhật lên {status.Latest}{trialVi}");
        }
        else
        {
            this.SetText(UpdateKey, "⇧ Check for updates", "⇧ Kiểm tra cập nhật");
        }

        var kind = status.Available || status.IsRunning ? ButtonKind.Primary : ButtonKind.Normal;
        foreach (var button in this._buttons[UpdateKey])
        {
            button.Tag = kind;
            Ui.Style(button, kind, this._theme);
        }
    }

    internal bool IsAllowed(string key)
    {
        if (this.NoHostAccount && !OpenWithoutHostAccount.Contains(key))
        {
            return false;
        }

        switch (key)
        {
            case "start-hnmo":
                return this._session.Status != TrayStatus.Stopping && (this._session.StoppedByHost || this._session.Status is TrayStatus.Stopped or TrayStatus.Error || this.StartupFailed);
            case "stop-hnmo":
                return !this._session.StoppedByHost && this._session.Status is not (TrayStatus.Stopping or TrayStatus.Stopped);
            case "cancel-restart":
                return this.HnmoUp && this._data?.RestartAt is not null;
            case "restore-undo" or "restore-discard":
                return this.HostAnswers && this.HasInterruptedRestore && !this._busy.Any(k => k.StartsWith("restore", StringComparison.Ordinal));
            case "create-account" or "create-account-offline":
                return this.HnmoUp && this.NoHostAccount;
            case "copy-internet":
                return !string.IsNullOrWhiteSpace(this._data?.InternetUrl);
            case "view-logs" or "open-save-folder" or "settings-language" or "online-players" or "copy-lan" or "copy-tailscale":
                return true;
            case "maintenance":
                return this.HnmoUp && this._data?.Maintenance is not null;
            case "weekend-boost":
                return this.HnmoUp && this._data?.WeekendBoost is not null;
            case "show-tailscale":
                // Without Tailscale there is nothing to show; what is on can always be turned off.
                return this.HnmoUp && this._data?.Phone is { ShownToPlayers: { } shown } phone && (shown || phone.TailscaleUrl is not null);
        }

        var colon = key.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && key.StartsWith("realm-", StringComparison.Ordinal))
        {
            var realm = this._data?.Realms.FirstOrDefault(r => Same(r.Season, key[(colon + 1)..]));
            return this.HnmoUp && realm is not null && (key.StartsWith("realm-start:", StringComparison.Ordinal) ? !realm.IsUp : realm.IsUp);
        }

        return this.HnmoUp;
    }

    private Button Action(string key, string en, string vi, Func<Task> click, ButtonKind kind = ButtonKind.Normal, bool fixedText = false)
    {
        var button = Ui.Button(this.T(en, vi), kind, this._theme);
        if (!fixedText)
        {
            this.Localize(button, en, vi);
        }

        button.Click += async (_, _) =>
        {
            try
            {
                await click().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // Whatever goes wrong in an action never ends the window.
                TrayLog.Write(this._session.Root, $"[{key}] FAILED: {ex.Message}");
                this.ShowError(this.T("The action failed: ", "Thao tác thất bại: ") + ex.Message);
            }
        };
        this.Register(key, button);
        return button;
    }

    private Button Action(string key, string en, string vi, Action click, ButtonKind kind = ButtonKind.Normal) =>
        this.Action(
            key,
            en,
            vi,
            () =>
            {
                click();
                return Task.CompletedTask;
            },
            kind);

    private void Register(string key, Button button)
    {
        if (!this._buttons.TryGetValue(key, out var list))
        {
            this._buttons[key] = list = [];
        }

        list.Add(button);
    }

    private void Forget(string prefix)
    {
        foreach (var key in this._buttons.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            this._buttons.Remove(key);
        }
    }

    private void SetText(string key, string en, string vi)
    {
        foreach (var button in this._buttons[key].Where(this._texts.ContainsKey))
        {
            if (this._texts[button] != (en, vi) || !Equals(button.Content, this.T(en, vi)))
            {
                this.Localize(button, en, vi);
            }
        }
    }

    private void UpdateButtons()
    {
        foreach (var (key, list) in this._buttons)
        {
            var open = !this._busy.Contains(key) && this.IsAllowed(key);
            foreach (var button in list)
            {
                button.IsEnabled = open;
                button.Opacity = open ? 1.0 : 0.52;
            }
        }

        foreach (var (season, box) in this._switchBoxes)
        {
            box.IsEnabled = this.HnmoUp && !this.NoHostAccount && !this._busy.Contains($"realm-switch:{season}") && this._data?.Switches.Any(s => Same(s.Season, season) && s.CanToggle) == true;
        }

        this._restartIn.IsEnabled = !this.NoHostAccount;
    }

    /// <summary>Runs one action: its buttons are locked meanwhile, and the result stands in the header, the activity and save/logs/tray.log.</summary>
    private async Task<bool> RunAsync(string key, string running, Func<Task<(bool Ok, string? Message)>> work, string done)
    {
        if (!this._busy.Add(key))
        {
            return false;
        }

        this.UpdateButtons();
        this._showingStoppingResult = false;
        this.ShowResult(running, Ui.MutedFor(this._theme));
        TrayLog.Write(this._session.Root, $"[{key}] {running}");
        var ok = false;
        string? message;
        try
        {
            (ok, message) = await work().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception or JsonException)
        {
            message = this.T("The action failed: ", "Thao tác thất bại: ") + ex.Message;
        }
        finally
        {
            this._busy.Remove(key);
        }

        var text = !string.IsNullOrWhiteSpace(message) ? message : ok ? done : this.T("The action failed.", "Thao tác thất bại.");
        TrayLog.Write(this._session.Root, $"[{key}] {(ok ? "OK" : "FAILED")}: {text}");
        this.ShowResult(text, ok ? Ui.GreenFor(this._theme) : Ui.RedFor(this._theme));
        if (ok)
        {
            this.AddRecent(text);
        }
        else
        {
            this.ShowError(text);
        }

        this.UpdateButtons();
        return ok;
    }

    private async Task RunLocalAsync(string key, string done, Func<Task> open)
    {
        try
        {
            await open().ConfigureAwait(true);
            this.ShowResult(done, Ui.GreenFor(this._theme));
            this.AddRecent(done);
            TrayLog.Write(this._session.Root, $"[{key}] OK: {done}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception or UnauthorizedAccessException)
        {
            var text = this.T("Could not open it: ", "Không mở được: ") + ex.Message;
            this.ShowResult(text, Ui.RedFor(this._theme));
            TrayLog.Write(this._session.Root, $"[{key}] FAILED: {ex.Message}");
            this.ShowError(text);
        }
    }

    private async Task<(bool Ok, string? Message)> PostAsync(string path, object body)
    {
        var answer = await this._session.Client.PostAsync(path, body).ConfigureAwait(true);
        if (!answer.Ok)
        {
            return (false, answer.Error);
        }

        return answer.Body is { } doc && (HostData.Flag(doc, "ok") == false || HostData.Flag(doc, "kicked") == false)
            ? (false, HostData.Text(doc, "message") ?? HostData.Text(doc, "error") ?? this.T("The server did not complete that action.", "Server chưa thực hiện được thao tác này."))
            : (true, null);
    }

    private async Task<(bool Ok, string? Message)> PostAndFollowAsync(string path, string name)
    {
        var answer = await this._session.Client.PostAsync(path, new { }).ConfigureAwait(true);
        if (!answer.Ok)
        {
            return (false, answer.Error);
        }

        var operation = TrayState.ParseControlOperation(answer.Body);
        if (answer.StatusCode != 202 && operation is not { State: "accepted" })
        {
            return operation is { State: "failed" } ? (false, TrayState.ControlOperationMessage(operation, this.Language)) : (true, null);
        }

        if (operation?.OperationId is not { Length: > 0 } id)
        {
            return (true, this.T($"{name}: HNMO accepted the request; watch the season status.", $"{name}: HNMO đã nhận yêu cầu; hãy theo dõi trạng thái season."));
        }

        var end = DateTimeOffset.UtcNow + PollLimit;
        var unreadable = 0;
        while (DateTimeOffset.UtcNow < end)
        {
            await Task.Delay(PollInterval).ConfigureAwait(true);
            var now = TrayState.ParseControlOperation(await this._session.Client.GetAsync($"/api/control/operations/{Uri.EscapeDataString(id)}").ConfigureAwait(true));
            if (now is null)
            {
                if (++unreadable >= 5)
                {
                    return (true, this.T($"{name}: HNMO accepted the request but its progress could not be read; watch the season status.", $"{name}: HNMO đã nhận yêu cầu nhưng không đọc được tiến độ; hãy theo dõi trạng thái season."));
                }

                continue;
            }

            unreadable = 0;
            if (now.IsFinished)
            {
                return now.Ok && now.State == "done"
                    ? (true, null)
                    : (false, TrayState.ControlOperationMessage(now, this.Language) ?? this.T($"{name}: the action failed.", $"{name}: thao tác thất bại."));
            }
        }

        return (true, this.T($"{name}: still working in the background; watch the season status.", $"{name}: vẫn đang xử lý; hãy theo dõi trạng thái season."));
    }

    internal Task OpenGameFromMenuAsync() => this._session.Status != TrayStatus.Ready
        ? Task.CompletedTask
        : this.RunLocalAsync("web-game", this.T("Opened the web game.", "Đã mở game web."), () => HostSystem.OpenAsync(this._session.GameUrl));

    internal Task OpenAdminPanelFromMenuAsync() => this._session.Status != TrayStatus.Ready
        ? Task.CompletedTask
        : this.OpenAdminPanel();

    internal Task OpenLogFromMenuAsync()
    {
        this.ShowAgain();
        return this.ShowLogsAsync();
    }

    internal Task RestartFromMenuAsync()
    {
        this.ShowAgain();
        return this.RestartHnmoAsync();
    }

    internal Task StopFromMenuAsync()
    {
        this.ShowAgain();
        return this.StopHnmoAsync();
    }

    // ---------- HNMO as a whole ----------
    private Task OpenAdminPanel() => this.NoHostAccount
        ? this.OpenSignUp("admin-panel", false)
        : this.RunLocalAsync("admin-panel", this.T("Opened the admin panel.", "Đã mở trang quản trị."), () => HostSystem.OpenAsync(this._session.AdminUrl()));

    private Task OpenSignUp(string key, bool offline) =>
        this.RunLocalAsync(key, this.T("Opened the host sign-up page.", "Đã mở trang đăng ký tài khoản chủ server."), () => HostSystem.OpenAsync(this._session.SignUpUrl(offline)));

    private Task OpenSaveFolder() => this.RunLocalAsync("open-save-folder", this.T("Opened the save folder.", "Đã mở thư mục lưu."), () =>
        HostSystem.OpenAsync(Directory.CreateDirectory(Path.Combine(this._session.Root, "save")).FullName));

    private Task StartHnmoAsync() => this.RunAsync(
        "start-hnmo",
        this.T("Starting HNMO…", "Đang bật HNMO…"),
        async () => (await this._session.StartAsync().ConfigureAwait(true)) ? (true, null) : (false, this.T("HNMO could not be started now.", "Chưa bật được HNMO lúc này.")),
        this.T("HNMO is starting.", "HNMO đang khởi động."));

    private async Task RestartHnmoAsync()
    {
        if (await this.ConfirmAsync(TrayState.HnmoActionConfirmText("restart", this.TotalOnline, this.Language), "HNMO").ConfigureAwait(true))
        {
            await this.RunAsync(
                "restart-hnmo",
                this.T("Restarting HNMO… saving players", "Đang khởi động lại HNMO… đang lưu người chơi"),
                async () => (await this._session.RestartAsync().ConfigureAwait(true)) ? (true, null) : (false, this._session.LastError ?? TrayState.ShutdownNotStoppedText(this.Language)),
                this.T("HNMO restarted and is starting.", "HNMO đã khởi động lại và đang chạy lên.")).ConfigureAwait(true);
        }
    }

    private async Task StopHnmoAsync()
    {
        if (await this.ConfirmAsync(TrayState.HnmoActionConfirmText("stop", this.TotalOnline, this.Language), "HNMO", warning: true).ConfigureAwait(true))
        {
            await this.RunAsync(
                "stop-hnmo",
                TrayState.StoppingProgressText(0, this.Language),
                async () => (await this._session.StopAsync().ConfigureAwait(true)) ? (true, null) : (false, this._session.LastError),
                this.T("HNMO stopped. Press Start HNMO to start it again.", "HNMO đã tắt. Bấm Bật HNMO để chạy lại.")).ConfigureAwait(true);
        }
    }

    private async Task UndoRestoreAsync()
    {
        if (this._data?.InterruptedRestoreId is not { Length: > 0 } id)
        {
            return;
        }

        await this.RunAsync(
            "restore-undo",
            this.T("Putting your data back… this can take a few minutes. Don't close HNMO.", "Đang đưa dữ liệu cũ về… có thể mất vài phút. Đừng tắt HNMO."),
            async () =>
            {
                var undone = await this.PostAsync("/api/control/restore-snapshots/rollback", new { snapshotId = id }).ConfigureAwait(true);
                return undone.Ok ? await this.PostAndFollowAsync("/api/control/start", "HNMO").ConfigureAwait(true) : undone;
            },
            this.T("Your data from before the restore is back and the seasons are running.", "Đã lấy lại dữ liệu trước khi khôi phục và các season đang chạy.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task DeleteRescueCopyAsync()
    {
        if (this._data?.InterruptedRestoreId is not { Length: > 0 } id
            || !await this.ConfirmAsync(this.T("This deletes the copy of your game data from before the restore for good. HNMO then starts with the half-restored data. Delete it?", "Thao tác này xóa hẳn bản dữ liệu game trước khi khôi phục. HNMO sẽ chạy với dữ liệu mới khôi phục một nửa. Xóa chứ?"), "HNMO", warning: true).ConfigureAwait(true))
        {
            return;
        }

        await this.RunAsync(
            "restore-discard",
            this.T("Deleting the rescue copy…", "Đang xóa bản cứu…"),
            () => this.PostAsync("/api/control/restore-snapshots/discard", new { snapshotId = id, confirm = true }),
            this.T("The rescue copy is deleted.", "Đã xóa bản cứu.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task CheckAndUpdateAsync()
    {
        TrayState.TrayUpdateStatus? offer = null;
        var usable = await this.RunAsync(
            UpdateKey,
            this.T("Checking for a new version…", "Đang kiểm tra bản mới…"),
            async () =>
            {
                offer = TrayState.ParseUpdateStatus(await this._session.Client.GetAsync("/api/control/update?check=1", TimeSpan.FromSeconds(60)).ConfigureAwait(true));
                if (offer is null)
                {
                    return (false, this.T("Could not check for updates. Try again in a minute.", "Chưa kiểm tra được bản mới. Hãy thử lại sau một phút."));
                }

                this.ApplyUpdateStatus(offer);
                if (offer.OfferProblem is { Length: > 0 })
                {
                    return (false, this.T("The offered update was refused: it is not a valid signed HNMO release. HNMO stays on this version.", "Bản cập nhật bị từ chối vì không phải bản HNMO có chữ ký hợp lệ. HNMO giữ phiên bản hiện tại."));
                }

                if (offer.CheckFailed && !offer.Available && !offer.IsRunning)
                {
                    return (false, this.T("Couldn't check for a newer version. Try again later.", "Chưa kiểm tra được bản mới. Hãy thử lại sau."));
                }

                return (true, offer.IsRunning
                    ? this.T("An update is already running.", "Đang có một bản cập nhật chạy rồi.")
                    : offer.Available
                        ? this.T($"HNMO {offer.Latest} is available.", $"Đã có HNMO {offer.Latest}.")
                        : this.T($"HNMO {offer.Current}: no newer version found.", $"HNMO {offer.Current}: chưa có bản mới hơn."));
            },
            string.Empty).ConfigureAwait(true);
        if (!usable || offer is null || (!offer.Available && !offer.IsRunning)
            || (!offer.IsRunning && !await this.ConfirmAsync(TrayState.UpdateConfirmText(offer.Latest!, this.TotalOnline, this.Language), "HNMO").ConfigureAwait(true)))
        {
            return;
        }

        await this.RunAsync(
            UpdateKey,
            this.T("Starting the update…", "Đang bắt đầu cập nhật…"),
            () => this.FollowUpdateAsync(!offer.IsRunning),
            this.T("Installing the update: HNMO and this window close and open again by themselves in a few minutes.", "Đang cài bản mới: HNMO và cửa sổ này sẽ tự đóng rồi tự mở lại sau vài phút.")).ConfigureAwait(true);
    }

    private async Task<(bool Ok, string? Message)> FollowUpdateAsync(bool start)
    {
        if (start && await this.PostAsync("/api/control/update", new { }).ConfigureAwait(true) is { Ok: false } refused)
        {
            return refused;
        }

        var installing = false;
        var unreadable = 0;
        while (!this._session.Leaving)
        {
            await Task.Delay(PollInterval).ConfigureAwait(true);
            var status = TrayState.ParseUpdateStatus(await this._session.Client.GetAsync("/api/control/update").ConfigureAwait(true));
            if (status is null)
            {
                if (installing)
                {
                    return (true, null); // HNMO stops for the installation
                }

                if (++unreadable >= 5)
                {
                    return (false, this.T("The progress of the update could not be read. Check the HNMO version in the admin panel.", "Không đọc được tiến độ cập nhật. Hãy xem phiên bản HNMO trong trang quản trị."));
                }

                continue;
            }

            unreadable = 0;
            this.ApplyUpdateStatus(status);
            if (!status.IsRunning)
            {
                return status.State == "done"
                    ? (true, this.T($"HNMO {status.Current} is installed.", $"Đã cài HNMO {status.Current}."))
                    : (false, this.T("The update did not finish; HNMO stays on this version. ", "Cập nhật chưa xong, HNMO giữ phiên bản hiện tại. ") + TrayState.UpdateStatusMessage(status, this.Language));
            }

            installing = status.State == "installing";
            this.ShowResult(TrayState.UpdateProgressText(status, this.Language), Ui.MutedFor(this._theme));
        }

        return (true, null);
    }

    // ---------- Seasons ----------
    private async Task RealmActionAsync(string season, string name, string action)
    {
        var online = this._data?.Realms.FirstOrDefault(r => Same(r.Season, season))?.Online ?? 0;
        if (action != "start" && !await this.ConfirmAsync(TrayState.RealmActionConfirmText(action, name, online, this.Language), name, warning: true).ConfigureAwait(true))
        {
            return;
        }

        var (running, done) = action switch
        {
            "start" => (this.T($"Starting {name}…", $"Đang bật {name}…"), this.T($"{name} started.", $"{name} đã bật.")),
            "restart" => (this.T($"Restarting {name}…", $"Đang khởi động lại {name}…"), this.T($"{name} restarted.", $"{name} đã khởi động lại.")),
            _ => (this.T($"Stopping {name}… saving players", $"Đang dừng {name}… đang lưu người chơi"), this.T($"{name} stopped.", $"{name} đã dừng.")),
        };
        await this.RunAsync($"realm-{action}:{season}", running, () => this.PostAndFollowAsync($"/api/control/realms/{Uri.EscapeDataString(season)}/{action}", name), done).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ShowRealmAgainAsync(string season, string name)
    {
        await this.RunAsync(
            $"realm-show:{season}",
            this.T($"Showing {name} to players…", $"Đang hiện lại {name} cho người chơi…"),
            () => this.PostAsync($"/api/control/realms/{Uri.EscapeDataString(season)}/visibility", new { visible = true }),
            this.T($"{name} is visible to players again.", $"{name} đã hiện lại với người chơi.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ToggleRealmAsync(SwitchRow choice, CheckBox box)
    {
        box.IsChecked = choice.Enabled; // it only moves once HNMO accepted the change
        var wanted = !choice.Enabled;
        var name = this.SeasonName(choice.Season);
        var online = this._data?.Realms.FirstOrDefault(r => Same(r.Season, choice.Season))?.Online ?? 0;
        var question = wanted
            ? this.T($"Turn on {name}? It will start now and with every HNMO start.", $"Bật {name}? Season sẽ chạy ngay và mỗi lần HNMO khởi động.")
            : this.T($"Turn off {name}? It stops now and no longer starts with HNMO.", $"Tắt {name}? Season dừng ngay và không chạy cùng HNMO nữa.") + " " + TrayState.RealmPlayersImpactText(online, this.Language);
        var restarting = choice.Restarts.Select(s => this._data?.Realms.FirstOrDefault(r => Same(r.Season, s))).ToArray();
        int? players = restarting.All(r => r is { OnlineKnown: true }) ? restarting.Sum(r => r!.Online) : null;
        question += TrayState.SwitchRestartsText(choice.Restarts.Select(this.SeasonName).ToArray(), players, this.Language);
        if (!await this.ConfirmAsync(question, name).ConfigureAwait(true))
        {
            return;
        }

        await this.RunAsync(
            $"realm-switch:{choice.Season}",
            wanted ? this.T($"Turning on {name}…", $"Đang bật {name}…") : this.T($"Turning off {name}…", $"Đang tắt {name}…"),
            () => this.PostAsync("/api/control/host-window/realm-enabled", new { season = choice.Season, enabled = wanted }),
            wanted ? this.T($"{name} now starts with HNMO.", $"{name} giờ chạy cùng HNMO.") : this.T($"{name} no longer starts with HNMO.", $"{name} không còn chạy cùng HNMO.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ScheduleRestartAsync()
    {
        if (this._section != Seasons && !await this.AskRestartMinutesAsync().ConfigureAwait(true))
        {
            return;
        }

        var minutes = this._restartIn.SelectedIndex switch { 1 => 10, 2 => 30, _ => 5 };
        if (!await this.ConfirmAsync(TrayState.HnmoActionConfirmText("restart", this.TotalOnline, this.Language) + "\n" + this.T($"Players get a {minutes}-minute countdown first.", $"Người chơi được báo đếm ngược {minutes} phút trước."), "HNMO").ConfigureAwait(true))
        {
            return;
        }

        await this.RunAsync(
            "schedule-restart",
            this.T("Scheduling the restart…", "Đang hẹn khởi động lại…"),
            () => this.PostAsync("/api/control/host-window/restart-countdown", new { minutes }),
            this.T($"HNMO restarts in {minutes} minutes; players were warned.", $"HNMO khởi động lại sau {minutes} phút; người chơi đã được báo.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task CancelRestartAsync()
    {
        await this.RunAsync(
            "cancel-restart",
            this.T("Cancelling the scheduled restart…", "Đang hủy lịch khởi động lại…"),
            () => this.PostAsync("/api/control/host-window/restart-countdown/cancel", new { }),
            this.T("Scheduled restart cancelled.", "Đã hủy lịch khởi động lại.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    // ---------- Everyday actions ----------
    private async Task BackUpAsync()
    {
        await this.RunAsync(
            "backup-now",
            this.T("Backing up… this can take a few minutes", "Đang sao lưu… có thể mất vài phút"),
            async () =>
            {
                var answer = await this._session.Client.PostAsync("/api/control/backup", new { manual = true }).ConfigureAwait(true);
                if (!answer.Ok || answer.Body is not { } doc || HostData.Part(doc, "backup") is not { } backup)
                {
                    return (answer.Ok, answer.Error);
                }

                return TrayState.BackupResult(HostData.Text(backup, "fileName"), HostData.Flag(doc, "databaseDump") == true, this.Language);
            },
            this.T("Backup created.", "Đã tạo bản sao lưu.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ToggleMaintenanceAsync()
    {
        if (this._data?.Maintenance is not { } now
            || !await this.ConfirmAsync(now ? this.T("Turn off maintenance mode and reopen player logins?", "Tắt bảo trì và mở lại đăng nhập cho người chơi?") : this.T("Turn on maintenance mode? New player logins are paused; only admins can log in.", "Bật chế độ bảo trì? Tạm đóng đăng nhập mới; chỉ quản trị viên đăng nhập được."), "HNMO").ConfigureAwait(true))
        {
            return;
        }

        if (await this.RunAsync(
            "maintenance",
            now ? this.T("Turning off maintenance mode…", "Đang tắt bảo trì…") : this.T("Turning on maintenance mode…", "Đang bật bảo trì…"),
            () => this.PostAsync("/api/control/host-window/maintenance", new { enabled = !now }),
            now ? this.T("Maintenance mode is off.", "Đã tắt bảo trì.") : this.T("Maintenance mode is on.", "Đã bật bảo trì.")).ConfigureAwait(true) && this._data is { } data)
        {
            data.Maintenance = !now;
            this.ShowAll();
        }

        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ToggleBoostAsync()
    {
        if (this._data?.WeekendBoost is not { } now
            || !await this.ConfirmAsync(now ? this.T("Turn off weekend boost and return EXP to normal?", "Tắt tăng EXP cuối tuần và đưa EXP về bình thường?") : this.T("Turn on weekend boost (2x EXP)? Players will earn double experience.", "Bật tăng EXP cuối tuần (x2)? Người chơi sẽ nhận gấp đôi kinh nghiệm."), "HNMO").ConfigureAwait(true))
        {
            return;
        }

        if (await this.RunAsync(
            "weekend-boost",
            now ? this.T("Turning off weekend boost…", "Đang tắt tăng EXP cuối tuần…") : this.T("Turning on weekend boost…", "Đang bật tăng EXP cuối tuần…"),
            () => this.PostAsync("/api/control/host-window/weekend-boost", new { enabled = !now }),
            now ? this.T("Weekend boost is off.", "Đã tắt tăng EXP cuối tuần.") : this.T("Weekend boost is on (double EXP).", "Đã bật tăng EXP cuối tuần (x2).")).ConfigureAwait(true) && this._data is { } data)
        {
            data.WeekendBoost = !now;
            this.ShowAll();
        }

        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task ToggleShowTailscaleAsync()
    {
        if (this._data?.Phone.ShownToPlayers is not { } now)
        {
            return;
        }

        if (await this.RunAsync(
            "show-tailscale",
            this.T("Saving…", "Đang lưu…"),
            () => this.PostAsync("/api/control/host-window/show-tailscale", new { enabled = !now }),
            now ? this.T("Players no longer see the Tailscale address.", "Người chơi không còn thấy địa chỉ Tailscale.") : this.T("Players now see the Tailscale address.", "Người chơi nay thấy địa chỉ Tailscale.")).ConfigureAwait(true) && this._data is { } data)
        {
            data.Phone = data.Phone with { ShownToPlayers = !now };
            this.ShowAll();
        }

        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    private async Task MessageAllAsync()
    {
        if (await this.AskTextAsync(this.T("Message all online players", "Nhắn cho tất cả người chơi")).ConfigureAwait(true) is { } text)
        {
            await this.RunAsync(
                "message-all",
                this.T("Sending the message…", "Đang gửi tin nhắn…"),
                () => this.PostAsync("/api/control/host-window/message", new { message = TrayState.TruncateNotice(text) }),
                this.T("Message sent to everyone online.", "Đã nhắn cho mọi người đang online.")).ConfigureAwait(true);
        }
    }

    private async Task MessagePlayerAsync(string season, string name)
    {
        if (await this.AskTextAsync(this.T($"Message {name}", $"Nhắn cho {name}")).ConfigureAwait(true) is { } text)
        {
            await this.RunAsync(
                $"player-message:{season}:{name}",
                this.T($"Sending to {name}…", $"Đang gửi cho {name}…"),
                () => this.PostAsync("/api/control/host-window/message", new { season, playerName = name, message = TrayState.TruncateNotice(text) }),
                this.T($"Message sent to {name}.", $"Đã nhắn cho {name}.")).ConfigureAwait(true);
        }
    }

    private async Task KickPlayerAsync(string season, string name)
    {
        if (!await this.ConfirmAsync(this.T($"Kick {name} from the game?", $"Đá {name} khỏi game?"), "HNMO", warning: true).ConfigureAwait(true))
        {
            return;
        }

        await this.RunAsync(
            $"player-kick:{season}:{name}",
            this.T($"Kicking {name}…", $"Đang đá {name}…"),
            () => this.PostAsync("/api/control/host-window/kick", new { season, playerName = name }),
            this.T($"{name} was kicked.", $"Đã đá {name} khỏi game.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    // ---------- Connection and Hub ----------
    private Task TestFromOutsideAsync() => this.RunAsync(
        "test-outside",
        this.T("Checking connection…", "Đang kiểm tra kết nối…"),
        async () =>
        {
            var answer = await this._session.Client.PostAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(true);
            var text = answer.Ok ? (answer.Body is { } doc ? HostData.Text(doc, this.Language == "vi" ? "vi" : "en") : null) ?? "—" : answer.Error;
            this._outsideResult.Text = text;
            return (answer.Ok, text);
        },
        this.T("Test finished.", "Đã kiểm tra xong."));

    private Task DiagnosePortsAsync() => this.RunAsync(
        "diagnose-ports",
        this.T("Checking ports…", "Đang kiểm tra cổng…"),
        async () =>
        {
            if (await this._session.Client.GetAsync("/api/control/ports").ConfigureAwait(true) is not { ValueKind: JsonValueKind.Array } ports)
            {
                return (false, this.T("Could not read the ports from HNMO.", "Không đọc được danh sách cổng từ HNMO."));
            }

            this._portsText.Text = string.Join('\n', ports.EnumerateArray().Select(p => $"{HostData.Text(p, "service") ?? "?"} ({HostData.Number(p, "port") ?? 0}): {(HostData.Flag(p, "listening") == true ? this.T("open", "đang mở") : this.T("closed", "đóng"))}"));
            return (true, null);
        },
        this.T("Ports checked.", "Đã kiểm tra cổng."));

    private async Task CopyAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url == "—")
        {
            this.ShowResult(this.T("Nothing to copy yet.", "Chưa có địa chỉ để sao chép."), Ui.AmberFor(this._theme));
            return;
        }

        try
        {
            await (this.Clipboard ?? throw new InvalidOperationException("no clipboard")).SetTextAsync(url).ConfigureAwait(true);
            var text = this.T($"Copied {url}", $"Đã sao chép {url}");
            this.ShowResult(text, Ui.GreenFor(this._theme));
            this.AddRecent(text);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            this.ShowError(this.T("Could not copy: ", "Không sao chép được: ") + ex.Message);
        }
    }

    private Task UnlinkHubAsync() => this.RunAsync(
        "hub-unlink",
        this.T("Unlinking HNMO Hub…", "Đang hủy liên kết HNMO Hub…"),
        async () =>
        {
            var result = await this.PostAsync("/api/control/hub-link/unlink", new { }).ConfigureAwait(true);
            if (result.Ok)
            {
                this.ShowHubLink(false, null);
            }

            return result;
        },
        this.T("HNMO Hub unlinked.", "Đã hủy liên kết HNMO Hub."));

    private async Task SetWindowThemeAsync(string theme)
    {
        var key = HostWindowTheme.NormalizePresetKey(theme);
        var preset = HostWindowTheme.Presets.First(p => string.Equals(p.Key, key, StringComparison.Ordinal));
        var label = this.T(preset.EnglishName, preset.VietnameseName);
        if (await this.RunAsync(
            "settings-theme",
            this.T($"Applying {label}…", $"Đang đổi sang {label}…"),
            () => this.PostAsync("/api/control/host-window/theme", new { theme = key }),
            this.T($"Window colour: {label}.", $"Màu cửa sổ: {label}.")).ConfigureAwait(true))
        {
            this._windowTheme = key;
            if (!this._hasCustomBrand)
            {
                this._themeKey = $"{preset.AccentHex}|{preset.BackgroundHex}|{preset.PanelHex}|{preset.TextHex}";
                this.ApplyTheme(HostWindowTheme.ForPreset(key));
            }
            else
            {
                this.ApplyThemeButtons();
            }

            await this._session.RefreshAsync().ConfigureAwait(true);
        }
    }
}
