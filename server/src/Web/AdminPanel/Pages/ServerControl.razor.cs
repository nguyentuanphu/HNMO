// <copyright file="ServerControl.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Native Blazor Server control page in the Admin Panel (R2: replaces the old /control iframe).
/// </summary>
public partial class ServerControl : ComponentBase, IDisposable
{
    [Inject]
    private ILogger<ServerControl> Logger { get; set; } = null!;

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly CancellationTokenSource _stop = new();
    private ControlStatusDto? _status;
    private List<PortStatusDto> _ports = [];
    private string? _confirmRestoreFile;
    private IReadOnlyList<OldWorldDto> _oldWorlds = [];
    private OldWorldDto? _confirmDeleteOldWorld;
    private string? _restoreAnywayFile;
    private string? _discardSnapshotId;
    private bool _restoreAnywayAllowLegacy;
    private string? _restoreLegacyFile;
    private string? _lastMessageKey;
    private string? _error;
    private string? _errorDetail;
    private string? _message;
    private bool _busy;
    private bool _launcherUnreachable;
    private bool _untrustedBrowser;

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

    private bool IsHostComputer =>
        this.Services?.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    private static string ScrubLauncherText(string? text) =>
        FolderSeatStatus.ScrubAbsolutePathsInText(text);

    private void SetError(string? rawError)
    {
        if (string.IsNullOrEmpty(rawError))
        {
            this._error = null;
            this._errorDetail = null;
            return;
        }

        var scrubbed = ScrubLauncherText(rawError);
        this._error = scrubbed;
        this._errorDetail = this.IsHostComputer && !string.Equals(scrubbed, rawError, StringComparison.Ordinal)
            ? rawError
            : null;
    }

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
        await this.LoadOldWorldsAsync().ConfigureAwait(true);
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
        HnmoSeasonInstance.Classic => L("The first start of Classic 0.97d takes a few minutes.", "Lần khởi động đầu tiên của Classic 0.97d mất vài phút."),
        _ => L("The first start of Season 9 takes a few minutes.", "Lần khởi động đầu tiên của Season 9 mất vài phút."),
    };

    private SeasonSwitchBannerDto? GetHubSeasonSwitch(string season) =>
        this._status?.SeasonSwitches?.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));

    private bool IsArenaBlockedByHubDependency(RealmStatusDto realm)
    {
        if (this._status?.SeasonSwitches is not { Count: > 0 })
        {
            return false;
        }

        if (!string.Equals(realm.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (this.GetHubSeasonSwitch(HnmoSeasonInstance.Arena) is not null)
        {
            return false;
        }

        var realms = this.GetRealms();
        var otherEnabled = realms.Where(r =>
            r.Enabled
            && !string.Equals(r.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)).ToList();
        return otherEnabled.Count == 0 || otherEnabled.All(r => this.GetHubSeasonSwitch(r.Season) is not null);
    }

    private bool AreAllEnabledRealmsBlockedByHub()
    {
        if (this._status?.SeasonSwitches is not { Count: > 0 })
        {
            return false;
        }

        var enabled = this.GetRealms().Where(r => r.Enabled).ToList();
        return enabled.Count > 0 && enabled.All(r => this.GetHubSeasonSwitch(r.Season) is not null || this.IsArenaBlockedByHubDependency(r));
    }

    private bool IsHubLinked() =>
        this._status?.HubLinked
        ?? this.Services.GetService<IHostSettingsService>()?.IsHubAccountLinked()
        ?? false;

    private bool IsSeveralSeasonsAllowed()
    {
        var isLinked = this.IsHubLinked();
        var settingsService = this.Services.GetService<IHostSettingsService>();
        var saveDir = settingsService is not null
            ? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(settingsService.SettingsFilePath))
            : null;
        return !string.IsNullOrWhiteSpace(saveDir)
            ? HNMO.Integrity.SavedHostRules.IsSeveralSeasonsAllowed(saveDir, isLinked)
            : isLinked;
    }

    private bool IsRealmStartDisabledByHubLimit(RealmStatusDto realm)
    {
        if (this.IsSeveralSeasonsAllowed())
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

    /// <summary>
    /// Whether the launcher refuses to stop this season alone, because no other season would stay on
    /// (the Arena doesn't count: it can't run by itself). The host stops the game with "Stop game servers" then.
    /// </summary>
    /// <param name="realm">The season.</param>
    /// <returns>True when it is the only season that is on.</returns>
    private bool IsOnlySeason(RealmStatusDto realm) =>
        !string.Equals(realm.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
        && !this.GetRealms().Any(other =>
            (other.Enabled || other.Running)
            && !string.Equals(other.Season, realm.Season, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(other.Season, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase));

    private static string FormatDownReason(string downReason) =>
        string.Equals(downReason, SeasonAdmissionRules.HubLinkRequiredDownReason, StringComparison.OrdinalIgnoreCase)
            ? Resources.SeasonsHubLimitToggleHint
            : string.Equals(downReason, SeasonAdmissionRules.SeveralSeasonsDisabledDownReason, StringComparison.OrdinalIgnoreCase)
              || string.Equals(downReason, SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey, StringComparison.OrdinalIgnoreCase)
                ? L(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn, SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi)
                : string.Equals(downReason, SeasonAdmissionRules.GrandfatherProbeFailedDownReason, StringComparison.OrdinalIgnoreCase)
                    ? Resources.SeasonsGrandfatherProbeFailedHint
                    : string.Equals(downReason, "arena-requires-running-realms", StringComparison.OrdinalIgnoreCase)
                        ? L(
                            "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.",
                            "Đấu trường (Arena) chưa thể khởi động cho đến khi có một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.")
                        : string.Equals(downReason, "missing-data", StringComparison.OrdinalIgnoreCase)
                            ? L(
                                "The Season 9 data pack (Data/packs/s9) is missing from this build.",
                                "Thiếu gói dữ liệu Season 9 (Data/packs/s9) trong bản cài đặt này.")
                            : SanitizeDisplayText(downReason);

    private static string LauncherRequestFailedText() =>
        L(
            "The launcher could not complete that request. Try again, or reopen HNMO from the icon next to the clock.",
            "Trình khởi chạy không hoàn tất được yêu cầu. Hãy thử lại hoặc mở lại HNMO từ biểu tượng cạnh đồng hồ.");

    private static string? CleanIfSafe(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || RawHttpStatusRegex().IsMatch(raw))
        {
            return null;
        }

        return raw;
    }

    private static string SanitizeDisplayText(string raw) =>
        CleanIfSafe(raw) ?? LauncherRequestFailedText();

    private static bool IsUntrustedStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    [GeneratedRegex(@"\bHTTP\s+[45]\d{2}\b|\b(?:status|code|returned|answered|trả về|trả lời)\s+[45]\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex RawHttpStatusRegex();

    private void EnterUntrustedState()
    {
        this._untrustedBrowser = true;
        this._status = null;
        this._error = null;
        this._message = null;
        this._launcherUnreachable = false;
    }

    private IReadOnlyList<RealmStatusDto> GetRealms()
    {
        if (this._status?.RealmStatuses is { Count: > 0 } realms)
        {
            return realms;
        }

        var fallback = new List<RealmStatusDto>
        {
            new("s6", "Season 6.3", true, this._status?.GameServer ?? false, this._status?.WebGame ?? false,
                (this._status?.GameServer ?? false) ? "ready" : "stopped", null, false, this._status?.GameServerDownReason, this._status?.WebGameReason, null),
        };
        if (this._status?.SecondaryServers is { Count: > 0 } secondaries)
        {
            foreach (var sec in secondaries)
            {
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
            this.SetError(null);
            this._message = null;
        }

        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/status");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (IsUntrustedStatus(response.StatusCode))
            {
                this.EnterUntrustedState();
                this.LogLauncherUnreachable($"HTTP {(int)response.StatusCode}");
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                this.SetError(LauncherRequestFailedText());
                if (this._status is null)
                {
                    this._launcherUnreachable = true;
                    this.LogLauncherUnreachable($"HTTP {(int)response.StatusCode}");
                }

                return;
            }

            this._status = await response.Content.ReadFromJsonAsync<ControlStatusDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
            this.SetError(null);
            this._launcherUnreachable = false;
            this._untrustedBrowser = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            this.SetError(L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy."));
            if (this._status is null)
            {
                this._launcherUnreachable = true;
                this.LogLauncherUnreachable(AdminHostError.ForHost(ex, this.Logger, "ServerControl.RefreshAsync failed"));
            }
        }
    }

    private async Task RealmActionAsync(string season, string action)
    {
        var realm = HnmoSeasonInstance.Describe(season);
        var name = L(realm.DisplayName, realm.DisplayNameVi);
        var label = action switch
        {
            "start" => L($"Starting {name}…", $"Đang bật {name}…"),
            "stop" => L($"Stopping {name}…", $"Đang tắt {name}…"),
            _ => L($"Restarting {name}…", $"Đang khởi động lại {name}…"),
        };
        var doneLabel = action switch
        {
            "start" => L($"{name} started.", $"Đã bật {name}."),
            "stop" => L($"{name} stopped.", $"Đã tắt {name}."),
            _ => L($"{name} restarted.", $"Đã khởi động lại {name}."),
        };
        await this.PostActionAsync($"/api/control/realms/{season}/{action}", label, doneMessage: doneLabel).ConfigureAwait(true);
    }

    private async Task ShowRealmAgainAsync(string season)
    {
        var realm = HnmoSeasonInstance.Describe(season);
        var name = L(realm.DisplayName, realm.DisplayNameVi);
        await this.PostActionAsync(
            $"/api/control/realms/{Uri.EscapeDataString(season)}/visibility",
            L($"Showing {name} to players…", $"Đang hiện lại {name} cho người chơi…"),
            body: new { visible = true },
            doneMessage: L($"{name} is visible to players again.", $"{name} đã hiện lại với người chơi.")).ConfigureAwait(true);
    }

    private async Task PostActionAsync(string path, string successMessage, object? body = null, string? doneMessage = null)
    {
        this._busy = true;
        this.SetError(null);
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

            if (IsUntrustedStatus(response.StatusCode))
            {
                this.EnterUntrustedState();
                return;
            }

            if (response.IsSuccessStatusCode)
            {
                if (string.Equals(op?.State, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    this._message = null;
                    this.SetError(CleanIfSafe(op?.Error)
                        ?? CleanIfSafe(op?.Message)
                        ?? CleanIfSafe(ExtractErrorDetail(rawText ?? string.Empty))
                        ?? L("Launcher operation failed.", "Thao tác trên trình khởi chạy thất bại."));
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
                        if (IsUntrustedStatus(opResp.StatusCode))
                        {
                            this.EnterUntrustedState();
                            return;
                        }

                        if (!opResp.IsSuccessStatusCode)
                        {
                            break;
                        }

                        var latest = await opResp.Content.ReadFromJsonAsync<ControlOperationDto>(cancellationToken: this._stop.Token).ConfigureAwait(true);
                        if (string.Equals(latest?.State, "done", StringComparison.OrdinalIgnoreCase))
                        {
                            this._message = doneMessage ?? successMessage;
                            this.SetError(null);
                            await this.RefreshAsync(false).ConfigureAwait(true);
                            return;
                        }

                        if (string.Equals(latest?.State, "failed", StringComparison.OrdinalIgnoreCase))
                        {
                            this._message = null;
                            this.SetError(CleanIfSafe(latest?.Error)
                                ?? CleanIfSafe(latest?.Message)
                                ?? L("Launcher operation failed.", "Thao tác trên trình khởi chạy thất bại."));
                            await this.RefreshAsync(false).ConfigureAwait(true);
                            return;
                        }
                    }

                    return;
                }

                this._message = HasFalse(rawText, "coinsAgree")
                    ? L(
                        "Backup created, but coin purchases could not be held while it was made. If you restore this backup, coins and items of a purchase made at that moment may not match. Please back up again in a few minutes.",
                        "Đã tạo bản sao lưu, nhưng không tạm giữ được các giao dịch xu trong lúc sao lưu. Nếu khôi phục bản này, xu và vật phẩm của giao dịch diễn ra đúng lúc đó có thể không khớp. Vui lòng sao lưu lại sau vài phút.")
                    : doneMessage ?? successMessage;
                this.SetError(null);
                await this.RefreshAsync(false).ConfigureAwait(true);
                return;
            }

            this._message = null;
            this._lastMessageKey = op?.MessageKey;
            this.SetError(CleanIfSafe(TryReadErrorMessage(rawText ?? string.Empty))
                ?? CleanIfSafe(op?.Error)
                ?? CleanIfSafe(op?.Message)
                ?? CleanIfSafe(ExtractErrorDetail(rawText ?? string.Empty))
                ?? LauncherRequestFailedText());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this.SetError(L("Unable to reach the local launcher.", "Không thể kết nối trình khởi chạy trên máy."));
        }
        finally
        {
            this._busy = false;
        }
    }

    /// <summary>Whether the launcher's answer says <c>false</c> for a property (an older launcher doesn't send it).</summary>
    private static bool HasFalse(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty(propertyName, out var prop)
                && prop.ValueKind == System.Text.Json.JsonValueKind.False;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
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
        await this.PostActionAsync("/api/control/backup", L("Backup created.", "Đã tạo bản sao lưu."), new { manual = true }).ConfigureAwait(true);

    private async Task ConfirmRestoreAsync()
    {
        var file = this._confirmRestoreFile;
        this._confirmRestoreFile = null;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        this._restoreAnywayFile = null;
        this._restoreAnywayAllowLegacy = false;
        this._restoreLegacyFile = null;
        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), new { fileName = file }).ConfigureAwait(true);

        if (this._lastMessageKey == "legacyBackupUnverified")
        {
            this._restoreLegacyFile = file;
        }
        else if (this._lastMessageKey == "restoreMissingRealms")
        {
            // i273: the backup lacks a realm database this HNMO has; the launcher said which, and nothing changed. The host
            // may restore it anyway after reading that.
            this._restoreAnywayFile = file;
        }
    }

    private async Task RestoreLegacyAsync()
    {
        var file = this._restoreLegacyFile;
        this._restoreLegacyFile = null;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), new { fileName = file, allowLegacyUnverified = true }).ConfigureAwait(true);
        if (this._lastMessageKey == "restoreMissingRealms")
        {
            this._restoreAnywayFile = file;
            this._restoreAnywayAllowLegacy = true;
        }
    }

    private async Task RestoreAnywayAsync()
    {
        var file = this._restoreAnywayFile;
        var allowLegacy = this._restoreAnywayAllowLegacy;
        this._restoreAnywayFile = null;
        this._restoreAnywayAllowLegacy = false;
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }

        object body = allowLegacy
            ? new { fileName = file, allowMissingRealms = true, allowLegacyUnverified = true }
            : new { fileName = file, allowMissingRealms = true };
        await this.PostActionAsync("/api/control/restore", L($"Restored {file}.", $"Đã khôi phục {file}."), body).ConfigureAwait(true);
    }

    /// <summary>The realms a backup holds, in the host's words (i273).</summary>
    /// <param name="databases">The databases the launcher listed, or null for a backup made before they were recorded.</param>
    /// <returns>The realm names, or what is known of them.</returns>
    internal static string RealmsText(IReadOnlyList<string>? databases, bool? separateSeasonSix = null)
    {
        if (databases is null)
        {
            return L("Unknown (older backup)", "Không rõ (bản cũ)");
        }

        if (databases.Count == 0)
        {
            return L("Save files only", "Chỉ file lưu");
        }

        // With a Shared Host, hnmo holds only the accounts, and Season 6.3 has its own database.
        var accountsOnly = databases.Contains("hnmo_s6") || (separateSeasonSix ?? HnmoSeasonInstance.IsStandaloneSharedHostEnabled());
        return string.Join(", ", databases.Select(db => db switch
        {
            "hnmo" => accountsOnly ? L("Shared accounts", "Tài khoản dùng chung") : "Season 6.3",
            "hnmo_s6" => "Season 6.3",
            "hnmo_s9" => "Season 9",
            "hnmo_arena" => "Arena",
            "hnmo_classic" or "classic" => "Classic 0.97d",
            _ => db,
        }));
    }

    // The mode a backup with a database was made in: a restore brings it back.
    internal static string? ModeText(IReadOnlyList<string>? databases, bool? separateSeasonSix)
        => databases is null or { Count: 0 }
            ? null
            : separateSeasonSix switch
            {
                true => L("Made with a separate Season 6.3", "Tạo khi Season 6.3 đã tách riêng"),
                false => L("Made before Season 6.3 was separate", "Tạo khi Season 6.3 chưa tách riêng"),
                null => null,
            };

    private static string OldWorldTime(OldWorldDto old)
        => ControlOperations.FormatSydneyTime(new DateTimeOffset(DateTime.SpecifyKind(old.AtUtc, DateTimeKind.Utc)))[..16];

    private async Task LoadOldWorldsAsync()
    {
        if (this._status is null)
        {
            return;
        }

        try
        {
            using var request = CreateLauncherRequest(HttpMethod.Get, "/api/control/old-worlds");
            using var response = await this.Http.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            this._oldWorlds = response.IsSuccessStatusCode
                && await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true) is { Length: > 0 } json
                && System.Text.Json.JsonSerializer.Deserialize<OldWorldsDto>(json, System.Text.Json.JsonSerializerOptions.Web)?.OldWorlds is { } oldWorlds
                    ? oldWorlds
                    : [];
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            this._oldWorlds = [];
        }
    }

    private async Task DeleteOldWorldAsync()
    {
        if (this._confirmDeleteOldWorld is not { } old)
        {
            return;
        }

        this._confirmDeleteOldWorld = null;
        await this.PostActionAsync("/api/control/old-worlds/delete", L("The old copy was deleted.", "Đã xoá bản cũ."), new { name = old.Name }).ConfigureAwait(true);
        await this.LoadOldWorldsAsync().ConfigureAwait(true);
    }

    private async Task RollbackSnapshotAsync(string snapshotId) =>
        await this.PostActionAsync(
            "/api/control/restore-snapshots/rollback",
            L("Rolled back to the pre-restore snapshot.", "Đã khôi phục về bản chụp trước khi lỗi."),
            new { snapshotId }).ConfigureAwait(true);

    /// <summary>Asks first when the snapshot is the way back to the data from before the restore (i369).</summary>
    /// <param name="snapshotId">The snapshot.</param>
    /// <param name="holdsData">Whether live data was already changed, so the snapshot may be the only complete copy.</param>
    private async Task AskDiscardSnapshotAsync(string snapshotId, bool holdsData)
    {
        if (holdsData)
        {
            this._discardSnapshotId = snapshotId;
            return;
        }

        await this.DiscardSnapshotAsync(snapshotId).ConfigureAwait(true);
    }

    private async Task DiscardSnapshotAsync(string snapshotId)
    {
        this._discardSnapshotId = null;
        await this.PostActionAsync(
            "/api/control/restore-snapshots/discard",
            L("Pre-restore snapshot discarded.", "Đã xoá bản chụp trước sự cố."),
            new { snapshotId, confirm = true }).ConfigureAwait(true);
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
            if (IsUntrustedStatus(response.StatusCode))
            {
                this.EnterUntrustedState();
                return;
            }

            if (response.IsSuccessStatusCode)
            {
                this._ports = await response.Content.ReadFromJsonAsync<List<PortStatusDto>>(cancellationToken: this._stop.Token).ConfigureAwait(true) ?? [];
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this.SetError(L("Unable to check ports.", "Không thể kiểm tra cổng."));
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
        int? MaxConcurrentSeasons = null,
        bool? HubSeasonSwitchActive = null,
        List<SeasonSwitchBannerDto>? SeasonSwitches = null);

    private sealed record SeasonSwitchBannerDto(
        string Season,
        string SeasonDisplayNameEn,
        string SeasonDisplayNameVi,
        string Mode,
        bool EmergencyStop,
        string Scope,
        string ReasonEn,
        string ReasonVi,
        DateTimeOffset? Until,
        DateTimeOffset UpdatedAt,
        bool StillRunning,
        string MessageEn,
        string MessageVi,
        string Source = "hub");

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
        string? LastError,
        string? ClosedPortsEn = null,
        string? ClosedPortsVi = null,
        bool Visible = true);

    private sealed record ControlOperationDto(string? OperationId, string? State, bool Ok, string? Error, string? Message, string? MessageKey = null);

    private sealed record SecondaryDto(string Season, string Name, bool Enabled, bool Running, string? DownReason);

    private sealed record BackupDto(string FileName, long SizeBytes, IReadOnlyList<string>? Databases = null, bool? SeparateSeasonSix = null);

    private sealed record OldWorldsDto(IReadOnlyList<OldWorldDto>? OldWorlds);

    private sealed record OldWorldDto(string Name, bool IsSeasonSixOnly, DateTime AtUtc, long SizeBytes);

    /// <summary>The part of <see cref="DiskUsageReport"/> this page shows; the names are the ones the launcher sends.</summary>
    private sealed record DiskDto(long TotalDriveBytes, long FreeDriveBytes)
    {
        public bool IsKnown => this.TotalDriveBytes > 0;

        public long FreeMb => this.FreeDriveBytes / (1024 * 1024);
    }

    private sealed record PortsSummaryDto(int Web, int Admin, int ConnectServer, int Database);

    private sealed record PortStatusDto(string Service, int Port, bool Listening, string? Owner);

    private async Task OnEncryptedBackupRestoredAsync()
    {
        await this.RefreshAsync(false).ConfigureAwait(true);
        await this.LoadOldWorldsAsync().ConfigureAwait(true);
    }
}
