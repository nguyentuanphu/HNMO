// <copyright file="CloudflareTunnelCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System;
using System.Globalization;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Administrator-only card for controlling the optional <c>cloudflared</c> outbound tunnel via Bridge IPC.
/// </summary>
public partial class CloudflareTunnelCard : ComponentBase, IDisposable
{
    private readonly HNMO.Web.Shared.Services.PageLanguage _language = new();

    private CloudflaredTunnelStatusDto? _status;
    private string _mode = "quick";
    private string _token = string.Empty;
    private string _publicUrl = string.Empty;
    private string? _statusError;
    private string? _error;
    private string? _message;
    private bool _bridgeUnavailable;
    private bool _busy;
    private bool _isHostComputer;
    private bool _disposed;
    private IHubFeatureGate? _subscribedGate;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private IHubFeatureGate FeatureGate =>
        this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private bool IsAutoTunnelAllowed => this.FeatureGate.IsFeatureAllowed("whitelabel-classic:auto-tunnel");

    private IControlBridgeClient Bridge =>
        this.ServiceProvider.GetService<IControlBridgeClient>() ?? new ControlBridgeClient();

    private string? SafePublicUrl =>
        this._status?.PublicUrl is { Length: > 0 } raw
        && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.AbsoluteUri
            : null;

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed = true;
        this._token = string.Empty;
        if (this._subscribedGate is not null)
        {
            this._subscribedGate.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
            this._subscribedGate = null;
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._isHostComputer = HostComputerRequest.IsFromHostComputer(
            this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext);
        this._subscribedGate = this.FeatureGate;
        this._subscribedGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        await this.RefreshStatusAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string ValidationErrorMessage(TunnelValidationError code) => code switch
    {
        TunnelValidationError.InvalidMode => L("Tunnel mode must be 'quick' or 'named'.", "Chế độ tunnel phải là 'quick' hoặc 'named'."),
        TunnelValidationError.TokenRequired => L("A Cloudflare Tunnel token is required for named tunnel mode.", "Cần nhập token Cloudflare Tunnel khi chọn chế độ named."),
        TunnelValidationError.TokenInvalidCharacters => L("Cloudflare Tunnel token is invalid or too long.", "Token Cloudflare Tunnel không hợp lệ hoặc quá dài."),
        TunnelValidationError.InvalidPublicUrl => L("Public tunnel URL must be a valid HTTPS domain without credentials.", "URL tunnel công khai phải là tên miền HTTPS hợp lệ và không chứa thông tin đăng nhập."),
        _ => L("Invalid tunnel settings.", "Cài đặt tunnel không hợp lệ."),
    };

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._disposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, () =>
        {
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        });
    }

    private void OnModeChanged(ChangeEventArgs e)
    {
        var selected = e.Value?.ToString();
        this._mode = string.Equals(selected, "named", StringComparison.OrdinalIgnoreCase) ? "named" : "quick";
        if (!string.Equals(this._mode, "named", StringComparison.Ordinal))
        {
            this._token = string.Empty;
        }

        this._error = null;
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

    private void ApplyStatus(CloudflaredTunnelStatusDto? status, string? secretToScrub)
    {
        this._status = status;
        this._statusError = string.IsNullOrWhiteSpace(status?.Error) && status?.ErrorKey is null
            ? null
            : MapBridgeMessageKey(status?.ErrorKey)
                ?? ControlBridgeClient.SanitizeErrorText(status?.Error, secretToScrub, this._isHostComputer);
        if (status?.Mode is "quick" or "named")
        {
            this._mode = status.Mode;
        }

        if (!string.Equals(this._mode, "named", StringComparison.Ordinal))
        {
            this._token = string.Empty;
        }
    }

    private async Task RefreshStatusAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._error = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                return;
            }

            var result = await this.Bridge.GetTunnelStatusAsync().ConfigureAwait(true);
            if (!result.Reachable)
            {
                this._bridgeUnavailable = true;
                return;
            }

            this._bridgeUnavailable = false;
            if (!result.Ok || result.Value is null)
            {
                this._error = this.FormatTunnelError(result.StatusCode, result.Error, result.MessageKey, secretToScrub: null, action: "status");
                return;
            }

            this._error = null;
            this.ApplyStatus(result.Value, secretToScrub: null);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task StartTunnelAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._error = null;
        this._message = null;
        var tokenToSend = this._token;
        this._token = string.Empty;
        this._busy = true;

        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._error = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                return;
            }

            if (!this.IsAutoTunnelAllowed)
            {
                this._error = L(
                    "Auto-tunnel is paused on this server. You can turn it back on under Paused features in Host settings.",
                    "Auto-tunnel đang tạm ngưng trên máy chủ này. Bạn có thể bật lại ở mục Tính năng tạm ngưng trong Cài đặt máy chủ.");
                return;
            }

            var validation = ControlBridgeClient.ValidateTunnelStart(
                this._mode,
                tokenToSend,
                this._publicUrl,
                out var normalizedMode,
                out var normalizedUrl);
            if (validation != TunnelValidationError.None)
            {
                this._error = ValidationErrorMessage(validation);
                return;
            }

            var request = new CloudflaredStartRequestDto(
                normalizedMode,
                normalizedMode == "named" ? tokenToSend.Trim() : null,
                normalizedUrl);

            var result = await this.Bridge.StartTunnelAsync(request).ConfigureAwait(true);
            if (result.Value is not null)
            {
                this.ApplyStatus(result.Value, tokenToSend);
            }

            if (!result.Reachable)
            {
                this._bridgeUnavailable = true;
                this._error = string.Equals(result.MessageKey, "timeout", StringComparison.Ordinal)
                    ? L("Starting the tunnel via the launcher timed out. Refresh status before retrying.", "Việc bật tunnel qua trình khởi chạy đã quá thời gian chờ. Hãy làm mới trạng thái trước khi thử lại.")
                    : L("Launcher control service is unreachable; cannot start tunnel.", "Không thể kết nối dịch vụ điều khiển của trình khởi chạy; chưa thể bật tunnel.");
                return;
            }

            this._bridgeUnavailable = false;
            if (!result.Ok)
            {
                this._error = this.FormatTunnelError(result.StatusCode, result.Error, result.MessageKey, tokenToSend, action: "start");
                return;
            }

            this._message = L("Cloudflare Tunnel started.", "Đã bật Cloudflare Tunnel.");
            this.ServiceProvider.GetService<IToastService>()?.ShowSuccess(this._message);
        }
        finally
        {
            tokenToSend = null;
            this._token = string.Empty;
            this._busy = false;
        }
    }

    private async Task StopTunnelAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._error = null;
        this._message = null;
        this._busy = true;

        try
        {
            if (!await this.EnsureAdministratorAsync().ConfigureAwait(true))
            {
                this._error = L("Administrator permission is required.", "Cần quyền Quản trị viên.");
                return;
            }

            var result = await this.Bridge.StopTunnelAsync().ConfigureAwait(true);
            if (!result.Reachable)
            {
                this._bridgeUnavailable = true;
                this._error = string.Equals(result.MessageKey, "timeout", StringComparison.Ordinal)
                    ? L("Stopping the tunnel via the launcher timed out. Refresh status before retrying.", "Việc dừng tunnel qua trình khởi chạy đã quá thời gian chờ. Hãy làm mới trạng thái trước khi thử lại.")
                    : L("Launcher control service is unreachable; cannot stop tunnel.", "Không thể kết nối dịch vụ điều khiển của trình khởi chạy; chưa thể dừng tunnel.");
                return;
            }

            this._bridgeUnavailable = false;
            if (!result.Ok || result.Value is null)
            {
                this._error = this.FormatTunnelError(result.StatusCode, result.Error, result.MessageKey, secretToScrub: null, action: "stop");
                return;
            }

            this.ApplyStatus(result.Value, secretToScrub: null);
            this._message = L("Cloudflare Tunnel stopped.", "Đã dừng Cloudflare Tunnel.");
            this.ServiceProvider.GetService<IToastService>()?.ShowSuccess(this._message);
        }
        finally
        {
            this._busy = false;
        }
    }

    private static string? MapBridgeMessageKey(string? messageKey) => messageKey switch
    {
        "responseTooLarge" => L("Launcher response exceeded the maximum allowed size.", "Phản hồi từ trình khởi chạy vượt quá dung lượng cho phép."),
        "invalidResponse" => L("Launcher answered with an unreadable response.", "Trình khởi chạy trả về dữ liệu không hợp lệ."),
        "timeout" => L("The launcher request timed out. Check the launcher status and try again.", "Yêu cầu tới trình khởi chạy đã quá thời gian chờ. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."),
        "launcherDisabled" => L("Launcher control is disabled on this server.", "Trình điều khiển khởi chạy đang bị tắt trên máy chủ này."),
        "autoTunnelDisabled" => L("Auto-tunnel is paused on this server. You can turn it back on under Paused features in Host settings.", "Auto-tunnel đang tạm ngưng trên máy chủ này. Bạn có thể bật lại ở mục Tính năng tạm ngưng trong Cài đặt máy chủ."),
        "tunnelNeedsGoogleAccount" => L("A public web address needs a Google account. Sign in with Google on the Host profile page.", "Cần đăng nhập Google để có địa chỉ web công khai. Hãy đăng nhập ở trang Hồ sơ máy chủ."),
        "cloudflaredNotInstalled" => L("cloudflared is not installed on the host computer. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.", "cloudflared chưa được cài đặt trên máy chủ. Hãy cài Cloudflare Tunnel (cloudflared) hoặc đặt nó cạnh HNMO, rồi thử lại."),
        "invalidRequest" => L("Invalid tunnel request.", "Yêu cầu tunnel không hợp lệ."),
        "tunnelStartFailed" => L("Could not start the tunnel. Check the launcher status and try again.", "Không thể bật tunnel. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."),
        "tunnelExited" => L("The tunnel stopped unexpectedly. Check the launcher log and try again.", "Tunnel đã dừng bất ngờ. Hãy xem nhật ký trình khởi chạy và thử lại."),
        "tunnelInvalidMode" => ValidationErrorMessage(TunnelValidationError.InvalidMode),
        "tunnelTokenRequired" => ValidationErrorMessage(TunnelValidationError.TokenRequired),
        "tunnelTokenInvalid" => ValidationErrorMessage(TunnelValidationError.TokenInvalidCharacters),
        "tunnelInvalidPublicUrl" => ValidationErrorMessage(TunnelValidationError.InvalidPublicUrl),
        "maintenanceUnavailable" => L("Maintenance service is unavailable.", "Dịch vụ bảo trì hiện không khả dụng."),
        _ => null,
    };

    private string FormatTunnelError(int statusCode, string? error, string? messageKey, string? secretToScrub, string action)
    {
        if (MapBridgeMessageKey(messageKey) is { } mapped)
        {
            return mapped;
        }

        if (statusCode is 401 or 403
            && !(action == "start" && error?.Contains("auto-tunnel", StringComparison.OrdinalIgnoreCase) == true))
        {
            return L(
                "Open HNMO from the HNMO icon next to the clock → Open admin panel.",
                "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.");
        }

        var detail = ControlBridgeClient.SanitizeErrorText(error, secretToScrub, this._isHostComputer);
        return action switch
        {
            "start" => detail is not null
                ? L($"Could not start tunnel: {detail}", $"Không thể bật tunnel: {detail}")
                : L(
                    "Could not start the tunnel. Check the launcher status and try again.",
                    "Không thể bật tunnel. Hãy kiểm tra trạng thái trình khởi chạy và thử lại."),
            "stop" => detail is not null
                ? L($"Could not stop tunnel: {detail}", $"Không thể dừng tunnel: {detail}")
                : L(
                    "Could not stop the tunnel. Check that HNMO is running and try again.",
                    "Không thể dừng tunnel. Hãy kiểm tra HNMO đang chạy và thử lại."),
            _ => detail is not null
                ? L($"Could not read tunnel status: {detail}", $"Không thể đọc trạng thái tunnel: {detail}")
                : L(
                    "Could not read the tunnel status. Check that HNMO is running and try again.",
                    "Không thể đọc trạng thái tunnel. Hãy kiểm tra HNMO đang chạy và thử lại."),
        };
    }
}
