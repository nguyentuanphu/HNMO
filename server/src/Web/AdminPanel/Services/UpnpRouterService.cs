// <copyright file="UpnpRouterService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>Single router UPnP port mapping entry matching Bridge <c>/api/control/upnp/*</c> camelCase JSON.</summary>
public sealed record UpnpRouterMappingSnapshot(
    int InternalPort,
    int ExternalPort,
    string Protocol,
    string Role,
    string RealmKey,
    bool Mapped,
    int LeaseDurationSeconds,
    DateTimeOffset? ExpiresAtUtc,
    string? ErrorCode,
    string? ErrorDetail);

/// <summary>Router UPnP status snapshot matching Bridge <c>/api/control/upnp/status</c> camelCase JSON.</summary>
public sealed record UpnpRouterStatusSnapshot(
    bool Enabled,
    string State,
    string ActiveProtocol,
    string? GatewayAddress,
    string? ExternalIpAddress,
    bool IsCgnatOrDoubleNat,
    DateTimeOffset? LastSyncUtc,
    string? ErrorCode,
    string? MessageEn,
    string? MessageVi,
    IReadOnlyList<UpnpRouterMappingSnapshot> Mappings);

/// <summary>Options payload posted to Bridge <c>POST /api/control/upnp/apply</c>.</summary>
public sealed record UpnpRouterApplyOptions(
    bool Enabled,
    bool IncludeWebPort,
    bool IncludeGamePorts,
    bool AcknowledgeIpExposure,
    int LeaseDurationSeconds = 3600);

/// <summary>Result wrapper returned by <see cref="IUpnpRouterService"/> operations.</summary>
public sealed record UpnpRouterActionResult(
    bool Ok,
    bool NotAvailable,
    int StatusCode,
    string? Error,
    UpnpRouterStatusSnapshot? Status);

/// <summary>
/// Client service calling the local Bridge's host-only UPnP router mapping endpoints
/// (<c>GET /api/control/upnp/status</c>, <c>GET /api/control/upnp/ports</c>,
/// <c>POST /api/control/upnp/apply</c>, <c>POST /api/control/upnp/refresh</c>,
/// <c>POST /api/control/upnp/clear</c>) with graceful fallback if the C2 engine returns 404.
/// </summary>
public interface IUpnpRouterService
{
    /// <summary>Reads current UPnP status and active mappings.</summary>
    Task<UpnpRouterActionResult> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads desired/planned UPnP port list for enabled realms.</summary>
    Task<UpnpRouterActionResult> GetPortsAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies UPnP port forwarding options.</summary>
    Task<UpnpRouterActionResult> ApplyAsync(UpnpRouterApplyOptions options, CancellationToken cancellationToken = default);

    /// <summary>Refreshes router discovery and active UPnP leases.</summary>
    Task<UpnpRouterActionResult> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Clears all HNMO UPnP port mappings on the router.</summary>
    Task<UpnpRouterActionResult> ClearAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class UpnpRouterService : IUpnpRouterService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private readonly Func<HttpMessageHandler>? _handlerFactory;

    /// <summary>Initializes a new instance of the <see cref="UpnpRouterService"/> class.</summary>
    public UpnpRouterService()
    {
    }

    internal UpnpRouterService(Func<HttpMessageHandler> handlerFactory)
    {
        this._handlerFactory = handlerFactory;
    }

    /// <inheritdoc />
    public Task<UpnpRouterActionResult> GetStatusAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Get, "/api/control/upnp/status", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpRouterActionResult> GetPortsAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Get, "/api/control/upnp/ports", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpRouterActionResult> ApplyAsync(UpnpRouterApplyOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var leaseDurationSeconds = options.LeaseDurationSeconds > 0 ? options.LeaseDurationSeconds : 3600;
        var json = JsonSerializer.Serialize(new
        {
            enabled = options.Enabled,
            includeWebPort = options.IncludeWebPort,
            includeGamePorts = options.IncludeGamePorts,
            acknowledgeIpExposure = options.AcknowledgeIpExposure,
            leaseDurationSeconds,
        });
        return this.SendAsync(HttpMethod.Post, "/api/control/upnp/apply", json, cancellationToken);
    }

