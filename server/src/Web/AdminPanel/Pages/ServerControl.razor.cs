// <copyright file="ServerControl.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Native Blazor Server control page in the Admin Panel (R2: replaces the old /control iframe).
/// </summary>
public partial class ServerControl : ComponentBase, IDisposable
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly CancellationTokenSource _stop = new();
    private ControlStatusDto? _status;
    private List<PortStatusDto> _ports = [];
    private string? _confirmRestoreFile;
    private string? _restoreAnywayFile;
    private string? _lastMessageKey;
    private string? _error;
    private string? _message;
    private bool _busy;
    private bool _launcherUnreachable;

    /// <summary>Gets or sets the launcher base URL override (tests only).</summary>
    internal static Func<string?>? LauncherUrlForTests { get; set; }

    /// <summary>Gets or sets the host token override (tests only).</summary>
    internal static Func<string?>? HostTokenForTests { get; set; }

    /// <summary>Gets or sets the HTTP client override (tests only).</summary>
    [Parameter]
    public HttpClient? Client { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    private HttpClient Http => this.Client ?? SharedHttp;

    /// <inheritdoc />
    public void Dispose()
    {
        this._stop.Cancel();
        this._stop.Dispose();
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (ResolveLauncherBaseUrl() is null)
        {
            this._launcherUnreachable = true;
            this.LogLauncherUnreachable("not set or invalid");
            return;
        }

        await this.RefreshAsync(false).ConfigureAwait(true);
        _ = this.PollAsync();
    }

    private void LogLauncherUnreachable(string detail)
    {
        this.Services?.GetService<ILogger<ServerControl>>()?.LogWarning(
            "Launcher control API is unreachable ({EnvVar}: {Detail}). Start Admin Panel via the HNMO launcher to enable Host/Realm controls.",
            HostSettingsStore.LauncherWebPortVariableName,
            detail);
    }

    private static string? ResolveLauncherBaseUrl()
    {
        if (LauncherUrlForTests is not null)
        {
            return LauncherUrlForTests();
        }

        if (int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var port)
            && port is >= 1 and <= 65535)
        {
            return $"http://127.0.0.1:{port}";
        }

        return null;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static HttpRequestMessage CreateLauncherRequest(HttpMethod method, string relativePath, object? body = null)
    {
        var baseUrl = ResolveLauncherBaseUrl() ?? throw new InvalidOperationException("Launcher URL is not configured.");
        var request = new HttpRequestMessage(method, new Uri($"{baseUrl.TrimEnd('/')}{relativePath}"));
        var token = HostTokenForTests?.Invoke() ?? Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static string RealmBadgeClass(string state) => state switch
    {
        "ready" => "bg-success",
        "starting" or "restarting" => "bg-warning text-dark",
        "stopped" or "failed" => "bg-danger",
        _ => "bg-secondary",
    };

    private static string RealmStateLabel(string state) => state switch
    {
        "ready" => L("Ready", "Sẵn sàng"),
        "starting" => L("Starting", "Đang khởi động"),
        "restarting" => L("Restarting", "Đang khởi động lại"),
        "stopped" => L("Stopped", "Đã tắt"),
        "failed" => L("Failed", "Thất bại"),
        _ => L("Off", "Tắt"),
    };

    private static string FirstStartNoteText(string season) => season.ToLowerInvariant() switch
    {
        HnmoSeasonInstance.Classic => L("The first start of Classic 0.97d takes a few minutes.", "Lần khởi động đầu tiên của Cổ điển 0.97d mất vài phút."),
        _ => L("The first start of Season 9 takes a few minutes.", "Lần khởi động đầu tiên của Season 9 mất vài phút."),
    };

    private bool IsHubLinked() =>
        this._status?.HubLinked
        ?? this.Services.GetService<IHostSettingsService>()?.IsHubAccountLinked()
        ?? false;

    private bool IsRealmStartDisabledByHubLimit(RealmStatusDto realm)
    {
        if (IsSharedHostId(realm.Season))
        {
            return true;
        }

        if (this.IsHubLinked())
        {
            return false;
        }

        if (realm.Running || realm.State is "ready" or "starting" or "restarting")
        {
            return false;
        }

        if (string.Equals(realm.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var activeCount = this.GetRealms().Count(r =>
            !IsSharedHostId(r.Season)
            && (r.Running || r.State is "ready" or "starting" or "restarting"));
        return activeCount >= SeasonAdmissionRules.UnlinkedMaxSeasons;
    }

    private static string FormatDownReason(string downReason) =>
        string.Equals(downReason, SeasonAdmissionRules.HubLinkRequiredDownReason, StringComparison.OrdinalIgnoreCase)
            ? Resources.SeasonsHubLimitToggleHint
            : downReason;

    private IReadOnlyList<RealmStatusDto> GetRealms()
    {
        if (this._status?.RealmStatuses is { Count: > 0 } realms)
        {
            return realms.Where(r => !IsSharedHostId(r.Season)).ToList();
        }

        HostSettings? hostSettings = null;
        try
        {
            hostSettings = (this.Services?.GetService(typeof(IHostSettingsService)) as IHostSettingsService)?.Load();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
        }

        var s6Enabled = hostSettings?.SeasonSixEnabled ?? true;
        var s6Running = this._status?.GameServer ?? false;
        var s6State = !s6Enabled ? "off" : (s6Running ? "ready" : "stopped");
        var fallback = new List<RealmStatusDto>
        {
            new("s6", "Season 6.3", s6Enabled, s6Enabled && s6Running, s6Enabled && (this._status?.WebGame ?? false),
                s6State, null, false, this._status?.GameServerDownReason, this._status?.WebGameReason, null),
        };
        if (this._status?.SecondaryServers is { Count: > 0 } secondaries)
        {
            foreach (var sec in secondaries)
            {
                if (IsSharedHostId(sec.Season))
                {
                    continue;
                }

                var state = !sec.Enabled ? "off" : (sec.Running ? "ready" : "stopped");
                fallback.Add(new(sec.Season, sec.Name, sec.Enabled, sec.Running, sec.Running, state, null, false, sec.DownReason, null, null));
            }
        }

        return fallback;
    }

    private async Task PollAsync()
    {
        try
        {
            while (!this._stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), this._stop.Token).ConfigureAwait(true);
                await this.RefreshAsync(false).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshAsync(bool clearMessages)
    {
        if (clearMessages)
        {
            this._error = null;
            this._message = null;
        }

        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/status");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                this._error = L($"Launcher returned {(int)response.StatusCode}.", $"Trình khởi chạy trả về {(int)response.StatusCode}.");
                if (this._status is null)
                {
                    this._launcherUnreachable = true;
                    this.LogLauncherUnreachable($"HTTP {(int)response.StatusCode}");
                }

                return;
            }

            this._status = await response.Content.ReadFromJsonAsync<ControlStatusDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            this._error = null;
            this._launcherUnreachable = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
            if (this._status is null)
            {
                this._launcherUnreachable = true;
                this.LogLauncherUnreachable(ex.Message);
            }
        }
    }

    private async Task RealmActionAsync(string season, string action)
    {
        if (IsSharedHostId(season))
        {
            return;
        }

        var displayName = RealmDisplayName(season);
        var label = action switch
        {
            "start" => L($"Starting {displayName}…", $"Đang bật {displayName}…"),
            "stop" => L($"Stopping {displayName}…", $"Đang tắt {displayName}…"),
            _ => L($"Restarting {displayName}…", $"Đang khởi động lại {displayName}…"),
        };
        var doneLabel = action switch
        {
            "start" => L($"{displayName} started.", $"Đã bật {displayName}."),
            "stop" => L($"{displayName} stopped.", $"Đã tắt {displayName}."),
            _ => L($"{displayName} restarted.", $"Đã khởi động lại {displayName}."),
        };
        await this.PostActionAsync($"/api/control/realms/{season}/{action}", label, doneMessage: doneLabel).ConfigureAwait(true);
    }

    private async Task PostActionAsync(string path, string successMessage, object? body = null, string? doneMessage = null)
    {
        this._busy = true;
        this._error = null;
        this._lastMessageKey = null;
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Post, path, body);
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            ControlOperationDto? op = null;
            string? rawText = null;
            if (response.Content.Headers.ContentLength is not 0)
            {
                try
                {
                    rawText = await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(rawText))
                    {
                        op = System.Text.Json.JsonSerializer.Deserialize<ControlOperationDto>(rawText, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                }
            }

            if (response.IsSuccessStatusCode)
            {
                if (string.Equals(op?.State, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    this._message = null;
                    this._error = op?.Error ?? op?.Message ?? ExtractErrorDetail(rawText ?? string.Empty) ?? L("Launcher operation failed.", "Thao tác trên trình khởi chạy thất bại.");
                    await this.RefreshAsync(false).ConfigureAwait(true);
                    return;
                }

                if (string.Equals(op?.State, "accepted", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(op?.OperationId))
                {
                    this._message = L($"Accepted ({successMessage}) — waiting for completion.", $"Đã tiếp nhận ({successMessage}) — đang chờ hoàn tất.");
                    await this.RefreshAsync(false).ConfigureAwait(true);
                    this.StateHasChanged();

                    var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
                    while (!this._stop.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
                    {
                        await Task.Delay(500, this._stop.Token).ConfigureAwait(true);
                        using var opReq = CreateLauncherRequest(HttpMethod.Get, $"/api/control/operations/{Uri.EscapeDataString(op.OperationId)}");
                        using var opResp = await this.Http.SendAsync(opReq, this._stop.Token).ConfigureAwait(true);
                        if (!opResp.IsSuccessStatusCode)
                        {
                            break;
                        }

                        var latest = await opResp.Content.ReadFromJsonAsync<ControlOperationDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
                        if (string.Equals(latest?.State, "done", StringComparison.OrdinalIgnoreCase))
                        {
                            this._message = doneMessage ?? successMessage;
                            this._error = null;
                            await this.RefreshAsync(false).ConfigureAwait(true);
                            return;
                        }

                        if (string.Equals(latest?.State, "failed", StringComparison.OrdinalIgnoreCase))
                        {
                            this._message = null;
                            this._error = latest?.Error ?? latest?.Message ?? L("Launcher operation failed.", "Thao tác trên trình khởi chạy thất bại.");
                            await this.RefreshAsync(false).ConfigureAwait(true);
                            return;
                        }
                    }

                    return;
                }

                this._message = doneMessage ?? successMessage;
                await this.RefreshAsync(false).ConfigureAwait(true);
                return;
            }

            this._message = null;
            this._lastMessageKey = op?.MessageKey;
            this._error = TryReadErrorMessage(rawText ?? string.Empty)
                ?? op?.Error
                ?? op?.Message
                ?? ExtractErrorDetail(rawText ?? string.Empty)
                ?? L($"Launcher returned {(int)response.StatusCode}.", $"Trình khởi chạy trả về {(int)response.StatusCode}.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._error = L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private static string? TryReadJsonString(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(propertyName, out var prop) && prop.ValueKind == System.Text.Json.JsonValueKind.String
                ? prop.GetString()
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string? ExtractErrorDetail(string json)
    {
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        return TryReadJsonString(json, isVi ? "messageVi" : "messageEn")
            ?? TryReadJsonString(json, "message");
    }

    private async Task CreateBackupAsync() =>
        await this.PostActionAsync("/api/control/backup", L("Backup created.", "Đã tạo bản sao lưu.")).ConfigureAwait(true);

    private async Task ConfirmRestoreAsync()
    {
        var file = this._confirmRestoreFile;
        this._confirmRestoreFile = null;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        this._restoreAnywayFile = null;
        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), new { fileName = file }).ConfigureAwait(true);

        // i273: the backup lacks a realm database this HNMO has; the launcher said which, and nothing changed. The host
        // may restore it anyway after reading that.
        if (this._lastMessageKey == "restoreMissingRealms")
        {
            this._restoreAnywayFile = file;
        }
    }

    private async Task RestoreAnywayAsync()
    {
        var file = this._restoreAnywayFile;
        this._restoreAnywayFile = null;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), new { fileName = file, allowMissingRealms = true }).ConfigureAwait(true);
    }

    private static bool IsSharedHostId(string? season) =>
        string.Equals(season?.Trim(), "shared", StringComparison.OrdinalIgnoreCase);

    private static string RealmDisplayName(string season) => season.Trim().ToLowerInvariant() switch
    {
        "shared" => L("Shared Host", "Máy chủ dùng chung"),
        HnmoSeasonInstance.SeasonSix => "Season 6.3",
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => "Arena",
        HnmoSeasonInstance.Classic => "Classic 0.97d",
        _ => season.ToUpperInvariant(),
    };

    private static HnmoHostMode SafeResolveHostMode()
    {
        try
        {
            return HnmoHostModeParser.Resolve(Environment.GetCommandLineArgs());
        }
        catch (ArgumentException)
        {
            return HnmoHostMode.AllInOne;
        }
    }

    /// <summary>The realms a backup holds, in the host's words (i273).</summary>
    /// <param name="databases">The databases the launcher listed, or null for a backup made before they were recorded.</param>
    /// <returns>The realm names, or what is known of them.</returns>
    internal static string RealmsText(IReadOnlyList<string>? databases)
    {
        if (databases is null)
        {
            return L("Unknown (older backup)", "Không rõ (bản cũ)");
        }

        if (databases.Count == 0)
        {
            return L("Save files only", "Chỉ file lưu");
        }

        var hasSplitS6 = databases.Any(db => string.Equals(db?.Trim(), "hnmo_s6", StringComparison.OrdinalIgnoreCase));
        var isSplitHost = hasSplitS6 || SafeResolveHostMode() is HnmoHostMode.Shared or HnmoHostMode.Realm;
        return string.Join(", ", databases.Select(db =>
        {
            var key = db?.Trim().ToLowerInvariant() ?? string.Empty;
            return key switch
            {
                "shared" or "hnmo_shared" => L("Shared Host", "Máy chủ dùng chung"),
                "hnmo" => isSplitHost ? L("Shared Host", "Máy chủ dùng chung") : "Season 6.3",
                "hnmo_s6" or "s6" => "Season 6.3",
                "hnmo_s9" or "s9" => "Season 9",
                "hnmo_arena" or "arena" => "Arena",
                "hnmo_classic" or "classic" => "Classic 0.97d",
                _ => db ?? string.Empty,
            };
        }));
    }

    private async Task RollbackSnapshotAsync(string snapshotId) =>
        await this.PostActionAsync(
            "/api/control/restore-snapshots/rollback",
            L("Rolled back to the pre-restore snapshot.", "Đã khôi phục về bản chụp trước khi lỗi."),
            new { snapshotId }).ConfigureAwait(true);

    private async Task DiscardSnapshotAsync(string snapshotId) =>
        await this.PostActionAsync(
            "/api/control/restore-snapshots/discard",
            L("Pre-restore snapshot discarded.", "Đã xoá bản chụp trước sự cố."),
            new { snapshotId }).ConfigureAwait(true);

    private async Task ToggleAutoStartAsync(ChangeEventArgs args)
    {
        var enabled = args.Value is bool b && b;
        await this.PostActionAsync("/api/control/autostart", L("Auto-start updated.", "Đã cập nhật tự khởi động."), new { enabled }).ConfigureAwait(true);
    }

    private async Task ToggleServiceAsync(ChangeEventArgs args)
    {
        var install = args.Value is bool b && b;
        await this.PostActionAsync("/api/control/service", L("Service setting updated.", "Đã cập nhật dịch vụ."), new { action = install ? "install" : "uninstall" }).ConfigureAwait(true);
    }

    private async Task LoadPortsAsync()
    {
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/ports");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (response.IsSuccessStatusCode)
            {
                this._ports = await response.Content.ReadFromJsonAsync<List<PortStatusDto>>(cancellationToken: this._stop.Token).ConfigureAwait(true) ?? [];
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._error = L("Unable to check ports.", "Không thể kiểm tra cổng.");
        }
    }

    private static string? TryReadErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            var isVi = string.Equals(
                System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
                "vi",
                StringComparison.OrdinalIgnoreCase);
            if (isVi && root.TryGetProperty("messageVi", out var vi) && vi.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var value = vi.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            if (root.TryGetProperty("messageEn", out var en) && en.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var value = en.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            if (root.TryGetProperty("message", out var msg) && msg.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var value = msg.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return null;
    }

    private sealed record ControlStatusDto(
        bool WebGame,
        string? WebGameReason,
        bool Database,
        bool GameServer,
        string? GameServerDownReason,
        bool LauncherEnabled,
        bool IsLaunching,
        bool AutoStartEnabled,
        bool ServiceInstalled,
        long BackupTotalBytes,
        List<BackupDto> Backups,
        DiskDto? Disk,
        PortsSummaryDto? Ports,
        List<SecondaryDto>? SecondaryServers,
        List<RealmStatusDto>? RealmStatuses,
        List<RestoreSnapshotDto>? RestoreSnapshots = null,
        bool? HubLinked = null,
        int? MaxConcurrentSeasons = null);

    private sealed record RestoreSnapshotDto(
        string Id,
        string CreatedSydney,
        string? BackupFileName,
        bool HasSaveFiles,
        List<string>? Databases,
        bool? CanRollback = null,
        string? State = null);

    private sealed record RealmStatusDto(
        string Season,
        string Name,
        bool Enabled,
        bool Running,
        bool WebReady,
        string State,
        int? ElapsedSeconds,
        bool FirstStartNote,
        string? DownReason,
        string? WebReason,
        string? LastError);

    private sealed record ControlOperationDto(string? OperationId, string? State, bool Ok, string? Error, string? Message, string? MessageKey = null);

    private sealed record SecondaryDto(string Season, string Name, bool Enabled, bool Running, string? DownReason);

    private sealed record BackupDto(string FileName, long SizeBytes, IReadOnlyList<string>? Databases = null);

    private sealed record DiskDto(long FreeMb);

    private sealed record PortsSummaryDto(int Web, int Admin, int ConnectServer, int Database);

    private sealed record PortStatusDto(string Service, int Port, bool Listening, string? Owner);
}
