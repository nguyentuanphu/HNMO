// <copyright file="HnmoUpdate.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The HNMO update page (owner's choices, 2026-11-21): the running and the offered version, and "Update", which the
/// launcher does (it downloads the changed files, backs up the save game, swaps the files and goes back when the new
/// version doesn't start). The page asks the launcher on this computer, so it works from afar too.
/// </summary>
public partial class HnmoUpdate : ComponentBase, IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly CancellationTokenSource _stop = new();
    private Status? _status;
    private string? _error;
    private bool _confirm;
    private bool _isChecking;

    /// <summary>Gets or sets the launcher's address (tests).</summary>
    internal static Func<string>? LauncherUrlForTests { get; set; }

    /// <summary>Gets or sets, for tests only, the HTTP client the page asks the launcher with.</summary>
    internal static HttpClient? HttpForTests { get; set; }

    /// <summary>Gets or sets how often <see cref="PollAsync"/> refreshes while an update or world-data move runs (tests shorten it).</summary>
    internal static TimeSpan PollIntervalForTests { get; set; } = TimeSpan.FromSeconds(3);

    private static HttpClient Client => HttpForTests ?? Http;

    private static bool IsVietnamese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";

    private static string LauncherUrl => LauncherUrlForTests?.Invoke()
        ?? $"http://127.0.0.1:{HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.WebPort ?? 8080}";

    /// <inheritdoc />
    public void Dispose()
    {
        this._stop.Cancel();
        this._stop.Dispose();
    }

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._isChecking = true;
        if (this.RendererInfo.IsInteractive)
        {
            _ = this.RefreshAsync(true);
            _ = this.PollAsync();
        }

        return Task.CompletedTask;
    }

    private static string L(string en, string vi) => IsVietnamese ? vi : en;

    private async Task PollAsync()
    {
        try
        {
            while (!this._stop.IsCancellationRequested)
            {
                await Task.Delay(PollIntervalForTests, this._stop.Token).ConfigureAwait(true);
                if (this._status?.State is "downloading" or "installing"
                    || string.Equals(this._status?.MessageKey, "updatedMovingWorldData", StringComparison.Ordinal))
                {
                    await this.RefreshAsync(false).ConfigureAwait(true);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // left the page
        }
    }

    private static HttpRequestMessage CreateControlRequest(HttpMethod method, string uri)
    {
        var request = new HttpRequestMessage(method, new Uri(uri));
        if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
        {
            request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
        }

        return request;
    }

    private async Task RefreshAsync(bool check)
    {
        this._isChecking = true;
        try
        {
            using var request = CreateControlRequest(HttpMethod.Get, $"{LauncherUrl}/api/control/update{(check ? "?check=1" : string.Empty)}");
            using var response = await Client.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                this._status = null;
                this._error = L("Open HNMO from the HNMO icon next to the clock → Open admin panel.", "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.");
                return;
            }

            response.EnsureSuccessStatusCode();
            this._status = await response.Content.ReadFromJsonAsync<Status>(this._stop.Token).ConfigureAwait(true);
            this._error = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // While installing, the launcher is away for a moment: keep the last state.
            if (this._status?.State != "installing")
            {
                this._error = L("The launcher doesn't answer (is HNMO started from its folder?).", "Chương trình khởi động không trả lời (HNMO có được mở từ thư mục của nó không?).");
            }
        }
        finally
        {
            this._isChecking = false;
            if (!this._stop.IsCancellationRequested)
            {
                await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
            }
        }
    }

    private async Task StartAsync()
    {
        this._confirm = false;
        try
        {
            // The launcher's control API needs the host secret it gave this server at start (i072).
            using var request = CreateControlRequest(HttpMethod.Post, $"{LauncherUrl}/api/control/update");

            using var response = await Client.SendAsync(request, this._stop.Token).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    this._status = null;
                    this._error = L("Open HNMO from the HNMO icon next to the clock → Open admin panel.", "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.");
                    return;
                }

                var raw = await response.Content.ReadAsStringAsync(this._stop.Token).ConfigureAwait(true);
                this._error = FormatStartError(raw);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._error = L(
                "Could not reach the launcher to start the update. Try again, or reopen HNMO from the icon next to the clock.",
                "Không liên hệ được trình khởi chạy để bắt đầu cập nhật. Hãy thử lại hoặc mở lại HNMO từ biểu tượng cạnh đồng hồ.");
        }

        await this.RefreshAsync(false).ConfigureAwait(true);
    }

    private static string FormatStartError(string raw)
    {
        var fallback = L(
            "Could not start the update right now. Try again, or reopen HNMO from the icon next to the clock.",
            "Chưa bắt đầu cập nhật được lúc này. Hãy thử lại hoặc mở lại HNMO từ biểu tượng cạnh đồng hồ.");
        var trimmed = raw.Trim();
        var candidate = TryReadJsonError(trimmed) ?? (trimmed.StartsWith('{') || trimmed.StartsWith('[') ? null : trimmed);
        if (string.IsNullOrWhiteSpace(candidate)
            || candidate.Length > 200
            || candidate.Contains('<', StringComparison.Ordinal)
            || candidate.Contains('>', StringComparison.Ordinal)
            || Regex.IsMatch(candidate, @"\bHTTP\s+[45]\d{2}\b|\b(?:status|code|returned|answered|trả về|trả lời)\s+[45]\d{2}\b", RegexOptions.IgnoreCase))
        {
            return fallback;
        }

        return candidate;
    }

    private static string? TryReadJsonError(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var err)
                && err.ValueKind == JsonValueKind.String)
            {
                return err.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? LocalizeUpdateMessage(Status status) => status.MessageKey switch
    {
        "wrongFile" => L(
            "A downloaded file doesn't match its hash; nothing was changed. Try again later.",
            "Tệp tải về không khớp mã băm (hash); chưa có gì thay đổi. Hãy thử lại sau."),
        "prefetching" => L(
            "Downloading the update (it installs at the host's quiet time)",
            "Đang tải bản cập nhật (sẽ cài vào giờ ít người chơi)"),
        "prefetched" => L(
            "The update is downloaded; it installs at the host's quiet time.",
            "Đã tải xong bản cập nhật; sẽ cài vào giờ ít người chơi."),
        "downloadFailed" => L(
            "The update download failed; nothing was changed.",
            "Tải bản cập nhật thất bại; chưa có gì thay đổi."),
        "checkingFiles" => L(
            "Checking the installed files",
            "Đang kiểm tra các tệp đã cài"),
        "backingUp" => L(
            "Backing up the save game",
            "Đang sao lưu dữ liệu game"),
        "installing" => L(
            "Installing: HNMO restarts in a moment",
            "Đang cài đặt: HNMO sẽ khởi động lại trong giây lát"),
        "installerStillFinishing" => L(
            "The installer of the last update is still finishing: try again in a minute.",
            "Trình cài đặt của bản cập nhật trước vẫn đang chạy: hãy thử lại sau một phút."),
        "restoreInProgress" => L(
            "Cannot install an update while a backup restore is in progress. Nothing was changed.",
            "Không thể cài đặt bản cập nhật khi đang khôi phục bản sao lưu. Chưa có gì thay đổi."),
        "backupFailed" => L(
            "The save game couldn't be backed up. Nothing was changed. See save/logs/launcher.log, then try again.",
            "Không sao lưu được dữ liệu game. Chưa có gì thay đổi. Xem save/logs/launcher.log rồi thử lại."),
        "backupNotCreated" => L(
            "The update didn't start: the save game backup before it wasn't made (no backup file). Nothing was changed. See save/logs/launcher.log, then try again.",
            "Chưa bắt đầu cập nhật: chưa tạo được bản sao lưu trước đó. Chưa có gì thay đổi. Xem save/logs/launcher.log rồi thử lại."),
        "backupMissingDb" => L(
            "The update didn't start: the backup before it holds no copy of the database. Nothing was changed. Start HNMO fully, then try again.",
            "Chưa bắt đầu cập nhật: bản sao lưu trước đó không có bản sao cơ sở dữ liệu. Chưa có gì thay đổi. Hãy bật HNMO đầy đủ rồi thử lại."),
        "updateFailed" => L(
            "The update failed before installing; nothing was changed. See save/logs/update.log for details.",
            "Cập nhật thất bại trước khi cài đặt; chưa có gì thay đổi. Xem chi tiết trong save/logs/update.log."),
        "updated" => L(
            $"Updated to {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}.",
            $"Đã cập nhật lên {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}."),
        "updatedMovingWorldData" => L(
            $"Updated to {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}. The Season 6.3 data is still being moved into its own database.",
            $"Đã cập nhật lên {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}. Dữ liệu Season 6.3 vẫn đang được chuyển sang cơ sở dữ liệu riêng."),
        "updatedMoveFailed" => L(
            $"Updated to {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}. The Season 6.3 data wasn't moved into its own database; see the Seasons page.",
            $"Đã cập nhật lên {(string.IsNullOrWhiteSpace(status.Current) ? "HNMO" : $"HNMO {status.Current}")}. Dữ liệu Season 6.3 chưa chuyển được sang cơ sở dữ liệu riêng; hãy xem trang Seasons."),
        _ => status.Message,
    };

    /// <summary>The launcher's answer (Updater.cs UpdateStatus).</summary>
    internal sealed class Status
    {
        /// <summary>Gets the running version.</summary>
        [JsonPropertyName("current")]
        public string Current { get; init; } = string.Empty;

        /// <summary>Gets the offered version.</summary>
        [JsonPropertyName("latest")]
        public string? Latest { get; init; }

        /// <summary>Gets the release notes.</summary>
        [JsonPropertyName("notes")]
        public string? Notes { get; init; }

        /// <summary>Gets a value indicating whether the offered version is newer.</summary>
        [JsonPropertyName("available")]
        public bool Available { get; init; }

        /// <summary>Gets the updater state: idle, downloading, installing, done, failed, or rolled-back.</summary>
        [JsonPropertyName("state")]
        public string State { get; init; } = string.Empty;

        /// <summary>Gets the download/install progress percentage.</summary>
        [JsonPropertyName("percent")]
        public int Percent { get; init; }

        /// <summary>Gets the last result message.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; init; }

        /// <summary>Gets what the update downloads in bytes.</summary>
        [JsonPropertyName("downloadBytes")]
        public long DownloadBytes { get; init; }

        /// <summary>Gets how many files change.</summary>
        [JsonPropertyName("changedFiles")]
        public int ChangedFiles { get; init; }

        /// <summary>Gets why an offered update was refused (a missing or invalid release signature), if it was.</summary>
        [JsonPropertyName("offerProblem")]
        public string? OfferProblem { get; init; }

        /// <summary>Gets a value indicating whether the offered release's signature was checked.</summary>
        [JsonPropertyName("offerSigned")]
        public bool OfferSigned { get; init; }

        /// <summary>Gets a value indicating whether the files to download are known yet (false while the installed files are checked).</summary>
        [JsonPropertyName("planned")]
        public bool Planned { get; init; }

        /// <summary>Gets how much of <see cref="DownloadBytes"/> is downloaded so far.</summary>
        [JsonPropertyName("downloadedBytes")]
        public long DownloadedBytes { get; init; }

        /// <summary>Gets a value indicating whether the last check got no answer, so nobody knows whether there is a newer version.</summary>
        [JsonPropertyName("checkFailed")]
        public bool CheckFailed { get; init; }

        /// <summary>Gets the localization key for <see cref="Message"/>.</summary>
        [JsonPropertyName("messageKey")]
        public string? MessageKey { get; init; }

        /// <summary>Gets a value indicating whether the offered update is a trial/test release.</summary>
        [JsonPropertyName("testVersion")]
        public bool TestVersion { get; init; }
    }
}
