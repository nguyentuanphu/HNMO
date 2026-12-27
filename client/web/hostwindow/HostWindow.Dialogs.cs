// <copyright file="HostWindow.Dialogs.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using HNMO.Tray;

/// <content>The questions and the two lists which open in their own window.</content>
internal sealed partial class HostWindow
{
    private static readonly string[] LogFiles = ["all", "launcher.log", "server.log", "database.log", "tray.log"];
    private static readonly FontFamily MonoFont = new(OperatingSystem.IsMacOS() ? "Menlo, Monaco, monospace" : "Consolas, DejaVu Sans Mono, monospace");

    /// <summary>Gets or sets the answers to questions in tests, instead of the dialog.</summary>
    internal Func<string, bool>? AnswerForTest { get; set; }

    /// <summary>Gets or sets the text typed in tests, instead of the dialog.</summary>
    internal string? TextForTest { get; set; }

    internal async Task<bool> ConfirmAsync(string message, string title, bool warning = false, string? yes = null, string? no = null)
    {
        if (this.AnswerForTest is { } answer)
        {
            return answer(message);
        }

        var dialog = this.Dialog(title, 460);
        var accept = Ui.Button(yes ?? this.T("Yes", "Có"), warning ? ButtonKind.Danger : ButtonKind.Primary);
        accept.IsDefault = !warning;
        accept.Click += (_, _) => dialog.Close(true);
        dialog.Content = Rows(Ui.Text(message, 13), Ui.Flow(accept, this.Closer(dialog, no ?? this.T("No", "Không"))));
        return await this.AskAsync<bool>(dialog).ConfigureAwait(true);
    }

    internal async Task AskForLogAsync(string question, string log)
    {
        if (await this.ConfirmAsync(question, "HNMO", warning: true).ConfigureAwait(true))
        {
            var file = Path.Combine(this._session.Root, "save", "logs", log);
            await this.RunLocalAsync("open-log", this.T("Opened the server logs.", "Đã mở nhật ký server."), () => HostSystem.OpenAsync(file)).ConfigureAwait(true);
        }
    }

    /// <summary>Reads the end of a log file which HNMO may be writing; never fails.</summary>
    internal static string ReadLogEnd(string path, int lines, string language, string? filter = null)
    {
        try
        {
            if (!File.Exists(path))
            {
                return TrayState.L("No logs available yet.", "Chưa có nhật ký.", language);
            }

            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var end = new Queue<string>(lines);
            var query = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            while (reader.ReadLine() is { } line)
            {
                if (query is not null && !line.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (end.Count == lines)
                {
                    end.Dequeue();
                }

                end.Enqueue(line);
            }

            return string.Join('\n', end);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return TrayState.L("Could not read the log: ", "Không đọc được nhật ký: ", language) + ex.Message;
        }
    }

    private static StackPanel Rows(params Control[] rows)
    {
        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(16, 14) };
        stack.Children.AddRange(rows);
        return stack;
    }

