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

/// <summary>Single router UPnP port mapping entry returned by Bridge <c>/api/control/upnp/*</c>.</summary>
public sealed record UpnpPortMappingSnapshot(
    string Protocol,
    int InternalPort,
    int ExternalPort,
    string Realm,
    string Description,
    string Status,
    string? Error,
    int LeaseSeconds,
    DateTimeOffset? MappedAtUtc);

/// <summary>Router UPnP status snapshot matching Bridge <c>/api/control/upnp/status</c> camelCase JSON.</summary>
public sealed record UpnpStatusSnapshot(
    bool Enabled,
    bool Supported,
    bool Discovering,
    string? GatewayAddress,
    string? ExternalIp,
    bool IncludeWebPort,
    bool IncludeGamePorts,
    bool AcknowledgeIpExposure,
    DateTimeOffset? LastUpdatedUtc,
    string? Error,
    IReadOnlyList<UpnpPortMappingSnapshot> Mappings);

/// <summary>Options payload posted to Bridge <c>POST /api/control/upnp/apply</c>.</summary>
public sealed record UpnpApplyOptions(
    bool Enabled,
    bool IncludeWebPort,
    bool IncludeGamePorts,
    bool AcknowledgeIpExposure);

/// <summary>Result wrapper returned by <see cref="IUpnpRouterService"/> operations.</summary>
public sealed record UpnpActionResult(
    bool Ok,
    bool NotAvailable,
    int StatusCode,
    string? Error,
    UpnpStatusSnapshot? Status);

/// <summary>
/// Client service calling the local Bridge's host-only UPnP router mapping endpoints
/// (<c>GET /api/control/upnp/status</c>, <c>GET /api/control/upnp/ports</c>,
/// <c>POST /api/control/upnp/apply</c>, <c>POST /api/control/upnp/refresh</c>,
/// <c>POST /api/control/upnp/clear</c>) with graceful fallback if the C2 engine returns 404.
/// </summary>
public interface IUpnpRouterService
{
    /// <summary>Reads current UPnP status and active mappings.</summary>
    Task<UpnpActionResult> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads desired/planned UPnP port list for enabled realms.</summary>
    Task<UpnpActionResult> GetPortsAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies UPnP port forwarding options.</summary>
    Task<UpnpActionResult> ApplyAsync(UpnpApplyOptions options, CancellationToken cancellationToken = default);

    /// <summary>Refreshes router discovery and active UPnP leases.</summary>
    Task<UpnpActionResult> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Clears all HNMO UPnP port mappings on the router.</summary>
    Task<UpnpActionResult> ClearAsync(CancellationToken cancellationToken = default);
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
    public Task<UpnpActionResult> GetStatusAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Get, "/api/control/upnp/status", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpActionResult> GetPortsAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Get, "/api/control/upnp/ports", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpActionResult> ApplyAsync(UpnpApplyOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var json = JsonSerializer.Serialize(new
        {
            enabled = options.Enabled,
            includeWebPort = options.IncludeWebPort,
            includeGamePorts = options.IncludeGamePorts,
            acknowledgeIpExposure = options.AcknowledgeIpExposure,
        });
        return this.SendAsync(HttpMethod.Post, "/api/control/upnp/apply", json, cancellationToken);
    }

    /// <inheritdoc />
    public Task<UpnpActionResult> RefreshAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Post, "/api/control/upnp/refresh", payload: null, cancellationToken);

    /// <inheritdoc />
    public Task<UpnpActionResult> ClearAsync(CancellationToken cancellationToken = default)
        => this.SendAsync(HttpMethod.Post, "/api/control/upnp/clear", payload: null, cancellationToken);

    private async Task<UpnpActionResult> SendAsync(
        HttpMethod method,
        string relativePath,
        string? payload,
        CancellationToken cancellationToken)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return new UpnpActionResult(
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
                return new UpnpActionResult(
                    Ok: false,
                    NotAvailable: true,
                    StatusCode: 404,
                    Error: L("Automatic UPnP router control is not enabled on this Bridge build yet; use the manual port forwarding instructions below.", "Dịch vụ mở cổng UPnP tự động chưa có trên bản Bridge này; bạn vẫn có thể xem hướng dẫn mở cổng thủ công bên dưới."),
                    Status: null);
            }

            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return new UpnpActionResult(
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
                var statusObj = root.TryGetProperty("status", out var sEl) && sEl.ValueKind == JsonValueKind.Object
                    ? ParseStatus(sEl)
                    : null;
                var err = GetString(root, "error") ?? GetString(root, "message")
                    ?? L("UPnP operation failed.", "Thao tác UPnP thất bại.");
                return new UpnpActionResult(false, false, (int)resp.StatusCode, err, statusObj);
            }

            var parsed = ParseStatus(root.TryGetProperty("status", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object ? wrapped : root);
            return new UpnpActionResult(true, false, (int)resp.StatusCode, null, parsed);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new UpnpActionResult(
                Ok: false,
                NotAvailable: true,
                StatusCode: 0,
                Error: L("Could not reach the UPnP service on Bridge right now.", "Hiện không kết nối được tới dịch vụ UPnP trên Bridge."),
                Status: null);
        }
    }

    private static UpnpStatusSnapshot ParseStatus(JsonElement root)
    {
        var mappings = new List<UpnpPortMappingSnapshot>();
        if (root.TryGetProperty("mappings", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in mArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    mappings.Add(ParseMapping(item));
                }
            }
        }
        else if (root.TryGetProperty("ports", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in pArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    mappings.Add(ParseMapping(item));
                }
            }
        }

        return new UpnpStatusSnapshot(
            Enabled: GetBool(root, "enabled"),
            Supported: !root.TryGetProperty("supported", out var sup) || sup.ValueKind != JsonValueKind.False,
            Discovering: GetBool(root, "discovering"),
            GatewayAddress: GetString(root, "gatewayAddress"),
            ExternalIp: GetString(root, "externalIp"),
            IncludeWebPort: !root.TryGetProperty("includeWebPort", out var iwp) || iwp.ValueKind != JsonValueKind.False,
            IncludeGamePorts: !root.TryGetProperty("includeGamePorts", out var igp) || igp.ValueKind != JsonValueKind.False,
            AcknowledgeIpExposure: GetBool(root, "acknowledgeIpExposure"),
            LastUpdatedUtc: GetDateTimeOffset(root, "lastUpdatedUtc"),
            Error: GetString(root, "error"),
            Mappings: mappings);
    }

    private static UpnpPortMappingSnapshot ParseMapping(JsonElement el)
        => new(
            Protocol: GetString(el, "protocol") ?? "TCP",
            InternalPort: GetInt(el, "internalPort") ?? GetInt(el, "port") ?? 0,
            ExternalPort: GetInt(el, "externalPort") ?? GetInt(el, "port") ?? 0,
            Realm: GetString(el, "realm") ?? GetString(el, "season") ?? string.Empty,
            Description: GetString(el, "description") ?? string.Empty,
            Status: GetString(el, "status") ?? "pending",
            Error: GetString(el, "error"),
            LeaseSeconds: GetInt(el, "leaseSeconds") ?? 0,
            MappedAtUtc: GetDateTimeOffset(el, "mappedAtUtc"));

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

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
