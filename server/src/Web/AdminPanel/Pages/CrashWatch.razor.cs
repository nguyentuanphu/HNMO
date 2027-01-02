// <copyright file="CrashWatch.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Admin Panel page displaying Crash Watch incidents, admin notices, and launcher auto-restart policy settings.
/// </summary>
public partial class CrashWatch : ComponentBase
{
    private MaintenanceSettings _settings = new();
    private IReadOnlyList<CrashIncident> _incidents = [];
    private int _unacknowledgedCount;
    private bool _autoReportsOn;
    private bool _settingsReadFailed;

    [Inject]
    private IHostSettingsService HostSettingsService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private string LatestSummary
    {
        get
        {
            var unread = this._incidents.FirstOrDefault(i => !i.Acknowledged);
            return unread is null
                ? string.Empty
                : $"{unread.OccurredAtSydney} — {(IsVi ? unread.SummaryVi : unread.SummaryEn)}";
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized() => this.Refresh();

    private string SaveDir => Path.GetDirectoryName(this.HostSettingsService.SettingsFilePath) ?? AppContext.BaseDirectory;

    private async Task<bool> EnsureAdministratorAsync()
    {
        if (await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            return true;
        }

        this.ToastService.ShowError(this.L("The operation is not allowed for this caller.", "Bạn không có quyền thực hiện thao tác này."));
        return false;
    }

    private string L(string en, string vi) => IsVi ? vi : en;

    private void Refresh()
    {
        var loaded = MaintenanceSettings.Load(this.SaveDir, out var readFailed);
        this._settingsReadFailed = readFailed;
        this._settings = new MaintenanceSettings
        {
            MaxLogDays = loaded.MaxLogDays,
            MaxLogTotalMb = loaded.MaxLogTotalMb,
            MaxLogFileMb = loaded.MaxLogFileMb,
            DbLogRetentionDays = loaded.DbLogRetentionDays,
            AutoBackupEnabled = loaded.AutoBackupEnabled,
            AutoBackupHourSydney = loaded.AutoBackupHourSydney,
            BackupKeepDaily = loaded.BackupKeepDaily,
            BackupKeepWeekly = loaded.BackupKeepWeekly,
            BackupKeepMonthly = loaded.BackupKeepMonthly,
            VacuumIntervalHours = loaded.VacuumIntervalHours,
            LowDiskWarningMb = loaded.LowDiskWarningMb,
            AutoRestartOnCrash = loaded.AutoRestartOnCrash,
            MaxCrashRestartsPerHour = loaded.MaxCrashRestartsPerHour,
            CrashRestartDelaySeconds = loaded.CrashRestartDelaySeconds,
        };
        this._autoReportsOn = loaded.AutoIncidentReportEnabled;
        this._incidents = CrashWatchStore.ListIncidents(this.SaveDir);
        this._unacknowledgedCount = this._incidents.Count(i => !i.Acknowledged);
    }

    private async Task AcknowledgeAllAsync()
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        CrashWatchStore.AcknowledgeAll(this.SaveDir);
        this.Refresh();
        this.ToastService.ShowSuccess(this.L("Crash watch notices acknowledged.", "Đã xác nhận cảnh báo sự cố."));
    }

    private async Task SaveSettingsAsync()
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        // Only what this card shows: the page may have been open while the rest was changed elsewhere.
        var current = MaintenanceSettings.Load(this.SaveDir, out var readFailed);
        if (readFailed)
        {
            this.ToastService.ShowError(this.L("The settings file can't be read; nothing was changed.", "Không đọc được tệp cài đặt; chưa thay đổi gì."));
            return;
        }

        current.AutoRestartOnCrash = this._settings.AutoRestartOnCrash;
        current.MaxCrashRestartsPerHour = this._settings.MaxCrashRestartsPerHour;
        current.CrashRestartDelaySeconds = this._settings.CrashRestartDelaySeconds;
        MaintenanceSettings.Save(this.SaveDir, current);
        this.Refresh();
        this.ToastService.ShowSuccess(this.L("Crash watch policy saved.", "Đã lưu chính sách Giám sát sự cố."));
    }

    private async Task SetAutoReportsAsync(bool isOn)
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        try
        {
            var current = MaintenanceSettings.Load(this.SaveDir, out var readFailed);
            if (readFailed)
            {
                this.ToastService.ShowError(this.L("The settings file can't be read; nothing was changed.", "Không đọc được tệp cài đặt; chưa thay đổi gì."));
                return;
            }

            current.AutoIncidentReportEnabled = isOn;
            MaintenanceSettings.Save(this.SaveDir, current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.ToastService.ShowError(this.L("The switch couldn't be saved; try again in a moment.", "Chưa lưu được công tắc; hãy thử lại sau giây lát."));
        }

        // What is saved counts, not what was clicked.
        var reloaded = MaintenanceSettings.Load(this.SaveDir, out var reloadFailed);
        this._settingsReadFailed = reloadFailed;
        this._autoReportsOn = !reloadFailed && reloaded.AutoIncidentReportEnabled;
        if (!reloadFailed && this._autoReportsOn == isOn)
        {
            this.ToastService.ShowSuccess(isOn
                ? this.L("Automatic error reports are on.", "Đã bật báo lỗi tự động.")
                : this.L("Automatic error reports are off. Nothing is sent any more.", "Đã tắt báo lỗi tự động. Không còn gì được gửi đi."));
        }
    }
}