    private Window Dialog(string title, double width, double? height = null)
    {
        var dialog = new Window
        {
            Title = title,
            Icon = this.Icon,
            Width = width,
            MinWidth = Math.Min(width, 360),
            Background = Ui.ToBrush(this._theme.BgCard),
            Foreground = Ui.ToBrush(this._theme.TextPrimary),
            RequestedThemeVariant = Ui.IsLightRgb(this._theme.BgCard) ? ThemeVariant.Light : ThemeVariant.Dark,
            FontSize = 13,
            ShowInTaskbar = false,
            CanMinimize = false,
            CanResize = height is not null,
            SizeToContent = height is null ? SizeToContent.Height : SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (height is { } h)
        {
            dialog.Height = h;
        }

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close();
            }
        };
        return dialog;
    }

    // The host may have closed (hidden) the window while the action prepared its question: a question brings it back.
    private Task<TAnswer> AskAsync<TAnswer>(Window dialog)
    {
        this.ShowAgain();
        return dialog.ShowDialog<TAnswer>(this);
    }

    private Button Closer(Window dialog, string text)
    {
        var button = Ui.Button(text, ButtonKind.Normal, this._theme);
        button.Click += (_, _) => dialog.Close();
        return button;
    }

    // One dialog of a kind at a time; its button is locked meanwhile.
    private async Task OnceAsync(string key, Func<Task> show)
    {
        if (!this._busy.Add(key))
        {
            return;
        }

        this.UpdateButtons();
        try
        {
            await show().ConfigureAwait(true);
        }
        finally
        {
            this._busy.Remove(key);
            this.UpdateButtons();
        }
    }

    private async Task<string?> AskTextAsync(string title)
    {
        if (this.TextForTest is { } typed)
        {
            return typed;
        }

        var dialog = this.Dialog(title, 460);
        var box = new TextBox { MaxLength = 160 };
        var send = Ui.Button(this.T("Send", "Gửi"), ButtonKind.Primary);
        send.IsDefault = true;
        send.Click += (_, _) => dialog.Close(box.Text);
        dialog.Content = Rows(Ui.Text(title, 13), box, Ui.Flow(send, this.Closer(dialog, this.T("Cancel", "Hủy"))));
        dialog.Opened += (_, _) => box.Focus();
        var text = await this.AskAsync<string?>(dialog).ConfigureAwait(true);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private async Task<bool> AskRestartMinutesAsync()
    {
        if (this.AnswerForTest is not null)
        {
            return true;
        }

        var dialog = this.Dialog(this.T("Schedule restart", "Hẹn khởi động lại"), 420);
        var choice = new ComboBox { Width = 180, ItemsSource = new[] { this.T("5 minutes", "5 phút"), this.T("10 minutes", "10 phút"), this.T("30 minutes", "30 phút") }, SelectedIndex = Math.Max(0, this._restartIn.SelectedIndex) };
        var next = Ui.Button(this.T("Continue", "Tiếp tục"), ButtonKind.Primary);
        next.IsDefault = true;
        next.Click += (_, _) => dialog.Close(true);
        dialog.Content = Rows(
            Ui.Text(this.T("Choose how long players have to finish up before HNMO restarts:", "Chọn thời gian đếm ngược trước khi HNMO khởi động lại:"), 13),
            choice,
            Ui.Flow(next, this.Closer(dialog, this.T("Cancel", "Hủy"))));
        if (!await this.AskAsync<bool>(dialog).ConfigureAwait(true))
        {
            return false;
        }

        this._restartIn.SelectedIndex = choice.SelectedIndex;
        return true;
    }

    private Task ShowBackupsAsync() => this.OnceAsync("backup-history", async () =>
    {
        var dialog = this.Dialog(this.T("Backup history & restore", "Lịch sử sao lưu & khôi phục"), 680, 470);
        var list = new StackPanel { Spacing = 6 };
        async Task FillAsync()
        {
            var fresh = await this._session.Client.GetAsync("/api/control/backups").ConfigureAwait(true);
            var backups = fresh is { } doc ? HostData.ReadBackups(doc) : this._data?.Backups ?? [];
            list.Children.Clear();
            list.Children.AddRange(backups.Select(this.BackupCard));
            if (backups.Count == 0)
            {
                list.Children.Add(Ui.Text(this.T("No backups found in save/backups.", "Chưa có bản sao lưu nào trong save/backups."), 12, Ui.Muted));
            }

            this.UpdateButtons();
        }

        await FillAsync().ConfigureAwait(true);
        var backup = Ui.Button(this.T("↓ Back up now", "↓ Sao lưu ngay"), ButtonKind.Primary);
        backup.Click += async (_, _) =>
        {
            backup.IsEnabled = false;
            await this.BackUpAsync().ConfigureAwait(true);
            await FillAsync().ConfigureAwait(true);
            backup.IsEnabled = true;
        };
        var folder = Ui.Button(this.T("Open backups folder", "Mở thư mục sao lưu"));
        folder.Click += async (_, _) => await this.RunLocalAsync("open-backups-folder", this.T("Opened the backups folder.", "Đã mở thư mục sao lưu."), () => HostSystem.OpenAsync(Directory.CreateDirectory(Path.Combine(this._session.Root, "save", "backups")).FullName));
        dialog.Content = Filled(null, new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, Ui.Flow(backup, folder, this.Closer(dialog, this.T("Close", "Đóng"))));
        await this.AskAsync<object?>(dialog).ConfigureAwait(true);

        // The rows of the dialog are gone: only those of the section stay.
        this._shown.Remove("backups");
        this.ShowBackups();
    });

    private static DockPanel Filled(Control? top, Control middle, Control bottom)
    {
        var page = new DockPanel { Margin = new Thickness(16, 14) };
        if (top is not null)
        {
            DockPanel.SetDock(top, Dock.Top);
            page.Children.Add(top);
        }

        DockPanel.SetDock(bottom, Dock.Bottom);
        bottom.Margin = new Thickness(0, 10, 0, 0);
        page.Children.Add(bottom);
        page.Children.Add(middle);
        return page;
    }

    private async Task RestoreAsync(BackupRow backup)
    {
        // One restore question at a time, and none while a restore runs.
        if (this._busy.Any(k => k.StartsWith("restore", StringComparison.Ordinal)))
        {
            return;
        }

        string? target = null;
        await this.OnceAsync("restore-confirm", async () =>
        {
            var origin = await this._session.Client.GetAsync($"/api/control/backup-origin?file={Uri.EscapeDataString(backup.FileName)}").ConfigureAwait(true);
            target = await this.AskRestoreAsync(backup, origin is { } o && HostData.Flag(o, "fromOtherFolder") == true).ConfigureAwait(true);
        }).ConfigureAwait(true);
        if (target is null)
        {
            return;
        }

        await this.RunAsync(
            $"restore:{backup.FileName}",
            this.T($"Restoring {backup.FileName}… this can take a few minutes", $"Đang khôi phục {backup.FileName}… có thể mất vài phút"),
            () => this.PostRestoreAsync(backup.FileName, target),
            this.T("Restore finished.", "Đã khôi phục xong.")).ConfigureAwait(true);
        await this._session.RefreshAsync().ConfigureAwait(true);
    }

    // The two extra questions of a restore: an old backup without a checksum, and a backup which lacks a season.
    private async Task<(bool Ok, string? Message)> PostRestoreAsync(string file, string target)
    {
        var (unverified, missing) = (false, false);
        while (true)
        {
            var answer = await this._session.Client.PostAsync("/api/control/restore", TrayState.BuildRestoreRequestBody(file, target, unverified, missing)).ConfigureAwait(true);
            var key = answer.StatusCode == 409 ? TrayState.ExtractControlMessageKey(answer.Body) : null;
            bool more;
            if (key == "legacyBackupUnverified" && !unverified)
            {
                more = unverified = await this.ConfirmAsync(TrayState.BuildLegacyUnverifiedRestorePrompt(file, null, this.Language), this.T("Older unverified backup", "Bản sao lưu cũ chưa xác minh"), warning: true).ConfigureAwait(true);
            }
            else if (key == "restoreMissingRealms" && !missing)
            {
                more = missing = await this.ConfirmAsync(TrayState.BuildMissingRealmsRestorePrompt(file, null, this.Language), this.T("Missing season database", "Thiếu cơ sở dữ liệu season"), warning: true).ConfigureAwait(true);
            }
            else
            {
                return (answer.Ok, answer.Ok ? (answer.Body is { } doc ? HostData.Text(doc, "message") : null) : answer.Error);
            }

            if (!more)
            {
                return (true, this.T("Restore cancelled.", "Đã hủy khôi phục."));
            }
        }
    }

    // Empty: this folder's own backup. Otherwise whose server identity stays. Null: cancelled.
    private async Task<string?> AskRestoreAsync(BackupRow backup, bool other)
    {
        var text = TrayState.BuildRestoreConfirmationMessage(backup.FileName, backup.Created, backup.SizeBytes, backup.HasDump, this.Language);
        if (this.AnswerForTest is { } answer)
        {
            return answer(text) ? other ? "keepThisFolder" : string.Empty : null;
        }

        var dialog = this.Dialog(this.T("Confirm restore target", "Xác nhận mục tiêu khôi phục"), 540);
        var pill = new Pill { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        pill.Set("●  " + TrayState.FormatBackupDumpBadge(backup.HasDump, this.Language), backup.HasDump ? Ui.GreenBack : Ui.AmberBack, backup.HasDump ? Ui.Green : Ui.Amber);
        var rows = new List<Control> { pill, Ui.Text(text, 12.5) };
        var take = new RadioButton { GroupName = "identity", Foreground = Ui.Light, Content = this.T("Take the backup's server identity (server moved here)", "Lấy danh tính từ bản sao lưu (chuyển server sang đây)") };
        if (other)
        {
            rows.Add(Ui.Text(this.T("This backup comes from another HNMO folder:", "Bản sao lưu này đến từ một thư mục HNMO khác:"), 12.5, Ui.Amber, true));
            rows.Add(new RadioButton { GroupName = "identity", IsChecked = true, Foreground = Ui.Light, Content = this.T("Keep this folder's server identity (data only)", "Giữ danh tính server hiện tại (chỉ chép dữ liệu)") });
            rows.Add(take);
        }

        var restore = Ui.Button(this.T("Restore backup", "Khôi phục ngay"), ButtonKind.Danger);
        restore.Click += (_, _) => dialog.Close(true);
        rows.Add(Ui.Flow(restore, this.Closer(dialog, this.T("Cancel", "Hủy"))));
        dialog.Content = Rows([.. rows]);
        return !await this.AskAsync<bool>(dialog).ConfigureAwait(true) ? null
            : !other ? string.Empty
            : take.IsChecked == true ? "takeBackup" : "keepThisFolder";
    }

    private Task ShowLogsAsync() => this.OnceAsync("view-logs", async () =>
    {
        var dialog = this.Dialog(this.T("Server logs", "Nhật ký server"), 720, 500);
        var file = new ComboBox { Width = 200, ItemsSource = LogFiles, SelectedIndex = 0, Margin = new Thickness(0, 0, 8, 6) };
        var filter = new TextBox { Width = 200, PlaceholderText = this.T("Filter lines…", "Lọc dòng nhật ký…"), Margin = new Thickness(0, 0, 8, 6) };
        var log = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = MonoFont,
            FontSize = 12,
            Background = Ui.ToBrush(this._theme.BgInner),
            Foreground = Ui.ToBrush(this._theme.TextPrimary),
            TextWrapping = TextWrapping.NoWrap,
        };
        async Task LoadAsync()
        {
            var name = file.SelectedItem as string ?? "all";
            var query = filter.Text?.Trim() ?? string.Empty;
            var language = this.Language;
            if (name == "tray.log")
            {
                log.Text = await Task.Run(() => ReadLogEnd(TrayLog.PathFor(this._session.Root), 200, language, query)).ConfigureAwait(true);
            }
            else if (await this._session.Client.GetAsync($"/api/control/logs?file={Uri.EscapeDataString(name)}&q={Uri.EscapeDataString(query)}&lines=200").ConfigureAwait(true) is { } doc
                && doc.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                log.Text = string.Join('\n', lines.EnumerateArray().Select(l => l.ValueKind == JsonValueKind.String ? l.GetString() : string.Empty));
            }
            else
            {
                log.Text = await Task.Run(() => ReadLogEnd(Path.Combine(this._session.Root, "save", "logs", "launcher.log"), 120, language, query)).ConfigureAwait(true);
            }
        }

        filter.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                await LoadAsync().ConfigureAwait(true);
            }
        };
        var refresh = Ui.Button(this.T("Refresh", "Làm mới"), ButtonKind.Normal, this._theme);
        refresh.Click += async (_, _) => await LoadAsync().ConfigureAwait(true);
        var copy = Ui.Button(this.T("Copy", "Sao chép"), ButtonKind.Normal, this._theme);
        copy.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(log.Text))
            {
                var empty = this.T("No logs to copy yet.", "Chưa có nhật ký để sao chép.");
                this.ShowResult(empty, Ui.Amber);
                return;
            }

            try
            {
                await (dialog.Clipboard ?? this.Clipboard ?? throw new InvalidOperationException("no clipboard")).SetTextAsync(log.Text).ConfigureAwait(true);
                var text = this.T("Copied logs.", "Đã sao chép nhật ký.");
                this.ShowResult(text, Ui.Green);
                copy.Content = text;
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                this.ShowError(this.T("Could not copy: ", "Không sao chép được: ") + ex.Message);
            }
        };
        var openFolder = Ui.Button(this.T("Open logs folder", "Mở thư mục nhật ký"), ButtonKind.Normal, this._theme);
        openFolder.Click += async (_, _) => await this.RunLocalAsync("open-logs-folder", this.T("Opened the logs folder.", "Đã mở thư mục nhật ký."), () => HostSystem.OpenAsync(Directory.CreateDirectory(Path.Combine(this._session.Root, "save", "logs")).FullName)).ConfigureAwait(true);
        var download = Ui.Button(this.T("Download log", "Tải log"), ButtonKind.Primary, this._theme);
        download.Click += async (_, _) =>
        {
            var name = file.SelectedItem is string s && s is not ("all" or "tray.log") ? s : "launcher.log";
            var target = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = name,
                FileTypeChoices =
                [
                    new FilePickerFileType("Log files") { Patterns = ["*.log", "*.gz"] },
                    FilePickerFileTypes.All,
                ],
            }).ConfigureAwait(true);
            if (target?.TryGetLocalPath() is { } path)
            {
                var ok = await this._session.Client.DownloadAsync($"/api/control/logs/download?file={Uri.EscapeDataString(name)}", path).ConfigureAwait(true);
                var text = ok ? this.T("Log downloaded.", "Đã tải file nhật ký.") : this.T("Could not download log.", "Không thể tải file nhật ký.");
                this.ShowResult(text, ok ? Ui.Green : Ui.Red);
                download.Content = text;
            }
        };
        dialog.Content = Filled(Ui.Flow(file, filter, refresh), log, Ui.Flow(download, copy, openFolder, this.Closer(dialog, this.T("Close", "Đóng"))));
        this.AddRecent(this.T("Opened the server logs.", "Đã mở nhật ký server."));
        await LoadAsync().ConfigureAwait(true);
        await this.AskAsync<object?>(dialog).ConfigureAwait(true);
    });
}
