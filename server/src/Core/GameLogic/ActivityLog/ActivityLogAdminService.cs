// <copyright file="ActivityLogAdminService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using Microsoft.Extensions.Logging;

/// <summary>
/// Administrator-only facade over <see cref="ActivityLogService"/> supporting EN/VI localized responses,
/// host-timezone date filtering and display, settings validation, preview-gated archived cleanup,
/// and safe error handling that never throws into the admin panel.
/// </summary>
public sealed class ActivityLogAdminService
{
    /// <summary>Default row cap applied on the admin viewer.</summary>
    public const int DefaultViewerLimit = 250;

    private readonly ActivityLogService _service;
    private readonly IClock _clock;
    private readonly Action<ActivityLogSettings>? _saveSettings;
    private readonly ILogger? _logger;

    /// <summary>Initializes a new instance of the <see cref="ActivityLogAdminService"/> class.</summary>
    /// <param name="service">The backing activity log service.</param>
    /// <param name="clock">Optional clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    /// <param name="saveSettings">Optional host callback persisting updated settings.</param>
    /// <param name="logger">Optional logger for unexpected storage errors.</param>
    public ActivityLogAdminService(
        ActivityLogService service,
        IClock? clock = null,
        Action<ActivityLogSettings>? saveSettings = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        this._service = service;
        this._clock = clock ?? SystemClock.Instance;
        this._saveSettings = saveSettings;
        this._logger = logger;
    }

    /// <summary>Returns the current activity log settings for an administrator.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <returns>The localized result containing settings on success.</returns>
    public ActivityLogAdminResult GetSettings(ActivityLogAdminCaller caller)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        return new ActivityLogAdminResult
        {
            Status = 200,
            Ok = true,
            Settings = this._service.Settings,
        };
    }

    /// <summary>Updates host-editable activity log settings, clamping bounds and validating the optional time zone ID.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <param name="update">The updated settings.</param>
    /// <returns>The localized result.</returns>
    public ActivityLogAdminResult UpdateSettings(ActivityLogAdminCaller caller, ActivityLogAdminSettingsUpdate update)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(update);
        if (!string.IsNullOrWhiteSpace(update.TimeZoneId) && !IsValidTimeZone(update.TimeZoneId))
        {
            return Error(
                400,
                "invalidTimeZone",
                Localize(caller, "The specified host time zone identifier is invalid.", "Mã múi giờ máy chủ không hợp lệ."));
        }

        var settings = this._service.Settings;
        var prevEnabled = settings.Enabled;
        var prevValuable = settings.OnlyValuableFloorDropsAndPickups;
        var prevLevel = settings.MinValuableUpgradeLevel;
        var prevRetention = settings.ActiveRetentionDays;
        var prevTz = settings.TimeZoneId;

        try
        {
            settings.Enabled = update.Enabled;
            settings.OnlyValuableFloorDropsAndPickups = update.OnlyValuableFloorDropsAndPickups;
            settings.MinValuableUpgradeLevel = Math.Clamp(update.MinValuableUpgradeLevel, ActivityLogSettings.MinAllowedUpgradeLevel, ActivityLogSettings.MaxAllowedUpgradeLevel);
            settings.ActiveRetentionDays = Math.Clamp(update.ActiveRetentionDays, ActivityLogSettings.MinAllowedRetentionDays, ActivityLogSettings.MaxAllowedRetentionDays);
            settings.TimeZoneId = string.IsNullOrWhiteSpace(update.TimeZoneId) ? null : update.TimeZoneId.Trim();

            this._saveSettings?.Invoke(settings);
            return new ActivityLogAdminResult
            {
                Status = 200,
                Ok = true,
                Message = Localize(caller, "Activity log settings saved.", "Đã lưu cài đặt nhật ký hoạt động."),
                Settings = settings,
            };
        }
