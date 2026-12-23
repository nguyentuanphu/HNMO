// <copyright file="UpnpPortForwardingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// AdminPanel-side <see cref="IUpnpPortForwardingService"/> client that delegates UPnP / NAT-PMP / PCP
/// operations to the Bridge loopback endpoints (<c>/api/control/upnp/*</c>).
/// </summary>
public sealed class UpnpPortForwardingService : IUpnpPortForwardingService, IDisposable
{
    private const string HostSetupTokenEnvVar = "HNMO_HOST_SETUP_TOKEN";
    private const string LauncherUnavailableMessageEn = "Launcher control service is unavailable. Ensure the HNMO launcher is running on this computer.";
    private const string LauncherUnavailableMessageVi = "Không thể kết nối dịch vụ điều khiển launcher. Hãy đảm bảo launcher HNMO đang chạy trên máy này.";
    private const string HostOnlyMessageEn = "UPnP / NAT-PMP settings can only be changed directly on the host computer.";
    private const string HostOnlyMessageVi = "Chỉ có thể thay đổi cài đặt UPnP / NAT-PMP trực tiếp trên máy chủ.";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly Func<HttpMessageHandler>? _handlerFactory;
    private readonly Func<string, string?> _envReader;
    private readonly Lazy<HttpClient> _httpClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpnpPortForwardingService"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">Optional HTTP context accessor used to enforce host-computer checks.</param>
    [ActivatorUtilitiesConstructor]
    public UpnpPortForwardingService(IHttpContextAccessor? httpContextAccessor = null)
        : this(httpContextAccessor, handlerFactory: null, envReader: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UpnpPortForwardingService"/> class with injectable transport hooks for tests.
    /// </summary>
    /// <param name="httpContextAccessor">Optional HTTP context accessor used to enforce host-computer checks.</param>
    /// <param name="handlerFactory">Optional factory creating <see cref="HttpMessageHandler"/> instances.</param>
    /// <param name="envReader">Optional environment variable reader.</param>
    public UpnpPortForwardingService(
        IHttpContextAccessor? httpContextAccessor,
        Func<HttpMessageHandler>? handlerFactory,
        Func<string, string?>? envReader = null)
    {
        this._httpContextAccessor = httpContextAccessor;
        this._handlerFactory = handlerFactory;
        this._envReader = envReader ?? Environment.GetEnvironmentVariable;
        this._httpClient = new Lazy<HttpClient>(this.CreateHttpClient, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public async Task<UpnpStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsNonHostRequest())
        {
            return HostOnlySnapshot();
        }

        if (!this.TryGetBridgeEndpoint(out var port, out var token))
        {
            return LauncherUnavailableSnapshot();
        }

        try
        {
            using var req = CreateBridgeRequest(HttpMethod.Get, port, token, "/api/control/upnp/status");
            using var resp = await this._httpClient.Value.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return await TryReadErrorSnapshotAsync(resp, cancellationToken).ConfigureAwait(false)
                    ?? LauncherUnavailableSnapshot();
            }

            return await resp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions, cancellationToken).ConfigureAwait(false)
                ?? LauncherUnavailableSnapshot();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return LauncherUnavailableSnapshot();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<UpnpPortMappingRequest>> ResolveEligiblePortsAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsNonHostRequest())
        {
            return [];
        }

        if (!this.TryGetBridgeEndpoint(out var port, out var token))
        {
            return [];
        }

        try
        {
            using var req = CreateBridgeRequest(HttpMethod.Get, port, token, "/api/control/upnp/ports");
            using var resp = await this._httpClient.Value.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            return await resp.Content.ReadFromJsonAsync<List<UpnpPortMappingRequest>>(JsonOptions, cancellationToken).ConfigureAwait(false)
                ?? [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public async Task<UpnpStatusSnapshot> ApplyAsync(UpnpApplyOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (this.IsNonHostRequest())
        {
            return HostOnlySnapshot();
        }

        if (!this.TryGetBridgeEndpoint(out var port, out var token))
        {
            return LauncherUnavailableSnapshot();
        }

        try
        {
            using var req = CreateBridgeRequest(HttpMethod.Post, port, token, "/api/control/upnp/apply");
            req.Content = JsonContent.Create(options, options: JsonOptions);
            using var resp = await this._httpClient.Value.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return await TryReadErrorSnapshotAsync(resp, cancellationToken).ConfigureAwait(false)
                    ?? LauncherUnavailableSnapshot();
            }

            return await resp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions, cancellationToken).ConfigureAwait(false)
                ?? LauncherUnavailableSnapshot();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return LauncherUnavailableSnapshot();
        }
    }

