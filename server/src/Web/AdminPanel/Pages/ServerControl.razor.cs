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
            this.Services.GetService<ILogger<ServerControl>>()?.LogWarning(
                "Server control launcher endpoint is unavailable because {EnvVar} is unset or invalid.",
                HostSettingsStore.LauncherWebPortVariableName);
            return;
        }

        await this.RefreshAsync(false).ConfigureAwait(true);
        _ = this.PollAsync();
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
        "stopped" => "bg-danger",
        _ => "bg-secondary",
    };

    private static string RealmStateLabel(string state) => state switch
    {
        "ready" => L("Ready", "Sẵn sàng"),
        "starting" => L("Starting", "Đang khởi động"),
        "restarting" => L("Restarting", "Đang khởi động lại"),
        "stopped" => L("Stopped", "Đã tắt"),
        _ => L("Off", "Tắt"),
    };

    private bool IsHubLinked() =>
        this._status?.HubLinked
        ?? this.Services.GetService<IHostSettingsService>()?.IsHubAccountLinked()
        ?? false;

    private bool IsRealmStartDisabledByHubLimit(RealmStatusDto realm)
    {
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
            r.Running || r.State is "ready" or "starting" or "restarting");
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
            return realms;
        }

        var fallback = new List<RealmStatusDto>
        {
            new("s6", "Season 6.3", true, this._status?.GameServer ?? false, this._status?.WebGame ?? false,
                (this._status?.GameServer ?? false) ? "ready" : "stopped", null, false, this._status?.GameServerDownReason, this._status?.WebGameReason),
        };
        if (this._status?.SecondaryServers is { Count: > 0 } secondaries)
        {
            foreach (var sec in secondaries)
            {
                var state = !sec.Enabled ? "off" : (sec.Running ? "ready" : "stopped");
                fallback.Add(new(sec.Season, sec.Name, sec.Enabled, sec.Running, sec.Running, state, null, false, sec.DownReason, null));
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
                }

                this.Services.GetService<ILogger<ServerControl>>()?.LogWarning(
                    "Server control status request failed with HTTP {StatusCode}.",
                    (int)response.StatusCode);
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
            }

            this.Services.GetService<ILogger<ServerControl>>()?.LogWarning(
                ex,
                "Unable to reach the local launcher endpoint for server control.");
        }
    }

    private async Task RealmActionAsync(string season, string action)
    {
        var label = action switch
        {
            "start" => L($"Starting {season}…", $"Đang bật {season}…"),
            "stop" => L($"Stopping {season}…", $"Đang tắt {season}…"),
            _ => L($"Restarting {season}…", $"Đang khởi động lại {season}…"),
        };
        await this.PostActionAsync($"/api/control/realms/{season}/{action}", label).ConfigureAwait(true);
    }

    private async Task PostActionAsync(string path, string successMessage, object? body = null)
    {
        this._busy = true;
        this._error = null;
        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Post, path, body);
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (response.IsSuccessStatusCode)
            {
                this._message = successMessage;
                await this.RefreshAsync(false).ConfigureAwait(true);
                return;
            }

            var bodyText = await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true);
            this._error = TryReadErrorMessage(bodyText)
                ?? L($"Launcher returned {(int)response.StatusCode}.", $"Trình khởi chạy trả về {(int)response.StatusCode}.");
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

        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), new { fileName = file }).ConfigureAwait(true);
    }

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
        bool? HubLinked = null,
        int? MaxConcurrentSeasons = null);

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
        string? WebReason);

    private sealed record SecondaryDto(string Season, string Name, bool Enabled, bool Running, string? DownReason);

    private sealed record BackupDto(string File, long SizeBytes);

    private sealed record DiskDto(long FreeMb);

    private sealed record PortsSummaryDto(int Web, int Admin, int ConnectServer, int Database);

    private sealed record PortStatusDto(string Service, int Port, bool Listening, string? Owner);
}
