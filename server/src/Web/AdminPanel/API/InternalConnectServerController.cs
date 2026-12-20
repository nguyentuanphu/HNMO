// <copyright file="InternalConnectServerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Loopback-only, host-token-authenticated internal endpoints allowing standalone realm processes
/// to register, renew, and unregister game server entries with a shared ConnectServer.
/// </summary>
[ApiController]
[Route("internal/connect-server")]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public class InternalConnectServerController : ControllerBase
{
    private const string RegistryUnavailableError = "ConnectServer registry is not available. / Dịch vụ đăng ký ConnectServer hiện chưa sẵn sàng.";
    private const string RegistrationFailedError = "ConnectServer registration failed. Check server logs for details. / Đăng ký ConnectServer thất bại. Vui lòng kiểm tra nhật ký máy chủ.";

    /// <summary>
    /// The default lease TTL in seconds reported to registering realm processes.
    /// </summary>
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    private readonly IRemoteConnectServerRegistry? _registry;
    private readonly ILogger<InternalConnectServerController>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="InternalConnectServerController"/> class.
    /// </summary>
    /// <param name="registry">Optional remote ConnectServer registry implementation.</param>
    /// <param name="connectServer">Optional <see cref="IConnectServer"/> fallback wrapped when no dedicated registry is registered.</param>
    /// <param name="logger">Optional logger recording registration failures server-side.</param>
    public InternalConnectServerController(
        IRemoteConnectServerRegistry? registry = null,
        IConnectServer? connectServer = null,
        ILogger<InternalConnectServerController>? logger = null)
    {
        this._registry = registry ?? (connectServer is not null ? new ConnectServerObserverAdapter(connectServer) : null);
        this._logger = logger;
    }

    /// <summary>
    /// Registers or refreshes a game server entry on the shared ConnectServer.
    /// </summary>
    /// <param name="request">The registration payload.</param>
    /// <returns>The registration response, or an authorization/validation error.</returns>
    [HttpPost("register")]
    public IActionResult Register([FromBody] ConnectServerRegisterRequest? request)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (!ConnectServerRegistryValidator.TryValidateRegister(request, out _, out var error))
        {
            return this.BadRequest(new { error });
        }

        if (this._registry is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "connect_server_unavailable", error = RegistryUnavailableError });
        }

        try
        {
            var response = this._registry.Register(request!);
            return this.Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            this._logger?.LogWarning(ex, "Internal ConnectServer registration failed for server {ServerId}.", request?.ServerId);
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "connect_server_registration_failed", error = RegistrationFailedError });
        }
    }

    /// <summary>
    /// Renews a registered game server's lease and updates its connection counts.
    /// </summary>
    /// <param name="request">The heartbeat payload.</param>
    /// <returns>200 OK when refreshed, 404 Not Found when unknown, or an authorization/validation error.</returns>
    [HttpPost("heartbeat")]
    public IActionResult Heartbeat([FromBody] ConnectServerHeartbeatRequest? request)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (!ConnectServerRegistryValidator.TryValidateHeartbeat(request, out var error))
        {
            return this.BadRequest(new { error });
        }

        if (this._registry is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "connect_server_unavailable", error = RegistryUnavailableError });
        }

        if (!this._registry.Heartbeat(request!))
        {
            return this.NotFound(new { error = $"Server {request!.ServerId} is not registered." });
        }

        return this.Ok(new { ok = true, serverId = request!.ServerId });
    }

    /// <summary>
    /// Unregisters a game server entry from the shared ConnectServer.
    /// </summary>
    /// <param name="request">The unregister payload.</param>
    /// <returns>200 OK when removed, 404 Not Found when unknown, or an authorization/validation error.</returns>
    [HttpPost("unregister")]
    public IActionResult Unregister([FromBody] ConnectServerUnregisterRequest? request)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (!ConnectServerRegistryValidator.TryValidateUnregister(request, out var error))
        {
            return this.BadRequest(new { error });
        }

        if (this._registry is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "connect_server_unavailable", error = RegistryUnavailableError });
        }

        if (!this._registry.Unregister(request!))
        {
            return this.NotFound(new { error = $"Server {request!.ServerId} is not registered." });
        }

        return this.Ok(new { ok = true, serverId = request!.ServerId });
    }

    private static bool TokenMatches(string? given, string expected)
    {
        if (string.IsNullOrEmpty(given) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        // Hash both sides to fixed-length SHA-256 digests so comparison does not leak token length.
        var givenHash = SHA256.HashData(Encoding.UTF8.GetBytes(given));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(givenHash, expectedHash);
    }

    private IActionResult? AuthorizeCaller()
    {
        if (!HostComputerRequest.IsFromHostComputer(this.HttpContext)
            || WebsitePrefixMiddleware.IsThroughWebsite(this.Request))
        {
            return this.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (this.Request.Headers.ContainsKey("Origin") || this.Request.Headers.ContainsKey("Sec-Fetch-Site"))
        {
            return this.StatusCode(StatusCodes.Status403Forbidden);
        }

        var expected = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        if (string.IsNullOrEmpty(expected))
        {
            // Fail closed when the host setup secret is unset.
            return this.StatusCode(StatusCodes.Status403Forbidden);
        }

        var given = this.Request.Headers[HostSetupEndpoints.TokenHeaderName].ToString();
        if (!TokenMatches(given, expected))
        {
            return this.StatusCode(StatusCodes.Status401Unauthorized);
        }

        return null;
    }

    private sealed class ConnectServerObserverAdapter : IRemoteConnectServerRegistry
    {
        private readonly IConnectServer _connectServer;
        private readonly ConcurrentDictionary<ushort, (ServerInfo Info, IPEndPoint EndPoint)> _registered = new();

        public ConnectServerObserverAdapter(IConnectServer connectServer)
        {
            this._connectServer = connectServer;
        }

        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
        {
            if (!ConnectServerRegistryValidator.TryValidateRegister(request, out var endPoint, out var error) || endPoint is null)
            {
                throw new ArgumentException(error ?? "Invalid registration request.", nameof(request));
            }

            var serverInfo = new ServerInfo(request.ServerId, request.Description, request.CurrentConnections, request.MaximumConnections);
            this._connectServer.RegisterGameServer(serverInfo, endPoint);
            this._registered[request.ServerId] = (serverInfo, endPoint);
            return new ConnectServerRegisterResponse(true, request.ServerId, DateTime.UtcNow, (int)DefaultLeaseTtl.TotalSeconds);
        }

        public bool Heartbeat(ConnectServerHeartbeatRequest request)
        {
            if (!ConnectServerRegistryValidator.TryValidateHeartbeat(request, out var error))
            {
                throw new ArgumentException(error ?? "Invalid heartbeat request.", nameof(request));
            }

            if (!this._registered.TryGetValue(request.ServerId, out var entry))
            {
                return false;
            }

            if (request.MaximumConnections is > 0 && request.MaximumConnections.Value != entry.Info.MaximumConnections)
            {
                var updated = new ServerInfo(entry.Info.Id, entry.Info.Description, request.CurrentConnections, request.MaximumConnections.Value);
                this._connectServer.RegisterGameServer(updated, entry.EndPoint);
                this._registered[request.ServerId] = (updated, entry.EndPoint);
            }
            else
            {
                this._connectServer.CurrentConnectionsChanged(request.ServerId, request.CurrentConnections);
            }

            return true;
        }

        public bool Unregister(ConnectServerUnregisterRequest request)
        {
            if (!ConnectServerRegistryValidator.TryValidateUnregister(request, out var error))
            {
                throw new ArgumentException(error ?? "Invalid unregister request.", nameof(request));
            }

            if (!this._registered.TryRemove(request.ServerId, out _))
            {
                return false;
            }

            this._connectServer.UnregisterGameServer(request.ServerId);
            return true;
        }
    }
}
