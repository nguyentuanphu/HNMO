// <copyright file="InternalHostLeaseController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Loopback-only, host-token-authenticated internal endpoints allowing the web bridge
/// to query, promote, and demote this host process through <see cref="IHostLeaseCoordinator"/>.
/// </summary>
[ApiController]
[Route("internal/ha")]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class InternalHostLeaseController : ControllerBase
{
    private const string CoordinatorUnavailableError = "Host lease coordinator is not available. / Bộ điều phối lease máy chủ hiện chưa sẵn sàng.";
    private const string OperationFailedError = "The high-availability operation failed. Check server logs for details. / Thao tác HA thất bại. Vui lòng kiểm tra nhật ký máy chủ.";

    private readonly IHostLeaseCoordinator? _coordinator;
    private readonly ILogger<InternalHostLeaseController>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="InternalHostLeaseController"/> class.
    /// </summary>
    /// <param name="coordinator">Optional host lease coordinator registered by <c>HNMO.Startup</c>.</param>
    /// <param name="logger">Optional logger recording server-side HA errors.</param>
    public InternalHostLeaseController(
        IHostLeaseCoordinator? coordinator = null,
        ILogger<InternalHostLeaseController>? logger = null)
    {
        this._coordinator = coordinator;
        this._logger = logger;
    }

    /// <summary>Returns the current active/standby lease status for this host process.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The lease snapshot, or 503 if no coordinator is configured.</returns>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (this._coordinator is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "ha_coordinator_unavailable", error = CoordinatorUnavailableError });
        }

        var snapshot = await this._coordinator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return this.Ok(new
        {
            roleKey = snapshot.RoleKey,
            nodeId = snapshot.NodeId,
            role = snapshot.Role.ToString().ToLowerInvariant(),
            canStartListeners = HostLeaseRules.CanStartGameListeners(snapshot.Role),
            leaseHeld = snapshot.LeaseHeld,
            fenceEpoch = snapshot.FenceEpoch,
            lease = snapshot.Lease,
            reason = snapshot.Reason,
        });
    }

    /// <summary>Attempts to promote this node through the PostgreSQL lease store and start listeners when granted.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>200 OK when promoted, 409 Conflict when held by another node or invalid state.</returns>
    [HttpPost("promote")]
    public async Task<IActionResult> Promote(CancellationToken cancellationToken)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (this._coordinator is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { ok = false, reason = "ha_coordinator_unavailable", error = CoordinatorUnavailableError });
        }

        try
        {
            var result = await this._coordinator.PromoteAsync(cancellationToken).ConfigureAwait(false);
            return this.StatusCode(result.StatusCode, new
            {
                ok = result.Ok,
                roleKey = result.Status.RoleKey,
                nodeId = result.Status.NodeId,
                role = result.Status.Role.ToString().ToLowerInvariant(),
                canStartListeners = HostLeaseRules.CanStartGameListeners(result.Status.Role),
                leaseHeld = result.Status.LeaseHeld,
                fenceEpoch = result.Status.FenceEpoch,
                lease = result.Status.Lease,
                reason = result.Reason,
                error = result.Ok ? null : result.Reason,
            });
        }
        catch (InvalidOperationException ex)
        {
            this._logger?.LogWarning(ex, "Internal HA promote failed.");
            return this.StatusCode(StatusCodes.Status409Conflict, new { ok = false, reason = "ha_operation_failed", error = OperationFailedError });
        }
    }

    /// <summary>Drains, stops game/connect listeners, and releases this node's lease.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>200 OK when demoted, 503 when lease release failed, or 409 Conflict on invalid state.</returns>
    [HttpPost("demote")]
    public async Task<IActionResult> Demote(CancellationToken cancellationToken)
    {
        if (this.AuthorizeCaller() is { } authFailure)
        {
            return authFailure;
        }

        this.Response.Headers.CacheControl = "no-store";
        if (this._coordinator is null)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { ok = false, reason = "ha_coordinator_unavailable", error = CoordinatorUnavailableError });
        }

        try
        {
            var result = await this._coordinator.DemoteAsync(cancellationToken).ConfigureAwait(false);
            return this.StatusCode(result.StatusCode, new
            {
                ok = result.Ok,
                roleKey = result.Status.RoleKey,
                nodeId = result.Status.NodeId,
                role = result.Status.Role.ToString().ToLowerInvariant(),
                canStartListeners = HostLeaseRules.CanStartGameListeners(result.Status.Role),
                leaseHeld = result.Status.LeaseHeld,
                fenceEpoch = result.Status.FenceEpoch,
                lease = result.Status.Lease,
                reason = result.Reason,
                error = result.Ok ? null : result.Reason,
            });
        }
        catch (InvalidOperationException ex)
        {
            this._logger?.LogWarning(ex, "Internal HA demote failed.");
            return this.StatusCode(StatusCodes.Status409Conflict, new { ok = false, reason = "ha_operation_failed", error = OperationFailedError });
        }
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
            return this.StatusCode(StatusCodes.Status403Forbidden);
        }

        var given = this.Request.Headers[HostSetupEndpoints.TokenHeaderName].ToString();
        if (!TokenMatches(given, expected))
        {
            return this.StatusCode(StatusCodes.Status401Unauthorized);
        }

        return null;
    }
}
