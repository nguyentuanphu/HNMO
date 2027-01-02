// <copyright file="DbLogRetention.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin page for configuring database chat/audit retention (<c>DbLogRetentionDays</c>),
/// log rotation, backup retention, PostgreSQL vacuum, and exporting old entries before deletion.
/// </summary>
public partial class DbLogRetention : ComponentBase
{
    [Inject]
    private ILogger<DbLogRetention> Logger { get; set; } = null!;

    private MaintenanceSettings _settings = new();
    private IReadOnlyList<ArchiveFileSummary> _archives = [];
    private string? _lastMessage;
    private string? _lastMessageDetail;
    private string? _lastAutoBackupSydney;
    private string? _lastVacuumSydney;
    private bool _bridgeOnline;
    private bool _isHostComputer;
    private bool _isBusy;

    /// <summary>Gets or sets optional save-directory override (used in tests).</summary>
    [Parameter]
    public string? SaveDirectory { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    private IControlBridgeClient Bridge =>
        this.ServiceProvider.GetService<IControlBridgeClient>() ?? new ControlBridgeClient();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            this._lastMessage = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
            return;
        }

        this._isHostComputer = HostComputerRequest.IsFromHostComputer(
            this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext);
        var saveDir = this.ResolveSaveDir();
        this._settings = MaintenanceSettings.Load(saveDir);
        this.RefreshArchives(saveDir);

        if (this.Bridge.IsConfigured)
        {
            var result = await this.Bridge.GetMaintenanceSettingsAsync().ConfigureAwait(true);
            if (result.Ok && result.Value is not null)
            {
                this._settings = result.Value;
                this._bridgeOnline = true;
                var timestamps = await this.Bridge.GetMaintenanceTimestampsAsync().ConfigureAwait(true);
                if (timestamps.Ok && timestamps.Value is not null)
                {
                    if (!string.IsNullOrWhiteSpace(timestamps.Value.LastAutoBackupSydney))
                    {
                        this._lastAutoBackupSydney = timestamps.Value.LastAutoBackupSydney;
                    }

                    if (!string.IsNullOrWhiteSpace(timestamps.Value.LastVacuumSydney))
                    {
                        this._lastVacuumSydney = timestamps.Value.LastVacuumSydney;
                    }
                }
            }
            else
            {
                this._bridgeOnline = false;
            }
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static MaintenanceSettings BuildMergedSettings(MaintenanceSettings edited, MaintenanceSettings current)
    {
        var merged = new MaintenanceSettings
        {
            MaxLogDays = edited.MaxLogDays,
            MaxLogTotalMb = edited.MaxLogTotalMb,
            MaxLogFileMb = edited.MaxLogFileMb,
            DbLogRetentionDays = edited.DbLogRetentionDays,
            AutoBackupEnabled = edited.AutoBackupEnabled,
            AutoBackupHourSydney = edited.AutoBackupHourSydney,
            BackupKeepDaily = edited.BackupKeepDaily,
            BackupKeepWeekly = edited.BackupKeepWeekly,
            BackupKeepMonthly = edited.BackupKeepMonthly,
            VacuumIntervalHours = edited.VacuumIntervalHours,
            LowDiskWarningMb = edited.LowDiskWarningMb,
            AutoRestartOnCrash = current.AutoRestartOnCrash,
            MaxCrashRestartsPerHour = current.MaxCrashRestartsPerHour,
            CrashRestartDelaySeconds = current.CrashRestartDelaySeconds,
            AutoIncidentReportEnabled = current.AutoIncidentReportEnabled,
        };
        merged.Clamp();
        return merged;
    }

    private string ResolveSaveDir() =>
        string.IsNullOrWhiteSpace(this.SaveDirectory)
            ? HNMO.GameLogic.PlugIns.HnmoSaveFolder.Default.Directory
            : Path.GetFullPath(this.SaveDirectory);

    private async Task<bool> EnsureAdministratorAsync()
    {
        var authStateProvider = this.ServiceProvider.GetService<AuthenticationStateProvider>();
        var authService = this.ServiceProvider.GetService<IAuthorizationService>();
        if (authStateProvider is null || authService is null)
        {
            return false;
        }

        var state = await authStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
        var result = await authService.AuthorizeAsync(state.User, AdminPolicies.Administrator).ConfigureAwait(true);
        return result.Succeeded;
    }

    private void RefreshArchives(string saveDir)
    {
        var archiveDir = Path.Combine(saveDir, "archives");
        if (!Directory.Exists(archiveDir))
        {
            this._archives = [];
            return;
        }

        this._archives = Directory.GetFiles(archiveDir, "db-logs-*.json.gz", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new ArchiveFileSummary(f.Name, f.Length, ControlOperations.FormatSydneyTime(new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero))))
            .ToArray();
    }

    private void SetError(string rawMessage, string saveDir)
    {
        var scrubbed = FolderSeatStatus.ScrubPaths(rawMessage, saveDir, Path.Combine(saveDir, "archives"));
        this._lastMessage = scrubbed;
        this._lastMessageDetail = this.IsHostComputer && !string.Equals(scrubbed, rawMessage, StringComparison.Ordinal)
            ? rawMessage
            : null;
        this.ToastService.ShowError(scrubbed);
    }