#pragma warning disable CA1031 // Admin panel must receive a safe localized error instead of crashing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            settings.Enabled = prevEnabled;
            settings.OnlyValuableFloorDropsAndPickups = prevValuable;
            settings.MinValuableUpgradeLevel = prevLevel;
            settings.ActiveRetentionDays = prevRetention;
            settings.TimeZoneId = prevTz;

            this._logger?.LogWarning(ex, "Failed to save activity log settings.");
            return Error(
                500,
                "settingsSaveFailed",
                Localize(caller, "Could not save activity log settings. Please try again.", "Không thể lưu cài đặt nhật ký hoạt động. Vui lòng thử lại."));
        }
    }

    /// <summary>Queries activity log entries for the admin viewer, converting host-timezone start/end bounds to UTC.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <param name="filter">The admin filter parameters.</param>
    /// <returns>The localized result containing projected viewer rows.</returns>
    public ActivityLogAdminResult QueryEntries(ActivityLogAdminCaller caller, ActivityLogAdminFilter filter)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(filter);
        var hostTz = this._service.Settings.ResolveHostTimeZone();
        var fromUtc = filter.FromHostTime.HasValue ? ConvertHostTimeToUtc(filter.FromHostTime.Value, hostTz) : (DateTime?)null;
        var toUtc = filter.ToHostTime.HasValue ? ConvertHostTimeToUtc(filter.ToHostTime.Value, hostTz) : (DateTime?)null;

        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            return Error(
                400,
                "invalidDateRange",
                Localize(caller, "Start time must be before or equal to end time.", "Thời gian bắt đầu phải nhỏ hơn hoặc bằng thời gian kết thúc."));
        }

        try
        {
            var effectiveLimit = filter.Unlimited
                ? (int?)null
                : Math.Clamp(filter.Limit ?? DefaultViewerLimit, 1, ActivityLogService.MaxQueryLimit);

            var entries = this._service.Query(new ActivityLogQuery
            {
                Account = filter.Account,
                PartnerAccount = filter.PartnerAccount,
                Character = filter.Character,
                ItemText = filter.ItemText,
                OriginSerial = filter.OriginSerial,
                Kind = filter.Kind,
                AllowedKinds = filter.AllowedKinds,
                CombatMode = filter.CombatMode,
                FromUtc = fromUtc,
                ToUtc = toUtc,
                ExcludeBots = filter.ExcludeBots,
                ExcludedAccounts = filter.ExcludedAccounts,
                RequireNonBlankAccount = filter.RequireAccount,
                Limit = effectiveLimit,
                Unlimited = filter.Unlimited,
            });

            var rows = entries.Select(e => ProjectRow(e, hostTz)).ToArray();
            return new ActivityLogAdminResult
            {
                Status = 200,
                Ok = true,
                Rows = rows,
            };
        }
#pragma warning disable CA1031 // Admin panel must receive a safe localized error instead of crashing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger?.LogWarning(ex, "Failed to query activity log entries.");
            return Error(
                500,
                "queryFailed",
                Localize(caller, "Could not load activity log entries. Please try again.", "Không thể tải nhật ký hoạt động. Vui lòng thử lại."));
        }
    }

    /// <summary>Updates the cleanup threshold days; changing the effective value clears any previous preview and confirmation.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <param name="days">Requested day threshold (<c>1..3,650</c>).</param>
    /// <param name="state">The admin cleanup state.</param>
    /// <returns>The localized result.</returns>
    public ActivityLogAdminResult SetCleanupThresholdDays(ActivityLogAdminCaller caller, int days, ActivityLogArchiveCleanupState state)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(state);
        var cleared = state.SetThresholdDays(days);
        return new ActivityLogAdminResult
        {
            Status = 200,
            Ok = true,
            Message = cleared
                ? Localize(caller, "Threshold updated. Previous preview and confirmation were cleared.", "Đã cập nhật số ngày. Đã xóa xem trước và xác nhận trước đó.")
                : Localize(caller, "Threshold unchanged.", "Số ngày không thay đổi."),
        };
    }

    /// <summary>Previews how many archived rows are older than <paramref name="olderThanDays"/> days without deleting anything.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <param name="olderThanDays">The retention threshold in days (<c>1..3,650</c>).</param>
    /// <param name="state">The admin cleanup state updated with the preview count.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>The localized result containing <see cref="ActivityLogAdminResult.AffectedCount"/>.</returns>
    public ActivityLogAdminResult PreviewArchivedCleanup(
        ActivityLogAdminCaller caller,
        int olderThanDays,
        ActivityLogArchiveCleanupState state,
        DateTime? nowUtc = null)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(state);
        state.SetThresholdDays(olderThanDays);

        try
        {
            var (count, cutoffUtc) = this._service.PreviewArchivedCleanup(state.ThresholdDays, nowUtc ?? this._clock.UtcNow);
            state.RecordPreview(count, cutoffUtc);
            return new ActivityLogAdminResult
            {
                Status = 200,
                Ok = true,
                AffectedCount = count,
                Message = Localize(
                    caller,
                    $"Preview: {count} archived row(s) older than {state.ThresholdDays} day(s) would be deleted. Type '{ActivityLogArchiveCleanupState.ConfirmWordEn}' to confirm.",
                    $"Xem trước: sẽ xóa {count} bản ghi lưu trữ cũ hơn {state.ThresholdDays} ngày. Nhập '{ActivityLogArchiveCleanupState.ConfirmWordVi}' để xác nhận."),
            };
        }
