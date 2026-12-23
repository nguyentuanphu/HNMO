// <copyright file="ClientUpdatesTab.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System;
using System.Globalization;
using System.Threading.Tasks;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Admin tab for inspecting staged desktop client update files and publishing a signed manifest via Bridge IPC.
/// </summary>
public partial class ClientUpdatesTab : ComponentBase
{
    private const string RelativeStagingDirectory = "client-update/files";

    private bool _isHostComputer;
    private bool _isBusy;
    private bool _bridgeUnavailable;
    private string? _hostFilesDir;
    private int _stagedFileCount;
    private ClientUpdateManifestDto? _manifest;
    private string _version = string.Empty;
    private string _minVersion = string.Empty;
    private bool _forceUpdate;
    private string _brandName = string.Empty;
    private string? _error;
    private string? _message;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private IControlBridgeClient Bridge =>
        this.ServiceProvider.GetService<IControlBridgeClient>() ?? new ControlBridgeClient();

    private string DisplayedFilesDir =>
        this._isHostComputer && !string.IsNullOrWhiteSpace(this._hostFilesDir)
            ? this._hostFilesDir
            : RelativeStagingDirectory;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._isHostComputer = HostComputerRequest.IsFromHostComputer(
            this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext);
        await this.RefreshAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string ShortHash(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
        {
            return "-";
        }

        return sha256.Length > 12 ? sha256[..12] : sha256;
    }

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