    /// <inheritdoc />
    public async Task<UpnpStatusSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsNonHostRequest())
        {
            return HostOnlySnapshot();
        }

        if (!this.TryGetBridgeEndpoint(out var port, out var token))
        {
            return LauncherUnavailableSnapshot();
        }

        return await this.PostForSnapshotAsync(port, token, "/api/control/upnp/refresh", cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<UpnpStatusSnapshot> ClearMappingsAsync(CancellationToken cancellationToken = default)
    {
        if (this.IsNonHostRequest())
        {
            return HostOnlySnapshot();
        }

        if (!this.TryGetBridgeEndpoint(out var port, out var token))
        {
            return LauncherUnavailableSnapshot();
        }

        return await this.PostForSnapshotAsync(port, token, "/api/control/upnp/clear", cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._httpClient.IsValueCreated)
        {
            this._httpClient.Value.Dispose();
        }
    }

    private static UpnpStatusSnapshot LauncherUnavailableSnapshot() => new(
        Enabled: false,
        State: UpnpServiceState.Unavailable,
        ActiveProtocol: UpnpProtocolKind.None,
        GatewayAddress: null,
        ExternalIpAddress: null,
        IsCgnatOrDoubleNat: false,
        LastSyncUtc: null,
        ErrorCode: UpnpErrorCodes.LauncherUnavailable,
        MessageEn: LauncherUnavailableMessageEn,
        MessageVi: LauncherUnavailableMessageVi,
        Mappings: []);

    private static UpnpStatusSnapshot HostOnlySnapshot() => new(
        Enabled: false,
        State: UpnpServiceState.Error,
        ActiveProtocol: UpnpProtocolKind.None,
        GatewayAddress: null,
        ExternalIpAddress: null,
        IsCgnatOrDoubleNat: false,
        LastSyncUtc: null,
        ErrorCode: UpnpErrorCodes.HostOnly,
        MessageEn: HostOnlyMessageEn,
        MessageVi: HostOnlyMessageVi,
        Mappings: []);

    private static HttpRequestMessage CreateBridgeRequest(HttpMethod method, int port, string token, string relativeUrl)
    {
        var req = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{relativeUrl}");
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
        return req;
    }

    private static async Task<UpnpStatusSnapshot?> TryReadErrorSnapshotAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await response.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return snapshot is not null && !string.IsNullOrWhiteSpace(snapshot.ErrorCode) ? snapshot : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private async Task<UpnpStatusSnapshot> PostForSnapshotAsync(int port, string token, string relativeUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var req = CreateBridgeRequest(HttpMethod.Post, port, token, relativeUrl);
            using var resp = await this._httpClient.Value.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return await TryReadErrorSnapshotAsync(resp, cancellationToken).ConfigureAwait(false)
                    ?? LauncherUnavailableSnapshot();
            }

            return await resp.Content.ReadFromJsonAsync<UpnpStatusSnapshot>(JsonOptions, cancellationToken).ConfigureAwait(false)
                ?? LauncherUnavailableSnapshot();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return LauncherUnavailableSnapshot();
        }
    }

    private bool IsNonHostRequest()
        => !HostComputerRequest.IsFromHostComputer(this._httpContextAccessor?.HttpContext);

    private bool TryGetBridgeEndpoint(out int port, out string token)
    {
        port = 0;
        token = this._envReader(HostSetupTokenEnvVar) ?? string.Empty;
        return int.TryParse(this._envReader(HostSettingsStore.LauncherWebPortVariableName), out port)
            && port is >= 1 and <= 65535
            && !string.IsNullOrWhiteSpace(token);
    }

    private HttpClient CreateHttpClient()
    {
        if (this._handlerFactory is not null)
        {
            return new HttpClient(this._handlerFactory(), disposeHandler: false) { Timeout = RequestTimeout };
        }

        return new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
        })
        {
            Timeout = RequestTimeout,
        };
    }
}