    private async Task SaveSettingsAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._isBusy = true;
        this._lastMessageDetail = null;
        var saveDir = this.ResolveSaveDir();
        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._lastMessage = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }

            var current = MaintenanceSettings.Load(saveDir, out var readFailed);
            if (readFailed)
            {
                this._lastMessage = L("The settings file can't be read; nothing was changed.", "Không đọc được tệp cài đặt; chưa thay đổi gì.");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }

            var bridgeReachable = this.Bridge.IsConfigured;
            if (bridgeReachable)
            {
                var currentRemote = await this.Bridge.GetMaintenanceSettingsAsync().ConfigureAwait(true);
                if (currentRemote.Ok && currentRemote.Value is not null)
                {
                    current = currentRemote.Value;
                }
                else if (currentRemote.Reachable)
                {
                    this._bridgeOnline = true;
                    this._lastMessage = this.FormatBridgeFailure(currentRemote.StatusCode, currentRemote.Error, currentRemote.MessageKey, "save");
                    this.ToastService.ShowError(this._lastMessage);
                    return;
                }
                else
                {
                    bridgeReachable = false;
                }
            }

            var toSave = BuildMergedSettings(this._settings, current);
            if (bridgeReachable)
            {
                var saveResult = await this.Bridge.SaveMaintenanceSettingsAsync(toSave).ConfigureAwait(true);
                if (saveResult.Ok && saveResult.Value is not null)
                {
                    this._settings = saveResult.Value;
                    this._bridgeOnline = true;
                    this._lastMessage = L(
                        "Settings saved. Log rotation and backup retention executed immediately.",
                        "Đã lưu cài đặt. Đã xoay vòng log và áp dụng giữ bản sao lưu ngay.");
                    this.ToastService.ShowSuccess(this._lastMessage);
                    return;
                }

                if (saveResult.Reachable)
                {
                    this._lastMessage = this.FormatBridgeFailure(saveResult.StatusCode, saveResult.Error, saveResult.MessageKey, "save");
                    this.ToastService.ShowError(this._lastMessage);
                    return;
                }

                this._bridgeOnline = false;
                this._lastMessage = string.Equals(saveResult.MessageKey, "timeout", StringComparison.Ordinal)
                    ? L(
                        "Saving via the launcher timed out. Refresh to check whether the changes were applied before retrying.",
                        "Việc lưu qua trình khởi chạy đã quá thời gian chờ. Hãy tải lại để kiểm tra thay đổi đã được áp dụng chưa trước khi thử lại.")
                    : L(
                        "Connection to the launcher was interrupted while saving. Refresh to check whether the changes were applied before retrying.",
                        "Kết nối tới trình khởi chạy bị gián đoạn khi đang lưu. Hãy tải lại để kiểm tra thay đổi đã được áp dụng chưa trước khi thử lại.");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }

            MaintenanceSettings.Save(saveDir, toSave);
            ControlOperations.ApplyBackupRetention(saveDir, toSave.BackupKeepDaily, toSave.BackupKeepWeekly, toSave.BackupKeepMonthly);
            this._settings = MaintenanceSettings.Load(saveDir);
            this._bridgeOnline = false;
            this._lastMessage = L(
                "Settings saved locally and backup retention applied. Immediate log rotation requires the launcher to be online (it runs on the next maintenance cycle).",
                "Đã lưu cài đặt cục bộ và áp dụng giữ bản sao lưu. Xoay vòng log ngay cần trình khởi chạy đang chạy (sẽ chạy ở chu kỳ bảo trì tiếp theo).");
            this.ToastService.ShowSuccess(this._lastMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "DbLogRetention.SaveSettingsAsync failed");
            this.SetError(ex.Message, saveDir);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task ExportAndPurgeNowAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._isBusy = true;
        this._lastMessageDetail = null;
        var saveDir = this.ResolveSaveDir();
        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._lastMessage = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }
            var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, this._settings.DbLogRetentionDays));
            var exporter = DbLogRetentionRegistry.Current;
            if (exporter is null)
            {
                this._lastMessage = L("No PostgreSQL connection is active; nothing to purge.", "Chưa kết nối PostgreSQL; không có dữ liệu để xuất.");
                return;
            }

            var res = exporter.ExportAndPurgeOlderThan(cutoff, Path.Combine(saveDir, "archives"));
            this.RefreshArchives(saveDir);
            this._lastMessage = res.ExportArchivePath is null
                ? L("No logs older than the retention window were found.", "Không có nhật ký nào vượt quá số ngày lưu trữ.")
                : L($"Exported & purged {res.DeletedChatRows} chat + {res.DeletedAuditRows} audit rows.", $"Đã xuất & dọn {res.DeletedChatRows} dòng chat + {res.DeletedAuditRows} dòng quản trị.");
        }
        catch (Exception ex)
        {
            this.ServiceProvider.GetService<ILogger<DbLogRetention>>()?.LogError(ex, "Database log export and purge failed.");
            var message = L(
                "Database log export failed. Check the server logs for details.",
                "Xuất nhật ký CSDL thất bại. Kiểm tra nhật ký server để biết chi tiết.");
            this._lastMessage = message;
            this.ToastService.ShowError(message);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task RunVacuumAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._isBusy = true;
        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._lastMessage = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }

            var result = await this.Bridge.RunVacuumAsync().ConfigureAwait(true);
            if (!result.Reachable)
            {
                this._bridgeOnline = false;
                this._lastMessage = string.Equals(result.MessageKey, "timeout", StringComparison.Ordinal)
                    ? L(
                        "PostgreSQL VACUUM via the launcher timed out. Check the launcher status before retrying.",
                        "Yêu cầu PostgreSQL VACUUM qua trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy trước khi thử lại.")
                    : L(
                        "Launcher control service is unreachable; PostgreSQL VACUUM requires the launcher to be online.",
                        "Không thể kết nối dịch vụ điều khiển của trình khởi chạy; PostgreSQL VACUUM cần trình khởi chạy đang chạy.");
                return;
            }

            this._bridgeOnline = true;
            if (!result.Ok || result.Value is null)
            {
                this._lastMessage = this.FormatBridgeFailure(result.StatusCode, result.Error, result.MessageKey, "vacuum");
                this.ToastService.ShowError(this._lastMessage);
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.Value.LastAutoBackupSydney))
            {
                this._lastAutoBackupSydney = result.Value.LastAutoBackupSydney;
            }

            if (!string.IsNullOrWhiteSpace(result.Value.LastVacuumSydney))
            {
                this._lastVacuumSydney = result.Value.LastVacuumSydney;
            }

            if (result.Value.VacuumRan)
            {
                this._lastMessage = string.IsNullOrWhiteSpace(result.Value.LastVacuumSydney)
                    ? L("PostgreSQL VACUUM ANALYZE completed.", "Đã hoàn tất PostgreSQL VACUUM ANALYZE.")
                    : L($"PostgreSQL VACUUM ANALYZE completed ({result.Value.LastVacuumSydney} Sydney).", $"Đã hoàn tất PostgreSQL VACUUM ANALYZE ({result.Value.LastVacuumSydney} Sydney).");
                this.ToastService.ShowSuccess(this._lastMessage);
            }
            else
            {
                this._lastMessage = L(
                    "Maintenance cycle ran, but PostgreSQL VACUUM ANALYZE was skipped.",
                    "Chu kỳ bảo trì đã chạy, nhưng PostgreSQL VACUUM ANALYZE đã bị bỏ qua.");
            }
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private static string? MapBridgeMessageKey(string? messageKey, string action) => messageKey switch
    {
        "responseTooLarge" => L("Launcher response exceeded the maximum allowed size.", "Phản hồi từ trình khởi chạy vượt quá dung lượng cho phép."),
        "invalidResponse" => L("Launcher answered with an unreadable response.", "Trình khởi chạy trả về dữ liệu không hợp lệ."),
        "timeout" => L("The launcher request timed out. Check the launcher status and try again.", "Yêu cầu tới trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."),
        "launcherDisabled" => L("Launcher control is disabled on this server.", "Trình điều khiển khởi chạy đang bị tắt trên server này."),
        "maintenanceUnavailable" => action == "vacuum"
            ? L("VACUUM refused: Maintenance service is unavailable.", "Yêu cầu VACUUM bị từ chối: Dịch vụ bảo trì hiện không khả dụng.")
            : L("Maintenance service is unavailable.", "Dịch vụ bảo trì hiện không khả dụng."),
        _ => null,
    };

    private string FormatBridgeFailure(int statusCode, string? error, string? messageKey, string action)
    {
        if (MapBridgeMessageKey(messageKey, action) is { } mapped)
        {
            return mapped;
        }

        if (statusCode is 401 or 403)
        {
            return L(
                "Open HNMO from the HNMO icon next to the clock → Open admin panel.",
                "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.");
        }

        var detail = ControlBridgeClient.SanitizeErrorText(error, secretToScrub: null, this._isHostComputer);
        return action == "vacuum"
            ? (detail is not null
                ? L($"VACUUM refused: {detail}", $"Yêu cầu VACUUM bị từ chối: {detail}")
                : L(
                    "Could not run PostgreSQL VACUUM ANALYZE. Check that the database and launcher are running and try again.",
                    "Không thể chạy PostgreSQL VACUUM ANALYZE. Hãy kiểm tra cơ sở dữ liệu và trình khởi chạy đang chạy rồi thử lại."))
            : (detail is not null
                ? L($"Could not save settings via launcher: {detail}", $"Không thể lưu cài đặt qua trình khởi chạy: {detail}")
                : L(
                    "Could not save settings via the launcher. Check the launcher status and try again.",
                    "Không thể lưu cài đặt qua trình khởi chạy. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."));
    }

    private sealed record ArchiveFileSummary(string FileName, long SizeBytes, string CreatedSydney);
}