    private async Task RefreshAsync()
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
                this._error = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                return;
            }

            await this.RefreshCoreAsync(afterPublish: false).ConfigureAwait(true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task RefreshCoreAsync(bool afterPublish)
    {
        var result = await this.Bridge.GetClientUpdateStatusAsync().ConfigureAwait(true);
        if (!result.Reachable)
        {
            this._bridgeUnavailable = true;
            this._hostFilesDir = null;
            if (afterPublish)
            {
                this._message = null;
                this._error = L(
                    "Manifest published, but reloading status failed because the launcher is unreachable.",
                    "Đã phát hành manifest nhưng không tải lại được trạng thái vì trình khởi chạy không phản hồi.");
            }

            return;
        }

        if (!result.Ok || result.Value is null)
        {
            this._bridgeUnavailable = false;
            var reloadError = this.FormatError(result.StatusCode, result.Error, result.MessageKey, isPublish: false);
            if (afterPublish)
            {
                this._message = null;
                this._error = L(
                    $"Manifest published, but reloading status failed. {reloadError}",
                    $"Đã phát hành manifest, nhưng không tải lại được trạng thái. {reloadError}");
            }
            else
            {
                this._error = reloadError;
            }

            return;
        }

        this._bridgeUnavailable = false;
        if (!afterPublish)
        {
            this._error = null;
        }

        this._hostFilesDir = this._isHostComputer ? result.Value.FilesDir : null;
        this._stagedFileCount = result.Value.StagedFileCount;
        this._manifest = result.Value.Manifest;
    }

    private async Task PublishAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._error = null;
        this._message = null;
        this._isBusy = true;
        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._error = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                return;
            }

            var cleanVersion = this._version.Trim();
            if (string.IsNullOrWhiteSpace(cleanVersion))
            {
                this._error = L("Version is required.", "Cần nhập phiên bản.");
                return;
            }

            if (cleanVersion.Length > 64 || cleanVersion.Any(char.IsControl))
            {
                this._error = L("Version must be at most 64 characters without control characters.", "Phiên bản tối đa 64 ký tự và không chứa ký tự điều khiển.");
                return;
            }

            var cleanMinVersion = string.IsNullOrWhiteSpace(this._minVersion) ? null : this._minVersion.Trim();
            if (cleanMinVersion is not null && (cleanMinVersion.Length > 64 || cleanMinVersion.Any(char.IsControl)))
            {
                this._error = L("Minimum version must be at most 64 characters without control characters.", "Phiên bản tối thiểu tối đa 64 ký tự và không chứa ký tự điều khiển.");
                return;
            }

            var cleanBrand = string.IsNullOrWhiteSpace(this._brandName) ? null : this._brandName.Trim();
            if (cleanBrand is not null && (cleanBrand.Length > 80 || cleanBrand.Any(char.IsControl)))
            {
                this._error = L("Brand name must be at most 80 characters without control characters.", "Tên thương hiệu tối đa 80 ký tự và không chứa ký tự điều khiển.");
                return;
            }

            var request = new ClientUpdatePublishRequestDto(
                cleanVersion,
                cleanMinVersion,
                this._forceUpdate,
                cleanBrand);

            var result = await this.Bridge.PublishClientUpdateAsync(request).ConfigureAwait(true);
            if (!result.Reachable)
            {
                this._bridgeUnavailable = true;
                this._error = string.Equals(result.MessageKey, "timeout", StringComparison.Ordinal)
                    ? L("Publishing the client update via the launcher timed out. Refresh status before retrying.", "Việc phát hành bản cập nhật client qua trình khởi chạy đã quá thời gian chờ. Hãy làm mới trạng thái trước khi thử lại.")
                    : L("Launcher control service is unreachable; cannot publish right now.", "Không thể kết nối dịch vụ điều khiển của trình khởi chạy; chưa thể phát hành lúc này.");
                return;
            }

            if (!result.Ok)
            {
                this._bridgeUnavailable = false;
                this._error = this.FormatError(result.StatusCode, result.Error, result.MessageKey, isPublish: true);
                return;
            }

            this._bridgeUnavailable = false;
            this._hostFilesDir = this._isHostComputer ? result.Value?.FilesDir : null;
            if (result.Value?.Manifest is not null)
            {
                this._manifest = result.Value.Manifest;
            }

            var toast = this.ServiceProvider.GetService<IToastService>();
            var successText = L($"Published client update {cleanVersion}.", $"Đã phát hành bản cập nhật client {cleanVersion}.");
            this._message = successText;
            toast?.ShowSuccess(successText);

            await this.RefreshCoreAsync(afterPublish: true).ConfigureAwait(true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private static string? MapBridgeMessageKey(string? messageKey) => messageKey switch
    {
        "responseTooLarge" => L("Launcher response exceeded the maximum allowed size.", "Phản hồi từ trình khởi chạy vượt quá dung lượng cho phép."),
        "invalidResponse" => L("Launcher answered with an unreadable response.", "Trình khởi chạy trả về dữ liệu không hợp lệ."),
        "timeout" => L("The launcher request timed out. Check the launcher status and try again.", "Yêu cầu tới trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."),
        "launcherDisabled" => L("Launcher control is disabled on this server.", "Trình điều khiển khởi chạy đang bị tắt trên máy chủ này."),
        "invalidRequest" => L("Invalid client update request.", "Yêu cầu cập nhật client không hợp lệ."),
        "versionRequired" => L("Version is required.", "Cần nhập phiên bản."),
        "maintenanceUnavailable" => L("Maintenance service is unavailable.", "Dịch vụ bảo trì hiện không khả dụng."),
        _ => null,
    };

    private string FormatError(int statusCode, string? error, string? messageKey, bool isPublish)
    {
        if (MapBridgeMessageKey(messageKey) is { } mapped)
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
        return isPublish
            ? (detail is not null
                ? L($"Publish failed: {detail}", $"Phát hành thất bại: {detail}")
                : L(
                    "Could not publish the client update. Check the launcher status and try again.",
                    "Không thể phát hành bản cập nhật client. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."))
            : (detail is not null
                ? L($"Could not load client update status: {detail}", $"Không thể tải trạng thái cập nhật client: {detail}")
                : L(
                    "Could not reach the client update settings. Check that HNMO is running and try again.",
                    "Không thể tải cài đặt cập nhật client. Hãy kiểm tra HNMO đang chạy và thử lại."));
    }
}
