// <copyright file="ControlBridgeClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;

/// <summary>Validation error codes for Cloudflare Tunnel start requests.</summary>
public enum TunnelValidationError
{
    /// <summary>Request is valid.</summary>
    None,

    /// <summary>Mode is neither <c>quick</c> nor <c>named</c>.</summary>
    InvalidMode,

    /// <summary>Named mode requires a non-empty tunnel token.</summary>
    TokenRequired,

    /// <summary>Tunnel token is too long or contains forbidden characters.</summary>
    TokenInvalidCharacters,

    /// <summary>Public URL is not a valid HTTPS domain/origin.</summary>
    InvalidPublicUrl,
}

/// <summary>Outcome of calling a local Bridge host-token IPC endpoint.</summary>
/// <typeparam name="T">Payload type.</typeparam>
/// <param name="Ok">Whether the endpoint returned HTTP 2xx with a valid payload.</param>
/// <param name="Reachable">Whether a configured local Bridge answered the HTTP request.</param>
/// <param name="StatusCode">HTTP status code, or <c>0</c> when unreachable.</param>
/// <param name="Value">Parsed payload when <paramref name="Ok"/> is <c>true</c>.</param>
/// <param name="Error">Optional sanitized error text from Bridge.</param>
/// <param name="MessageKey">Optional Bridge message key.</param>
public sealed record ControlBridgeResult<T>(
    bool Ok,
    bool Reachable,
    int StatusCode,
    T? Value,
    string? Error,
    string? MessageKey = null);

/// <summary>The answer of <c>POST /api/control/backup</c>.</summary>
/// <param name="DatabaseDump">Whether the backup holds the databases, and not only the settings.</param>
public sealed record BackupResultDto(bool DatabaseDump);

/// <summary>Last automatic backup and vacuum timestamps returned by <c>GET /api/control/status</c>.</summary>
/// <param name="LastAutoBackupSydney">Last automatic backup Sydney timestamp, if any.</param>
/// <param name="LastVacuumSydney">Last vacuum Sydney timestamp, if any.</param>
public sealed record ControlMaintenanceTimestampsDto(
    string? LastAutoBackupSydney,
    string? LastVacuumSydney);

/// <summary>Result payload returned by <c>POST /api/control/vacuum</c>.</summary>
/// <param name="VacuumRan">Whether PostgreSQL <c>VACUUM ANALYZE</c> ran successfully.</param>
/// <param name="LastAutoBackupSydney">Last automatic backup Sydney timestamp, if any.</param>
/// <param name="LastVacuumSydney">Last vacuum Sydney timestamp, if any.</param>
public sealed record VacuumResultDto(
    bool VacuumRan,
    string? LastAutoBackupSydney,
    string? LastVacuumSydney);

/// <summary>Single file entry inside a published desktop client update manifest.</summary>
/// <param name="Path">Relative file path.</param>
/// <param name="Sha256">SHA-256 hex digest.</param>
/// <param name="Size">File size in bytes.</param>
public sealed record ClientUpdateManifestFileDto(string Path, string Sha256, long Size);

/// <summary>Published desktop client update manifest returned by Bridge.</summary>
/// <param name="Version">Published version string.</param>
/// <param name="MinVersion">Optional minimum supported client version.</param>
/// <param name="ForceUpdate">Whether clients must update.</param>
/// <param name="BrandName">Optional brand name override.</param>
/// <param name="PublishedUtc">UTC ISO-8601 publish timestamp.</param>
/// <param name="Files">Files included in this generation.</param>
/// <param name="GenerationId">Immutable snapshot generation identifier.</param>
public sealed record ClientUpdateManifestDto(
    string Version,
    string? MinVersion,
    bool ForceUpdate,
    string? BrandName,
    string? PublishedUtc,
    IReadOnlyList<ClientUpdateManifestFileDto>? Files,
    string? GenerationId = null);

/// <summary>Payload returned by <c>GET /api/control/client-update</c>.</summary>
/// <param name="FilesDir">Host-side staging directory path (only display on the host computer).</param>
/// <param name="StagedFileCount">Number of files currently staged.</param>
/// <param name="Manifest">Currently published manifest, or <c>null</c>.</param>
public sealed record ClientUpdateStatusDto(
    string? FilesDir,
    int StagedFileCount,
    ClientUpdateManifestDto? Manifest);

