// <copyright file="EncryptedBackupRestoreCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Shared host card for restoring an encrypted <c>.enc</c> remote backup with its recovery key,
/// reachable both on <c>/setup</c> (including fresh installations with no database yet) and <c>/server-control</c>.
/// </summary>
public partial class EncryptedBackupRestoreCard : ComponentBase, IDisposable
{
    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    })
    {
        Timeout = TimeSpan.FromMinutes(30),
    };

    private readonly CancellationTokenSource _stop = new();
    private IBrowserFile? _selectedFile;
    private string _recoveryKey = string.Empty;
    private string? _pendingOriginFile;
    private string? _pendingMissingRealmsFile;
    private string? _pendingLegacyFile;
    private string? _pendingInstallId;
    private bool _pendingAllowLegacy;
    private string? _error;
    private string? _message;
    private bool _busy;
    private bool _launcherUnavailable;

    /// <summary>Gets or sets the launcher base URL override (tests only).</summary>
    internal static Func<string?>? LauncherUrlForTests { get; set; }

    /// <summary>Gets or sets the host token override (tests only).</summary>
    internal static Func<string?>? HostTokenForTests { get; set; }

    /// <summary>Gets or sets a test override returning simulated free disk bytes on the host drive.</summary>
    internal static Func<long?>? FreeDiskBytesForTests { get; set; }

    /// <summary>Gets or sets the HTTP client override (tests only).</summary>
    [Parameter]
    public HttpClient? Client { get; set; }

    /// <summary>Gets or sets a callback invoked after a restore completes.</summary>
    [Parameter]
    public EventCallback OnRestored { get; set; }

    [Inject]
    private IServiceProvider? Services { get; set; }

    [Inject]
    private AuthenticationStateProvider? AuthenticationStateProvider { get; set; }

    [Inject]
    private ILogger<EncryptedBackupRestoreCard> Logger { get; set; } = null!;

    private HttpClient Http => this.Client ?? SharedHttp;

    /// <inheritdoc />
    public void Dispose()
    {
        this._stop.Cancel();
        this._stop.Dispose();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._launcherUnavailable = ResolveLauncherBaseUrl() is null;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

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

    private static HttpRequestMessage CreateLauncherRequest(HttpMethod method, string relativePath)
    {
        var baseUrl = ResolveLauncherBaseUrl() ?? throw new InvalidOperationException("Launcher URL is not configured.");
        var request = new HttpRequestMessage(method, new Uri($"{baseUrl.TrimEnd('/')}{relativePath}"));
        var token = HostTokenForTests?.Invoke() ?? Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, token);
        }

        return request;
    }

    internal static bool TryGetHostFreeDiskBytes(
        out long freeBytes,
        string? baseDirectoryOverride = null,
        Func<string, (bool IsReady, long TotalBytes, long AvailableFreeBytes)>? driveInfoProvider = null)
    {
        if (baseDirectoryOverride is null && driveInfoProvider is null && FreeDiskBytesForTests?.Invoke() is { } mocked)
        {
            freeBytes = Math.Max(0L, mocked);
            return true;
        }

        try
        {
            var baseDir = baseDirectoryOverride ?? AppContext.BaseDirectory;
            var settingsPath = HostSettingsStore.ResolveDefaultPath(baseDir);
            var dir = Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? baseDir;
            return DiskSpaceHelper.TryGetAvailableFreeBytes(dir, out freeBytes, driveInfoProvider);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }

        freeBytes = 0;
        return false;
    }

    private void OnFileSelected(InputFileChangeEventArgs e)
    {
        this._selectedFile = e.File;
        this._error = null;
        this._message = null;
    }

    private void CancelPendingRestore()
    {
        this._pendingOriginFile = null;
        this._pendingMissingRealmsFile = null;
        this._pendingLegacyFile = null;
        this._pendingInstallId = null;
        this._pendingAllowLegacy = false;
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
            return true;
        }

        var state = await this.AuthenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
        var user = state.User;
        return user.Identity?.IsAuthenticated == true && user.IsInRole(AdminRoles.Administrator);
    }

    private async Task SubmitAsync()
    {
        if (!await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this._error = L("Only administrators can restore an encrypted backup.", "Chỉ quản trị viên mới có thể khôi phục từ bản sao lưu mã hóa.");
            return;
        }

        if (ResolveLauncherBaseUrl() is null)
        {
            this._launcherUnavailable = true;
            return;
        }

        if (this._selectedFile is null || this._selectedFile.Size <= 0)
        {
            this._error = L("Choose an encrypted backup file (.enc) first.", "Hãy chọn tệp sao lưu mã hóa (.enc) trước.");
            return;
        }

        var requiredBytes = checked((this._selectedFile.Size * 2L) + (16L * 1024L * 1024L));
        if (TryGetHostFreeDiskBytes(out var freeBytes) && freeBytes < requiredBytes)
        {
            var neededGb = Math.Max(0.1, requiredBytes / (1024.0 * 1024.0 * 1024.0));
            this._error = L(
                $"Not enough free disk space on this drive for this backup. Free at least {neededGb:0.1} GB and try again.",
                $"Ổ đĩa không còn đủ dung lượng trống cho bản sao lưu này. Hãy dọn trống ít nhất {neededGb:0.1} GB rồi thử lại.");
            return;
        }

        var key = this._recoveryKey.Trim();
        if (RemoteBackup.ParseKey(key) is null)
        {
            this._error = L(
                "Invalid recovery key format. Check every character (32 characters in 8 groups) and try again.",
                "Định dạng khóa khôi phục không hợp lệ. Hãy kiểm tra đủ 32 ký tự (8 nhóm) rồi thử lại.");
            return;
        }

        this._busy = true;
        this._error = null;
        this._message = null;
        this.CancelPendingRestore();
        try
        {
            using var content = new MultipartFormDataContent();
            content.Add(new StringContent(key), "recoveryKey");
            await using var fileStream = this._selectedFile.OpenReadStream(long.MaxValue, this._stop.Token);
            using var streamContent = new StreamContent(fileStream, 81_920);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            streamContent.Headers.ContentLength = this._selectedFile.Size;
            content.Add(streamContent, "file", string.IsNullOrWhiteSpace(this._selectedFile.Name) ? "hnmo-backup.enc" : this._selectedFile.Name);

            using var request = CreateLauncherRequest(HttpMethod.Post, "/api/control/backups/import-encrypted");
            request.Content = content;
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            var json = await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true);

            if (!response.IsSuccessStatusCode)
            {
                this._error = ExtractErrorMessage(json) ?? L(
                    "Could not open this encrypted backup. Check that the recovery key is right and the file is complete.",
                    "Không thể mở bản sao lưu mã hóa này. Hãy kiểm tra lại khóa khôi phục và bảo đảm tệp không bị hỏng hay cắt dở.");
                return;
            }

            var imported = JsonSerializer.Deserialize<ImportEncryptedResponseDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (imported is null || string.IsNullOrWhiteSpace(imported.FileName))
            {
                this._error = L("Received an invalid response from the local launcher.", "Nhận được phản hồi không hợp lệ từ trình khởi chạy trên máy.");
                return;
            }

            if (imported.IsLegacyUnverified)
            {
                this._pendingAllowLegacy = true;
            }

            if (imported.FromOtherFolder)
            {
                this._pendingOriginFile = imported.FileName;
                return;
            }

            await this.ExecuteRestoreCoreAsync(imported.FileName, installId: null, allowMissingRealms: false, allowLegacyUnverified: imported.IsLegacyUnverified).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException or IOException)
        {
            this._error = AdminHostError.ForHost(
                ex,
                this.Logger,
                nameof(EncryptedBackupRestoreCard),
                "Unable to reach the local launcher or read the selected file.",
                "Không thể kết nối trình khởi chạy trên máy hoặc đọc tệp đã chọn.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ExecuteRestoreAsync(string fileName, string installId)
    {
        this._busy = true;
        this._error = null;
        this._message = null;
        try
        {
            await this.ExecuteRestoreCoreAsync(fileName, installId, allowMissingRealms: false, allowLegacyUnverified: this._pendingAllowLegacy).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RestoreMissingRealmsAnywayAsync()
    {
        var file = this._pendingMissingRealmsFile;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        this._busy = true;
        this._error = null;
        this._message = null;
        try
        {
            await this.ExecuteRestoreCoreAsync(file, this._pendingInstallId, allowMissingRealms: true, allowLegacyUnverified: this._pendingAllowLegacy).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RestoreLegacyAnywayAsync()
    {
        var file = this._pendingLegacyFile;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        this._busy = true;
        this._error = null;
        this._message = null;
        try
        {
            await this.ExecuteRestoreCoreAsync(file, this._pendingInstallId, allowMissingRealms: false, allowLegacyUnverified: true).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ExecuteRestoreCoreAsync(string fileName, string? installId, bool allowMissingRealms, bool allowLegacyUnverified)
    {
        using var request = CreateLauncherRequest(HttpMethod.Post, "/api/control/restore");
        request.Content = JsonContent.Create(new
        {
            fileName,
            installId,
            allowMissingRealms,
            allowLegacyUnverified,
        });

        using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
        var json = await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true);
        if (response.IsSuccessStatusCode)
        {
            this.CancelPendingRestore();
            this._recoveryKey = string.Empty;
            this._selectedFile = null;
            this._message = L(
                $"Restored from encrypted backup ({fileName}).",
                $"Đã khôi phục từ bản sao lưu mã hóa ({fileName}).");
            if (this.OnRestored.HasDelegate)
            {
                await this.OnRestored.InvokeAsync().ConfigureAwait(true);
            }

            return;
        }

        var messageKey = TryReadString(json, "messageKey");
        if (response.StatusCode == HttpStatusCode.Conflict && messageKey == "installIdChoiceRequired")
        {
            this._pendingMissingRealmsFile = null;
            this._pendingLegacyFile = null;
            this._pendingOriginFile = fileName;
            this._pendingInstallId = installId;
            this._pendingAllowLegacy = allowLegacyUnverified;
            return;
        }

        if (response.StatusCode == HttpStatusCode.Conflict && messageKey == "restoreMissingRealms")
        {
            this._pendingOriginFile = null;
            this._pendingLegacyFile = null;
            this._pendingInstallId = installId;
            this._pendingAllowLegacy = allowLegacyUnverified;
            this._pendingMissingRealmsFile = fileName;
            return;
        }

        if (response.StatusCode == HttpStatusCode.Conflict && messageKey == "legacyBackupUnverified")
        {
            this._pendingOriginFile = null;
            this._pendingMissingRealmsFile = null;
            this._pendingInstallId = installId;
            this._pendingLegacyFile = fileName;
            return;
        }

        this._error = ExtractErrorMessage(json) ?? L("Could not restore the backup.", "Không thể khôi phục bản sao lưu.");
    }

    private static string? TryReadString(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(propertyName, out var prop)
                && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ExtractErrorMessage(string json)
    {
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        return TryReadString(json, isVi ? "messageVi" : "messageEn")
            ?? TryReadString(json, "message");
    }

    private sealed record ImportEncryptedResponseDto(
        bool Ok,
        string? FileName,
        bool FromOtherFolder,
        bool BackupHasInstallId,
        bool ThisFolderHasInstallId,
        bool IsLegacyUnverified);
}
