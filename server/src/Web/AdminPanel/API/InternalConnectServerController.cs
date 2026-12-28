// <copyright file="InternalConnectServerController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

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
    /// <summary>
    /// The default lease TTL in seconds reported to registering realm processes.
    /// </summary>
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    private readonly IRemoteConnectServerRegistry? _registry;

    /// <summary>
    /// Initializes a new instance of the <see cref="InternalConnectServerController"/> class.
    /// </summary>
    /// <param name="registry">Optional remote ConnectServer registry implementation.</param>
    /// <param name="connectServer">Optional <see cref="IConnectServer"/> fallback wrapped when no dedicated registry is registered.</param>
    public InternalConnectServerController(
        IRemoteConnectServerRegistry? registry = null,
        IConnectServer? connectServer = null)
    {
        // Prefer native IRemoteConnectServerRegistry (e.g. ConnectServer itself) so local server occupancy is checked directly.
        this._registry = registry
            ?? (connectServer is IRemoteConnectServerRegistry remoteRegistry
                ? remoteRegistry
                : connectServer is not null
                    ? new ConnectServerObserverAdapter(connectServer)
                    : null);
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "ConnectServer registry is not available." });
        }

        try
        {
            var response = this._registry.Register(request!);
            return this.Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = ex.Message });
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "ConnectServer registry is not available." });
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "ConnectServer registry is not available." });
        }

        if (!this._registry.Unregister(request!))
        {
            return this.NotFound(new { error = $"Server {request!.ServerId} is not registered." });
        }

        return this.Ok(new { ok = true, serverId = request!.ServerId });
    }

    private static bool TokenMatches(string? given, string expected)
        => !string.IsNullOrEmpty(given)
           && !string.IsNullOrEmpty(expected)
           && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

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

        var expected = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName)?.Trim();
        if (string.IsNullOrEmpty(expected))
        {
            // Fail closed when the host setup secret is unset.
            return this.StatusCode(StatusCodes.Status403Forbidden);
        }

        var given = this.Request.Headers[HostSetupEndpoints.TokenHeaderName].ToString().Trim();
        if (!TokenMatches(given, expected))
        {
            return this.StatusCode(StatusCodes.Status401Unauthorized);
        }

        return null;
    }

    private sealed class ConnectServerObserverAdapter : IRemoteConnectServerRegistry
    {
        private readonly IConnectServer _connectServer;
        private readonly Lock _sync = new();
        private readonly Dictionary<ConnectServerEntryKey, (ushort EffectiveServerId, ServerInfo Info, IPEndPoint EndPoint)> _registered = new();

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

            var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
            ushort effectiveServerId;
            ServerInfo serverInfo;
            lock (this._sync)
            {
                effectiveServerId = this._registered.TryGetValue(key, out var existing)
                    ? existing.EffectiveServerId
                    : this.AllocateEffectiveServerIdUnlocked(key);
                serverInfo = new ServerInfo(effectiveServerId, request.Description, request.CurrentConnections, request.MaximumConnections, request.HumanConnections);
                this._connectServer.RegisterGameServer(serverInfo, endPoint);
                this._registered[key] = (effectiveServerId, serverInfo, endPoint);
            }

            return new ConnectServerRegisterResponse(true, effectiveServerId, DateTime.UtcNow, (int)DefaultLeaseTtl.TotalSeconds);
        }

        public bool Heartbeat(ConnectServerHeartbeatRequest request)
        {
            if (!ConnectServerRegistryValidator.TryValidateHeartbeat(request, out var error))
            {
                throw new ArgumentException(error ?? "Invalid heartbeat request.", nameof(request));
            }

            var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
            lock (this._sync)
            {
                if (!this._registered.TryGetValue(key, out var entry))
                {
                    return false;
                }

                if (request.MaximumConnections is > 0 && request.MaximumConnections.Value != entry.Info.MaximumConnections)
                {
                    var updated = new ServerInfo(entry.EffectiveServerId, entry.Info.Description, request.CurrentConnections, request.MaximumConnections.Value, request.HumanConnections);
                    this._connectServer.RegisterGameServer(updated, entry.EndPoint);
                    this._registered[key] = (entry.EffectiveServerId, updated, entry.EndPoint);
                }
                else
                {
                    this._connectServer.CurrentConnectionsChanged(
                        entry.EffectiveServerId,
                        request.CurrentConnections,
                        request.HumanConnections ?? request.CurrentConnections);
                }

                return true;
            }
        }

        public bool Unregister(ConnectServerUnregisterRequest request)
        {
            if (!ConnectServerRegistryValidator.TryValidateUnregister(request, out var error))
            {
                throw new ArgumentException(error ?? "Invalid unregister request.", nameof(request));
            }

            var key = ConnectServerEntryKey.Create(request.Realm, request.ClientKey, request.ServerId);
            lock (this._sync)
            {
                if (!this._registered.Remove(key, out var entry))
                {
                    return false;
                }

                this._connectServer.UnregisterGameServer(entry.EffectiveServerId);
                return true;
            }
        }

        private ushort AllocateEffectiveServerIdUnlocked(ConnectServerEntryKey key)
        {
            // Fallback adapter cannot inspect ClientVersion, so cap IDs at byte.MaxValue to stay compatible with Season 0 clients.
            // Native ConnectServer instances implement IRemoteConnectServerRegistry and bypass this adapter, checking local occupancy directly.
            const ushort maxId = byte.MaxValue;
            var occupied = new HashSet<ushort>(this._registered.Values.Select(v => v.EffectiveServerId));
            if (key.ServerId <= maxId && !occupied.Contains(key.ServerId))
            {
                return key.ServerId;
            }

            for (int candidate = 1; candidate <= maxId; candidate++)
            {
                var id = (ushort)candidate;
                if (!occupied.Contains(id))
                {
                    return id;
                }
            }

            throw new InvalidOperationException($"No free ConnectServer slot (0..{maxId}) is available for realm '{key.Realm}' client '{key.ClientKey}' server {key.ServerId}.");
        }
    }
}