/// <summary>Request payload for <c>POST /api/control/client-update/publish</c>.</summary>
/// <param name="Version">Required version string.</param>
/// <param name="MinVersion">Optional minimum client version.</param>
/// <param name="ForceUpdate">Whether clients are forced to update.</param>
/// <param name="BrandName">Optional brand name.</param>
public sealed record ClientUpdatePublishRequestDto(
    string Version,
    string? MinVersion,
    bool ForceUpdate,
    string? BrandName);

/// <summary>Response payload for <c>POST /api/control/client-update/publish</c>.</summary>
/// <param name="Ok">Whether publish succeeded.</param>
/// <param name="FilesDir">Host-side staging directory path (only display on the host computer).</param>
/// <param name="Manifest">Published manifest.</param>
public sealed record ClientUpdatePublishResponseDto(
    bool Ok,
    string? FilesDir,
    ClientUpdateManifestDto? Manifest);

/// <summary>Status payload returned by Bridge <c>/api/control/tunnel/*</c> endpoints.</summary>
/// <param name="Installed">Whether <c>cloudflared</c> is installed on the host.</param>
/// <param name="Running">Whether the tunnel process is currently running.</param>
/// <param name="Mode">Active or last tunnel mode (<c>quick</c> or <c>named</c>).</param>
/// <param name="PublicUrl">Public HTTPS URL, if known.</param>
/// <param name="Error">Last error message, if any.</param>
/// <param name="StartedAtUtc">UTC start timestamp when running.</param>
/// <param name="ErrorKey">Bridge message key for <paramref name="Error"/>; the admin maps it to EN/VI text.</param>
public sealed record CloudflaredTunnelStatusDto(
    bool Installed,
    bool Running,
    string? Mode,
    string? PublicUrl,
    string? Error,
    DateTimeOffset? StartedAtUtc,
    string? ErrorKey = null);

/// <summary>Request payload for <c>POST /api/control/tunnel/start</c>.</summary>
/// <param name="Mode"><c>quick</c> or <c>named</c>.</param>
/// <param name="Token">Cloudflare Tunnel token (only used for <c>named</c> mode; never logged or echoed).</param>
/// <param name="PublicUrl">Optional HTTPS public URL for <c>named</c> mode.</param>
public sealed record CloudflaredStartRequestDto(string Mode, string? Token, string? PublicUrl);

/// <summary>
/// Calls the local Bridge host-token IPC endpoints for maintenance settings, PostgreSQL vacuum,
/// desktop client-update publishing, and Cloudflare Tunnel control.
/// </summary>
public interface IControlBridgeClient
{
    /// <summary>Gets a value indicating whether loopback Bridge port and host token are configured.</summary>
    bool IsConfigured { get; }

