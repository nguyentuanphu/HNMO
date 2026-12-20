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
    private readonly IHostLeaseCoordinator? _coordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="InternalHostLeaseController"/> class.
    /// </summary>
    /// <param name="coordinator">Optional host lease coordinator registered by <c>HNMO.Startup</c>.</param>
    public InternalHostLeaseController(IHostLeaseCoordinator? coordinator = null)
    {
        this._coordinator = coordinator;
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Host lease coordinator is not available." });
        }

        var snapshot = await this._coordinator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return this.Ok(new
        {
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { ok = false, error = "Host lease coordinator is not available." });
        }

        try
        {
            var result = await this._coordinator.PromoteAsync(cancellationToken).ConfigureAwait(false);
            return this.StatusCode(result.StatusCode, new
            {
                ok = result.Ok,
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
            return this.StatusCode(StatusCodes.Status409Conflict, new { ok = false, reason = "ha_operation_failed", error = ex.Message });
        }
    }

    /// <summary>Drains, stops game/connect listeners, and releases this node's lease.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>200 OK when demoted, or 409 Conflict on invalid state.</returns>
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
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { ok = false, error = "Host lease coordinator is not available." });
        }

        try
        {
            var result = await this._coordinator.DemoteAsync(cancellationToken).ConfigureAwait(false);
            return this.StatusCode(result.StatusCode, new
            {
                ok = result.Ok,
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
            return this.StatusCode(StatusCodes.Status409Conflict, new { ok = false, reason = "ha_operation_failed", error = ex.Message });
        }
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
