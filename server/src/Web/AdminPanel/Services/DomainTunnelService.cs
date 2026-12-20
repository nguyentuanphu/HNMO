// <copyright file="DomainTunnelService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>Live status snapshot of the Cloudflare Domain &amp; HTTPS tunnel.</summary>
/// <param name="Installed">Whether <c>cloudflared</c> was found on disk.</param>
/// <param name="BinaryPath">Resolved path to <c>cloudflared</c>, if found.</param>
/// <param name="BinaryVerified">Whether the binary passed SHA-256 (and OS signature) verification.</param>
/// <param name="BinarySha256">Actual SHA-256 hex digest of the found binary.</param>
/// <param name="BinaryVerificationError">Failure detail if binary verification failed.</param>
/// <param name="Running">Whether the tunnel process is currently running.</param>
/// <param name="Mode">Configured mode (<c>named</c> or <c>quick</c>).</param>
/// <param name="PublicUrl">Active public tunnel URL if known.</param>
/// <param name="Error">Latest tunnel error, if any.</param>
/// <param name="StartedAtUtc">UTC timestamp when the current tunnel process started.</param>
/// <param name="HasToken">Write-only indicator showing whether an encrypted tunnel token is stored.</param>
/// <param name="PublicDomainUrl">Configured HTTPS domain URL.</param>
/// <param name="AutoStart">Whether auto-start on boot is enabled.</param>
/// <param name="ExposeAdminOptIn">Whether AdminPanel exposure over tunnel is opted in.</param>
/// <param name="ConfiguredBinaryPath">Configured explicit binary path override.</param>
/// <param name="ExpectedSha256">Configured expected SHA-256 override.</param>
/// <param name="AutoTunnelAllowed">Whether <c>whitelabel-classic:auto-tunnel</c> feature gate allows running.</param>
/// <param name="BridgeReachable">Whether the local bridge control service answered.</param>
/// <param name="RecentLines">Sanitized recent log lines from <c>cloudflared</c>.</param>
public sealed record DomainTunnelStatusSnapshot(
    bool Installed,
    string? BinaryPath,
    bool BinaryVerified,
    string? BinarySha256,
    string? BinaryVerificationError,
    bool Running,
    string Mode,
    string? PublicUrl,
    string? Error,
    DateTimeOffset? StartedAtUtc,
    bool HasToken,
    string PublicDomainUrl,
    bool AutoStart,
    bool ExposeAdminOptIn,
    string ConfiguredBinaryPath,
    string ExpectedSha256,
    bool AutoTunnelAllowed,
    bool BridgeReachable,
    IReadOnlyList<string> RecentLines);

/// <summary>Result of a domain tunnel start/stop/token operation.</summary>
/// <param name="Ok">Whether the operation succeeded.</param>
/// <param name="Error">Localized error message when <paramref name="Ok"/> is false.</param>
/// <param name="Status">Updated status snapshot when available.</param>
public sealed record DomainTunnelActionResult(
    bool Ok,
    string? Error,
    DomainTunnelStatusSnapshot? Status);

/// <summary>Single verification item returned by the live Check step.</summary>
/// <param name="Key">Stable check key.</param>
/// <param name="TitleEn">English check title.</param>
/// <param name="TitleVi">Vietnamese check title.</param>
/// <param name="Status"><c>pass</c>, <c>fail</c>, or <c>disabled</c>.</param>
/// <param name="HttpStatus">Observed HTTP status code, if applicable.</param>
/// <param name="DetailEn">English detail.</param>
/// <param name="DetailVi">Vietnamese detail.</param>
/// <param name="RemediationEn">Plain English remediation when failed.</param>
/// <param name="RemediationVi">Plain Vietnamese remediation when failed.</param>
public sealed record DomainTunnelCheckItemSnapshot(
    string Key,
    string TitleEn,
    string TitleVi,
    string Status,
    int? HttpStatus,
    string DetailEn,
    string DetailVi,
    string? RemediationEn,
    string? RemediationVi);

