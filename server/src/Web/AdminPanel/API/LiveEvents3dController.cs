// <copyright file="LiveEvents3dController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameServer;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Host-local REST endpoints for 3D live event rooms and AdminPanel <c>/live-view</c> controls.
/// Strictly runs on the host machine (never relayed through the Hub).
/// </summary>
[ApiController]
[Route("api/website/live-events")]
public sealed class LiveEvents3dController : ControllerBase
{
    /// <summary>Lists active live event rooms for a realm.</summary>
    /// <param name="realm">Optional realm key filter (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <returns>Active room metrics list.</returns>
    [HttpGet("rooms")]
    [AllowAnonymous]
    public IActionResult GetRooms([FromQuery] string? realm = null)
    {
        this.Response.Headers.CacheControl = "no-store";
        var hub = EventSpectatorFanoutHub.Default;
        if (!hub.Enabled)
        {
            return this.StatusCode(403, new { error = "feature_disabled" });
        }

        return this.Ok(hub.GetRooms(realm));
    }

    /// <summary>Returns aggregated live event telemetry for <c>/live-view</c>.</summary>
    /// <returns>Viewer counts, KB/s, session MB, drops, and room metrics.</returns>
    [HttpGet("metrics")]
    [Authorize(Policy = AdminPolicies.Administrator)]
    public IActionResult GetMetrics()
    {
        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(EventSpectatorFanoutHub.Default.GetTelemetry());
    }

    /// <summary>Disconnects all viewers inside one live event room.</summary>
    /// <param name="roomId">The target room ID.</param>
    /// <returns>Result payload.</returns>
    [HttpPost("disconnect")]
    [Authorize(Policy = AdminPolicies.Administrator)]
    public IActionResult DisconnectRoom([FromQuery] string roomId)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(roomId) || !EventSpectatorFanoutHub.Default.DisconnectRoomViewers(roomId))
        {
            return this.NotFound(new { error = "room_not_found" });
        }

        return this.Ok(new { ok = true, roomId });
    }

    /// <summary>Disconnects every live event viewer across all rooms immediately.</summary>
    /// <returns>Result payload.</returns>
    [HttpPost("disconnect-all")]
    [Authorize(Policy = AdminPolicies.Administrator)]
    public IActionResult DisconnectAll()
    {
        this.Response.Headers.CacheControl = "no-store";
        EventSpectatorFanoutHub.Default.DisconnectAllViewers();
        return this.Ok(new { ok = true });
    }
}