    /// <summary>Loads maintenance settings from <c>GET /api/control/maintenance-settings</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<MaintenanceSettings>> GetMaintenanceSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads last automatic backup and vacuum timestamps from <c>GET /api/control/status</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<ControlMaintenanceTimestampsDto>> GetMaintenanceTimestampsAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves maintenance settings via <c>POST /api/control/maintenance-settings</c>.</summary>
    /// <param name="settings">Settings to persist and apply immediately on Bridge.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result containing normalized settings.</returns>
    Task<ControlBridgeResult<MaintenanceSettings>> SaveMaintenanceSettingsAsync(MaintenanceSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Triggers PostgreSQL <c>VACUUM ANALYZE</c> via <c>POST /api/control/vacuum</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<VacuumResultDto>> RunVacuumAsync(CancellationToken cancellationToken = default);

    /// <summary>Makes a backup of all databases and settings via <c>POST /api/control/backup</c>; it is kept like one the host made by hand.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<BackupResultDto>> CreateBackupAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads staged file count and manifest via <c>GET /api/control/client-update</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<ClientUpdateStatusDto>> GetClientUpdateStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Publishes staged client-update files via <c>POST /api/control/client-update/publish</c>.</summary>
    /// <param name="request">Publish metadata.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<ClientUpdatePublishResponseDto>> PublishClientUpdateAsync(ClientUpdatePublishRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Reads tunnel status via <c>GET /api/control/tunnel/status</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> GetTunnelStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts the tunnel via <c>POST /api/control/tunnel/start</c>.</summary>
    /// <param name="request">Tunnel mode and optional named-mode parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result; <see cref="ControlBridgeResult{T}.Value"/> may carry updated status even on non-2xx responses.</returns>
    Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> StartTunnelAsync(CloudflaredStartRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Stops the tunnel via <c>POST /api/control/tunnel/stop</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bridge call result.</returns>
    Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> StopTunnelAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed partial class ControlBridgeClient : IControlBridgeClient
{
    private const string BridgeSnapshotEndpoint = "/api/control/status";
    private const string MaintenanceSettingsRoute = "/api/control/maintenance-settings";
    private const string VacuumRoute = "/api/control/vacuum";
    private const string BackupRoute = "/api/control/backup";
    private const string ClientUpdateRoute = "/api/control/client-update";
    private const string ClientUpdatePublishRoute = "/api/control/client-update/publish";
    private const string TunnelStatusRoute = "/api/control/tunnel/status";
    private const string TunnelStartRoute = "/api/control/tunnel/start";
    private const string TunnelStopRoute = "/api/control/tunnel/stop";

    private const int MaxResponseBytes = 512 * 1024;
    private const int MaxManifestResponseBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan QuickTunnelTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan VacuumTimeout = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan BackupTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PublishClientUpdateTimeout = TimeSpan.FromMinutes(5);

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly Func<string?> _baseUrlProvider;
    private readonly Func<string?> _hostTokenProvider;

    /// <summary>Initializes a new instance of the <see cref="ControlBridgeClient"/> class using environment configuration.</summary>
    public ControlBridgeClient()
        : this(SharedHttp, ResolveDefaultBaseUrl, ResolveDefaultHostToken)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ControlBridgeClient"/> class with explicit test dependencies.</summary>
    /// <param name="httpClient">HTTP client used for loopback Bridge calls.</param>
    /// <param name="baseUrlProvider">Provides the loopback Bridge base URL.</param>
    /// <param name="hostTokenProvider">Provides the host setup token header value.</param>
    public ControlBridgeClient(
        HttpClient httpClient,
        Func<string?> baseUrlProvider,
        Func<string?> hostTokenProvider)
    {
        this._http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this._baseUrlProvider = baseUrlProvider ?? throw new ArgumentNullException(nameof(baseUrlProvider));
        this._hostTokenProvider = hostTokenProvider ?? throw new ArgumentNullException(nameof(hostTokenProvider));
    }

    /// <inheritdoc />
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(this._baseUrlProvider())
        && !string.IsNullOrWhiteSpace(this._hostTokenProvider());

    /// <summary>Validates a tunnel start request matching Bridge <c>CloudflaredTunnelService</c> rules.</summary>
    /// <param name="mode">Requested mode (<c>quick</c> or <c>named</c>).</param>
    /// <param name="token">Cloudflare Tunnel token for <c>named</c> mode.</param>
    /// <param name="publicUrl">Optional public HTTPS domain/URL for <c>named</c> mode.</param>
    /// <param name="normalizedMode">Normalized lowercase mode.</param>
    /// <param name="normalizedUrl">Normalized HTTPS authority URL, if provided.</param>
    /// <returns>Validation error code, or <see cref="TunnelValidationError.None"/> when valid.</returns>
    public static TunnelValidationError ValidateTunnelStart(
        string? mode,
        string? token,
        string? publicUrl,
        out string normalizedMode,
        out string? normalizedUrl)
    {
        normalizedMode = string.IsNullOrWhiteSpace(mode) ? "quick" : mode.Trim().ToLowerInvariant();
        normalizedUrl = null;
        if (normalizedMode is not ("quick" or "named"))
        {
            return TunnelValidationError.InvalidMode;
        }

        if (normalizedMode == "named")
        {
            var trimmedToken = token?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedToken))
            {
                return TunnelValidationError.TokenRequired;
            }

            if (trimmedToken.Length > 2048
                || trimmedToken.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\''))
            {
                return TunnelValidationError.TokenInvalidCharacters;
            }

            if (!string.IsNullOrWhiteSpace(publicUrl))
            {
                var raw = publicUrl.Trim();
                if (raw.Length > 256 || raw.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
                {
                    return TunnelValidationError.InvalidPublicUrl;
                }

                if (raw.Contains("://", StringComparison.Ordinal)
                    && !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return TunnelValidationError.InvalidPublicUrl;
                }

                if (!raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    raw = "https://" + raw;
                }

                if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                    || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(uri.UserInfo)
                    || string.IsNullOrWhiteSpace(uri.Host))
                {
                    return TunnelValidationError.InvalidPublicUrl;
                }

                normalizedUrl = uri.GetLeftPart(UriPartial.Authority);
            }
        }

        return TunnelValidationError.None;
    }