    /// <inheritdoc />
    public Task<UpnpRouterActionResult> RefreshAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Post, "/api/control/upnp/refresh", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpRouterActionResult> ClearAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Post, "/api/control/upnp/clear", payload: null, cancellationToken);

    private async Task<UpnpRouterActionResult> SendAsync(
        HttpMethod method,
        string relativePath,
        string? payload,
        CancellationToken cancellationToken)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return new UpnpRouterActionResult(
                Ok: false,
                NotAvailable: true,
                StatusCode: 0,
                Error: L("Local bridge control service is not reachable from this panel.", "Không kết nối được tới dịch vụ điều khiển bridge từ bảng điều khiển này."),
                Status: null);
        }

        try
        {
            using var handler = this._handlerFactory?.Invoke() ?? new HttpClientHandler();
            using var client = new HttpClient(handler, disposeHandler: this._handlerFactory is null)
            {
                Timeout = RequestTimeout,
            };
            using var req = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{relativePath}");
            req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            if (payload is not null)
            {
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            }

            using var resp = await client.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpnpRouterActionResult(
                    Ok: false,
                    NotAvailable: true,
                    StatusCode: 404,
                    Error: L("Automatic UPnP router control is not enabled on this Bridge build yet; use the manual port forwarding instructions below.", "Dịch vụ mở cổng UPnP tự động chưa có trên bản Bridge này; bạn vẫn có thể xem hướng dẫn mở cổng thủ công bên dưới."),
                    Status: null);
            }

            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return new UpnpRouterActionResult(
                    Ok: resp.IsSuccessStatusCode,
                    NotAvailable: false,
                    StatusCode: (int)resp.StatusCode,
                    Error: resp.IsSuccessStatusCode ? null : L("UPnP request returned an empty error.", "Yêu cầu UPnP trả về lỗi rỗng."),
                    Status: null);
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode)
            {
                UpnpRouterStatusSnapshot? statusObj = null;
                string? err = null;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("status", out var sEl) && sEl.ValueKind == JsonValueKind.Object)
                    {
                        statusObj = ParseStatus(sEl);
                    }
                    else if (root.TryGetProperty("state", out _))
                    {
                        statusObj = ParseStatus(root);
                    }

                    err = GetLocalizedMessage(root)
                        ?? GetString(root, "error")
                        ?? GetString(root, "message")
                        ?? GetLocalizedMessage(statusObj)
                        ?? GetString(root, "errorCode");
                }

                err ??= L("UPnP operation failed.", "Thao tác UPnP thất bại.");
                return new UpnpRouterActionResult(false, false, (int)resp.StatusCode, err, statusObj);
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                var mappings = ParseMappingsArray(root);
                var arrayStatus = new UpnpRouterStatusSnapshot(
                    Enabled: false,
                    State: "Disabled",
                    ActiveProtocol: "None",
                    GatewayAddress: null,
                    ExternalIpAddress: null,
                    IsCgnatOrDoubleNat: false,
                    LastSyncUtc: null,
                    ErrorCode: null,
                    MessageEn: null,
                    MessageVi: null,
                    Mappings: mappings);
                return new UpnpRouterActionResult(true, false, (int)resp.StatusCode, null, arrayStatus);
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new UpnpRouterActionResult(
                    Ok: false,
                    NotAvailable: false,
                    StatusCode: (int)resp.StatusCode,
                    Error: L("UPnP response format was unexpected.", "Định dạng phản hồi UPnP không hợp lệ."),
                    Status: null);
            }

            var targetObj = root.TryGetProperty("status", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
                ? wrapped
                : root;
            var parsed = ParseStatus(targetObj);
            return new UpnpRouterActionResult(true, false, (int)resp.StatusCode, null, parsed);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return new UpnpRouterActionResult(
                Ok: false,
                NotAvailable: true,
                StatusCode: 0,
                Error: L("Could not reach the UPnP service on Bridge right now.", "Hiện không kết nối được tới dịch vụ UPnP trên Bridge."),
                Status: null);
        }
    }

    private static UpnpRouterStatusSnapshot ParseStatus(JsonElement root)
    {
        var mappings = root.TryGetProperty("mappings", out var mArr) && mArr.ValueKind == JsonValueKind.Array
            ? ParseMappingsArray(mArr)
            : [];

        return new UpnpRouterStatusSnapshot(
            Enabled: GetBool(root, "enabled"),
            State: ParseState(root),
            ActiveProtocol: ParseActiveProtocol(root),
            GatewayAddress: GetString(root, "gatewayAddress"),
            ExternalIpAddress: GetString(root, "externalIpAddress"),
            IsCgnatOrDoubleNat: GetBool(root, "isCgnatOrDoubleNat"),
            LastSyncUtc: GetDateTimeOffset(root, "lastSyncUtc"),
            ErrorCode: GetString(root, "errorCode"),
            MessageEn: GetString(root, "messageEn"),
            MessageVi: GetString(root, "messageVi"),
            Mappings: mappings);
    }

    private static List<UpnpRouterMappingSnapshot> ParseMappingsArray(JsonElement arr)
    {
        var mappings = new List<UpnpRouterMappingSnapshot>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                mappings.Add(ParseMapping(item));
            }
        }

        return mappings;
    }

    private static UpnpRouterMappingSnapshot ParseMapping(JsonElement el)
        => new(
            InternalPort: GetInt(el, "internalPort") ?? 0,
            ExternalPort: GetInt(el, "externalPort") ?? 0,
            Protocol: GetString(el, "protocol") ?? "TCP",
            Role: GetString(el, "role") ?? string.Empty,
            RealmKey: GetString(el, "realmKey") ?? string.Empty,
            Mapped: GetBool(el, "mapped"),
            LeaseDurationSeconds: GetInt(el, "leaseDurationSeconds") ?? 0,
            ExpiresAtUtc: GetDateTimeOffset(el, "expiresAtUtc"),
            ErrorCode: GetString(el, "errorCode"),
            ErrorDetail: GetString(el, "errorDetail"));

    private static string ParseState(JsonElement root)
    {
        if (!root.TryGetProperty("state", out var prop))
        {
            return "Disabled";
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var num))
        {
            return num switch
            {
                0 => "Disabled",
                1 => "Discovering",
                2 => "Active",
                3 => "Partial",
                4 => "Unavailable",
                5 => "Error",
                _ => "Disabled",
            };
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var raw = prop.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return "Disabled";
            }

            return raw.ToLowerInvariant() switch
            {
                "0" or "disabled" => "Disabled",
                "1" or "discovering" => "Discovering",
                "2" or "active" => "Active",
                "3" or "partial" => "Partial",
                "4" or "unavailable" => "Unavailable",
                "5" or "error" => "Error",
                _ => raw,
            };
        }

        return "Disabled";
    }

    private static string ParseActiveProtocol(JsonElement root)
    {
        if (!root.TryGetProperty("activeProtocol", out var prop))
        {
            return "None";
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var num))
        {
            return num switch
            {
                0 => "None",
                1 => "UpnpIgdV1",
                2 => "UpnpIgdV2",
                3 => "NatPmp",
                4 => "Pcp",
                _ => "None",
            };
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var raw = prop.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return "None";
            }

            var normalized = raw.Replace("_", string.Empty, StringComparison.Ordinal)
                .Replace("-", string.Empty, StringComparison.Ordinal)
                .ToLowerInvariant();
            return normalized switch
            {
                "0" or "none" => "None",
                "1" or "upnpigdv1" => "UpnpIgdV1",
                "2" or "upnpigdv2" => "UpnpIgdV2",
                "3" or "natpmp" => "NatPmp",
                "4" or "pcp" => "Pcp",
                _ => raw,
            };
        }

        return "None";
    }

    private static string? GetLocalizedMessage(JsonElement el)
    {
        var en = GetString(el, "messageEn");
        var vi = GetString(el, "messageVi");
        return IsVi() ? (vi ?? en) : (en ?? vi);
    }

    private static string? GetLocalizedMessage(UpnpRouterStatusSnapshot? status)
        => status is null ? null : (IsVi() ? (status.MessageVi ?? status.MessageEn) : (status.MessageEn ?? status.MessageVi));

    private static bool TryGetBridgeEndpoint(out int port, out string token)
    {
        port = 0;
        token = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") ?? string.Empty;
        return int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out port)
               && port is >= 1 and <= 65535
               && !string.IsNullOrWhiteSpace(token);
    }

    private static string? GetString(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static bool GetBool(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static int? GetInt(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) ? val : null;

    private static DateTimeOffset? GetDateTimeOffset(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop)
           && prop.ValueKind == JsonValueKind.String
           && DateTimeOffset.TryParse(prop.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

    private static bool IsVi()
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private static string L(string en, string vi)
        => IsVi() ? vi : en;
}
