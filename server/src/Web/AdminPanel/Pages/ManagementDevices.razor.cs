// <copyright file="ManagementDevices.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using QRCoder;

/// <summary>
/// AdminPanel page to pair, inspect, and revoke private-network management devices via the loopback bridge control API.
/// The loopback host token is sent exclusively server-side and is never exposed to the browser or logs.
/// </summary>
public partial class ManagementDevices : ComponentBase, IDisposable
{
    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };
    private static readonly Regex SafePairingCodePattern = new(@"^[A-Z0-9-]{4,16}\z", RegexOptions.Compiled);
    private static readonly Regex SafeDeviceIdPattern = new(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z", RegexOptions.Compiled);
    private readonly CancellationTokenSource _stop = new();
    private List<PairedDeviceDto> _devices = [];
    private PairingStartDto? _activePairing;
    private string? _activePairingQrSvg;
    private PairedDeviceDto? _confirmRevokeDevice;
    private RemoteBackupKeyStatusDto? _backupKeyStatus;
    private string? _revealedBackupKey;
    private bool _copiedBackupKey;
    private string _selectedRole = "Viewer";
    private string? _error;
    private string? _message;
    private bool _busy;
    private bool _launcherUnreachable;
    private bool _accessDenied;

    /// <summary>Gets or sets the launcher base URL override (tests only).</summary>
    internal static Func<string?>? LauncherUrlForTests { get; set; }

    /// <summary>Gets or sets the host token override (tests only).</summary>
    internal static Func<string?>? HostTokenForTests { get; set; }

    /// <summary>Gets or sets the HTTP client override (tests only).</summary>
    [Parameter]
    public HttpClient? Client { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private AuthenticationStateProvider? AuthenticationStateProvider { get; set; }

    [Inject]
    private NavigationManager? NavigationManager { get; set; }

    [Inject]
    private IJSRuntime? JsRuntime { get; set; }

    private HttpClient Http => this.Client ?? SharedHttp;

    /// <inheritdoc />
    public void Dispose()
    {
        if (this.NavigationManager is not null)
        {
            this.NavigationManager.LocationChanged -= this.OnLocationChanged;
        }

        this.HideBackupKey();
        this._stop.Cancel();
        this._stop.Dispose();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (this.NavigationManager is not null)
        {
            this.NavigationManager.LocationChanged += this.OnLocationChanged;
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (!await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        if (ResolveLauncherBaseUrl() is null)
        {
            this._launcherUnreachable = true;
            this.LogLauncherUnreachable("not set or invalid");
            return;
        }

        await this.RefreshDevicesAsync(clearMessages: false).ConfigureAwait(true);
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        this.HideBackupKey();
        _ = this.InvokeAsync(this.StateHasChanged);
    }

    private async Task<bool> IsAdministratorAsync()
    {
        if (this.Services?.GetService<AdminAuditSettings>() is { IsDemo: true } demo
            && this.Services.GetService<AdminUserAvailabilityService>() is { } availability
            && demo.IsOpenDemo(await availability.AnyUserExistsAsync().ConfigureAwait(true)))
        {
            return true;
        }

        if (this.AuthenticationStateProvider is null)
        {
            return false;
        }

        var state = await this.AuthenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
        var user = state.User;
        return user.Identity?.IsAuthenticated == true && user.IsInRole(AdminRoles.Administrator);
    }

    private void LogLauncherUnreachable(string detail)
    {
        this.Services?.GetService<ILogger<ManagementDevices>>()?.LogWarning(
            "Launcher control API is unreachable ({EnvVar}: {Detail}). Start Admin Panel via the HNMO launcher to manage paired devices.",
            HostSettingsStore.LauncherWebPortVariableName,
            detail);
    }

    private static string? ResolveLauncherBaseUrl()
    {
        if (LauncherUrlForTests is not null)
        {
            return LauncherUrlForTests();
        }

        if (int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            && port is >= 1 and <= 65535)
        {
            return $"http://127.0.0.1:{port}";
        }

        return null;
    }

    private static HttpRequestMessage CreateLauncherRequest(HttpMethod method, string relativePath, object? body = null)
    {
        var baseUrl = ResolveLauncherBaseUrl() ?? throw new InvalidOperationException("Launcher URL is not configured.");
        var request = new HttpRequestMessage(method, new Uri($"{baseUrl.TrimEnd('/')}{relativePath}"));
        var token = HostTokenForTests?.Invoke() ?? Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string RoleLabel(string? role) => (role ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "administrator" => L("Administrator", "Quản trị viên"),
        "operator" => L("Operator", "Vận hành"),
        _ => L("Viewer", "Chỉ xem"),
    };

    private static string FormatUtc(DateTimeOffset value)
        => value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string BuildLocalQrSvg(string pairingCode)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode($"hnmo-pair://{pairingCode}", QRCodeGenerator.ECCLevel.Q);
        return new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
    }

    private async Task RetryLoadAsync()
    {
        if (!await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        if (ResolveLauncherBaseUrl() is null)
        {
            this._launcherUnreachable = true;
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
            this.LogLauncherUnreachable("not set or invalid");
            return;
        }

        await this.RefreshDevicesAsync(clearMessages: true).ConfigureAwait(true);
    }

    private async Task RefreshDevicesAsync(bool clearMessages)
    {
        if (this._accessDenied || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        if (clearMessages)
        {
            this._error = null;
            this._message = null;
        }

        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/devices");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                this._error = L("The launcher refused the request. Start HNMO again, then retry.", "Trình khởi chạy từ chối yêu cầu. Hãy khởi động lại HNMO rồi thử lại.");
                if (this._devices.Count == 0)
                {
                    this._launcherUnreachable = true;
                    this.LogLauncherUnreachable($"HTTP {(int)response.StatusCode}");
                }

                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<DeviceListResponseDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            this._devices = payload?.Devices ?? [];
            this._error = null;
            this._launcherUnreachable = false;
            await this.RefreshBackupKeyStatusAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            this._error = L("Received an invalid response from the local launcher.", "Nhận được phản hồi không hợp lệ từ trình khởi chạy trên máy.");
            if (this._devices.Count == 0)
            {
                this._launcherUnreachable = true;
                this.LogLauncherUnreachable("invalid JSON response");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
            if (this._devices.Count == 0)
            {
                this._launcherUnreachable = true;
                this.LogLauncherUnreachable("connection failed");
            }
        }
    }

    private async Task StartPairingAsync()
    {
        if (this._accessDenied || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        var role = this._selectedRole is "Viewer" or "Operator" or "Administrator"
            ? this._selectedRole
            : "Viewer";
        this._busy = true;
        this._error = null;
        this._message = null;
        this.ClearActivePairing();
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Post, "/api/control/pairing/start", new { role });
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                this._error = L("Could not generate a pairing code.", "Không thể tạo mã ghép nối.");
                return;
            }

            var started = await response.Content.ReadFromJsonAsync<PairingStartDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            if (started is null || !SafePairingCodePattern.IsMatch(started.Code))
            {
                this._error = L("Received an invalid pairing code from the launcher.", "Nhận được mã ghép nối không hợp lệ từ trình khởi chạy.");
                return;
            }

            // Always render the QR SVG locally from the validated pairing code rather than injecting remote markup.
            this._activePairing = started;
            this._activePairingQrSvg = BuildLocalQrSvg(started.Code);
            this._message = L("Pairing code ready. Share it only with a trusted device.", "Đã tạo mã ghép nối. Chỉ chia sẻ mã này cho thiết bị đáng tin cậy.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            this._error = L("Received an invalid pairing response from the launcher.", "Nhận được phản hồi ghép nối không hợp lệ từ trình khởi chạy.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private void ClearActivePairing()
    {
        this._activePairing = null;
        this._activePairingQrSvg = null;
    }

    private async Task ConfirmRevokeAsync()
    {
        if (this._accessDenied || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        var target = this._confirmRevokeDevice;
        this._confirmRevokeDevice = null;
        if (target is null || string.IsNullOrWhiteSpace(target.DeviceId) || !SafeDeviceIdPattern.IsMatch(target.DeviceId))
        {
            this._error = L("Invalid device identifier.", "Mã thiết bị không hợp lệ.");
            return;
        }

        this._busy = true;
        this._error = null;
        this._message = null;
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Post, $"/api/control/devices/{Uri.EscapeDataString(target.DeviceId)}/revoke");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                this._error = L("Could not revoke the selected device.", "Không thể thu hồi thiết bị đã chọn.");
                return;
            }

            this._message = L($"Revoked access for '{target.Name}'.", $"Đã thu hồi quyền của '{target.Name}'.");
            await this.RefreshDevicesAsync(clearMessages: false).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RefreshBackupKeyStatusAsync()
    {
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/remote-backup-key/status");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                return;
            }

            var statusDto = await response.Content.ReadFromJsonAsync<RemoteBackupKeyStatusDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            if (statusDto is not null && !string.IsNullOrWhiteSpace(statusDto.KeyId))
            {
                this._backupKeyStatus = statusDto;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            // Keep paired-devices panel usable when an older launcher or stub test omits the key status endpoint.
        }
    }

    private async Task RevealBackupKeyAsync()
    {
        if (this._accessDenied || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        this._busy = true;
        this._error = null;
        this._copiedBackupKey = false;
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/remote-backup-key");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                this._error = L(
                    "Could not load the recovery key from the local launcher.",
                    "Không thể tải khóa khôi phục từ trình khởi chạy trên máy.");
                return;
            }

            var keyDto = await response.Content.ReadFromJsonAsync<RemoteBackupKeyDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            if (keyDto is null || string.IsNullOrWhiteSpace(keyDto.Key) || string.IsNullOrWhiteSpace(keyDto.KeyId))
            {
                this._error = L("Received an invalid response from the local launcher.", "Nhận được phản hồi không hợp lệ từ trình khởi chạy trên máy.");
                return;
            }

            this._backupKeyStatus = new RemoteBackupKeyStatusDto(keyDto.KeyId, keyDto.Saved);
            this._revealedBackupKey = keyDto.Key;
            await this.AuditBackupKeyViewedAsync(keyDto.KeyId).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private void HideBackupKey()
    {
        this._revealedBackupKey = null;
        this._copiedBackupKey = false;
    }

    private async Task AuditBackupKeyViewedAsync(string keyId)
    {
        try
        {
            if (this.Services?.GetService<IAdminAuditRepository>() is not { } audit)
            {
                return;
            }

            var actor = "host";
            if (this.AuthenticationStateProvider is not null)
            {
                var state = await this.AuthenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
                actor = state.User.Identity?.Name is { Length: > 0 } name ? name : actor;
            }

            var now = DateTime.UtcNow;
            var entry = new AdminAuditEntry
            {
                Id = Guid.NewGuid(),
                StartedAt = now,
                CompletedAt = now,
                PrincipalId = actor,
                PrincipalName = actor,
                Frontend = "AdminPanel",
                Operation = "ViewRemoteBackupKey",
                ArgumentsJson = JsonSerializer.Serialize(new { keyId }),
                ResultJson = """{"shown":true}""",
                Outcome = "Succeeded",
            };
            await audit.AddAsync(entry, this._stop.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            this.Services?.GetService<ILogger<ManagementDevices>>()?.LogWarning(
                ex,
                "Failed to record backup recovery key view in AdminAudit.");
        }
    }

    private async Task ConfirmBackupKeySavedAsync()
    {
        if (this._accessDenied || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._accessDenied = true;
            return;
        }

        var keyInfo = this._backupKeyStatus;
        if (keyInfo is null || string.IsNullOrWhiteSpace(keyInfo.KeyId))
        {
            return;
        }

        this._busy = true;
        this._error = null;
        this._message = null;
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Post, "/api/control/remote-backup-key/saved", new { keyId = keyInfo.KeyId });
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                await this.RefreshBackupKeyStatusAsync().ConfigureAwait(true);
                this._error = L(
                    "Could not confirm the recovery key. Reload and verify the current key.",
                    "Không thể xác nhận khóa khôi phục. Hãy tải lại và kiểm tra khóa hiện tại.");
                return;
            }

            this._backupKeyStatus = keyInfo with { Saved = true };
            this._message = L(
                "Saved confirmation recorded. Keep that recovery key safely off this computer.",
                "Đã ghi nhận bạn đã lưu khóa khôi phục. Hãy giữ khóa đó an toàn bên ngoài máy này.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task CopyBackupKeyAsync()
    {
        var key = this._revealedBackupKey;
        if (string.IsNullOrWhiteSpace(key) || this.JsRuntime is null)
        {
            return;
        }

        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", key).ConfigureAwait(true);
            this._copiedBackupKey = true;
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException)
        {
            this._copiedBackupKey = false;
            this._error = L("Could not copy automatically. Select the key box and press Ctrl+C.", "Không thể tự sao chép. Hãy chọn ô khóa và nhấn Ctrl+C.");
        }
    }

    private sealed record RemoteBackupKeyStatusDto(string KeyId, bool Saved);

    private sealed record RemoteBackupKeyDto(
        string Key,
        string KeyId,
        bool Saved);

    private sealed record DeviceListResponseDto(List<PairedDeviceDto>? Devices);

    private sealed record PairedDeviceDto(
        string DeviceId,
        string Name,
        string Role,
        DateTimeOffset CreatedUtc,
        DateTimeOffset? LastUsedUtc,
        DateTimeOffset? RevokedUtc,
        string? PairedBy = null);

    private sealed record PairingStartDto(
        string Code,
        string Role,
        DateTimeOffset ExpiresUtc);
}