    /// <summary>Scrubs secrets and (for remote admins) local filesystem paths from Bridge error messages.</summary>
    /// <param name="raw">Raw error string.</param>
    /// <param name="secretToScrub">Optional secret value (such as a tunnel token) to redact.</param>
    /// <param name="isHostComputer">Whether the current request originates directly from the host computer.</param>
    /// <returns>Sanitized text, or <c>null</c> when input is empty.</returns>
    public static string? SanitizeErrorText(string? raw, string? secretToScrub, bool isHostComputer) =>
        SanitizeErrorText(raw, secretToScrub, isHostComputer, ResolveDefaultHostToken());

    /// <summary>Scrubs secrets (including an explicit host token) and (for remote admins) local paths from text.</summary>
    /// <param name="raw">Raw error string.</param>
    /// <param name="secretToScrub">Optional secret value (such as a tunnel token) to redact.</param>
    /// <param name="isHostComputer">Whether the current request originates directly from the host computer.</param>
    /// <param name="hostToken">Optional host token value to redact.</param>
    /// <returns>Sanitized text, or <c>null</c> when input is empty.</returns>
    public static string? SanitizeErrorText(string? raw, string? secretToScrub, bool isHostComputer, string? hostToken)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var sanitized = ScrubSecrets(raw.Trim(), secretToScrub, hostToken);
        if (!isHostComputer)
        {
            sanitized = WindowsDrivePathRegex().Replace(sanitized, "[path]");
            sanitized = UncPathRegex().Replace(sanitized, "[path]");
            sanitized = UnixPathRegex().Replace(sanitized, "[path]");
            sanitized = FileUriRegex().Replace(sanitized, "[path]");
        }