/// <summary>Aggregated live verification report across tunnel, HTTPS, JSON, WSS, and all 4 realms.</summary>
/// <param name="AllPassed">Whether every enabled check passed.</param>
/// <param name="PublicDomainUrl">Normalized HTTPS domain checked.</param>
/// <param name="CheckedAtUtc">UTC timestamp when checks ran.</param>
/// <param name="Checks">Individual check results.</param>
/// <param name="Error">Top-level transport error if bridge could not be reached.</param>
public sealed record DomainTunnelCheckReportSnapshot(
    bool AllPassed,
    string? PublicDomainUrl,
    DateTimeOffset CheckedAtUtc,
    IReadOnlyList<DomainTunnelCheckItemSnapshot> Checks,
    string? Error = null);

/// <summary>
/// Coordinates AdminPanel Domain &amp; HTTPS page and Dashboard overview with the Bridge's host-only
/// <c>/api/control/domain-tunnel/*</c> endpoints and encrypted <see cref="CloudflaredTokenStore"/>.
/// </summary>
public interface IDomainTunnelService
{
    /// <summary>Loads current tunnel status and write-only token presence (<c>HasToken</c>).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current status snapshot.</returns>
    Task<DomainTunnelStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves a new Cloudflare Tunnel token encrypted at rest (write-only).</summary>
    /// <param name="token">Raw tunnel token pasted by the host.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Action result.</returns>
    Task<DomainTunnelActionResult> SaveTokenAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>Clears any stored Cloudflare Tunnel token.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Action result.</returns>
    Task<DomainTunnelActionResult> ClearTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts the verified Cloudflare Tunnel process.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Action result.</returns>
    Task<DomainTunnelActionResult> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the running Cloudflare Tunnel process.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Action result.</returns>
    Task<DomainTunnelActionResult> StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs live HTTP/WSS/4-realm domain verification through the Bridge.</summary>
    /// <param name="publicDomainUrl">Optional domain override to check.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Verification report.</returns>
    Task<DomainTunnelCheckReportSnapshot> CheckAsync(string? publicDomainUrl = null, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class DomainTunnelService : IDomainTunnelService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private readonly IHostSettingsService _settingsService;

    /// <summary>Initializes a new instance of the <see cref="DomainTunnelService"/> class.</summary>
    /// <param name="settingsService">Host settings service.</param>
    public DomainTunnelService(IHostSettingsService settingsService)
    {
        this._settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    }

    /// <inheritdoc />
    public async Task<DomainTunnelStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return this.BuildOfflineSnapshot(bridgeReachable: false);
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Get, port, token, "/api/control/domain-tunnel/status");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return this.BuildOfflineSnapshot(bridgeReachable: false);
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ParseStatus(doc.RootElement, bridgeReachable: true);
        }
        catch
        {
            return this.BuildOfflineSnapshot(bridgeReachable: false);
        }
    }

    /// <inheritdoc />
    public async Task<DomainTunnelActionResult> SaveTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (!CloudflaredTokenStore.IsValidTokenFormat(token))
        {
            return new DomainTunnelActionResult(
                false,
                L("Cloudflare Tunnel token is empty or contains invalid characters.", "Cloudflare Tunnel token bị trống hoặc chứa ký tự không hợp lệ."),
                null);
        }

        if (!TryGetBridgeEndpoint(out var port, out var hostToken))
        {
            var saveDir = this.ResolveSaveDir();
            var saved = CloudflaredTokenStore.SaveToken(saveDir, token);
            return saved
                ? new DomainTunnelActionResult(true, null, this.BuildOfflineSnapshot(bridgeReachable: false))
                : new DomainTunnelActionResult(false, L("Could not save tunnel token securely.", "Không thể lưu an toàn tunnel token."), null);
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, hostToken, "/api/control/domain-tunnel/token");
            req.Content = new StringContent(JsonSerializer.Serialize(new { token = token.Trim(), clear = false }), Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new DomainTunnelActionResult(
                    false,
                    GetString(doc.RootElement, "error") ?? L("Failed to save tunnel token.", "Lưu tunnel token thất bại."),
                    null);
            }

            return new DomainTunnelActionResult(true, null, await this.GetStatusAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new DomainTunnelActionResult(false, ex.Message, null);
        }
    }

    /// <inheritdoc />
    public async Task<DomainTunnelActionResult> ClearTokenAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var hostToken))
        {
            var saveDir = this.ResolveSaveDir();
            var cleared = CloudflaredTokenStore.ClearToken(saveDir);
            return cleared
                ? new DomainTunnelActionResult(true, null, this.BuildOfflineSnapshot(bridgeReachable: false))
                : new DomainTunnelActionResult(false, L("Could not clear tunnel token.", "Không thể xóa tunnel token."), null);
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, hostToken, "/api/control/domain-tunnel/token");
            req.Content = new StringContent("""{"clear":true}""", Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new DomainTunnelActionResult(false, L("Failed to clear tunnel token.", "Xóa tunnel token thất bại."), null);
            }

            return new DomainTunnelActionResult(true, null, await this.GetStatusAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new DomainTunnelActionResult(false, ex.Message, null);
        }
    }

    /// <inheritdoc />
    public Task<DomainTunnelActionResult> StartAsync(CancellationToken cancellationToken = default)
        => this.InvokeControlActionAsync("/api/control/domain-tunnel/start", cancellationToken);

    /// <inheritdoc />
    public Task<DomainTunnelActionResult> StopAsync(CancellationToken cancellationToken = default)
        => this.InvokeControlActionAsync("/api/control/domain-tunnel/stop", cancellationToken);

    /// <inheritdoc />
    public async Task<DomainTunnelCheckReportSnapshot> CheckAsync(string? publicDomainUrl = null, CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var hostToken))
        {
            var msg = L("Launcher bridge control service is not reachable from this panel.", "Không kết nối được tới dịch vụ điều khiển bridge từ bảng điều khiển này.");
            return new DomainTunnelCheckReportSnapshot(false, publicDomainUrl, DateTimeOffset.UtcNow, [], msg);
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, hostToken, "/api/control/domain-tunnel/check");
            if (!string.IsNullOrWhiteSpace(publicDomainUrl))
            {
                req.Content = new StringContent(JsonSerializer.Serialize(new { publicDomainUrl }), Encoding.UTF8, "application/json");
            }

            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode)
            {
                return new DomainTunnelCheckReportSnapshot(
                    false,
                    publicDomainUrl,
                    DateTimeOffset.UtcNow,
                    [],
                    GetString(root, "error") ?? L("Domain check failed.", "Kiểm tra tên miền thất bại."));
            }

            var items = new List<DomainTunnelCheckItemSnapshot>();
            if (root.TryGetProperty("checks", out var checksEl) && checksEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in checksEl.EnumerateArray())
                {
                    items.Add(new DomainTunnelCheckItemSnapshot(
                        GetString(item, "key") ?? string.Empty,
                        GetString(item, "titleEn") ?? string.Empty,
                        GetString(item, "titleVi") ?? string.Empty,
                        GetString(item, "status") ?? "fail",
                        item.TryGetProperty("httpStatus", out var hs) && hs.ValueKind == JsonValueKind.Number ? hs.GetInt32() : null,
                        GetString(item, "detailEn") ?? string.Empty,
                        GetString(item, "detailVi") ?? string.Empty,
                        GetString(item, "remediationEn"),
                        GetString(item, "remediationVi")));
                }
            }

            var allPassed = root.TryGetProperty("allPassed", out var ap) && ap.ValueKind == JsonValueKind.True;
            var checkedDomain = GetString(root, "publicDomainUrl");
            var checkedAt = root.TryGetProperty("checkedAtUtc", out var dt) && dt.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(dt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
                ? parsed
                : DateTimeOffset.UtcNow;

            return new DomainTunnelCheckReportSnapshot(allPassed, checkedDomain, checkedAt, items);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new DomainTunnelCheckReportSnapshot(false, publicDomainUrl, DateTimeOffset.UtcNow, [], ex.Message);
        }
    }

    private async Task<DomainTunnelActionResult> InvokeControlActionAsync(string relativeUrl, CancellationToken cancellationToken)
    {
        if (!TryGetBridgeEndpoint(out var port, out var hostToken))
        {
            return new DomainTunnelActionResult(
                false,
                L("Launcher bridge control service is not reachable from this panel.", "Không kết nối được tới dịch vụ điều khiển bridge từ bảng điều khiển này."),
                null);
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, hostToken, relativeUrl);
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode)
            {
                var statusObj = root.TryGetProperty("status", out var stEl) && stEl.ValueKind == JsonValueKind.Object
                    ? ParseStatus(stEl, bridgeReachable: true)
                    : null;
                return new DomainTunnelActionResult(
                    false,
                    GetString(root, "error") ?? L("Tunnel operation failed.", "Thao tác tunnel thất bại."),
                    statusObj);
            }

            return new DomainTunnelActionResult(true, null, ParseStatus(root, bridgeReachable: true));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new DomainTunnelActionResult(false, ex.Message, null);
        }
    }

    private DomainTunnelStatusSnapshot BuildOfflineSnapshot(bool bridgeReachable)
    {
        var settings = this._settingsService.Load();
        var saveDir = this.ResolveSaveDir();
        return new DomainTunnelStatusSnapshot(
            Installed: false,
            BinaryPath: null,
            BinaryVerified: false,
            BinarySha256: null,
            BinaryVerificationError: null,
            Running: false,
            Mode: string.IsNullOrWhiteSpace(settings.CloudflaredMode) ? "named" : settings.CloudflaredMode,
            PublicUrl: null,
            Error: null,
            StartedAtUtc: null,
            HasToken: CloudflaredTokenStore.HasToken(saveDir),
            PublicDomainUrl: settings.PublicDomainUrl,
            AutoStart: settings.CloudflaredAutoStart,
            ExposeAdminOptIn: settings.CloudflaredExposeAdminOptIn,
            ConfiguredBinaryPath: settings.CloudflaredBinaryPath,
            ExpectedSha256: settings.CloudflaredExpectedSha256,
            AutoTunnelAllowed: true,
            BridgeReachable: bridgeReachable,
            RecentLines: []);
    }

    private string ResolveSaveDir()
        => Path.GetDirectoryName(Path.GetFullPath(this._settingsService.SettingsFilePath)) ?? ".";

    private static DomainTunnelStatusSnapshot ParseStatus(JsonElement root, bool bridgeReachable)
    {
        var lines = new List<string>();
        if (root.TryGetProperty("recentLines", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } line)
                {
                    lines.Add(line);
                }
            }
        }

        DateTimeOffset? startedAt = root.TryGetProperty("startedAtUtc", out var sEl)
            && sEl.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(sEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

        return new DomainTunnelStatusSnapshot(
            Installed: GetBool(root, "installed"),
            BinaryPath: GetString(root, "binaryPath"),
            BinaryVerified: GetBool(root, "binaryVerified"),
            BinarySha256: GetString(root, "binarySha256"),
            BinaryVerificationError: GetString(root, "binaryVerificationError"),
            Running: GetBool(root, "running"),
            Mode: GetString(root, "mode") ?? "named",
            PublicUrl: GetString(root, "publicUrl"),
            Error: GetString(root, "error"),
            StartedAtUtc: startedAt,
            HasToken: GetBool(root, "hasToken"),
            PublicDomainUrl: GetString(root, "publicDomainUrl") ?? string.Empty,
            AutoStart: GetBool(root, "autoStart"),
            ExposeAdminOptIn: GetBool(root, "exposeAdminOptIn"),
            ConfiguredBinaryPath: GetString(root, "configuredBinaryPath") ?? string.Empty,
            ExpectedSha256: GetString(root, "expectedSha256") ?? string.Empty,
            AutoTunnelAllowed: !root.TryGetProperty("autoTunnelAllowed", out var ata) || ata.ValueKind != JsonValueKind.False,
            BridgeReachable: bridgeReachable,
            RecentLines: lines);
    }

    private static bool TryGetBridgeEndpoint(out int port, out string token)
    {
        port = 0;
        token = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") ?? string.Empty;
        return int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out port)
               && port is >= 1 and <= 65535
               && !string.IsNullOrWhiteSpace(token);
    }

    private static HttpRequestMessage CreateBridgeRequest(HttpMethod method, int port, string token, string relativeUrl)
    {
        var req = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{relativeUrl}");
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
        return req;
    }

    private static string? GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static bool GetBool(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
