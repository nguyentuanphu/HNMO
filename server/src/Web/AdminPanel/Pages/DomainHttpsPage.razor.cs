// <copyright file="DomainHttpsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.JSInterop;

/// <summary>
/// Simple guided page for publishing the website and web game on a custom HTTPS domain
/// via Cloudflare Tunnel without exposing AdminPanel by default.
/// </summary>
public partial class DomainHttpsPage : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    private readonly List<string> _errors = [];
    private HostSettings? _settings;
    private DomainTunnelStatusSnapshot? _status;
    private DomainTunnelCheckReportSnapshot? _checkReport;
    private InternetReachabilityReportSnapshot? _internetReport;
    private R2StatusSnapshot? _r2Status;
    private UpnpRouterActionResult? _upnpResult;
    private UpnpRouterStatusSnapshot? _upnpStatus;
    private string _tokenInput = string.Empty;
    private string _r2SecretInput = string.Empty;
    private string _confirmTcpGameAddress = string.Empty;
    private string? _statusMessage;
    private string? _r2Message;
    private bool _r2Ok;
    private string? _pendingConfirmAction;
    private string? _copiedKey;
    private bool _editingToken;
    private bool _busy;
    private bool _checking;
    private bool _checkingInternet;
    private bool _upnpBusy;
    private bool _upnpEnabled;
    private bool _upnpIncludeWebPort = true;
    private bool _upnpIncludeGamePorts = true;
    private bool _upnpAckIpExposure;
    private bool _copiedOrigin;
    private bool _disposed;

    private sealed record CopyUrlItem(string Key, string LabelEn, string LabelVi, string Url);

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = default!;

    [Inject]
    private IHttpContextAccessor HttpContextAccessor { get; set; } = default!;

    [Inject]
    private IToastService ToastService { get; set; } = default!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = default!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    private IDomainTunnelService? DomainTunnelService =>
        this.ServiceProvider.GetService(typeof(IDomainTunnelService)) as IDomainTunnelService;

    private IUpnpRouterService? UpnpRouterService =>
        this.ServiceProvider.GetService(typeof(IUpnpRouterService)) as IUpnpRouterService;

    private bool IsHostComputer { get; set; }

    private HostFeatureRules? ActiveHostRules => HostFeatureSource.Current();

    private bool IsOwnDomainAllowed => this.ActiveHostRules?.IsAllowed(HostFeatureKeys.OwnDomain) ?? true;

    private bool IsOwnDomainLinked => this.ActiveHostRules?.IsLinked ?? true;

    private bool CanEditOwnDomain => this.IsHostComputer && this.IsOwnDomainAllowed;

    private string LocalOriginUrl => $"http://localhost:{this._settings?.WebPort ?? 8080}";

    private string NormalizedDomainPrefix => HostSettings.NormalizePublicDomainUrl(this._settings?.PublicDomainUrl);

    private IReadOnlyList<CopyUrlItem> IntegrationUrls => string.IsNullOrEmpty(this.NormalizedDomainPrefix)
        ? []
        :
        [
            new("oauth-origin", "Google Authorised JavaScript origin", "Nguồn web hợp lệ (Authorised JS origin)", this.NormalizedDomainPrefix),
            new("oauth-portal", "Google Redirect URI (website login)", "Google Redirect URI (đăng nhập website)", $"{this.NormalizedDomainPrefix}/portal/google"),
            new("oauth-ticket", "Google Redirect URI (desktop launcher)", "Google Redirect URI (launcher PC)", $"{this.NormalizedDomainPrefix}/portal/google-ticket"),
            new("oauth-admin", "Google Redirect URI (AdminPanel OIDC)", "Google Redirect URI (OIDC Quản trị)", $"{this.NormalizedDomainPrefix}/signin-google"),
            new("webhook-casso", "Casso Bank Top-up Webhook URL", "URL Webhook Nạp Ngân hàng Casso", $"{this.NormalizedDomainPrefix}/topup/casso"),
            new("webhook-sepay", "SePay Bank Top-up Webhook URL", "URL Webhook Nạp Ngân hàng SePay", $"{this.NormalizedDomainPrefix}/topup/sepay"),
        ];

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._tokenInput = string.Empty;
        this._r2SecretInput = string.Empty;
        this._closing.Cancel();
        this._closing.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this._settings = this.SettingsService.Load();
        this._confirmTcpGameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        await this.RefreshStatusAsync().ConfigureAwait(true);
        await this.LoadUpnpStatusAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task RefreshStatusAsync()
    {
        if (this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        try
        {
            this._status = await tunnelService.GetStatusAsync(this._closing.Token).ConfigureAwait(true);
            this._r2Status = await tunnelService.GetR2StatusAsync(this._closing.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (this._closing.IsCancellationRequested)
        {
        }
    }

    private async Task<bool> SaveSettingsInternalAsync(bool showSavedMessage)
    {
        if (!this.CanEditOwnDomain || this._settings is null)
        {
            return false;
        }

        this._errors.Clear();
        this._statusMessage = null;

        var rawDomain = this._settings.PublicDomainUrl?.Trim() ?? string.Empty;
        if (rawDomain.Length > 0)
        {
            var normalized = HostSettings.NormalizePublicDomainUrl(rawDomain);
            if (normalized.Length == 0)
            {
                this._errors.Add(L(
                    "Public domain URL must be a valid HTTPS domain (for example https://mu.example.com).",
                    "Tên miền công khai phải là địa chỉ HTTPS hợp lệ (ví dụ https://mu.example.com)."));
                return false;
            }

            this._settings.PublicDomainUrl = normalized;
        }
        else
        {
            this._settings.PublicDomainUrl = string.Empty;
        }

        this._settings.CloudflaredBinaryPath = this._settings.CloudflaredBinaryPath?.Trim() ?? string.Empty;
        this._settings.CloudflaredExpectedSha256 = this._settings.CloudflaredExpectedSha256?.Trim().ToLowerInvariant() ?? string.Empty;
        this._settings.R2AccountId = this._settings.R2AccountId?.Trim() ?? string.Empty;
        this._settings.R2BucketName = this._settings.R2BucketName?.Trim() ?? string.Empty;
        this._settings.R2AccessKeyId = this._settings.R2AccessKeyId?.Trim() ?? string.Empty;
        this._settings.R2S3Endpoint = HostSettings.NormalizePublicDomainUrl(this._settings.R2S3Endpoint);
        this._settings.R2PublicBaseUrl = HostSettings.NormalizePublicDomainUrl(this._settings.R2PublicBaseUrl);
        if (string.IsNullOrWhiteSpace(this._settings.CloudflaredMode))
        {
            this._settings.CloudflaredMode = "named";
        }

        var validationErrors = this.SettingsService.Validate(this._settings);
        if (validationErrors.Count > 0)
        {
            this._errors.AddRange(validationErrors);
            return false;
        }

        await this.SettingsService.SaveAsync(this._settings, null, this._closing.Token).ConfigureAwait(true);
        if (showSavedMessage)
        {
            this._statusMessage = L("Domain & connection settings saved.", "Đã lưu cài đặt Tên miền & kết nối.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }

        await this.RefreshStatusAsync().ConfigureAwait(true);
        return true;
    }

    private async Task SaveSettingsAsync()
    {
        if (!this.CanEditOwnDomain || this._busy)
        {
            return;
        }

        this._busy = true;
        try
        {
            await this.SaveSettingsInternalAsync(showSavedMessage: true).ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    private void BeginChangeToken()
    {
        this._tokenInput = string.Empty;
        this._editingToken = true;
    }

    private void CancelChangeToken()
    {
        this._tokenInput = string.Empty;
        this._editingToken = false;
    }

    private async Task SaveTokenAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        this._busy = true;
        try
        {
            var tokenToSave = this._tokenInput;
            this._tokenInput = string.Empty;
            var res = await tunnelService.SaveTokenAsync(tokenToSave, this._closing.Token).ConfigureAwait(true);
            if (!res.Ok)
            {
                this._errors.Add(res.Error ?? L("Could not save tunnel token.", "Không thể lưu tunnel token."));
                return;
            }

            this._editingToken = false;
            this._status = res.Status ?? await tunnelService.GetStatusAsync(this._closing.Token).ConfigureAwait(true);
            this._statusMessage = L("Tunnel token encrypted and saved (write-only).", "Đã mã hóa và lưu tunnel token (chỉ ghi).");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        finally
        {
            this._tokenInput = string.Empty;
            this._busy = false;
        }
    }

    private async Task ClearTokenAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        this._busy = true;
        try
        {
            var res = await tunnelService.ClearTokenAsync(this._closing.Token).ConfigureAwait(true);
            if (!res.Ok)
            {
                this._errors.Add(res.Error ?? L("Could not clear tunnel token.", "Không thể xóa tunnel token."));
                return;
            }

            this._editingToken = false;
            this._status = res.Status ?? await tunnelService.GetStatusAsync(this._closing.Token).ConfigureAwait(true);
            this._statusMessage = L("Tunnel token cleared.", "Đã xóa tunnel token.");
            this.ToastService.ShowInfo(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task StartTunnelAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._busy = true;
        try
        {
            if (!await this.SaveSettingsInternalAsync(showSavedMessage: false).ConfigureAwait(true))
            {
                return;
            }

            var res = await tunnelService.StartAsync(this._closing.Token).ConfigureAwait(true);
            if (res.Status is not null)
            {
                this._status = res.Status;
            }

            if (!res.Ok)
            {
                this._errors.Add(res.Error ?? L("Could not start Cloudflare Tunnel.", "Không thể bật Cloudflare Tunnel."));
                return;
            }

            this._statusMessage = L("Cloudflare Tunnel is running.", "Cloudflare Tunnel đang chạy.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task StopTunnelAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        this._busy = true;
        try
        {
            var res = await tunnelService.StopAsync(this._closing.Token).ConfigureAwait(true);
            if (res.Status is not null)
            {
                this._status = res.Status;
            }

            if (!res.Ok)
            {
                this._errors.Add(res.Error ?? L("Could not stop Cloudflare Tunnel.", "Không thể tắt Cloudflare Tunnel."));
                return;
            }

            this._statusMessage = L("Cloudflare Tunnel stopped.", "Đã tắt Cloudflare Tunnel.");
            this.ToastService.ShowInfo(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RunCheckAsync()
    {
        if (!this.CanEditOwnDomain || this._checking || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._checking = true;
        this._pendingConfirmAction = null;
        try
        {
            if (!await this.SaveSettingsInternalAsync(showSavedMessage: false).ConfigureAwait(true))
            {
                return;
            }

            this._checkReport = await tunnelService
                .CheckAsync(this._settings?.PublicDomainUrl, this._closing.Token)
                .ConfigureAwait(true);
        }
        finally
        {
            this._checking = false;
        }
    }

    private async Task CopyOriginAsync()
    {
        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._closing.Token, this.LocalOriginUrl).ConfigureAwait(true);
            this._copiedOrigin = true;
        }
        catch (JSException)
        {
            this._copiedOrigin = false;
        }
    }

    private void RequestConfirm(string action)
    {
        this._pendingConfirmAction = action;
    }

    private void CancelConfirmAction()
    {
        this._pendingConfirmAction = null;
    }

    private async Task ApplyOpenBrowserUrlAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this._checkReport is not { AllPassed: true, PublicDomainUrl: { Length: > 0 } domain })
        {
            return;
        }

        this._busy = true;
        try
        {
            await this.SettingsService.ApplyDomainOpenBrowserUrlAsync(domain, this._closing.Token).ConfigureAwait(true);
            this._settings = this.SettingsService.Load();
            this._pendingConfirmAction = null;
            this._statusMessage = L("OpenBrowserUrl updated to your HTTPS domain.", "Đã cập nhật URL mở trình duyệt sang tên miền HTTPS.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ApplyClientDownloadLinksAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this._checkReport is not { AllPassed: true, PublicDomainUrl: { Length: > 0 } domain })
        {
            return;
        }

        this._errors.Clear();
        var tcpAddr = this._confirmTcpGameAddress?.Trim() ?? string.Empty;
        if (tcpAddr.Length > 0 && !HostSettingsValidator.IsValidGameAddress(tcpAddr))
        {
            this._errors.Add(L(
                "GameAddress must be empty, \"public\", a DNS name, or an IPv4 address.",
                "GameAddress phải để trống, \"public\", tên miền hoặc địa chỉ IPv4."));
            return;
        }

        this._busy = true;
        try
        {
            await this.SettingsService.ApplyDomainClientDownloadLinksAsync(domain, tcpAddr, this._closing.Token).ConfigureAwait(true);
            this._settings = this.SettingsService.Load();
            this._pendingConfirmAction = null;
            this._statusMessage = L("Client download links & ServerIP updated.", "Đã cập nhật link tải client & ServerIP.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ApplyWebsiteLinkAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this._checkReport is not { AllPassed: true, PublicDomainUrl: { Length: > 0 } domain })
        {
            return;
        }

        this._busy = true;
        try
        {
            await this.SettingsService.ApplyDomainWebsiteLinkAsync(domain, this._closing.Token).ConfigureAwait(true);
            if (this.ServiceProvider.GetService(typeof(HostBrandState)) is HostBrandState brandState)
            {
                brandState.Invalidate();
                brandState.NotifyChanged();
            }

            this._settings = this.SettingsService.Load();
            this._pendingConfirmAction = null;
            this._statusMessage = L("Website link updated to your HTTPS domain.", "Đã cập nhật liên kết website sang tên miền HTTPS.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task CopyTextAsync(string key, string value)
    {
        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._closing.Token, value).ConfigureAwait(true);
            this._copiedKey = key;
        }
        catch (JSException)
        {
            this._copiedKey = null;
        }
    }

    private async Task SaveR2SecretAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._busy = true;
        this._r2Message = null;
        try
        {
            var raw = this._r2SecretInput;
            this._r2SecretInput = string.Empty;
            var res = await tunnelService.SaveR2SecretAsync(raw, this._closing.Token).ConfigureAwait(true);
            this._r2Ok = res.Ok;
            this._r2Message = res.Message;
            this._r2Status = await tunnelService.GetR2StatusAsync(this._closing.Token).ConfigureAwait(true);
        }
        finally
        {
            this._r2SecretInput = string.Empty;
            this._busy = false;
        }
    }

    private async Task ClearR2SecretAsync()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._busy = true;
        this._r2Message = null;
        try
        {
            var res = await tunnelService.ClearR2SecretAsync(this._closing.Token).ConfigureAwait(true);
            this._r2Ok = res.Ok;
            this._r2Message = res.Message;
            this._r2Status = await tunnelService.GetR2StatusAsync(this._closing.Token).ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task TestR2Async()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._busy = true;
        this._r2Message = null;
        try
        {
            if (!await this.SaveSettingsInternalAsync(showSavedMessage: false).ConfigureAwait(true))
            {
                return;
            }

            var res = await tunnelService.TestR2Async(this._closing.Token).ConfigureAwait(true);
            this._r2Ok = res.Ok;
            this._r2Message = res.Message;
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task UploadR2Async()
    {
        if (!this.CanEditOwnDomain || this._busy || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._busy = true;
        this._r2Message = null;
        try
        {
            if (!await this.SaveSettingsInternalAsync(showSavedMessage: false).ConfigureAwait(true))
            {
                return;
            }

            var res = await tunnelService.UploadR2AssetsAsync(this._closing.Token).ConfigureAwait(true);
            this._r2Ok = res.Ok;
            this._r2Message = res.Message;
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RunInternetCheckAsync()
    {
        if (!this.IsHostComputer || this._checkingInternet || this.DomainTunnelService is not { } tunnelService)
        {
            return;
        }

        this._checkingInternet = true;
        try
        {
            if (this.IsOwnDomainAllowed && !await this.SaveSettingsInternalAsync(showSavedMessage: false).ConfigureAwait(true))
            {
                return;
            }

            this._internetReport = await tunnelService
                .CheckInternetAsync(
                    this._settings?.PublicDomainUrl,
                    this._settings?.PublicAddress,
                    this._settings?.GameAddress,
                    this._closing.Token)
                .ConfigureAwait(true);
        }
        finally
        {
            this._checkingInternet = false;
        }
    }

    private static string FormatUpnpState(string state) => state switch
    {
        "Active" => L("Active", "Đang hoạt động"),
        "Partial" => L("Partial", "Mở một phần"),
        "Discovering" => L("Discovering", "Đang dò tìm"),
        "Unavailable" => L("Unavailable", "Không khả dụng"),
        "Error" => L("Error", "Lỗi"),
        _ => L("Disabled", "Đã tắt"),
    };

    private async Task LoadUpnpStatusAsync()
    {
        if (this.UpnpRouterService is not { } upnp)
        {
            return;
        }

        this._upnpBusy = true;
        try
        {
            this._upnpResult = await upnp.GetStatusAsync(this._closing.Token).ConfigureAwait(true);
            if (this._upnpResult.Status is { } st)
            {
                this._upnpStatus = st;
                this._upnpEnabled = st.Enabled;
            }
        }
        catch (OperationCanceledException) when (this._closing.IsCancellationRequested)
        {
        }
        finally
        {
            this._upnpBusy = false;
        }
    }

    private async Task RefreshUpnpAsync()
    {
        if (!this.IsHostComputer || this._upnpBusy || this.UpnpRouterService is not { } upnp)
        {
            return;
        }

        this._upnpBusy = true;
        try
        {
            this._upnpResult = await upnp.RefreshAsync(this._closing.Token).ConfigureAwait(true);
            if (this._upnpResult.Status is { } st)
            {
                this._upnpStatus = st;
                this._upnpEnabled = st.Enabled;
            }
        }
        catch (OperationCanceledException) when (this._closing.IsCancellationRequested)
        {
        }
        finally
        {
            this._upnpBusy = false;
        }
    }

    private async Task ApplyUpnpAsync()
    {
        if (!this.IsHostComputer || this._upnpBusy || this.UpnpRouterService is not { } upnp)
        {
            return;
        }

        this._upnpBusy = true;
        try
        {
            var res = await upnp.ApplyAsync(
                new UpnpRouterApplyOptions(this._upnpEnabled, this._upnpIncludeWebPort, this._upnpIncludeGamePorts, this._upnpAckIpExposure),
                this._closing.Token).ConfigureAwait(true);
            this._upnpResult = res;
            if (res.Status is not null)
            {
                this._upnpStatus = res.Status;
            }
        }
        finally
        {
            this._upnpBusy = false;
        }
    }

    private async Task ClearUpnpAsync()
    {
        if (!this.IsHostComputer || this._upnpBusy || this.UpnpRouterService is not { } upnp)
        {
            return;
        }

        this._upnpBusy = true;
        try
        {
            var res = await upnp.ClearAsync(this._closing.Token).ConfigureAwait(true);
            this._upnpResult = res;
            if (res.Status is not null)
            {
                this._upnpStatus = res.Status;
                this._upnpEnabled = res.Status.Enabled;
            }
        }
        finally
        {
            this._upnpBusy = false;
        }
    }
}