        return sanitized;
    }

    /// <inheritdoc />
    public Task<ControlBridgeResult<MaintenanceSettings>> GetMaintenanceSettingsAsync(CancellationToken cancellationToken = default) =>
        this.SendJsonAsync<MaintenanceSettings>(HttpMethod.Get, MaintenanceSettingsRoute, body: null, secretToScrub: null, DefaultTimeout, cancellationToken);

    /// <inheritdoc />
    public Task<ControlBridgeResult<ControlMaintenanceTimestampsDto>> GetMaintenanceTimestampsAsync(CancellationToken cancellationToken = default) =>
        this.SendJsonAsync<ControlMaintenanceTimestampsDto>(HttpMethod.Get, BridgeSnapshotEndpoint, body: null, secretToScrub: null, DefaultTimeout, cancellationToken);

    /// <inheritdoc />
    public Task<ControlBridgeResult<MaintenanceSettings>> SaveMaintenanceSettingsAsync(MaintenanceSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return this.SendJsonAsync<MaintenanceSettings>(HttpMethod.Post, MaintenanceSettingsRoute, settings, secretToScrub: null, DefaultTimeout, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ControlBridgeResult<VacuumResultDto>> RunVacuumAsync(CancellationToken cancellationToken = default) =>
        this.SendJsonAsync<VacuumResultDto>(HttpMethod.Post, VacuumRoute, body: null, secretToScrub: null, VacuumTimeout, cancellationToken);

    /// <inheritdoc />
    public Task<ControlBridgeResult<BackupResultDto>> CreateBackupAsync(CancellationToken cancellationToken = default) =>
        this.SendJsonAsync<BackupResultDto>(HttpMethod.Post, BackupRoute, new { manual = true }, secretToScrub: null, BackupTimeout, cancellationToken);

    /// <inheritdoc />
    public Task<ControlBridgeResult<ClientUpdateStatusDto>> GetClientUpdateStatusAsync(CancellationToken cancellationToken = default) =>
        this.SendJsonAsync<ClientUpdateStatusDto>(HttpMethod.Get, ClientUpdateRoute, body: null, secretToScrub: null, DefaultTimeout, cancellationToken, MaxManifestResponseBytes);

    /// <inheritdoc />
    public Task<ControlBridgeResult<ClientUpdatePublishResponseDto>> PublishClientUpdateAsync(ClientUpdatePublishRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return this.SendJsonAsync<ClientUpdatePublishResponseDto>(HttpMethod.Post, ClientUpdatePublishRoute, request, secretToScrub: null, PublishClientUpdateTimeout, cancellationToken, MaxManifestResponseBytes);
    }

    /// <inheritdoc />
    public async Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> GetTunnelStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await this.SendJsonAsync<CloudflaredTunnelStatusDto>(HttpMethod.Get, TunnelStatusRoute, body: null, secretToScrub: null, DefaultTimeout, cancellationToken).ConfigureAwait(false);
        return result with { Value = this.ScrubTunnelStatus(result.Value, secretToScrub: null) };
    }

    /// <inheritdoc />
    public Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> StartTunnelAsync(CloudflaredStartRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return this.SendTunnelStartAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> StopTunnelAsync(CancellationToken cancellationToken = default)
    {
        var result = await this.SendJsonAsync<CloudflaredTunnelStatusDto>(HttpMethod.Post, TunnelStopRoute, body: null, secretToScrub: null, DefaultTimeout, cancellationToken).ConfigureAwait(false);
        return result with { Value = this.ScrubTunnelStatus(result.Value, secretToScrub: null) };
    }

    private static string ScrubSecrets(string text, string? extraSecret, string? hostToken)
    {
        var sanitized = text;
        if (!string.IsNullOrWhiteSpace(extraSecret))
        {
            sanitized = sanitized.Replace(extraSecret.Trim(), "[redacted]", StringComparison.Ordinal);
        }

        if (!string.IsNullOrWhiteSpace(hostToken))
        {
            sanitized = sanitized.Replace(hostToken, "[redacted]", StringComparison.Ordinal);
        }

        sanitized = AuthBearerRegex().Replace(sanitized, "Authorization: Bearer [redacted]");
        sanitized = AuthBasicRegex().Replace(sanitized, "Authorization: Basic [redacted]");
        sanitized = BareBearerRegex().Replace(sanitized, "Bearer [redacted]");
        sanitized = HostTokenHeaderRegex().Replace(sanitized, "X-HNMO-Host-Token: [redacted]");
        sanitized = ShutdownTokenHeaderRegex().Replace(sanitized, "X-HNMO-Shutdown-Token: [redacted]");
        sanitized = ApiKeyHeaderRegex().Replace(sanitized, "X-Api-Key: [redacted]");
        sanitized = JsonTokenFieldRegex().Replace(sanitized, "\"token\":\"[redacted]\"");
        sanitized = JsonCredentialFieldRegex().Replace(sanitized, "\"$1\":\"[redacted]\"");
        sanitized = KeyValueTokenRegex().Replace(sanitized, "token=[redacted]");
        sanitized = KeyValueCredentialRegex().Replace(sanitized, "$1=[redacted]");
        sanitized = JwtLikeTokenRegex().Replace(sanitized, "[redacted]");

        if (sanitized.Contains("TUNNEL_TOKEN", StringComparison.OrdinalIgnoreCase)
            || sanitized.Contains("--token", StringComparison.OrdinalIgnoreCase))
        {
            return "[redacted tunnel token]";
        }

        return sanitized;
    }

    private static string? ResolveDefaultBaseUrl()
    {
        if (int.TryParse(
                Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var port)
            && port is >= 1 and <= 65535)
        {
            return $"http://127.0.0.1:{port}";
        }

        return null;
    }

    private static string? ResolveDefaultHostToken()
    {
        var token = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    private static async Task<(bool TooLarge, string Text)> ReadBoundedStringAsync(HttpResponseMessage response, int maxResponseBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxResponseBytes)
        {
            return (true, string.Empty);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        var totalRead = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxResponseBytes)
            {
                return (true, string.Empty);
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        var encoding = System.Text.Encoding.UTF8;
        return (false, encoding.GetString(memory.GetBuffer(), 0, (int)memory.Length));
    }

    private static (string? Error, string? MessageKey) ReadErrorFields(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var error = ReadString(doc.RootElement, "error") ?? ReadString(doc.RootElement, "message");
            var key = ReadString(doc.RootElement, "messageKey");
            return (error, key);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? ReadString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private HttpRequestMessage? CreateRequest(HttpMethod method, string relativePath, object? body)
    {
        var baseUrl = this._baseUrlProvider();
        var token = this._hostTokenProvider();
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var trimmedBase = baseUrl.Trim();
        var normalizedBase = trimmedBase.TrimEnd('/');
        if (!Uri.TryCreate(trimmedBase, UriKind.Absolute, out var baseUri)
            || !string.Equals(baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseUri.Host, "127.0.0.1", StringComparison.Ordinal)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.Equals(baseUri.AbsolutePath, "/", StringComparison.Ordinal)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment)
            || baseUri.Port is < 1 or > 65535
            || !string.Equals(normalizedBase, $"http://127.0.0.1:{baseUri.Port}", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!Uri.TryCreate(baseUri, relativePath, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
            || uri.Port != baseUri.Port
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        return request;
    }

    private string? ScrubToken(string? text, string? extraSecret) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : ScrubSecrets(text.Trim(), extraSecret, this._hostTokenProvider());

    private CloudflaredTunnelStatusDto? ScrubTunnelStatus(CloudflaredTunnelStatusDto? status, string? secretToScrub)
    {
        if (status is null || string.IsNullOrWhiteSpace(status.Error))
        {
            return status;
        }

        return status with { Error = this.ScrubToken(status.Error, secretToScrub) };
    }

    private async Task<ControlBridgeResult<T>> SendJsonAsync<T>(
        HttpMethod method,
        string relativePath,
        object? body,
        string? secretToScrub,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        int maxResponseBytes = MaxResponseBytes)
    {
        using var request = this.CreateRequest(method, relativePath, body);
        if (request is null)
        {
            return new ControlBridgeResult<T>(false, false, 0, default, null);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            var statusCode = (int)response.StatusCode;
            var (tooLarge, raw) = await ReadBoundedStringAsync(response, maxResponseBytes, timeoutCts.Token).ConfigureAwait(false);
            if (tooLarge)
            {
                return new ControlBridgeResult<T>(false, true, statusCode, default, null, "responseTooLarge");
            }

            if (!response.IsSuccessStatusCode)
            {
                var (error, key) = ReadErrorFields(raw);
                return new ControlBridgeResult<T>(false, true, statusCode, default, this.ScrubToken(error, secretToScrub), key);
            }

            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                return new ControlBridgeResult<T>(true, true, statusCode, default, null);
            }

            try
            {
                var value = string.IsNullOrWhiteSpace(raw)
                    ? default
                    : JsonSerializer.Deserialize<T>(raw, JsonOptions);
                return value is not null
                    ? new ControlBridgeResult<T>(true, true, statusCode, value, null)
                    : new ControlBridgeResult<T>(false, true, statusCode, default, null, "invalidResponse");
            }
            catch (JsonException)
            {
                return new ControlBridgeResult<T>(false, true, statusCode, default, null, "invalidResponse");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or HttpIOException or IOException or TaskCanceledException or OperationCanceledException)
        {
            var key = ex is OperationCanceledException && timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested
                ? "timeout"
                : null;
            return new ControlBridgeResult<T>(false, false, 0, default, null, key);
        }
    }

    private async Task<ControlBridgeResult<CloudflaredTunnelStatusDto>> SendTunnelStartAsync(
        CloudflaredStartRequestDto body,
        CancellationToken cancellationToken)
    {
        var secret = body.Token;
        using var request = this.CreateRequest(HttpMethod.Post, TunnelStartRoute, body);
        if (request is null)
        {
            return new ControlBridgeResult<CloudflaredTunnelStatusDto>(false, false, 0, null, null);
        }

        var timeout = string.Equals(body.Mode, "quick", StringComparison.OrdinalIgnoreCase)
            ? QuickTunnelTimeout
            : DefaultTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            var statusCode = (int)response.StatusCode;
            var (tooLarge, raw) = await ReadBoundedStringAsync(response, MaxResponseBytes, timeoutCts.Token).ConfigureAwait(false);
            if (tooLarge)
            {
                return new ControlBridgeResult<CloudflaredTunnelStatusDto>(false, true, statusCode, null, null, "responseTooLarge");
            }

            if (response.IsSuccessStatusCode)
            {
                try
                {
                    var status = string.IsNullOrWhiteSpace(raw)
                        ? null
                        : JsonSerializer.Deserialize<CloudflaredTunnelStatusDto>(raw, JsonOptions);
                    return status is not null
                        ? new ControlBridgeResult<CloudflaredTunnelStatusDto>(true, true, statusCode, this.ScrubTunnelStatus(status, secret), null)
                        : new ControlBridgeResult<CloudflaredTunnelStatusDto>(false, true, statusCode, null, null, "invalidResponse");
                }
                catch (JsonException)
                {
                    return new ControlBridgeResult<CloudflaredTunnelStatusDto>(false, true, statusCode, null, null, "invalidResponse");
                }
            }

            CloudflaredTunnelStatusDto? parsedStatus = null;
            var (error, key) = ReadErrorFields(raw);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("status", out var statusEl)
                        && statusEl.ValueKind == JsonValueKind.Object)
                    {
                        parsedStatus = this.ScrubTunnelStatus(statusEl.Deserialize<CloudflaredTunnelStatusDto>(JsonOptions), secret);
                    }
                }
                catch (JsonException)
                {
                }
            }

            return new ControlBridgeResult<CloudflaredTunnelStatusDto>(
                false,
                true,
                statusCode,
                parsedStatus,
                this.ScrubToken(error, secret),
                key);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or HttpIOException or IOException or TaskCanceledException or OperationCanceledException)
        {
            var key = ex is OperationCanceledException && timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested
                ? "timeout"
                : null;
            return new ControlBridgeResult<CloudflaredTunnelStatusDto>(false, false, 0, null, null, key);
        }
    }

    [GeneratedRegex(@"[A-Za-z]:[\\/](?:(?!\s+(?:because|was|is|were|are|does|did|exited|failed|returned|timed|not\s+found|does\s+not|could\s+not|cannot)\b)[^\r\n""<>|;,])+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDrivePathRegex();

    [GeneratedRegex(@"\\\\(?:(?!\s+(?:because|was|is|were|are|does|did|exited|failed|returned|timed|not\s+found|does\s+not|could\s+not|cannot)\b)[^\r\n""<>|;,])+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_:])/(?:private|home|Users|opt|var|tmp|etc|srv|root|app|data|Applications|Volumes|Library|run|usr|mnt|media)/(?:(?!\s+(?:because|was|is|were|are|does|did|exited|failed|returned|timed|not\s+found|does\s+not|could\s+not|cannot)\b)[^\r\n""<>|;,])+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnixPathRegex();

    [GeneratedRegex(@"file://[^\r\n""<>|;,]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileUriRegex();

    [GeneratedRegex(@"Authorization\s*:\s*Bearer\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthBearerRegex();

    [GeneratedRegex(@"Authorization\s*:\s*Basic\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthBasicRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9._~+/-]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareBearerRegex();

    [GeneratedRegex(@"X-HNMO-Host-Token\s*[:=]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HostTokenHeaderRegex();

    [GeneratedRegex(@"X-HNMO-Shutdown-Token\s*[:=]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShutdownTokenHeaderRegex();

    [GeneratedRegex(@"X-Api-Key\s*[:=]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyHeaderRegex();

    [GeneratedRegex(@"""token""\s*:\s*""[^""]*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonTokenFieldRegex();

    [GeneratedRegex(@"""(password|pwd|secret|api_?key)""\s*:\s*""[^""]*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonCredentialFieldRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])token\s*[:=]\s*(?:""[^""]*""|'[^']*'|[^\s""'&,;)}\]]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueTokenRegex();

    [GeneratedRegex(@"(?<!X-)(?<![A-Za-z0-9])(password|pwd|secret|api[_-]?key)\s*[:=]\s*(?:""[^""]*""|'[^']*'|[^\s""'&,;)}\]]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueCredentialRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{16,}\.?[A-Za-z0-9._-]*", RegexOptions.CultureInvariant)]
    private static partial Regex JwtLikeTokenRegex();
}