#pragma warning disable CA1031 // Admin panel must receive a safe localized error instead of crashing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            state.ResetPreviewAndConfirmation();
            this._logger?.LogWarning(ex, "Failed to preview archived activity log cleanup.");
            return Error(
                500,
                "archivePreviewFailed",
                Localize(caller, "Could not preview archived activity logs. Please try again.", "Không thể xem trước nhật ký lưu trữ. Vui lòng thử lại."));
        }
    }

    /// <summary>Executes archived cleanup only after an active preview AND an explicit English/Vietnamese confirmation word.</summary>
    /// <param name="caller">The caller identity and language.</param>
    /// <param name="confirmationText">The typed confirmation word (<c>DELETE</c> / <c>XOA</c> / <c>XÓA</c>).</param>
    /// <param name="state">The admin cleanup state.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>The localized result containing deleted count.</returns>
    public ActivityLogAdminResult ExecuteArchivedCleanup(
        ActivityLogAdminCaller caller,
        string? confirmationText,
        ActivityLogArchiveCleanupState state,
        DateTime? nowUtc = null)
    {
        if (Authorize(caller) is { } denied)
        {
            return denied;
        }

        ArgumentNullException.ThrowIfNull(state);
        if (!state.HasPreview)
        {
            return Error(
                400,
                "previewRequired",
                Localize(caller, "Preview archived rows before deleting.", "Vui lòng xem trước các bản ghi lưu trữ trước khi xóa."));
        }

        if (!state.CanExecute(confirmationText))
        {
            return Error(
                400,
                "confirmationRequired",
                Localize(
                    caller,
                    $"Type '{ActivityLogArchiveCleanupState.ConfirmWordEn}' to confirm cleanup.",
                    $"Nhập '{ActivityLogArchiveCleanupState.ConfirmWordVi}' để xác nhận dọn dẹp."));
        }

        try
        {
            var deleted = this._service.DeleteArchivedOlderThan(state.ThresholdDays, nowUtc ?? this._clock.UtcNow);
            state.ResetPreviewAndConfirmation();
            return new ActivityLogAdminResult
            {
                Status = 200,
                Ok = true,
                AffectedCount = deleted,
                Message = Localize(
                    caller,
                    $"Deleted {deleted} archived activity log row(s).",
                    $"Đã xóa {deleted} bản ghi nhật ký lưu trữ."),
            };
        }
#pragma warning disable CA1031 // Admin panel must receive a safe localized error instead of crashing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            state.ResetPreviewAndConfirmation();
            this._logger?.LogWarning(ex, "Failed to delete archived activity log rows.");
            return Error(
                500,
                "archiveCleanupFailed",
                Localize(caller, "Could not delete archived activity logs. Please try again.", "Không thể xóa nhật ký lưu trữ. Vui lòng thử lại."));
        }
    }

    private static ActivityLogAdminResult? Authorize(ActivityLogAdminCaller? caller)
    {
        if (caller is null || !caller.IsAuthenticated)
        {
            return Error(
                401,
                "unauthenticated",
                Localize(caller, "Authentication is required.", "Cần đăng nhập để thực hiện thao tác này."));
        }

        if (!caller.IsAdministrator)
        {
            return Error(
                403,
                "forbidden",
                Localize(caller, "Administrator permission is required.", "Chỉ quản trị viên mới có quyền truy cập nhật ký hoạt động."));
        }

        return null;
    }

    private static ActivityLogAdminResult Error(int status, string code, string message) => new()
    {
        Status = status,
        Ok = false,
        ErrorCode = code,
        Message = message,
    };

    private static string Localize(ActivityLogAdminCaller? caller, string en, string vi)
        => caller?.Vietnamese == true ? vi : en;

    private static bool IsValidTimeZone(string id)
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }

    private static DateTime ConvertHostTimeToUtc(DateTime hostTime, TimeZoneInfo hostTz)
        => hostTime.Kind switch
        {
            DateTimeKind.Utc => hostTime,
            _ => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(hostTime, DateTimeKind.Unspecified), hostTz),
        };

    private static ActivityLogAdminRowView ProjectRow(ActivityLogEntry entry, TimeZoneInfo hostTz)
    {
        var utc = DateTime.SpecifyKind(entry.TimestampUtc, DateTimeKind.Utc);
        var host = TimeZoneInfo.ConvertTimeFromUtc(utc, hostTz);
        return new ActivityLogAdminRowView
        {
            RowId = entry.RowId,
            TimestampUtc = utc,
            TimestampHost = host,
            HostTimeZoneId = hostTz.Id,
            Kind = entry.Kind,
            Account = entry.Account,
            Character = entry.Character,
            PartnerAccount = entry.PartnerAccount,
            PartnerCharacter = entry.PartnerCharacter,
            ItemSummary = entry.ItemSummary,
            LegacyItemIds = entry.LegacyItemIds,
            OriginSerialsCsv = entry.OriginSerials.Count == 0 ? string.Empty : string.Join(",", entry.OriginSerials),
            BeforeItems = entry.BeforeItems,
            AfterItems = entry.AfterItems,
            ServerId = entry.ServerId,
            MapNumber = entry.MapNumber,
            CombatMode = entry.CombatMode,
            PickupQuantity = entry.PickupQuantity,
            ZenChange = entry.ZenChange,
            Details = entry.Details,
            IsBot = entry.IsBot,
        };
    }
}
